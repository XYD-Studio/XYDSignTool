using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace XYDSignTool.Tests
{
    public partial class V13Tests
    {
        static object FrameCall(object target, string method, params object[] args)
        {
            var type = target is string name ? typeof(FrameTemplate).Assembly.GetType("XYDSignTool." + name) : target.GetType();
            return type.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                .Invoke(target is string ? null : target, args);
        }

        static IList ScanFrames(string file, params string[] samples)
        {
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(file, FileShare.Read, true, "");
                var issues = new List<string>();
                var rows = (IList)FrameCall("FrameEditing", "ScanWithSamples", db, file, true, "全部", issues, samples);
                Check(issues.Count == 0, string.Join("\n", issues));
                return rows;
            }
        }

        static void WriteFrames(IList rows)
        {
            var report = (List<string>)FrameCall("FrameEditing", "Write", rows, new string[0]);
            Check(report.Any(s => s.Contains("更新") || s.Contains("写入") || s.Contains("保存")) &&
                !report.Any(s => s.Contains("失败")), string.Join("\n", report));
        }

        static void VerifyExternalFrames(string output)
        {
            var drawing = Path.Combine(output, "external.dwg");
            // Use real dynamic ATTs without any XYD metadata. Include a layout and
            // a similarly named block to exercise both the scope and effective name.
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(Path.Combine(output, "custom-frame.dwg"), FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var master = (BlockTableRecord)tr.GetObject(bt["QA_NEW"], OpenMode.ForRead);
                    var dict = (DBDictionary)tr.GetObject(master.ExtensionDictionary, OpenMode.ForWrite);
                    dict.Remove("XYD_FRAME_V2");
                    foreach (var space in new[] { BlockTableRecord.ModelSpace, BlockTableRecord.PaperSpace })
                    {
                        var owner = (BlockTableRecord)tr.GetObject(bt[space], OpenMode.ForWrite);
                        var br = (BlockReference)FrameCall("FrameBuilder", "Insert", owner, tr, master.ObjectId, Point3d.Origin);
                        if (space == BlockTableRecord.PaperSpace)
                        {
                            var attr = AttributeMappingService.ReadAttributes(br,tr)["子项"];
                            using (var mt = attr.MTextAttribute)
                            {
                                mt.Contents = @"A{\C1;B}C";
                                attr.MTextAttribute = mt;
                            }
                        }
                        else
                        {
                            foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                                if (p.PropertyName == "图幅") p.Value = "A2+0.5";
                        }
                    }
                    tr.Commit();
                }
                CreateFrame(db, "QA_NEW_MOTOR", new Dictionary<string,string>{{"设备", "1"}});
                db.SaveAs(drawing, DwgVersion.AC1027);
            }
            Check(ScanFrames(drawing).Count == 0, "no implicit external rules");
            var rows = ScanFrames(drawing, "QA_NEW");
            Check(rows.Count == 2, "external dynamic block in model and layout");
            AttributeRecord Source(object r) => (AttributeRecord)r.GetType().GetField("Source",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(r);
            var plain = rows.Cast<object>().Single(r => Source(r).Layout == "Model");
            var rich = rows.Cast<object>().Single(r => Source(r).Layout != "Model");
            Check(!Source(plain).Restrictions.ContainsKey("子项") && Source(rich).Restrictions.ContainsKey("子项"),
                "keep external inline formatting read-only");
            plain.GetType().GetProperty("Checked").SetValue(plain, true);
            FrameCall(plain, "Set", "子项", "A\nB");
            FrameCall(plain, "SetWidth", "子项", .7);
            var warnings = (List<string>)FrameCall("FrameRow", "CheckLayouts", rows);
            Check(warnings.Any(w => w.Contains("未定义限高")), "explain missing external height bounds");
            WriteFrames(rows);
            rows = ScanFrames(drawing, "QA_NEW");
            Check(rows.Cast<object>().Any(r => (string)FrameCall(r, "Get", "子项") == "A\nB" &&
                Math.Abs((double)FrameCall(r,"WidthFor","子项") - .7) < .001), "external multiline roundtrip");
            Check(rows.Cast<object>().Any(r => Source(r).Restrictions.ContainsKey("子项") &&
                (string)FrameCall(r, "Get", "子项") == "ABC"), "rich external unchanged");
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(drawing, FileShare.Read, true, "");
                Check(db.OriginalFileVersion == DwgVersion.AC1027 && Directory.GetFiles(output,"external.dwg.XYDBackup_*.bak").Length == 1,
                    "external version and backup");
            }
        }

        static void VerifyTemplateRules(FrameTemplate original)
        {
            var spec = (FrameTemplate)FrameCall(original, "Copy");
            foreach (string invalid in new[]{"","子项"})
            {
                spec.Fields[2].Tag = invalid;
                bool rejected = false;
                try { FrameCall(spec,"Validate"); }
                catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { rejected = true; }
                Check(rejected, "reject blank or duplicate CAD tag");
            }
            spec = (FrameTemplate)FrameCall(original,"Copy");
            var signer = new FrameField { Tag = "专业签名", Kind = "会签", TradeSlot = 7 };
            var date = new FrameField { Tag = "对应日期", Kind = "会签日期", TradeSlot = 7 };
            spec.Fields.AddRange(new[] { signer, date });
            foreach (var s in spec.Sheets)
            {
                s.Points.Add(new FramePosition { Tag = signer.Tag, Hidden = true });
                s.Points.Add(new FramePosition { Tag = date.Tag, Hidden = true });
            }
            FrameCall(spec,"Validate");
            Check(FrameCall(spec,"DateFor",signer) == date, "custom signature and date linked by slot");
            // A legacy XML did not write an AllowWrap element.
            spec.Fields[0].Purpose = "图纸名称";
            var xml = new System.Xml.XmlDocument();
            using (var stream = new MemoryStream())
            {
                new System.Xml.Serialization.XmlSerializer(typeof(FrameTemplate)).Serialize(stream, spec);
                stream.Position = 0;
                xml.Load(stream);
            }
            foreach (System.Xml.XmlNode n in xml.SelectNodes("//AllowWrap|//SourceSize|//Inherited|//Fixed"))
                n.ParentNode.RemoveChild(n);
            using (var stream = new MemoryStream())
            {
                xml.Save(stream);
                stream.Position = 0;
                var old = (FrameTemplate)FrameCall("FrameTemplate","Load",stream);
                Check(old.Fields[0].AllowWrap && old.Sheets.All(sh => sh.SourceSize == null) &&
                    old.Sheets[1].Find("子项").X == -70 && old.Sheets[1].Find("设计").SignX == -117,
                    "load old XML without silently inheriting");
            }
        }

        static void VerifyDuplicateAndProtectedTags(string output)
        {
            using (var db = new Database(true,true))
            {
                var dup = CreateFrame(db,"DUPLICATE",new Dictionary<string,string>{{"编号","A"},{"另一项","B"}});
                var controlled = CreateFrame(db,"CONTROLLED",new Dictionary<string,string>{{"编号","C"}});
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    AttributeReference Attr(ObjectId id, string key)
                    {
                        var attr = AttributeMappingService.ReadAttributes((BlockReference)tr.GetObject(id,OpenMode.ForRead),tr)[key];
                        attr.UpgradeOpen();
                        return attr;
                    }
                    Attr(dup, "另一项").Tag = "编号";
                    var field = new Field(@"%<\AcVar DwgName>%");
                    Attr(controlled, "编号").SetField(field);
                    tr.AddNewlyCreatedDBObject(field,true);
                    tr.Commit();
                }
                var issues = new List<string>();
                var frames = (IList)FrameCall("FrameEditing","ScanWithSamples",db,Path.Combine(output,"protected.dwg"),true,
                    "全部",issues,new[] { "DUPLICATE", "CONTROLLED" });
                Check(frames.Count == 1 && issues.Count == 1 && issues[0].Contains("重复属性标签"), "reject duplicate tags");
                var source = (AttributeRecord)frames[0].GetType().GetField("Source",BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frames[0]);
                Check(source.Restrictions["编号"] == "字段控制","field is read-only");
                FrameCall(frames[0],"SetWidth","编号",.71);
                Check(!(bool)frames[0].GetType().GetProperty("Dirty",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(frames[0]),
                    "no formatting changes for protected fields");
            }
        }

        static void VerifyCustomOnlyFrame(Database source, FrameTemplate original, string output)
        {
            var spec = (FrameTemplate)FrameCall(original,"Copy");
            spec.Fields.RemoveAll(f => f.Tag != "子项");
            foreach (var sheet in spec.Sheets) sheet.Points.RemoveAll(p => p.Tag != "子项");
            spec.Sheets[1].Find("子项").WrapWidth = 60;
            spec.Name = "CUSTOM_ONLY";
            var library = Path.Combine(output,"custom-only.dwg");
            FrameCall("FrameBuilder","Export",source,spec,library);
            var drawing = Path.Combine(output,"scaled.dwg");
            using (var db = new Database(false,true))
            {
                db.ReadDwgFile(library, FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace],OpenMode.ForWrite);
                    var br = (BlockReference)FrameCall("FrameBuilder","Insert",ms,tr,bt[spec.Name],Point3d.Origin);
                    foreach (DynamicBlockReferenceProperty prop in br.DynamicBlockReferencePropertyCollection)
                        if (prop.PropertyName == "图幅") prop.Value = "A2+0.5";
                    br.TransformBy(Matrix3d.Scaling(2, Point3d.Origin));
                    br.TransformBy(Matrix3d.Rotation(.3, Vector3d.ZAxis, Point3d.Origin));
                    tr.Commit();
                }
                db.SaveAs(drawing,DwgVersion.Current);
            }
            var rows = ScanFrames(drawing);
            Check(rows.Count == 1 && (string)rows[0].GetType().GetProperty("Size").GetValue(rows[0]) == "A2+0.5",
                "custom-only template recognized after grip change");
            rows[0].GetType().GetProperty("Checked").SetValue(rows[0], true);
            FrameCall(rows[0],"Set","子项","XYZ");
            FrameCall(rows[0],"SetWidth","子项",.65);
            Check(((List<string>)FrameCall("FrameRow","CheckLayouts",rows)).Count == 0, "scaled text fits");
            WriteFrames(rows);
            using (var db = new Database(false,true))
            {
                db.ReadDwgFile(drawing,FileShare.Read,true,"");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    var br = (BlockReference)tr.GetObject(ms.Cast<ObjectId>().Single(), OpenMode.ForRead);
                    var attr = AttributeMappingService.ReadAttributes(br,tr)["子项"];
                    using (var text = attr.MTextAttribute)
                        Check(Math.Abs(text.TextHeight-10) < .001 && Math.Abs(text.Width-90) < .001 &&
                            Math.Abs(br.Rotation-.3) < 1e-6 && text.ActualWidth <= 90, "scaled rotated fixed-height text");
                    tr.Commit();
                }
            }
        }

        static void VerifyMissingHandle(string output)
        {
            var spec = new FrameTemplate { Name = "QA_HANDLE", LayoutVersion = 3 };
            spec.Fields.Add(new FrameField { Tag = "图名", Value = "PLAN" });
            var s = new FrameSheet { Size = "A2", Width = 594, Height = 420 };
            spec.Sheets.Add(s);
            var path = Path.Combine(output, "handle-test.dwg");
            using (var db = new Database(true,true))
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    var outline = new Line(Point3d.Origin, new Point3d(594,0,0));
                    ms.AppendEntity(outline);
                    tr.AddNewlyCreatedDBObject(outline,true);
                    s.Handles.Add(outline.Handle.ToString());
                    var title = new DBText { Position = new Point3d(500,30,0), Height = 3, TextString = "TITLE" };
                    ms.AppendEntity(title);
                    tr.AddNewlyCreatedDBObject(title,true);
                    s.Handles.Add(title.Handle.ToString());
                    s.Points.Add(new FramePosition { Tag = "图名", X = 500, Y = 30, TextHandle = title.Handle.ToString() });
                    tr.Commit();
                }
                var live = s.Handles.ToList();
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    var old = new DBText { Position = new Point3d(490,30,0), Height = 3, TextString = "OLD" };
                    ms.AppendEntity(old);
                    tr.AddNewlyCreatedDBObject(old,true);
                    s.Handles.Add(old.Handle.ToString());
                    old.Erase();
                    tr.Commit();
                }
                s.Handles.Add("ABCDEF");
                s.Handles.Add("invalid-id");
                string warning = null;
                FrameTemplate Review(bool accept) => (FrameTemplate)FrameCall("FrameBuilder","ReviewSources",db,spec,
                    new Func<string,bool>(message => { warning = message; return accept; }));
                Check(Review(false) == null && warning.Contains("A2") && warning.Contains("ABCDEF") && warning.Contains("3 个") &&
                    s.Handles.Count == 5 && !File.Exists(path), "decline cleanup without modifying the template");
                var ready = Review(true);
                Check(ready.Sheets[0].Handles.SequenceEqual(live) && s.Handles.Count == 5 &&
                    ready.Sheets[0].Find("图名").TextHandle == live[1], "remove only missing background references");
                FrameCall("FrameBuilder","Export",db,ready,path);
                Check(File.Exists(path) && CustomBlockLibraryStore.ScanInsertableBlockNames(path,out var error).Count == 1,
                    "recovered frame available after reopen");
                var originalPoint = s.Find("图名");
                FrameCall("FrameBuilder","ReplaceSelection",s,new[]{live[0]});
                Check(originalPoint.NeedsReview && originalPoint.X == 500 && originalPoint.Y == 30,
                    "reselect keeps position and prompts for a replacement text");
                s.Handles = new List<string> { "ABCDEF", live[1] };
                bool refused = false;
                try { Review(true); }
                catch(TargetInvocationException e) when (e.InnerException is InvalidDataException &&
                    e.InnerException.Message.Contains("重选图元")) { refused = true; }
                Check(refused, "do not export a template without a usable background");
            }
        }

        static void VerifyClientWrapBox(string output)
        {
            var spec = new FrameTemplate { Name = "QA_CLIENT", LayoutVersion = 3 };
            var sheet = new FrameSheet { Size = "A2", BaseX = 200000, BaseY = 50000, Left = -594, Width = 594, Height = 420 };
            var client = new FrameField { Tag = "建设单位", Purpose = "建设单位", AllowWrap = true, Value = "建设单位" };
            var ordinary = new FrameField { Tag = "图号", Rotation = .25, Justification = (int)AttachmentPoint.BaseLeft };
            spec.Fields.AddRange(new[] { client, ordinary });
            sheet.Points.Add(new FramePosition { Tag = ordinary.Tag, X = -90, Y = 8 });
            spec.Sheets.Add(sheet);
            var path = Path.Combine(output,"client-wrap.dwg");
            using (var source = new Database(true,true))
            {
                using (var tr = source.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(source.BlockTableId,OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace],OpenMode.ForWrite);
                    var line = new Line(new Point3d(199406,50000,0),new Point3d(200000,50000,0));
                    ms.AppendEntity(line);
                    tr.AddNewlyCreatedDBObject(line,true);
                    sheet.Handles.Add(line.Handle.ToString());
                    var original = new MText { Location = new Point3d(199915,50018,0), Attachment = AttachmentPoint.MiddleCenter,
                        Rotation = 0, TextHeight = 3, Width = 50, Contents = client.Tag };
                    ms.AppendEntity(original);
                    tr.AddNewlyCreatedDBObject(original,true);
                    sheet.Handles.Add(original.Handle.ToString());
                    void Bind() => FrameCall("FrameWizard","BindText",spec,sheet,client,original,tr,false);
                    Bind();
                    var pos = sheet.Find(client.Tag);
                    client.Rotation = Math.PI * 2;
                    bool Needs(string expected)
                    {
                        try { FrameCall(spec,"Validate"); }
                        catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException)
                        {
                            var msg = ex.InnerException.Message;
                            return msg.Contains("建设单位") && msg.Contains("A2") && msg.Contains(expected);
                        }
                        return false;
                    }
                    Check(Needs("尚未框选换行区域"), "native MTEXT width is not a measured cell height");
                    pos.WrapWidth = 50;
                    pos.WrapHeight = 14;
                    pos.X = -10;
                    Check(Needs("超出外框"), "report actual wrap boundary");
                    pos.X = -80;
                    pos.Y = 21;
                    Bind();
                    Check(pos.X == -80 && pos.Y == 21 && pos.WrapWidth == 50 && pos.WrapHeight == 14,
                        "reselecting original text preserves explicit box");
                    Check(original.Location.DistanceTo(new Point3d(199915,50018,0)) < .001 && original.Width == 50,
                        "source text unchanged");
                    tr.Commit();
                }
                client.Rotation = Math.PI * 2;
                client.Justification = (int)AttachmentPoint.BaseLeft;
                spec = (FrameTemplate)FrameCall(spec, "Copy");
                FrameCall("FrameBuilder","Export",source,spec,path);
                Check(spec.Fields[0].Rotation == 0 && spec.Fields[0].Justification == (int)AttachmentPoint.MiddleCenter &&
                    spec.Fields[1].Rotation == .25 && spec.Fields[1].Justification == (int)AttachmentPoint.BaseLeft,
                    "normalize only the boxed field after XML round trip");
            }
            using (var db = new Database(false,true))
            {
                db.ReadDwgFile(path,FileShare.Read,true,"");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
                    var root = (BlockTableRecord)tr.GetObject(bt[spec.Name],OpenMode.ForRead);
                    var def = root.Cast<ObjectId>().Select(id => tr.GetObject(id,OpenMode.ForRead))
                        .OfType<AttributeDefinition>().Single(a => a.Tag == client.Tag);
                    Check(def.IsMTextAttributeDefinition, "wrapped client attribute");
                    using (var mt = def.MTextAttributeDefinition)
                        Check(mt.Attachment == AttachmentPoint.MiddleCenter && Math.Abs(Math.Cos(mt.Rotation)-1) < 1e-8 &&
                            mt.Location.DistanceTo(new Point3d(-80,21,0)) < .001 && Math.Abs(mt.Width-50) < .001 &&
                            Math.Abs(mt.TextHeight-3) < .001, "saved client centered at selected cell with original height");
                    tr.Commit();
                }
            }
        }

        static void VerifyCopiedFrameText(string output)
        {
            var spec = new FrameTemplate { Name = "QA_COPIED_TEXT", LayoutVersion = 3 };
            var sheet = new FrameSheet { Size = "A2", BaseX = 1700, BaseY = 850, Left = -594, Bottom = -10, Width = 594, Height = 420 };
            spec.Sheets.Add(sheet);
            var number = new FrameField { Tag = "编号", Height = 3, HeightSpecifiedByUser = true, Value = "B01" };
            var note = new FrameField { Tag = "说明", Value = "NOTE" };
            spec.Fields.AddRange(new[] { number, note });
            var library = Path.Combine(output, "copied-text.dwg");
            using (var db = new Database(true,true))
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    var ps = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.PaperSpace], OpenMode.ForWrite);
                    void Append(Entity entity, BlockTableRecord owner)
                    {
                        owner.AppendEntity(entity);
                        tr.AddNewlyCreatedDBObject(entity,true);
                    }
                    var original = new DBText { TextString = "LABEL", Position = new Point3d(1500,900,0), Height = 5 };
                    Append(original, ms);
                    sheet.Handles.Add(original.Handle.ToString());
                    // Snapshot already taken. All later copies have different handles.
                    DBText CopyTo(double offset, BlockTableRecord owner)
                    {
                        var copy = (DBText)original.Clone();
                        copy.TransformBy(Matrix3d.Displacement(new Vector3d(offset,0,0)));
                        Append(copy, owner);
                        return copy;
                    }
                    var copyInFrame = CopyTo(100, ms);
                    var outside = CopyTo(260, ms);
                    var anotherLayout = CopyTo(100, ps);
                    var multiline = new MText { Location = new Point3d(1650,930,0), TextHeight = 4,
                        Contents = "ADDED", Attachment = AttachmentPoint.MiddleCenter };
                    Append(multiline, ms);
                    void Pick(FrameField f, Entity text, bool handleOnly = false) =>
                        FrameCall("FrameWizard","BindText",spec,sheet,f,text,tr,handleOnly);
                    void Reject(Entity entity, string message)
                    {
                        try { Pick(note,entity); }
                        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException &&
                            e.InnerException.Message.Contains(message)) { return; }
                        throw new InvalidOperationException("Expected rejection " + message);
                    }
                    Pick(number,copyInFrame);
                    Pick(number,copyInFrame);
                    Reject(copyInFrame, "已绑定");
                    Reject(outside, "外框之外");
                    Reject(anotherLayout, "模型空间或布局");
                    Check(sheet.Handles.Count == 2 && sheet.Points.Count == 1 && sheet.Find(number.Tag).X == -100 &&
                        sheet.Find(number.Tag).Y == 50 && number.Height == 3, "add only picked copy, retain height and offset");
                    Pick(note,multiline);
                    Check(sheet.Handles.Count == 3 && note.Height == 4 && sheet.Find(note.Tag).TextHandle == multiline.Handle.ToString(),
                        "accept newly drawn MTEXT");
                    var linked = new FrameSheet { Size = "A2+1", SourceSize = "A2", BaseX = 3000, BaseY = 850,
                        Left = -1188, Bottom = -10, Width = 1188, Height = 420 };
                    var extra = CopyTo(1380, ms);
                    var line = new Line(new Point3d(1812,840,0),new Point3d(3000,840,0));
                    Append(line,ms);
                    linked.Handles.Add(line.Handle.ToString());
                    sheet.Find(number.Tag).Fixed = true;
                    spec.Sheets.Add(linked);
                    FrameCall(spec,"ResolvePositions",db);
                    Check(linked.Find(number.Tag).NeedsReview,"manual binding required");
                    FrameCall("FrameWizard","BindText",spec,linked,number,extra,tr,true);
                    FrameCall(spec,"ResolvePositions",db);
                    var chosen = linked.Find(number.Tag);
                    Check(!chosen.NeedsReview && chosen.Inherited && chosen.X == -100 && chosen.TextHandle == extra.Handle.ToString(),
                        "manual binding of a copied label does not move inherited point");
                    spec.Sheets.Remove(linked);
                    tr.Commit();
                }
                spec = (FrameTemplate)FrameCall(spec,"Copy");
                Check(spec.Sheets[0].Points.All(p => spec.Sheets[0].Handles.Contains(p.TextHandle)), "XML retains added handles");
                FrameCall("FrameBuilder","Export",db,spec,library);
            }
            using (var db = new Database(false,true))
            {
                db.ReadDwgFile(library,FileShare.Read,true,"");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
                    var master = (BlockTableRecord)tr.GetObject(bt[spec.Name],OpenMode.ForRead);
                    var items = master.Cast<ObjectId>().Select(id => tr.GetObject(id,OpenMode.ForRead)).ToList();
                    var background = items.OfType<BlockReference>()
                        .SelectMany(br => ((BlockTableRecord)tr.GetObject(br.BlockTableRecord,OpenMode.ForRead)).Cast<ObjectId>())
                        .Select(id => tr.GetObject(id,OpenMode.ForRead)).ToList();
                    Check(items.OfType<AttributeDefinition>().Count() == 2 && background.OfType<DBText>().Single().TextString == "LABEL" &&
                        !background.OfType<MText>().Any(), "original retained, copied texts converted exactly once");
                    tr.Commit();
                }
            }
        }

        static void VerifyFrameWorkflow(string output)
        {
            var spec = new FrameTemplate { Name = "QA_NEW", LayoutVersion = 3 };
            spec.Fields.Add(new FrameField { Tag = "子项", Height = 5, WidthFactor = .8, Value = "ABC", AllowWrap = true });
            spec.Fields.Add(new FrameField { Tag = "设计", Kind = "岗位" });
            spec.Fields.Add(new FrameField { Tag = "另一个编号", Value = "A", Purpose = "图纸编号" });
            spec.Fields.Add(new FrameField { Tag = "左图号", Value = "A", Purpose = "图纸编号" });
            spec.Fields.Add(new FrameField { Tag = "加长说明", AllowWrap = true });
            var library = Path.Combine(output, "custom-frame.dwg");
            var file = Path.Combine(output, "width.dwg");
            using (var source = new Database(true, true))
            {
                using (var tr = source.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(source.BlockTableId, OpenMode.ForRead);
                    var owner = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    foreach (var size in new[] { "A2", "A2+0.5", "A2+1" })
                    {
                        double x = 1000 + spec.Sheets.Count * 1500;
                        var sheet = new FrameSheet { Size = size, Width = 594 + 297 * spec.Sheets.Count,
                            Height = 420, BaseX = x, BaseY = 100, Bottom = 0 };
                        sheet.Left = -sheet.Width;
                        var line = new Line(new Point3d(x - sheet.Width,100,0), new Point3d(x,100,0));
                        owner.AppendEntity(line);
                        tr.AddNewlyCreatedDBObject(line, true);
                        sheet.Handles.Add(line.Handle.ToString());
                        var text = new DBText { Position = new Point3d(x - 80, 125, 0), Height = 5, TextString = "原文字" };
                        owner.AppendEntity(text);
                        tr.AddNewlyCreatedDBObject(text, true);
                        sheet.Handles.Add(text.Handle.ToString());
                        if (size == "A2")
                        {
                            sheet.Points.Add(new FramePosition { Tag = "子项", X = -80, Y = 25, WrapWidth = 45, WrapHeight = 13,
                                Fixed = true, TextHandle = text.Handle.ToString() });
                            sheet.Points.Add(new FramePosition { Tag = "设计", X = -90, Y = 35, SignX = -120, SignY = 35,
                                Width = 20, Height = 8, Fixed = true });
                        }
                        else sheet.SourceSize = "A2";
                        sheet.Points.Add(new FramePosition { Tag = "另一个编号", X = -40, Y = 8 });
                        sheet.Points.Add(new FramePosition { Tag = "左图号", X = 35 - sheet.Width, Y = 390 });
                        sheet.Points.Add(new FramePosition { Tag = "加长说明", Hidden = size == "A2",
                            X = -95, Y = 60, WrapWidth = size == "A2" ? 0 : 49, WrapHeight = size == "A2" ? 0 : 14 });
                        spec.Sheets.Add(sheet);
                    }
                    tr.Commit();
                }
                var review = (FrameTemplate)FrameCall(spec, "Copy");
                review.Sheets[1].Handles.RemoveAt(1);
                using (var tr = source.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(source.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    var text = new DBText { Position = new Point3d(review.Sheets[2].BaseX - 80,125,0), Height = 5, TextString = "同位置的栏名" };
                    ms.AppendEntity(text);
                    tr.AddNewlyCreatedDBObject(text, true);
                    review.Sheets[2].Handles.Add(text.Handle.ToString());
                    tr.Commit();
                }
                FrameCall(review, "ResolvePositions", source);
                Check(review.Sheets.Skip(1).All(sh => sh.Find("子项").NeedsReview && sh.Find("子项").TextHandle == null), "missing and ambiguous text");
                bool blocked = false;
                try { FrameCall(review, "Validate"); }
                catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException &&
                    ex.InnerException.Message.Contains("核对原文字")) { blocked = true; }
                Check(blocked, "unresolved text must block export");
                review.Sheets[1].Find("子项").NeedsReview = false;
                review.Sheets[2].Find("子项").TextHandle = review.Sheets[2].Handles[1];
                review.Sheets[2].Find("子项").NeedsReview = false;
                FrameCall(review, "ResolvePositions", source);
                FrameCall(review, "Validate");
                Check(review.Sheets[1].Find("子项").TextHandle == null &&
                    review.Sheets[2].Find("子项").TextHandle == review.Sheets[2].Handles[1], "confirmed blank and manual choice");
                FrameCall(spec, "ResolvePositions", source);
                var local = spec.Sheets[1].Find("子项");
                Check(local.Inherited && local.TextHandle == spec.Sheets[1].Handles[1] && local.X == -80 &&
                    local.WrapWidth == 45, "target text handle and box");
                FrameCall("FrameTemplate", "Detach", local);
                local.X = -70;
                spec = (FrameTemplate)FrameCall(spec, "Copy");
                spec.Sheets[0].Find("子项").Y += 2;
                spec.Sheets[0].Find("设计").SignX += 3;
                FrameCall("FrameBuilder", "Export", source, spec, library);
                Check(spec.Sheets[1].Find("子项").Y == 25 && spec.Sheets[2].Find("子项").Y == 27 &&
                    spec.Sheets.All(x => x.Find("设计").SignX == -117), "inherited signatures and per-field exception");
                VerifyTemplateRules(spec);
                VerifyCustomOnlyFrame(source,spec,output);
                var independent = new FrameSheet { Size = "A3" };
                spec.Sheets.Add(independent);
                FrameCall(spec,"ResolvePositions",source);
                Check(independent.Points.Count == 0 && (string)FrameCall("FrameTemplate","StandardSize","A2+0.5") == "A2" &&
                    FrameCall("FrameTemplate","StandardSize","A3") == null, "independent size unaffected");
                spec.Sheets.Remove(independent);
                spec.Dynamic = false;
                var separate = Path.Combine(output,"custom-independent.dwg");
                FrameCall("FrameBuilder","Export",source,spec,separate);
                Check(CustomBlockLibraryStore.ScanInsertableBlockNames(separate, out var error).Count == 3, "independent roots " + error);
            }
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(library, FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    for (int i = 0; i < 2; i++)
                        FrameCall("FrameBuilder", "Insert", ms, tr, bt[spec.Name], new Point3d(i * 1400,0,0));
                    tr.Commit();
                }
                foreach (var name in new[] { "OFFICE_Q", "OFFICE_Q", "OFFICE_Q_OTHER" })
                    CreateFrame(db, name, new Dictionary<string,string>{{"自编号", "123"}}, transformed:false);
                db.SaveAs(file, DwgVersion.Current);
            }
            var rows = ScanFrames(file);
            Check(rows.Count == 2, "plugin frames");
            void SelectRow(object row) => row.GetType().GetProperty("Checked").SetValue(row, true);
            double Factor(object row) => (double)FrameCall(row, "WidthFor", "子项");
            var first = rows[0];
            Check((bool)FrameCall(first, "CanWrap", "加长说明") && !(bool)FrameCall(first, "CanWrap", "左图号"),
                "multiline only visible after switching size");
            FrameCall(first,"Set","左图号","A\nB");
            Check((string)FrameCall(first, "Get", "左图号") == "A B", "single line normalization");
            FrameCall(first,"Set","左图号","A");
            SelectRow(first);
            FrameCall(first, "SetWidth", "子项", .65);
            Check(((IList)FrameCall("FrameEditing", "Pending", rows)).Count == 1, "width only is dirty");
            WriteFrames(rows);
            rows = ScanFrames(file);
            Check(Math.Abs(Factor(rows[0]) - .65) < 1e-6 && Math.Abs(Factor(rows[1]) - .8) < 1e-6,
                "independent widths " + Factor(rows[0]) + " " + Factor(rows[1]));
            first = rows[0];
            SelectRow(first);
            const string multiline = "ABCDEFGHIJKLMNOPQRSTUVWXYZ\n第二行\n末行";
            FrameCall(first, "Set", "子项", multiline);
            FrameCall(first, "Set", "另一个编号", "B");
            var warnings = (List<string>)FrameCall("FrameRow", "CheckLayouts", rows);
            Check(warnings.Any(x => x.Contains("超高") && x.Contains("超宽")), "measure overflow " + string.Join("/",warnings));
            Check((string)FrameCall(ScanFrames(file)[0],"Get","子项") == "ABC", "preview does not write");
            WriteFrames(rows);
            rows = ScanFrames(file, "OFFICE_Q");
            Check(rows.Count == 4, "sample exact match");
            Check((string)FrameCall(rows[0], "Get", "子项") == multiline && (string)FrameCall(rows[0], "Get", "左图号") == "A",
                "preserve explicit lines and independent duplicate role");
            SelectRow(rows[2]);
            SelectRow(rows[0]);
            FrameCall(rows[0], "Set", "自编号", "567");
            FrameCall(rows[0], "SetWidth", "自编号", .72);
            Check((string)FrameCall(rows[0], "Get", "自编号") == "", "no addition of missing tag in mixed selection");
            FrameCall(rows[2], "Set", "自编号", "567");
            FrameCall(rows[2], "SetWidth", "自编号", .72);
            WriteFrames(rows);
            rows = ScanFrames(file, "OFFICE_Q");
            Check((string)FrameCall(rows[2],"Get","自编号") == "567" && (string)FrameCall(rows[3],"Get","自编号") == "123", "external sample");
            Check(Math.Abs((double)FrameCall(rows[2], "WidthFor", "自编号") - .72) < 1e-6, "external single line width");
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(file, FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    var br = (BlockReference)tr.GetObject(ms.Cast<ObjectId>().First(), OpenMode.ForRead);
                    using (var text = AttributeMappingService.ReadAttributes(br,tr)["子项"].MTextAttribute)
                        Check(Math.Abs(text.TextHeight - 5) < .001 && text.ActualWidth > 45, "fixed height and manual line width " + text.Contents);
                    tr.Commit();
                }
            }
            var copy = Path.Combine(output, "automatic.dwg");
            File.Copy(file, copy);
            var stale = ScanFrames(copy);
            rows = ScanFrames(copy);
            const string automatic = "THE SAME LONG NAME IS WRAPPED AUTOMATICALLY";
            foreach (var row in rows)
            {
                SelectRow(row);
                FrameCall(row, "SetWidth", "子项", .713456);
                FrameCall(row, "Set", "子项", automatic);
            }
            WriteFrames(rows);
            SelectRow(stale[0]);
            FrameCall(stale[0],"SetWidth", "子项", .99);
            var conflict = (List<string>)FrameCall("FrameEditing", "Write", stale, new string[0]);
            Check(conflict.Any(x => x.Contains("已改变")), "source changes after scan must block stale writes");
            rows = ScanFrames(copy);
            Check(rows.Cast<object>().All(r => (string)FrameCall(r,"Get","子项") == automatic && Math.Abs(Factor(r)-.713456) < .0001),
                "automatic wrap does not create explicit breaks or affect other widths");
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(copy, FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    var br = (BlockReference)tr.GetObject(ms.Cast<ObjectId>().First(), OpenMode.ForRead);
                    using (var text = AttributeMappingService.ReadAttributes(br,tr)["子项"].MTextAttribute)
                        Check(Math.Abs(text.TextHeight - 5) < .001 && Math.Abs(text.Width - 45) < .001 && text.ActualHeight > 5.01,
                            "automatic column restored after manual breaks");
                    tr.Commit();
                }
            }
        }
    }
}
