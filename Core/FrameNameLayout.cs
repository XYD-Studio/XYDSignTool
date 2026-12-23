using System;
using System.Globalization;
using System.IO;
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
        internal static void Write(AttributeReference a, string value, FrameField field, FrameTemplate spec,
            BlockReference br, Database db)
        {
            if (!a.IsWriteEnabled) a.UpgradeOpen();
            if (field?.Kind == "岗位") value = FramePeople.Display(value);
            var sheet = spec?.Sheets.Count > 0 ? spec.Sheet(br) : null;
            var p = sheet?.Find(a.Tag);
            double factor = Math.Abs(br.ScaleFactors.X);
            if (a.IsMTextAttribute)
            {
                using (var mt = a.MTextAttribute)
                {
                    mt.Contents = Escape(Normalize(value));
                    if (p?.HasWrapBox == true && field != null)
                    {
                        var boxes = spec.Sheets.Select(t => t.Find(a.Tag)).Where(t => t != null && !t.Hidden && t.HasWrapBox);
                        double target = factor * p.TextScale;
                        double width = boxes.Min(t => t.WrapWidth / t.TextScale) * target;
                        double limit = boxes.Min(t => t.WrapHeight / t.TextScale) * target;
                        double max = field.Height * target;
                        bool manual = value.Contains("\n");
                        // MText retrieved from an attribute can retain the previous paragraph
                        // bounds. Measure unrotated text before AutoCAD expands the attribute.
                        using (var measure = new MText { TextStyleId = a.TextStyleId, Width = manual ? 0 : width,
                            TextHeight = max, Contents = Escape(Normalize(value)) })
                        {
                            bool Fits() => measure.ActualWidth <= width * .99 && measure.ActualHeight <= limit;
                            if (value.Length > 0 && !Fits())
                            {
                                double low = 0, high = max;
                                for (int i = 0; i < 16; ++i)
                                {
                                    measure.TextHeight = (low + high) / 2;
                                    if (Fits()) low = measure.TextHeight; else high = measure.TextHeight;
                                }
                                if (low <= 0) throw new InvalidDataException(a.Tag + " 文字净空不足。");
                                measure.TextHeight = low;
                            }
                            a.Height = measure.TextHeight;
                            mt.TextHeight = measure.TextHeight;
                        }
                        mt.Width = width;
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
                if (points.All(p => p == null || p.Hidden || dim.X <= p.WrapWidth && dim.Y <= p.WrapHeight))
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
                        Width = p.WrapWidth,
                        Contents = @"{\W" + attr.WidthFactor.ToString("0.######", CultureInfo.InvariantCulture)
                            + ";" + Escape(attr.TextString) + "}"
                    };
                    FrameBuilder.Add(slot, tr, text);
                    Fit(text, p, dim.X);
                }
            }
        }

        static string Escape(string value) => value.Replace(@"\", @"\\").Replace("{", @"\{").Replace("}", @"\}")
            .Replace("%", @"\U+0025").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", @"\P");

        static void Fit(MText text, FramePosition box, double originalWidth)
        {
            double height = text.TextHeight;
            bool Fits() => text.ActualHeight <= box.WrapHeight && text.ActualWidth <= box.WrapWidth;
            bool multiline = originalWidth > box.WrapWidth;
            if (!Fits())
            {
                // Measure through the drawing's font engine. A narrow cell can need
                // a smaller font even for two lines. Keep the largest size that fits.
                double lo = 0, hi = height;
                for (int n = 0; n < 12; n++)
                {
                    text.TextHeight = (lo + hi) / 2;
                    if (multiline)
                        text.Width = Math.Min(box.WrapWidth, originalWidth * .90 * text.TextHeight / height);
                    if (Fits())
                        lo = text.TextHeight;
                    else
                        hi = text.TextHeight;
                }
                if (lo <= 0)
                    throw new InvalidDataException(box.Tag + " 换行区域过小。");
                text.TextHeight = lo;
                if (multiline)
                    text.Width = Math.Min(box.WrapWidth, originalWidth * .90 * lo / height);
            }
            if (!multiline)
                return;
            // Balance the lines without inserting hard line breaks into the stored name.
            double maxHeight = Math.Min(box.WrapHeight, text.ActualHeight + text.TextHeight * .25);
            double min = 0, max = text.Width;
            for (int n = 0; n < 8; n++)
            {
                text.Width = (min + max) / 2;
                if (text.ActualHeight <= maxHeight && text.ActualWidth <= text.Width)
                    max = text.Width;
                else
                    min = text.Width;
            }
            text.Width = max;
        }
    }
}
