using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool.Tests
{
    public partial class V13Tests
    {
        // No customer assets. Compose two samples entirely from primitives in a scratch database.
        private static void VerifyV20Frames(string output)
        {
            var people = typeof(FrameTemplate).Assembly.GetType("XYDSignTool.FramePeople");
            object Names(string method, params object[] args) =>
                people.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
            const string roster = "张  伟1、李　明2;王五，张三；赵六,周七";
            Check(((string[])Names("Keys", roster)).SequenceEqual(new[] { "张伟1", "李明2", "王五", "张三", "赵六", "周七" }), "signature keys");
            string display = (string)Names("Display", roster);
            Check(display == "张  伟、李　明;王五，张三；赵六,周七", "printed name spacing without numbers");
            Check((string)Names("Restore", display, roster) == roster, "staff number round trip");
            Check((string)Names("Restore", "新人、李明", roster) == "新人、李明2", "do not transfer staff numbers");
            var spec = new FrameTemplate { Name = "QA_FRAME" };
            spec.Fields.Add(new FrameField { Tag = "标题", Purpose = "图纸名称", Value = "平面图" });
            spec.Fields.Add(new FrameField { Tag = "子项名称", Purpose = "子项名称" });
            spec.Fields.Add(new FrameField { Tag = "版次", Purpose = "当前版本", Value = "B" });
            spec.Fields.Add(new FrameField { Tag = "记录版次", Purpose = "版本号", Row = 1, Kind = "修订", Value = "C" });
            spec.Fields.Add(new FrameField { Tag = "审核", Purpose = "审核", Kind = "岗位" });
            spec.Fields.Add(new FrameField { Tag = "比例", Purpose = "图纸比例", Value = "1:100" });
            spec.Fields.Add(new FrameField { Tag = "图号", Purpose = "图纸编号", Value = "A-1" });
            const string project = "公共服务中心改扩建及周边配套设施提升工程（一期）";
            spec.Fields.Add(new FrameField { Tag = "工程", Purpose = "项目名称", Value = project });
            var builder = typeof(FrameTemplate).Assembly.GetType("XYDSignTool.FrameBuilder");
            var export = builder.GetMethod("Export", BindingFlags.Static | BindingFlags.NonPublic);
            using (var source = new Database(true, true))
            {
                using (var tx = source.TransactionManager.StartTransaction())
                {
                    var table = (BlockTable)tx.GetObject(source.BlockTableId, OpenMode.ForRead);
                    var space = (BlockTableRecord)tx.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    foreach (int width in new[] { 420, 594 })
                    {
                        int height = width == 420 ? 297 : 420;
                        int x = width == 420 ? 0 : 500;
                        var sheet = new FrameSheet { Size = width == 420 ? "A3" : "A2", Width = width, Height = height, BaseX = x };
                        string Add(Entity e)
                        {
                            space.AppendEntity(e);
                            tx.AddNewlyCreatedDBObject(e, true);
                            sheet.Handles.Add(e.Handle.ToString());
                            return e.Handle.ToString();
                        }
                        var outline = new Polyline();
                        foreach (var p in new[] { new Point2d(x,0), new Point2d(x+width,0), new Point2d(x+width,height), new Point2d(x,height) })
                            outline.AddVertexAt(outline.NumberOfVertices, p, 0, 0, 0);
                        outline.Closed = true;
                        Add(outline);
                        int y = 10;
                        foreach (var field in spec.Fields)
                        {
                            string text = Add(new DBText { Position = new Point3d(x+width-40,y,0), TextString = "原文字", Height = 2 });
                            sheet.Points.Add(new FramePosition { Tag = field.Tag, X = width-40, Y = y, TextHandle = text,
                                WrapWidth = field.Tag == "工程" ? (width == 420 ? 32 : 52) : 0,
                                WrapHeight = field.Tag == "工程" ? 8 : 0,
                                SignX = width-15, SignY = y, Width = 20, Height = 6 });
                            y += 10;
                        }
                        spec.Sheets.Add(sheet);
                    }
                    tx.Commit();
                }
                foreach (var kind in new[] { "separate", "variable", "compact", "compact-separate", "native", "native-separate" })
                {
                    spec.LayoutVersion = kind.StartsWith("native") ? 3 : 0;
                    bool dynamic = !kind.EndsWith("separate", StringComparison.Ordinal);
                    spec.Dynamic = dynamic;
                    spec.CompactProperties = kind.StartsWith("compact", StringComparison.Ordinal);
                    spec.UseSongFont = spec.CompactProperties;
                    var file = Path.Combine(output, kind + ".dwg");
                    export.Invoke(null, new object[] { source, spec, file });
                    var names = CustomBlockLibraryStore.ScanInsertableBlockNames(file, out var error);
                    Check(error == null && names.Count == (dynamic ? 1 : 2), "custom library roots " + error);
                    using (var db = new Database(false, true))
                    {
                        db.ReadDwgFile(file, FileShare.Read, true, "");
                        var id = CreateFrame(db, names[0], new Dictionary<string,string> { ["子项名称"] = "一号楼" });
                        using (var tx = db.TransactionManager.StartTransaction())
                        {
                            var br = (BlockReference)tx.GetObject(id, OpenMode.ForWrite);
                            Check(br.IsDynamicBlock == dynamic, "output kind");
                            if (dynamic)
                            {
                                foreach (DynamicBlockReferenceProperty prop in br.DynamicBlockReferencePropertyCollection)
                                    if (prop.PropertyName == "图幅") prop.Value = "A2";
                                var grips = new GripDataCollection();
                                br.GetGripPoints(grips, 1, 5, Vector3d.ZAxis, (GetGripPointsFlags)0);
                                Check(grips.Count == 2, "native paper grip plus insertion point");
                            }
                            var attrs = AttributeMappingService.ReadAttributes(br, tx);
                            if (spec.LayoutVersion == 3)
                            {
                                var block = (BlockTableRecord)tx.GetObject(br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord, OpenMode.ForRead);
                                Check(block.BlockScaling == BlockScaling.Uniform, "uniform frame scaling");
                                var tags = br.AttributeCollection.Cast<ObjectId>().Select(i => ((AttributeReference)tx.GetObject(i, OpenMode.ForRead)).Tag).ToList();
                                Check(tags.Count == spec.Fields.Count && tags.Take(3).SequenceEqual(new[] { "标题", "图号", "比例" }), "native group order");
                                Check(attrs["工程"].IsMTextAttribute, "multiline attribute");
                            }
                            else if (spec.CompactProperties)
                            {
                                var tags = br.AttributeCollection.Cast<ObjectId>().Select(i => ((AttributeReference)tx.GetObject(i, OpenMode.ForRead)).Tag);
                                Check(tags.SequenceEqual(new[] { "标题", "图号", "比例" }), "compact native attribute order");
                                Check(attrs.Values.All(a => a.TextStyleName == "XYD_FRAME_SimSun"), "frame font");
                            }
                            else
                                Check(attrs["子项名称"].TextString == "一号楼" && attrs["记录版次"].TextString == "C", "shared values");
                            var active = (BlockTableRecord)tx.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                            var children = active.Cast<ObjectId>().Select(i=>tx.GetObject(i,OpenMode.ForRead))
                                .OfType<BlockReference>().Where(b=>b.Visible);
                            int wrapped = 0;
                            foreach (var child in children)
                            {
                                var layer = (BlockTableRecord)tx.GetObject(child.BlockTableRecord, OpenMode.ForRead);
                                Check(!layer.Cast<ObjectId>().Any(i=>tx.GetObject(i,OpenMode.ForRead) is DBText text && !(text is AttributeDefinition)), "remove converted originals");
                                foreach (var m in layer.Cast<ObjectId>().Select(i => tx.GetObject(i, OpenMode.ForRead)).OfType<MText>())
                                {
                                    Check(m.Text == project && m.ActualHeight <= 8.01 && m.ActualWidth <= 52.01, "wrapped project bounds");
                                    wrapped++;
                                }
                            }
                            Check(wrapped == (spec.CompactProperties ? 1 : 0), "one visible name per sheet");
                            tx.Commit();
                        }
                        var result = TitleBlockExtractor.ScanDatabase(db, file).Single();
                        Check(result.DrawTitle == "平面图" && result.Version == "B" && result.PageSize == "A2", "directory mapping");
                        var corners = (Point3d[])typeof(TitleBlockModel).GetProperty("PlotCorners", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(result);
                        Check(Math.Abs(corners[0].DistanceTo(corners[1])-1188)<.001, "rotated print boundary");
                        if (kind == "compact")
                        {
                            CreateFrame(db, names[0], new Dictionary<string, string> { ["图号"] = "A-2" });
                            db.SaveAs(Path.Combine(output, "selection.dwg"), DwgVersion.Current);
                        }
                        if (kind == "native")
                            VerifyBackgroundFrames(db, names[0], output);
                    }
                }
            }
            var type = typeof(FrameTemplate).Assembly.GetType("XYDSignTool.FrameEditorWindow");
            var editor = (System.Windows.Window)Activator.CreateInstance(type, true);
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var input = new AttributeSource { Path = Path.Combine(output, "selection.dwg") };
                void Load() => type.GetMethod("Load", flags).Invoke(editor, new object[] { new[] { input }, "全部" });
                Load();
                var rows = (System.Collections.IList)type.GetField("rows", flags).GetValue(editor);
                Check(rows.Count == 2, "both frames loaded");
                var selected = rows[0].GetType().GetProperty("Checked");
                Check(rows.Cast<object>().All(r => (bool)selected.GetValue(r)), "all frames checked by default");
                selected.SetValue(rows[0], false);
                Load();
                Check(rows.Count == 2 && !(bool)selected.GetValue(rows[0]) && (bool)selected.GetValue(rows[1]),
                    "reloading an existing source preserves manual exclusions");
            }
            finally { editor.Close(); }
            VerifyLegacyUpgrade(output);
        }

        static void VerifyLegacyUpgrade(string output)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            string drawing = Path.Combine(output, "upgrade-test.dwg");
            File.Copy(Path.Combine(output, "selection.dwg"), drawing);
            string library = Path.Combine(output, "upgrade-library.dwg");
            var rows = ScanFrames(drawing);
            FrameTemplate Spec(object row) => (FrameTemplate)row.GetType().GetField("Spec",flags).GetValue(row);
            string oldId = Spec(rows[0]).Id;
            string project = (string)FrameCall(rows[0],"Get","工程");
            string number = (string)FrameCall(rows[0],"Get","图号");
            using (var db = new Database(false,true))
            {
                db.ReadDwgFile(Path.Combine(output, "native.dwg"), FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var b = (BlockTableRecord)tr.GetObject(bt["QA_FRAME"], OpenMode.ForWrite);
                    var template = (FrameTemplate)typeof(FrameTemplate).GetMethod("Read", BindingFlags.NonPublic | BindingFlags.Static,
                        null, new[] { typeof(BlockTableRecord), typeof(Transaction) }, null).Invoke(null,new object[] { b, tr });
                    template.UpgradeIds.Add(oldId);
                    FrameCall(template,"Store",b,tr);
                    tr.Commit();
                }
                db.SaveAs(library,DwgVersion.Current);
            }
            void Select(object item) => item.GetType().GetProperty("Checked").SetValue(item,true);
            Select(rows[0]);
            FrameCall(rows[0],"SetWidth","工程",.67);
            WriteFrames(rows);
            rows = ScanFrames(drawing);
            var changed = rows.Cast<object>().Single(r => (string)FrameCall(r,"Get","图号") == number);
            Check(rows.Cast<object>().All(r => Math.Abs((double)FrameCall(r,"WidthFor","工程") -
                (r == changed ? .67 : 1)) < 1e-6), "legacy shared width isolated");
            Select(changed);
            changed.GetType().GetField("UpgradeFile",flags).SetValue(changed,library);
            WriteFrames(rows);
            rows = ScanFrames(drawing);
            var upgraded = rows.Cast<object>().Single(r => !Spec(r).CompactProperties);
            Check((string)FrameCall(upgraded,"Get","工程") == project && (string)FrameCall(upgraded,"Get","图号") == number &&
                Math.Abs((double)FrameCall(upgraded,"WidthFor","工程") - .67) < 1e-6 &&
                (bool)FrameCall(upgraded,"CanWrap","工程") && rows.Cast<object>().Count(r => Spec(r).Id == oldId) == 1,
                "upgrade retains text and adjusted width, unselected block still uses old template");
        }

        // Multiple INSERTs may share one signed definition. Exercise the real external
        // DWG writer with another database current, then check the persisted text origins.
        static void VerifyBackgroundFrames(Database db, string name, string output)
        {
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic;
            var editing = typeof(FrameTemplate).Assembly.GetType("XYDSignTool.FrameEditing");
            string path = Path.Combine(output, "background.dwg");
            string library = Path.Combine(output, "ink.dwg");
            using (var ink = new Database(true, true))
            {
                using (var tr = ink.TransactionManager.StartTransaction())
                {
                    var table = (BlockTable)tr.GetObject(ink.BlockTableId, OpenMode.ForWrite);
                    var block = new BlockTableRecord { Name = "--测试-手签" };
                    table.Add(block);
                    tr.AddNewlyCreatedDBObject(block, true);
                    var hatch = new Hatch();
                    block.AppendEntity(hatch);
                    tr.AddNewlyCreatedDBObject(hatch, true);
                    hatch.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
                    hatch.AppendLoop(HatchLoopTypes.External, new Point2dCollection(new[] {
                        new Point2d(-3, -1), new Point2d(3, -1), new Point2d(3, 1), new Point2d(-3, 1)
                    }), new DoubleCollection(new double[4]));
                    hatch.EvaluateHatch(true);
                    tr.Commit();
                }
                ink.SaveAs(library, DwgVersion.Current);
            }
            var positions = new Dictionary<string, Point3d>();
            foreach (var n in new[] { 2, 3 })
            {
                var point = new Point3d(2000 * n, 100, 0);
                positions["A-" + n] = point;
                var id = CreateFrame(db, name, new Dictionary<string, string> { ["图号"] = "A-" + n, ["审核"] = "测试" }, position: point);
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var br = (BlockReference)tr.GetObject(id, OpenMode.ForWrite);
                    foreach (DynamicBlockReferenceProperty prop in br.DynamicBlockReferencePropertyCollection)
                        if (prop.PropertyName == "图幅") prop.Value = "A2";
                    tr.Commit();
                }
            }
            db.SaveAs(path, DwgVersion.Current);
            var second = Path.Combine(output, "background2.dwg");
            File.Copy(path, second);
            var active = HostApplicationServices.WorkingDatabase;
            var issues = new List<string>();
            var rows = (System.Collections.IList)editing.GetMethod("Scan", methods)
                .Invoke(null, new object[] { db, path, true, "全部", issues });
            Check(rows.Count == 3 && issues.Count == 0, "scan same-size frames");
            using (var other = new Database(false, true))
            {
                other.ReadDwgFile(second, FileShare.Read, true, "");
                var more = (System.Collections.IList)editing.GetMethod("Scan", methods)
                    .Invoke(null, new object[] { other, second, true, "全部", issues });
                foreach (var item in more) rows.Add(item);
            }
            Check(rows.Count == 6 && issues.Count == 0, "multi-document signature batch");
            foreach (object row in rows)
            {
                var type = row.GetType();
                if (!positions.ContainsKey((string)type.GetProperty("Number").GetValue(row))) continue;
                type.GetProperty("Checked").SetValue(row, true);
                ((Dictionary<string, string>)type.GetField("Commands", instance).GetValue(row))["审核"] = "加签";
            }
            var report = (List<string>)editing.GetMethod("Write", methods).Invoke(null, new object[] { rows, new[] { library } });
            Check(HostApplicationServices.WorkingDatabase == active, "restore working database");
            foreach (var drawing in new[] { path, second })
            using (var saved = new Database(false, true))
            {
                saved.ReadDwgFile(drawing, FileShare.Read, true, "");
                var all = TitleBlockExtractor.ScanDatabase(saved, drawing);
                Check(all.Count == 3 && all.Any(x => x.DrawNum == "A-1"), "retain unselected frame");
                using (var tr = saved.TransactionManager.StartTransaction())
                {
                    foreach (var pair in positions)
                    {
                        var br = (BlockReference)tr.GetObject(all.Single(x => x.DrawNum == pair.Key).ObjId, OpenMode.ForRead);
                        Check(br.Position.DistanceTo(pair.Value) < 1e-6 && AttributeMappingService.EffectiveName(br, tr).StartsWith("XYD$FRAME_"),
                            "signed instance and position " + string.Join(" ", report));
                        var read = typeof(FrameTemplate).GetMethod("Read", methods, null, new[] { typeof(BlockReference), typeof(Transaction) }, null);
                        var spec = (FrameTemplate)read.Invoke(null, new object[] { br, tr });
                        var ink = spec.Stamps.Single(s => s.Tag == "审核");
                        var table = (BlockTable)tr.GetObject(saved.BlockTableId, OpenMode.ForRead);
                        var def = (BlockTableRecord)tr.GetObject(table[ink.Definition], OpenMode.ForRead);
                        var hatch = (Hatch)tr.GetObject(def.Cast<ObjectId>().Single(), OpenMode.ForRead);
                        Check(hatch.NumberOfLoops == 1 && Math.Abs(hatch.Area - 12) < .001, "persisted solid signature geometry");
                        var attrs = AttributeMappingService.ReadAttributes(br, tr);
                        foreach (var tag in new[] { "图号", "审核" })
                        {
                            var a = attrs[tag];
                            Check(a.Justify == AttachmentPoint.MiddleCenter && a.Position.DistanceTo(a.AlignmentPoint) > .1,
                                "centered text origin " + tag);
                        }
                    }
                }
            }
        }
    }
}
