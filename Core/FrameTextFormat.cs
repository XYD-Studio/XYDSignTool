using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool
{
    internal sealed partial class FrameRow
    {
        internal Dictionary<string, double> OriginalWidths = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, double> Widths = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> Multiline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal bool WidthChanged(string tag) => Widths.TryGetValue(tag, out var width) &&
            OriginalWidths.TryGetValue(tag, out var before) && Math.Abs(width - before) > 1e-8;
        internal double WidthFor(string tag) => Widths.TryGetValue(tag, out var width) ? width : 1;
        internal bool SameFormatting(FrameRow current) => Multiline.SetEquals(current.Multiline) &&
            OriginalWidths.All(x => current.Widths.TryGetValue(x.Key, out var w) && Math.Abs(x.Value - w) < 1e-6);

        internal void SetWidth(string tag, double width)
        {
            if (!FrameTemplate.ValidFactor(width)) throw new ArgumentException("宽度因子应在 0.01 到 100 之间。");
            if (!Widths.ContainsKey(tag) || Source.Restrictions.ContainsKey(tag)) return;
            Widths[tag] = width;
            Changed();
        }

        internal void CaptureFormat(AttributeReference attr, bool external, Transaction tr)
        {
            string tag = attr.Tag;
            var field = Spec.Fields.FirstOrDefault(f => string.Equals(f.Tag, tag, StringComparison.OrdinalIgnoreCase));
            if (field == null) return;
            if (((LayerTableRecord)tr.GetObject(attr.LayerId, OpenMode.ForRead)).IsLocked)
                Source.Restrictions[tag] = "属性所在图层已锁定";
            double width = attr.WidthFactor;
            if (attr.IsMTextAttribute)
            {
                Multiline.Add(tag);
                Source.OriginalAttributes[tag] = FrameNameLayout.Read(attr);
                using (var mt = attr.MTextAttribute)
                {
                    width = FrameNameLayout.Factor(mt, attr.WidthFactor);
                    if (external && FrameNameLayout.HasLocalFormatting(mt))
                        Source.Restrictions[tag] = "包含局部文字格式，请在 CAD 中编辑以保留格式";
                }
            }
            if (field.Kind == "文字")
                OriginalWidths[tag] = Widths[tag] = width;
        }

        // Use native font metrics in the source database. Never retain ObjectIds of closed DWGs.
        internal static List<string> CheckLayouts(IEnumerable<FrameRow> rows)
        {
            var warnings = new List<string>();
            foreach (var group in rows.GroupBy(x => x.Source.FilePath, StringComparer.OrdinalIgnoreCase))
            {
                var doc = AttributeMappingService.FindOpen(group.First().Source);
                if (doc != null)
                    using (doc.LockDocument()) Measure(doc.Database, group, warnings);
                else
                    using (var db = new Database(false, true))
                    {
                        db.ReadDwgFile(group.Key, FileShare.Read, true, "");
                        Measure(db, group, warnings);
                    }
            }
            return warnings;
        }

        static void Measure(Database db, IEnumerable<FrameRow> rows, List<string> warnings)
        {
            using (new FrameDatabaseScope(db))
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var row in rows)
                {
                    var br = (BlockReference)tr.GetObject(AttributeMappingService.Resolve(db, row.Source), OpenMode.ForRead);
                    var attrs = AttributeMappingService.ReadAttributes(br, tr);
                    var spec = row.UpdateLayout ? row.NewLayout : row.Spec;
                    if (row.Spec.CompactProperties)
                    {
                        var master = (BlockTableRecord)tr.GetObject(br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord, OpenMode.ForRead);
                        foreach (var attr in row.Spec.SharedAttributes(master, tr)) attrs.Add(attr.Tag, attr);
                    }
                    var sheet = spec.Sheets.FirstOrDefault(s => s.Size == row.Size) ?? spec.Sheets.FirstOrDefault();
                    foreach (var key in row.Modified.Concat(row.Size != row.OriginalSize || row.UpdateLayout || row.Upgrading ? row.Values.Keys.AsEnumerable() : Enumerable.Empty<string>())
                        .Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (!attrs.TryGetValue(key, out var attr) || string.IsNullOrEmpty(row.Get(key))) continue;
                        var field = spec.Fields.FirstOrDefault(f => f.Tag.Equals(key, StringComparison.OrdinalIgnoreCase));
                        var pos = sheet?.Find(key);
                        if (field?.Kind != "文字" || pos?.Hidden == true) continue;
                        var label = $"{row.Drawing} / {row.Layout} / {row.Number} #{row.Handle} / {key}　";
                        bool shared = row.Spec.IsShared(field);
                        double w, h, height, column;
                        if (pos?.HasWrapBox == true)
                        {
                            double scale = shared ? 1 : Math.Abs(br.ScaleFactors.X) * pos.TextScale;
                            w = shared ? pos.WrapWidth : FrameNameLayout.WrapWidth(spec, key, scale);
                            h = shared ? pos.WrapHeight : pos.WrapHeight * Math.Abs(br.ScaleFactors.X);
                            height = shared ? attr.Height : field.Height * scale;
                            column = row.Get(key).Contains("\n") ? 0 : w;
                        }
                        else if (attr.IsMTextAttribute)
                        {
                            using (var mt = attr.MTextAttribute)
                            {
                                w = column = mt.Width;
                                h = 0;
                                height = mt.TextHeight;
                            }
                            warnings.Add(label + (w > 0 ? "未定义限高，仅检查宽度" : "未定义文字区域，无法判断边界"));
                        }
                        else continue;
                        using (var text = new MText { TextStyleId = attr.TextStyleId, TextHeight = height,
                            Width = column, Contents = FrameNameLayout.Contents(row.Get(key), row.WidthFor(key)) })
                        {
                            var problems = new List<string>();
                            if (w > 0 && text.ActualWidth > w + .001) problems.Add($"超宽（{text.ActualWidth:0.##} > {w:0.##}）");
                            if (h > 0 && text.ActualHeight > h + .001) problems.Add($"超高（{text.ActualHeight:0.##} > {h:0.##}）");
                            if (problems.Count > 0) warnings.Add(label + string.Join("、", problems));
                        }
                    }
                }
                tr.Commit();
            }
        }
    }
}
