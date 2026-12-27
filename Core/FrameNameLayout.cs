using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool
{
    internal static class FrameNameLayout
    {
        internal static string Normalize(string text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        internal static string SingleLine(string text) => Normalize(text).Replace('\n', ' ').Trim();
        internal static string Read(AttributeReference attribute)
        {
            if (!attribute.IsMTextAttribute) return attribute.TextString ?? "";
            using (var m = attribute.MTextAttribute)
            {
                // TextString flattens paragraph breaks. Preserve only explicit paragraphs,
                // never automatic line wraps or a literal escaped backslash.
                const string marker = "\uE213";
                m.Contents = System.Text.RegularExpressions.Regex.Replace(m.Contents, @"\\\\|\\P", v => v.Value == @"\P" ? marker : v.Value);
                return Normalize(m.Text).Replace(marker, "\n");
            }
        }
        // An MTEXT column width is a paper distance. \W changes only glyphs in this reference.
        static readonly Regex WidthCode = new Regex(@"(?<!\\)\\W([0-9]+(?:\.[0-9]+)?)x?;", RegexOptions.CultureInvariant);
        internal static double Factor(MText text, double fallback = 1)
        {
            // AcDb may prepend an outer width run mirroring AttributeReference.WidthFactor.
            var matches = WidthCode.Matches(text.Contents);
            if (matches.Count == 0) return fallback;
            var match = matches[matches.Count - 1];
            if (!double.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var n) || n <= 0) return fallback;
            // AutoCAD serializes the inline width with only four fractional digits.
            // Keep the full attribute factor if the run merely rounds that value.
            return Math.Abs(n - fallback) <= .00005001 ? fallback : n;
        }

        internal static bool HasLocalFormatting(MText text)
        {
            var raw = text.Contents;
            var widths = WidthCode.Matches(raw);
            if (widths.Count > 1 || widths.Count == 1 && raw.Substring(0, widths[0].Index).Trim('{').Length != 0)
                return true;
            return Regex.IsMatch(WidthCode.Replace(raw, "").Replace(@"\\", ""), @"\\(?!P|[{}]|U\+[0-9A-Fa-f]{4})");
        }

        internal static string Contents(string value, double factor) =>
            @"{\W" + factor.ToString("0.########", CultureInfo.InvariantCulture) + ";" + Escape(Normalize(value)) + "}";

        internal static double WrapWidth(FrameTemplate spec, string tag, double scale) =>
            spec.Sheets.Select(t => t.Find(tag)).Where(t => t != null && !t.Hidden && t.HasWrapBox)
                .Select(t => t.WrapWidth / t.TextScale * scale).DefaultIfEmpty(0).Min();

        internal static void Write(AttributeReference a, string value, FrameField field, FrameTemplate spec,
            BlockReference br, Database db, double widthFactor)
        {
            if (!a.IsWriteEnabled) a.UpgradeOpen();
            if (field?.Kind == "岗位") value = FramePeople.Display(value);
            var sheet = spec?.Sheets.Count > 0 ? spec.Sheet(br) : null;
            var p = sheet?.Find(a.Tag);
            double factor = Math.Abs(br.ScaleFactors.X);
            if (field?.Kind == "文字" && Math.Abs(a.WidthFactor - widthFactor) > 1e-8)
                a.WidthFactor = widthFactor;
            if (a.IsMTextAttribute)
            {
                using (var mt = a.MTextAttribute)
                {
                    mt.Contents = Escape(Normalize(value));
                    if (field != null && p != null)
                    {
                        double target = factor * p.TextScale;
                        double width = WrapWidth(spec, a.Tag, target);
                        if (width > 0)
                        {
                            // Explicit breaks must survive even if the user accepts overflow.
                            mt.Width = value.Contains("\n") ? 0 : width;
                            mt.TextHeight = field.Height * target;
                        }
                    }
                    a.MTextAttribute = mt;
                }
                return;
            }
            a.TextString = value;
            if (p != null && field != null && spec.LayoutVersion >= 3 && (p.NameWidth > 0 || field.Kind.StartsWith("专业")))
            {
                // Native scale actions transform any offset from the nominal name centre.
                // Use the same relative offset on every sheet, even when a grip changes size.
                var areas = spec.Sheets.Select(s => s.Find(a.Tag)).Where(q => q != null && !q.Hidden && q.NameWidth > 0).ToList();
                bool pair = areas.Any(q => q.PairWidth > 0) && FramePeople.Split(value).Length > 1;
                double delta = pair ? areas.Max(q => (q.PairWidth - q.NameWidth) / q.TextScale) * p.TextScale / 2 : 0;
                var center = new Point3d(p.X + delta, p.Y, 0).TransformBy(br.BlockTransform);
                if (a.Justify == AttachmentPoint.BaseLeft) a.Position = center;
                else a.AlignmentPoint = center;
                a.Height = factor * field.Height * p.TextScale;
                if (value.Length > 0)
                {
                    double allowed = p.NameWidth > 0 ? areas.Min(q =>
                        (pair && q.PairWidth > 0 ? q.PairWidth : q.NameWidth) / q.TextScale) * p.TextScale :
                        spec.Sheets.Any(sh => sh.Height >= 594) ? (field.Kind == "专业中文" ? 9 : 10) : 19;
                    using (var t = new DBText { TextStyleId = a.TextStyleId, Height = a.Height, WidthFactor = a.WidthFactor,
                        TextString = value, Position = Point3d.Origin })
                    {
                        var e = t.GeometricExtents;
                        double width = e.MaxPoint.X - e.MinPoint.X;
                        if (width > allowed * factor) a.Height *= allowed * factor / width;
                    }
                }
            }
            if (value.Length > 0) a.AdjustAlignment(db);
        }
        internal static ObjectId SongStyle(Database db, Transaction tr)
        {
            const string name = "XYD_FRAME_SimSun";
            var styles = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            if (styles.Has(name))
                return styles[name];
            if (!styles.IsWriteEnabled)
                styles.UpgradeOpen();
            var style = new TextStyleTableRecord { Name = name };
            var id = styles.Add(style);
            tr.AddNewlyCreatedDBObject(style, true);
            style.FileName = "simsun.ttc";
            style.Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor("SimSun", false, false, 134, 54);
            return id;
        }

        // Keep one unformatted attribute for editing. The paper-specific blocks already
        // switch natively with the grip, so their text needs no plug-in when switching sizes.
        internal static void Render(FrameTemplate spec, BlockTableRecord master, Transaction tr)
        {
            if (!spec.CompactProperties || !spec.Sheets.Any(s => s.Points.Any(p => p.HasWrapBox)))
                return;
            var table = (BlockTable)tr.GetObject(master.Database.BlockTableId, OpenMode.ForRead);
            var attrs = spec.SharedAttributes(master, tr).ToDictionary(a => a.Tag, StringComparer.OrdinalIgnoreCase);
            foreach (var field in spec.Fields.Where(f => f.IsLongName))
            {
                var points = spec.Sheets.Select(s => s.Find(field.Tag)).ToArray();
                if (!points.Any(p => p?.HasWrapBox == true))
                    continue;
                var attr = attrs[field.Tag];
                if (!attr.IsWriteEnabled)
                    attr.UpgradeOpen();
                attr.Visible = true;
                attr.Invisible = false;
                if (string.IsNullOrWhiteSpace(attr.TextString))
                    continue;
                var ext = attr.GeometricExtents;
                var dim = ext.MaxPoint - ext.MinPoint;
                if (!attr.TextString.Contains("\n") && points.All(p => p == null || p.Hidden || dim.X <= p.WrapWidth && dim.Y <= p.WrapHeight))
                    continue;

                attr.Visible = false;
                attr.Invisible = true;
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    if (p == null || p.Hidden)
                        continue;
                    var slot = (BlockTableRecord)tr.GetObject(table[spec.SlotPrefix + "S" + i], OpenMode.ForWrite);
                    var text = new MText
                    {
                        TextStyleId = attr.TextStyleId,
                        TextHeight = attr.Height,
                        LayerId = attr.LayerId,
                        Attachment = AttachmentPoint.MiddleCenter,
                        Location = new Point3d(p.X, p.Y, 0),
                        Width = attr.TextString.Contains("\n") ? 0 : p.WrapWidth,
                        Contents = Contents(attr.TextString, attr.WidthFactor)
                    };
                    FrameBuilder.Add(slot, tr, text);
                }
            }
        }

        internal static string Escape(string value) => value.Replace(@"\", @"\\").Replace("{", @"\{").Replace("}", @"\}")
            .Replace("%", @"\U+0025").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", @"\P");
    }
}
