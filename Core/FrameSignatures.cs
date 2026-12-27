using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool
{
    // One short-lived catalog per write. Library changes are picked up on the next retry.
    internal sealed partial class FrameSignatures : IDisposable
    {
        readonly Dictionary<string, List<string>> index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, PreparedSignature> cache = new Dictionary<string, PreparedSignature>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Warnings = new List<string>();
        internal FrameSignatures(IEnumerable<string> files = null)
        {
            if (files == null) LoadChoices();
            files = files ?? CustomBlockLibraryStore.Load().Libraries.Select(x => x.FilePath);
            foreach (var path in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    foreach (var person in ElectronicSignatureService.Catalog(path))
                    {
                        if (!index.TryGetValue(person.BlockName, out var paths))
                            index[person.BlockName] = paths = new List<string>();
                        paths.Add(path);
                    }
                }
                catch (Exception e) { Warnings.Add(Path.GetFileName(path) + " · " + e.Message); }
            }
        }
        void UpdateStamps(FrameTemplate spec, FrameRow row, Dictionary<string,string> tasks, Dictionary<string,PreparedSignature> changes)
        {
            foreach (var task in tasks)
            {
                var old = spec.Stamps.Where(x => x.Tag == task.Key).ToList();
                spec.Stamps.RemoveAll(x => x.Tag == task.Key);
                if (task.Value == "移除") continue;
                var people = FramePeople.Split(row.Get(task.Key));
                for (int i = 0; i < people.Length; i++)
                {
                    var name = FramePeople.Key(people[i]);
                    var prior = old.Find(x => x.Index == i && FramePeople.Key(x.Person) == name);
                    row.Library.TryGetValue(Slot(task.Key, i), out var selected);
                    if (selected == null && people.Length == 1) row.Library.TryGetValue(task.Key, out selected);
                    if (prior != null && !string.IsNullOrEmpty(prior.Definition) && string.IsNullOrEmpty(prior.Status) &&
                        selected == null && old.Count == people.Length && (task.Value == "补签" || task.Value == "换签"))
                    {
                        spec.Stamps.Add(prior);
                        continue;
                    }
                    var stamp = new FrameStamp { Tag = task.Key, Person = name, Index = i };
                    try
                    {
                        var items = Candidates(spec, name);
                        var candidate = Selection(items, name, selected);
                        if (candidate == null)
                            throw new InvalidOperationException(items.Count > 0 ? "请选择手签" : "图库缺少手签");
                        var sig = Prepare(candidate);
                        stamp.Definition = "XYD$" + sig.DefinitionName + "_BASE";
                        stamp.BlockName = candidate.Block;
                        changes[stamp.Definition] = sig;
                    }
                    catch (Exception ex)
                    {
                        if (!string.IsNullOrEmpty(prior?.Definition) && old.Count == people.Length)
                        {
                            stamp = prior;
                            stamp.Status = "已保留原签 · " + ex.Message;
                        }
                        else stamp.Status = ex.Message;
                    }
                    spec.Stamps.Add(stamp);
                }
            }
            string Get(string key) => row.Values.TryGetValue(key, out var value) ? value :
                spec.Fields.FirstOrDefault(f => f.Tag == key)?.Value ?? "";
            foreach (var stamp in spec.Stamps)
                if (stamp.Specialty == null || row.TradeConfirmed.Contains(stamp.Tag))
                    stamp.Specialty = FramePeople.Specialty(spec, stamp.Tag, Get);
            spec.Identities = spec.Fields.Where(f => f.Kind == "岗位" && FramePeople.Display(Get(f.Tag)) != Get(f.Tag))
                .Select(f => new FrameIdentity { Tag = f.Tag, Value = Get(f.Tag) }).ToList();
            foreach (var f in spec.Fields.Where(f => f.Kind == "会签" && f.TradeSlot > 0))
            {
                var prior = spec.TradeLabels.Find(x => x.Tag == f.Tag);
                bool occupied = spec.Fields.Any(p => p.TradeSlot == f.TradeSlot && p.Kind.StartsWith("会签") &&
                    !string.IsNullOrWhiteSpace(Get(p.Tag)));
                if (!occupied) spec.TradeLabels.RemoveAll(x => x.Tag == f.Tag);
                else if (prior == null)
                    spec.TradeLabels.Add(new FrameIdentity { Tag = f.Tag, Value = FramePeople.Specialty(spec, f.Tag, Get) });
                else if (row.TradeConfirmed.Contains(f.Tag)) prior.Value = FramePeople.Specialty(spec, f.Tag, Get);
            }
        }

        static void PlaceInk(BlockReference insert, FrameStamp stamp, FrameSheet sheet, int count)
        {
            var pt = sheet.Find(stamp.Tag);
            var old = stamp.Original?.FirstOrDefault(x => x.Size == sheet.Size);
            if (old != null)
            {
                insert.ScaleFactors = new Scale3d(old.Scale);
                insert.Rotation = old.Angle;
                insert.Position = new Point3d(old.X, old.Y, 0);
                return;
            }
            double delta = count > 1 && pt.PairWidth > 0 ? pt.PairWidth - pt.NameWidth : 0;
            double width = pt.Width - delta;
            double gap = Math.Min(1, width / (2 * count));
            double cell = (width + gap) / count;
            double offset = delta / 2 + cell * (stamp.Index - (count - 1) / 2.0);
            if (stamp.BlockName == null)
            {
                // Older embedded ink is already centered. No source origin is available.
                var bounds = insert.GeometricExtents;
                var size = bounds.MaxPoint - bounds.MinPoint;
                insert.ScaleFactors = new Scale3d(Math.Min((cell-gap) / Math.Max(size.X,1e-8), pt.Height / Math.Max(size.Y,1e-8)));
            }
            else insert.ScaleFactors = new Scale3d(Math.Min((cell - gap) / 20, pt.Height / 8));
            insert.Rotation = pt.Rotation;
            insert.Position = new Point3d(pt.SignX + offset * Math.Cos(pt.Rotation), pt.SignY + offset * Math.Sin(pt.Rotation), 0);
        }

        // Rebuild only a private copy of the affected definition. References to the original
        // definition, including ordinary COPY results, never acquire someone else's changes.
        internal ObjectId Variant(Database db, BlockReference br, FrameRow row, Dictionary<string, string> tasks, Dictionary<string, ObjectId> reusable)
        {
            var source = br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord;
            if (row.Upgrading) source = FrameUpgrade.Import(db, row.UpgradeFile, row.Template, row.Spec.Id);
            var spec = row.Upgrading ? FrameUpgrade.Transfer(db, source, br, row) : row.Spec.Copy();
            var changes = new Dictionary<string, PreparedSignature>();
            UpdateStamps(spec, row, tasks, changes);
            // References can share a definition only when the nested text and all stamps agree.
            string Key(FrameTemplate t, IDictionary<string, string> values, IDictionary<string, double> widths)
            {
                var parts = t.Fields.Where(t.IsShared).SelectMany(f => new[] { values[f.Tag],
                    widths.TryGetValue(f.Tag, out var width) ? width.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : "" })
                    .Concat(t.Identities.SelectMany(x => new[] { x.Tag, x.Value }))
                    .Concat(t.TradeLabels.SelectMany(x => new[] { x.Tag, x.Value }))
                    .Concat(t.Stamps.OrderBy(x => x.Tag).ThenBy(x => x.Index).SelectMany(x => new[] { x.Tag, x.Person, x.Definition, x.Status, x.Specialty, x.Index.ToString() }));
                return t.Id + "|" + string.Concat(parts.Select(s => (s?.Length ?? 0) + ":" + s));
            }
            var key = Key(spec, row.Values, row.Widths);
            if (!row.Upgrading && !row.UpdateLayout && key == Key(row.Spec, row.Source.OriginalAttributes, row.OriginalWidths))
                return source;
            if (row.UpdateLayout)
                FrameLayoutUpdate.Apply(spec, row.NewLayout);
            key += spec.UseSongFont + "|" + spec.Sheets.Sum(sh => sh.Points.Count(p => p.HasWrapBox));
            if (row.Upgrading || spec.Stamps.Any(x => x.Original?.Count > 0)) key += "|" + br.Handle;
            if (reusable.TryGetValue(key, out var found))
                return found;
            using (var mem = new Database(true, true))
            {
                var cloned = FrameBuilder.Clone(db, source, mem.BlockTableId);
                if (row.Upgrading)
                {
                    var bt = (BlockTable)db.TransactionManager.TopTransaction.GetObject(db.BlockTableId, OpenMode.ForRead);
                    foreach (string name in spec.Stamps.Where(st => st.Original?.Count > 0).Select(st => st.Definition).Distinct())
                        FrameBuilder.Clone(db, bt[name], mem.BlockTableId);
                }
                using (new FrameDatabaseScope(mem))
                using (var tx = mem.TransactionManager.StartTransaction())
                {
                    var master = (BlockTableRecord)tx.GetObject(cloned, OpenMode.ForWrite);
                    // Upgrade imports a completed master, including its multiline attributes.
                    // Only a legacy in-place layout update needs a font substitution.
                    var font = !row.Upgrading && spec.UseSongFont && !row.Spec.UseSongFont
                        ? FrameNameLayout.SongStyle(mem, tx) : ObjectId.Null;
                    if (!font.IsNull)
                        foreach (ObjectId id in master)
                            if (tx.GetObject(id, OpenMode.ForRead) is AttributeDefinition def)
                            {
                                if (!def.IsWriteEnabled)
                                    def.UpgradeOpen();
                                def.TextStyleId = font;
                                if (!string.IsNullOrEmpty(def.TextString))
                                    def.AdjustAlignment(mem);
                            }
                    foreach (var attr in spec.SharedAttributes(master, tx))
                    {
                        string desired = row.Get(attr.Tag);
                        if (font.IsNull && (attr.TextString ?? "") == desired && !row.WidthChanged(attr.Tag))
                            continue;
                        if (!attr.IsWriteEnabled)
                            attr.UpgradeOpen();
                        if (!font.IsNull)
                            attr.TextStyleId = font;
                        if (row.WidthChanged(attr.Tag)) attr.WidthFactor = row.WidthFor(attr.Tag);
                        attr.TextString = spec.Fields.Any(x => x.Tag == attr.Tag && x.Kind == "岗位") ? FramePeople.Display(desired) : desired;
                        if (!string.IsNullOrEmpty(desired))
                            attr.AdjustAlignment(mem);
                    }
                    string uid = Guid.NewGuid().ToString("N");
                    master.Name = "XYD$FRAME_" + uid;
                    if (master.IsDynamicBlock)
                        using (var data = new ResultBuffer(new TypedValue(1001, "AcDbDynamicBlockGUID"),
                            new TypedValue(1000, Guid.NewGuid().ToString("B").ToUpperInvariant()),
                            new TypedValue(1001, "AcDbDynamicBlockTrueName"), new TypedValue(1000, master.Name)))
                            master.XData = data;
                    var table = (BlockTable)tx.GetObject(mem.BlockTableId, OpenMode.ForRead);
                    string prefix = "XYD$" + uid + "_";
                    for (int i = 0; i < spec.Sheets.Count; i++)
                    {
                        var sheet = spec.Sheets[i];
                        var layer = (BlockTableRecord)tx.GetObject(table[spec.SlotPrefix + "S" + i], OpenMode.ForWrite);
                        layer.Name = prefix + "S" + i;
                        foreach (ObjectId id in layer.Cast<ObjectId>().ToArray())
                            tx.GetObject(id, OpenMode.ForWrite).Erase();
                        foreach (var mark in spec.Stamps.Where(x => !string.IsNullOrEmpty(x.Definition)))
                        {
                            if (!table.Has(mark.Definition))
                            {
                                var ink = FrameBuilder.Define(mem, tx, mark.Definition);
                                var sig = changes[mark.Definition];
                                foreach (var original in sig.Geometry)
                                {
                                    var e = ElectronicSignatureService.CopyGeometry(original);
                                    e.SetDatabaseDefaults(mem);
                                    // Geometry stays relative to the original insertion point.
                                    FrameBuilder.Add(ink, tx, e);
                                }
                            }
                            var pt = sheet.Find(mark.Tag);
                            if (pt.Hidden)
                                continue;
                            var insert = new BlockReference(Point3d.Origin, table[mark.Definition]);
                            FrameBuilder.Add(layer, tx, insert);
                            PlaceInk(insert, mark, sheet, spec.Stamps.Count(x => x.Tag == mark.Tag));
                        }
                    }
                    spec.SlotPrefix = prefix;
                    FrameNameLayout.Render(spec, master, tx);
                    spec.Store(master, tx);
                    tx.Commit();
                }
                var result = FrameBuilder.Clone(mem, cloned, db.BlockTableId);
                reusable.Add(key, result);
                return result;
            }
        }
        // Only inspect definitions superseded by this transaction. Purge checks hard
        // references, including ordinary copies and references in other layouts.
        internal static void PurgeReplaced(Database db, Transaction tr, IEnumerable<FrameTemplate> old)
        {
            var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var candidates = old.GroupBy(x => x.SlotPrefix).Select(g => g.First()).ToList();
            var layers = new HashSet<string>();
            var ink = new HashSet<string>();
            var masters = new HashSet<string>();
            foreach (var spec in candidates)
            {
                if (string.IsNullOrEmpty(spec.SlotPrefix) || !spec.SlotPrefix.StartsWith("XYD$", StringComparison.Ordinal)
                    || !Guid.TryParseExact(spec.SlotPrefix.Substring(4).TrimEnd('_'), "N", out var id))
                    continue;
                var name = "XYD$FRAME_" + id.ToString("N");
                if (!table.Has(name))
                    continue;
                var record = (BlockTableRecord)tr.GetObject(table[name], OpenMode.ForRead);
                if (FrameTemplate.Read(record, tr)?.SlotPrefix != spec.SlotPrefix)
                    continue;
                masters.Add(name);
                for (int i = 0; i < spec.Sheets.Count; i++)
                    layers.Add(spec.SlotPrefix + "S" + i);
                foreach (var stamp in spec.Stamps)
                    if (stamp.Definition?.StartsWith("XYD$XYD_SIG_", StringComparison.Ordinal) == true)
                        ink.Add(stamp.Definition);
            }
            foreach (var names in new[] { masters, layers, ink })
            {
                var candidatesInTable = names.Where(n => table.Has(n)).Select(n => table[n]).ToArray();
                if (candidatesInTable.Length == 0)
                    continue;
                var ids = new ObjectIdCollection(candidatesInTable);
                db.Purge(ids);
                foreach (ObjectId id in ids)
                    if (!id.IsErased)
                        tr.GetObject(id, OpenMode.ForWrite).Erase();
            }
        }
        internal void ReleaseGeometry()
        {
            foreach (var item in cache.Values)
                item.Dispose();
            cache.Clear();
        }
        public void Dispose() => ReleaseGeometry();
    }
}
