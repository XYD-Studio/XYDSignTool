using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool
{
    public sealed class FrameUnit
    {
        public string Name { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Scale { get; set; } = 1;
    }
    internal static partial class FrameBuilder
    {
        internal static BlockTableRecord Define(Database db, Transaction tr, string name)
        {
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
            var def = new BlockTableRecord { Name = name, Units = UnitsValue.Millimeters };
            bt.Add(def);
            tr.AddNewlyCreatedDBObject(def, true);
            return def;
        }
        internal static string Add(BlockTableRecord def, Transaction tr, Entity entity)
        {
            def.AppendEntity(entity);
            tr.AddNewlyCreatedDBObject(entity, true);
            return entity.Handle.ToString();
        }
        internal static ObjectId Clone(Database src, ObjectId from, ObjectId to)
        {
            using (var map = new IdMapping())
            {
                src.WblockCloneObjects(new ObjectIdCollection(new[] { from }), to, map, DuplicateRecordCloning.Ignore, false);
                var id = map[from].Value;
                if (id.IsNull || !id.IsValid || id.IsErased || id.Database != to.Database)
                    throw new InvalidDataException("图框对象复制不完整，已取消插入。");
                return id;
            }
        }
        internal static void Paste(Database src, Transaction tr, BlockTableRecord def, FrameSheet sheet)
        {
            var outlines = OutlineIds(src, sheet, out var missing);
            // Recheck at the point of cloning, including callers outside the wizard.
            if (missing.Count > 0)
                throw new InvalidDataException(DescribeMissing(sheet, missing) + " 请先在制作向导中检查全部规格。");
            var ids = new ObjectIdCollection(outlines);
            var map = new IdMapping();
            src.WblockCloneObjects(ids, def.ObjectId, map, DuplicateRecordCloning.Ignore, false);
            var offset = Matrix3d.Displacement(new Vector3d(-sheet.BaseX, -sheet.BaseY, 0));
            foreach (ObjectId id in ids)
            {
                var p = map[id];
                if (!p.IsCloned)
                    continue;
                var e = tr.GetObject(p.Value, OpenMode.ForWrite) as Entity;
                if (e == null)
                    continue;
                e.TransformBy(offset);
            }
        }
        internal static BlockReference Insert(BlockTableRecord owner, Transaction tr, ObjectId definition, Point3d pt)
        {
            var br = new BlockReference(pt, definition);
            Add(owner, tr, br);
            var b = (BlockTableRecord)tr.GetObject(definition, OpenMode.ForRead);
            foreach (ObjectId id in b)
            {
                var a = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                if (a == null || a.Constant)
                    continue;
                var r = new AttributeReference();
                r.SetAttributeFromBlock(a, br.BlockTransform);
                br.AttributeCollection.AppendAttribute(r);
                tr.AddNewlyCreatedDBObject(r, true);
            }
            return br;
        }
        internal static void Export(Database src, FrameTemplate original, string output)
        {
            original.ResolvePositions(src);
            original.Validate();
            if (File.Exists(output))
                throw new IOException("目标文件已存在，请另选文件名。");
            string tmp = Path.Combine(Path.GetTempPath(), "XYDFrame_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                using (var library = new Database(true, true))
                {
                    library.Insunits = UnitsValue.Millimeters;
                    int count = original.Dynamic ? 1 : original.Sheets.Count;
                    for (int i = 0; i < count; i++)
                    {
                        var spec = original.Copy();
                        // Templates with no per-sheet fields still need editable attributes.
                        if (!spec.Fields.Any(f => FrameTemplate.SheetFields.Contains(f.Purpose)))
                            spec.CompactProperties = false;
                        if (!spec.Dynamic)
                        {
                            spec.Sheets = new List<FrameSheet> { spec.Sheets[i] };
                            if (count > 1)
                                spec.Name += "_" + spec.Sheets[0].Size;
                        }
                        spec.Id = Guid.NewGuid().ToString("N");
                        spec.SlotPrefix = "XYD$" + spec.Id + "_";
                        Build(src, library, spec, tmp, spec.Units);
                    }
                    library.SaveAs(Path.Combine(tmp, "output.dwg"), DwgVersion.AC1027);
                }
                File.Copy(Path.Combine(tmp, "output.dwg"), output, false);
            }
            finally { try { Directory.Delete(tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        private static void Build(Database src, Database target, FrameTemplate spec, string tmp, List<FrameUnit> units)
        {
            string input = Path.Combine(tmp, "base.dxf"), result = Path.Combine(tmp, "frame.dxf"), dict = null;
            var first = spec.Sheets[0];
            var paper = new FrameParameter { Name = "图幅", X = first.Left + first.Width - Math.Min(first.Width / 4, 60), Y = first.Bottom };
            var org = new FrameParameter { Name = "设计单位", Interactive = false };
            var parameters = new List<FrameParameter>();
            var moves = new List<FrameMotion>();
            using (var d = new Database(true, true))
            {
                d.Insunits = UnitsValue.Millimeters;
                using (var tr = d.TransactionManager.StartTransaction())
                using (var source = src.TransactionManager.StartTransaction())
                {
                    var def = Define(d, tr, spec.Name);
                    def.BlockScaling = BlockScaling.Uniform;
                    int i = 0;
                    foreach (var sheet in spec.Sheets)
                    {
                        var outlines = Define(d, tr, spec.SlotPrefix + "P" + i);
                        try { Paste(src, tr, outlines, sheet); }
                        catch (Autodesk.AutoCAD.Runtime.Exception ex)
                        {
                            throw new InvalidDataException(sheet.Size + " 复制样板图元失败，请在“选取样板”页重选该规格图元。" + ex.Message, ex);
                        }
                        var marks = Define(d, tr, spec.SlotPrefix + "S" + i);
                        var set = new List<string>();
                        foreach (var sub in new[] { outlines, marks })
                            set.Add(Add(def, tr, new BlockReference(Point3d.Origin, sub.ObjectId) { Visible = i == 0 }));
                        paper.States.Add(sheet.Size, set);
                        i++;
                    }
                    if (paper.States.Count > 1)
                        parameters.Add(paper);
                    var styles = (TextStyleTable)tr.GetObject(d.TextStyleTableId, OpenMode.ForRead);
                    var layers = (LayerTable)tr.GetObject(d.LayerTableId, OpenMode.ForRead);
                    var originalStyles = (TextStyleTable)source.GetObject(src.TextStyleTableId, OpenMode.ForRead);
                    var originalLayers = (LayerTable)source.GetObject(src.LayerTableId, OpenMode.ForRead);
                    // A nested INSERT moves its own attributes together. Group only fields
                    // whose displacement and visibility agree on every sheet.
                    var groups = new Dictionary<string, BlockTableRecord>();
                    var positions = new Dictionary<string, FramePosition[]>();
                    void Track(string handle, FramePosition[] pts)
                    {
                        if (pts.Any(p => p.Hidden))
                            for (int a = 0; a < pts.Length; a++)
                                if (!pts[a].Hidden)
                                    paper.States[spec.Sheets[a].Size].Add(handle);
                        Motion(moves, pts.Select(x => x.X).ToArray(), handle, false);
                        Motion(moves, pts.Select(x => x.Y).ToArray(), handle, true);
                    }
                    foreach (var f in spec.Fields.OrderBy(x => {
                        int n = Array.IndexOf(FrameTemplate.SheetFields, x.Purpose);
                        return n < 0 ? int.MaxValue : n;
                    }))
                    {
                        var pts = spec.Sheets.Select(s => s.Find(f.Tag)).ToArray();
                        var pt = new Point3d(pts[0].X, pts[0].Y, 0);
                        ObjectId style = d.Textstyle;
                        if (spec.UseSongFont)
                            style = FrameNameLayout.SongStyle(d, tr);
                        else if (!string.IsNullOrEmpty(f.Style) && originalStyles.Has(f.Style))
                            style = styles.Has(f.Style) ? styles[f.Style] : Clone(src, originalStyles[f.Style], d.TextStyleTableId);
                        var att = new AttributeDefinition(pt, f.Value ?? "", f.Tag, f.Tag, style)
                        {
                            Height = f.Height,
                            Rotation = f.Rotation,
                            WidthFactor = f.WidthFactor,
                            Justify = (AttachmentPoint)f.Justification,
                            LockPositionInBlock = true,
                            Invisible = f.Kind == "会签",
                            Visible = spec.IsShared(f) || !pts[0].Hidden,
                            Preset = true
                        };
                        if (att.Justify != AttachmentPoint.BaseLeft)
                            att.AlignmentPoint = pt;
                        if (!string.IsNullOrEmpty(f.Layer) && originalLayers.Has(f.Layer))
                            att.LayerId = layers.Has(f.Layer) ? layers[f.Layer] : Clone(src, originalLayers[f.Layer], d.LayerTableId);
                        if (spec.LayoutVersion >= 3 && f.CanWrap && pts.Any(p => p.HasWrapBox && !p.Hidden))
                        {
                            att.IsMTextAttributeDefinition = true;
                            using (var mt = att.MTextAttributeDefinition)
                            {
                                mt.TextStyleId = style;
                                mt.Attachment = AttachmentPoint.MiddleCenter;
                                mt.Location = pt;
                                // A native scale action also scales the wrapping width. Use
                                // the common safe width so grip edits cannot cross a border.
                                mt.Width = FrameNameLayout.Normalize(f.Value).Contains("\n") ? 0 :
                                    FrameNameLayout.WrapWidth(spec, f.Tag, pts[0].TextScale);
                                mt.TextHeight = f.Height;
                                mt.Contents = FrameNameLayout.Escape(FrameNameLayout.Normalize(f.Value));
                                att.MTextAttributeDefinition = mt;
                            }
                        }
                        if (!spec.IsShared(f))
                        {
                            var handle = Add(def, tr, att);
                            if (!ScaleText(moves, handle, pts))
                                Track(handle, pts);
                            continue;
                        }
                        string key = string.Join(";", pts.Select(p => string.Format(CultureInfo.InvariantCulture,
                            "{0:F6},{1:F6},{2}", p.X - pt.X, p.Y - pt.Y, p.Hidden)));
                        if (!groups.TryGetValue(key, out var group))
                        {
                            groups[key] = group = Define(d, tr, spec.DataPrefix + groups.Count);
                            positions[key] = pts;
                        }
                        Add(group, tr, att);
                    }
                    foreach (var group in groups)
                    {
                        var pts = positions[group.Key];
                        var data = Insert(def, tr, group.Value.ObjectId, Point3d.Origin);
                        data.Visible = !pts[0].Hidden;
                        Track(data.Handle.ToString(), pts);
                    }
                    if (units != null && units.Count > 0)
                    {
                        var bt = (BlockTable)source.GetObject(src.BlockTableId, OpenMode.ForRead);
                        var scale = new FrameMotion { Scale = true, X = spec.UnitPivotX, Y = spec.UnitPivotY, Values = spec.Sheets.Select(s => s.UnitScale * 100).ToArray() };
                        foreach (var u in units)
                        {
                            var id = Clone(src, bt[u.Name], d.BlockTableId);
                            double ratio = spec.Sheets[0].UnitScale;
                            var center = new Point3d(spec.UnitPivotX, spec.UnitPivotY, 0);
                            var position = center + (new Point3d(u.X, u.Y, 0) - center) * ratio;
                            var br = new BlockReference(position, id) { Visible = org.States.Count == 0, ScaleFactors = new Scale3d(u.Scale * ratio) };
                            var h = Add(def, tr, br);
                            org.States.Add(u.Name, new List<string> { h });
                            scale.Targets.Add(h);
                        }
                        parameters.Add(org);
                        if (scale.Values.Distinct().Count() > 1)
                            moves.Add(scale);
                    }
                    var embedded = spec.Copy();
                    embedded.Source = null;
                    embedded.WrapForId = null;
                    foreach (var sheet in embedded.Sheets)
                    {
                        sheet.SourceSize = null;
                        sheet.Handles.Clear();
                        sheet.BaseX = sheet.BaseY = 0;
                        if (spec.LayoutVersion < 3) sheet.Points.RemoveAll(x => !embedded.Fields.Any(f => f.Tag == x.Tag &&
                            (f.IsSign || embedded.IsShared(f) && f.IsLongName && x.HasWrapBox)));
                        foreach (var p in sheet.Points)
                        {
                            p.TextHandle = null;
                            FrameTemplate.Detach(p);
                        }
                    }
                    FrameNameLayout.Render(embedded, def, tr);
                    embedded.Store(def, tr);
                    if (parameters.Count > 0)
                    {
                        FrameGraph.Mark(d, tr, def);
                        dict = def.ExtensionDictionary.Handle.ToString();
                    }
                    source.Commit();
                    tr.Commit();
                }
                if (parameters.Count == 0)
                {
                    Import(d, target, spec.Name);
                    return;
                }
                d.DxfOut(input, 16, DwgVersion.AC1027);
            }
            FrameGraph.Write(input, result, dict, parameters, moves);
            using (var compiled = new Database(false, true))
            {
                compiled.DxfIn(result, Path.Combine(tmp, "build.log"));
                Import(compiled, target, spec.Name);
            }
        }
        static void Import(Database src, Database target, string name)
        {
            using (var tr = src.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(src.BlockTableId, OpenMode.ForRead);
                var id = Clone(src, bt[name], target.BlockTableId);
                using (var check = target.TransactionManager.StartTransaction())
                {
                    var def = (BlockTableRecord)check.GetObject(id, OpenMode.ForRead);
                    var spec = FrameTemplate.Read(def, check);
                    if (spec == null || spec.Sheets.Count > 1 && !def.IsDynamicBlock)
                        throw new InvalidDataException("生成的图框未通过结构校验。");
                    check.Commit();
                }
                tr.Commit();
            }
        }
        // A single native scale action can both move and resize text between
        // two title panels. Derive its fixed pivot from the two anchor points.
        static bool ScaleText(List<FrameMotion> moves, string handle, FramePosition[] points)
        {
            var a = points[0];
            var b = points.FirstOrDefault(t => Math.Abs(t.TextScale - a.TextScale) > 1e-7);
            if (b == null || points.Any(t => t.Hidden)) return false;
            double ratio = b.TextScale / a.TextScale;
            double x = (b.X - a.X * ratio) / (1 - ratio), y = (b.Y - a.Y * ratio) / (1 - ratio);
            if (points.Any(t => Math.Abs(x + (a.X - x) * t.TextScale / a.TextScale - t.X) > .001 ||
                                Math.Abs(y + (a.Y - y) * t.TextScale / a.TextScale - t.Y) > .001)) return false;
            moves.Add(new FrameMotion { Scale = true, X = x, Y = y, Values = points.Select(t => 100 * t.TextScale / a.TextScale).ToArray(),
                Targets = new List<string> { handle } });
            return true;
        }
        static void Motion(List<FrameMotion> moves, double[] values, string handle, bool vertical)
        {
            double min = values.Min();
            var offsets = values.Select(v => Math.Round(v - min + 10, 6)).ToArray();
            if (offsets.Distinct().Count() <= 1)
                return;
            var m = moves.FirstOrDefault(x => !x.Scale && x.Y == (vertical ? 1 : 0) && x.Values.SequenceEqual(offsets));
            if (m == null)
            {
                m = new FrameMotion { X = vertical ? 0 : 1, Y = vertical ? 1 : 0, Values = offsets };
                moves.Add(m);
            }
            m.Targets.Add(handle);
        }
    }
}
