using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool
{
    internal static class FrameUpgrade
    {
        internal static string Find(FrameRow row)
        {
            if (row.Spec.LayoutVersion >= 3 || string.IsNullOrEmpty(row.Spec.Id)) return null;
            var paths = new List<string>();
            foreach (var entry in CustomBlockLibraryStore.Load().Libraries.Where(x => x.BlockNames.Contains(row.Template)))
            {
                try
                {
                    using (var d = new Database(false, true))
                    {
                        d.ReadDwgFile(entry.FilePath, FileShare.Read, true, "");
                        using (var t = d.TransactionManager.StartTransaction())
                        {
                            var table = (BlockTable)t.GetObject(d.BlockTableId, OpenMode.ForRead);
                            if (!table.Has(row.Template)) continue;
                            var spec = FrameTemplate.Read((BlockTableRecord)t.GetObject(table[row.Template], OpenMode.ForRead), t);
                            if (spec?.LayoutVersion >= 3 && spec.UpgradeIds.Contains(row.Spec.Id)) paths.Add(entry.FilePath);
                        }
                    }
                }
                catch (Exception ex) { row.Error = Path.GetFileName(entry.FilePath) + " · " + ex.Message; }
            }
            if (paths.Count > 1) row.Error = "检测到多个新版模板，请核对已加载的图库。";
            return paths.Count == 1 ? paths[0] : null;
        }

        // A same-name import must never redefine old references when inserting a new frame.
        internal static ObjectId Import(Database target, string file, string name, string expected = null)
        {
            using (var d = new Database(false, true))
            {
                d.ReadDwgFile(file, FileShare.Read, true, "");
                d.CloseInput(true);
                ObjectId from;
                using (var t = d.TransactionManager.StartTransaction())
                {
                    var table = (BlockTable)t.GetObject(d.BlockTableId, OpenMode.ForRead);
                    if (!table.Has(name)) throw new InvalidDataException("图库内未找到指定图框。");
                    from = table[name];
                    var root = (BlockTableRecord)t.GetObject(from, OpenMode.ForRead);
                    var spec = FrameTemplate.Read(root, t);
                    if (spec == null || spec.LayoutVersion < 3 || expected != null && !spec.UpgradeIds.Contains(expected))
                        throw new InvalidDataException("无法确认图框模板版本，请重新加载图库。");
                    var existing = (BlockTable)target.TransactionManager.TopTransaction.GetObject(target.BlockTableId, OpenMode.ForRead);
                    if (existing.Has(name))
                    {
                        var previous = FrameTemplate.Read((BlockTableRecord)target.TransactionManager.TopTransaction.GetObject(existing[name], OpenMode.ForRead), target.TransactionManager.TopTransaction);
                        if (previous?.Id == spec.Id) return existing[name];
                        root.UpgradeOpen();
                        root.Name = "XYD$TEMPLATE_" + spec.Id;
                        if (existing.Has(root.Name))
                        {
                            var tr = target.TransactionManager.TopTransaction;
                            if (FrameTemplate.Read((BlockTableRecord)tr.GetObject(existing[root.Name], OpenMode.ForRead), tr)?.Id != spec.Id)
                                throw new InvalidDataException("模板名称冲突。");
                            return existing[root.Name];
                        }
                    }
                    t.Commit();
                }
                // Release the source definition and its dynamic graph before cross-database cloning.
                return FrameBuilder.Clone(d, from, target.BlockTableId);
            }
        }

        internal static FrameTemplate Transfer(Database db, ObjectId target, BlockReference br, FrameRow row)
        {
            var tr = db.TransactionManager.TopTransaction;
            var spec = FrameTemplate.Read((BlockTableRecord)tr.GetObject(target, OpenMode.ForRead), tr);
            var old = row.Spec;
            if (spec == null || !spec.UpgradeIds.Contains(old.Id) || spec.Name != old.Name ||
                old.Sheets.Any(s => !spec.Sheets.Any(q => q.Size == s.Size)) ||
                old.Fields.Any(f => !spec.Fields.Any(q => q.Tag == f.Tag && q.Kind == f.Kind)) ||
                !spec.Sheets.Any(s => s.Size == row.Size) ||
                (!string.IsNullOrEmpty(row.Unit) && !spec.Units.Any(u => u.Name == row.Unit)))
                throw new InvalidDataException("新版模板无法完整保留当前图幅、设计单位或属性。");
            var scale = br.ScaleFactors;
            if (Math.Abs(Math.Abs(scale.X) - Math.Abs(scale.Y)) > 1e-7 || Math.Abs(Math.Abs(scale.X) - Math.Abs(scale.Z)) > 1e-7)
                throw new InvalidDataException("原图框未等比缩放，已保留原框。XYZ " + scale);
            if (row.Source.Restrictions.Any()) throw new InvalidDataException("受锁定图层或字段控制，已保留原框。");
            var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            spec.Stamps = old.Copy().Stamps;
            foreach (var stamp in spec.Stamps.Where(s => !string.IsNullOrEmpty(s.Definition)))
            {
                if (!table.Has(stamp.Definition)) throw new InvalidDataException("原签名定义缺失 · " + stamp.Tag);
                stamp.Original = new List<FrameInk>();
                foreach (var sh in spec.Sheets)
                {
                    var prev = old.Sheets.FirstOrDefault(x => x.Size == sh.Size) ??
                        old.Sheets.FirstOrDefault(x => x.Size == sh.Size.Split('+')[0]);
                    var from = prev?.Find(stamp.Tag);
                    var to = sh.Find(stamp.Tag);
                    if (to?.Hidden == true) continue;
                    if (from == null || to == null || from.Hidden) throw new InvalidDataException("签位不完整 · " + stamp.Tag);
                    var layer = (BlockTableRecord)tr.GetObject(table[old.SlotPrefix + "S" + old.Sheets.IndexOf(prev)], OpenMode.ForRead);
                    var origin = new Point3d(from.SignX, from.SignY, 0);
                    var hits = layer.Cast<ObjectId>().Select(i => tr.GetObject(i, OpenMode.ForRead)).OfType<BlockReference>()
                        .Where(i => i.BlockTableRecord == table[stamp.Definition] &&
                            i.Position.DistanceTo(origin) <= Math.Max(.01, from.Width * .5)).OrderBy(i => i.Position.DistanceTo(origin)).ToList();
                    var members = spec.Stamps.Where(x => x.Tag == stamp.Tag).OrderBy(x => x.Index).ToArray();
                    if (hits.Count == 0 || hits.Count > 1 && members.Length == 1 && hits[0].Position.DistanceTo(origin) > .01)
                        throw new InvalidDataException("无法确认原手签位置 · " + sh.Size + " / " + stamp.Tag);
                    var ink = members.Length == 1 ? hits[0] :
                        hits.OrderBy(i => i.Position.X * Math.Cos(from.Rotation) + i.Position.Y * Math.Sin(from.Rotation))
                            .ElementAt(Math.Min(stamp.Index, hits.Count - 1));
                    stamp.Original.Add(new FrameInk { Size = sh.Size, Scale = ink.ScaleFactors.X, Angle = ink.Rotation,
                        X = to.SignX + ink.Position.X - from.SignX, Y = to.SignY + ink.Position.Y - from.SignY });
                }
            }
            return spec;
        }
    }
}
