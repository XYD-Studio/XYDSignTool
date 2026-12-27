using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool
{
    public partial class FrameTemplate
    {
        internal static string StandardSize(string size)
        {
            var match = Regex.Match(size ?? "", @"^(A[0-4])\s*\+\s*\d+(?:\.\d+)?$", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
        }

        internal FrameSheet ParentOf(FrameSheet sheet) => string.IsNullOrEmpty(sheet.SourceSize) ? null :
            Sheets.FirstOrDefault(x => string.Equals(x.Size, sheet.SourceSize, StringComparison.OrdinalIgnoreCase));

        internal void Link(FrameSheet sheet, FrameSheet parent)
        {
            if (parent == sheet || parent?.SourceSize != null ||
                parent != null && Sheets.Any(s => ParentOf(s) == sheet))
                throw new InvalidDataException("请选择独立的标准规格，不能多级继承。");
            if (ParentOf(sheet) == parent && sheet.SourceSize == parent?.Size) return;
            // Manual positions and explicit hidden items always win over defaults.
            foreach (var point in sheet.Points.Where(x => x.Inherited).ToList())
            {
                if (parent == null && !point.NeedsReview) Detach(point);
                else sheet.Points.Remove(point);
            }
            sheet.SourceSize = parent?.Size;
        }

        internal static void Detach(FramePosition point)
        {
            point.Inherited = false;
            point.SourceTextHandle = null;
            point.Fixed = false;
        }

        internal static Point3d Anchor(Entity entity)
        {
            if (entity is DBText text)
                return text.Justify == AttachmentPoint.BaseLeft ? text.Position : text.AlignmentPoint;
            var ext = entity.GeometricExtents;
            return ext.MinPoint + (ext.MaxPoint - ext.MinPoint) * .5;
        }

        static Entity TextAt(Database db, Transaction tr, string handle)
        {
            if (string.IsNullOrEmpty(handle)) return null;
            try
            {
                var id = FrameBuilder.Resolve(db, handle);
                if (id.IsNull) return null;
                var obj = tr.GetObject(id, OpenMode.ForRead);
                return obj is MText || obj.GetType() == typeof(DBText) ? (Entity)obj : null;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { return null; }
        }

        // Coordinates, signature rectangles and wrap boxes are already relative to each
        // sample's insertion point. Only the original TEXT/MTEXT handle is sample-specific.
        internal void ResolvePositions(Database db)
        {
            if (!Sheets.Any(s => !string.IsNullOrEmpty(s.SourceSize))) return;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var sheet in Sheets.Where(s => !string.IsNullOrEmpty(s.SourceSize)))
                {
                    var parent = ParentOf(sheet);
                    if (parent == null || parent == sheet || !string.IsNullOrEmpty(parent.SourceSize))
                        throw new InvalidDataException(sheet.Size + " 的继承来源无效，请重新指定标准规格。");
                    var fixedItems = parent.Points.Where(p => p.Fixed && !p.Hidden).ToList();
                    sheet.Points.RemoveAll(p => p.Inherited && !fixedItems.Any(f => f.Tag == p.Tag));
                    List<Entity> candidates = null;
                    foreach (var source in fixedItems)
                    {
                        var old = sheet.Find(source.Tag);
                        if (old != null && !old.Inherited) continue;
                        var next = source.Copy();
                        next.Fixed = false;
                        next.Inherited = true;
                        next.TextHandle = null;
                        next.SourceTextHandle = source.TextHandle;
                        if (!string.IsNullOrEmpty(source.TextHandle))
                        {
                            if (old != null && !old.NeedsReview && old.SourceTextHandle == source.TextHandle &&
                                (old.TextHandle == null || sheet.Handles.Contains(old.TextHandle) && TextAt(db,tr,old.TextHandle) != null))
                                next.TextHandle = old.TextHandle;
                            else
                            {
                                var reference = TextAt(db, tr, source.TextHandle);
                                if (reference != null)
                                {
                                    if (candidates == null)
                                        candidates = sheet.Handles.Select(h => TextAt(db,tr,h)).Where(x => x != null).ToList();
                                    var expected = Anchor(reference) + new Vector3d(sheet.BaseX - parent.BaseX, sheet.BaseY - parent.BaseY, 0);
                                    var hits = candidates.Where(x => x.ObjectId != reference.ObjectId &&
                                        Anchor(x).DistanceTo(expected) <= .1).Take(2).ToArray();
                                    if (hits.Length == 1 && !sheet.Points.Any(p => p != old && p.TextHandle == hits[0].Handle.ToString()))
                                        next.TextHandle = hits[0].Handle.ToString();
                                }
                                next.NeedsReview = next.TextHandle == null;
                            }
                        }
                        if (old != null) sheet.Points.Remove(old);
                        sheet.Points.Add(next);
                    }
                }
                tr.Commit();
            }
        }
    }
}
