using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool
{
    // Text metrics and dynamic block evaluation use the current working database,
    // even when AdjustAlignment is passed an explicit Database.
    internal sealed class FrameDatabaseScope : IDisposable
    {
        readonly Database previous = HostApplicationServices.WorkingDatabase;
        public FrameDatabaseScope(Database db)
        {
            if (previous != db) HostApplicationServices.WorkingDatabase = db;
        }
        public void Dispose()
        {
            if (HostApplicationServices.WorkingDatabase != previous)
                HostApplicationServices.WorkingDatabase = previous;
        }
    }

    internal sealed partial class FrameRow : INotifyPropertyChanged
    {
        internal FrameTemplate Spec;
        internal FrameTemplate NewLayout;
        internal bool RequestLayout;
        internal string UpgradeFile;
        internal bool Upgrading => !string.IsNullOrEmpty(UpgradeFile);
        internal readonly HashSet<string> TradeConfirmed = new HashSet<string>();
        internal bool UpdateLayout => !Upgrading && NewLayout != null && (RequestLayout ||
            Spec.Fields.Any(f => f.IsLongName && Modified.Contains(f.Tag, StringComparer.OrdinalIgnoreCase)));
        internal AttributeRecord Source;
        internal string[] Sizes, Units;
        internal string OriginalSize, OriginalUnit;
        internal readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, string> Commands = new Dictionary<string, string>();
        internal readonly Dictionary<string, string> Library = new Dictionary<string, string>();
        internal Action SelectionChanged;
        internal Action Edited;
        internal string Error;
        bool check;
        public bool Checked
        {
            get => check; set
            {
                if (check == value)
                    return;
                check = value;
                Notify();
                SelectionChanged?.Invoke();
            }
        }
        public string Drawing => Source.SourceDisplay;
        public string Layout => Source.Layout;
        public string Handle => Source.Handle;
        public string Template => Spec.Name;
        public string Number
        {
            get => ByPurpose("图纸编号"); set => Set(Spec.Tag("图纸编号"), value);
        }
        public string Title
        {
            get => ByPurpose("图纸名称"); set => Set(Spec.Tag("图纸名称"), value);
        }
        public string Scale
        {
            get => ByPurpose("图纸比例"); set => Set(Spec.Tag("图纸比例"), value);
        }
        public string Size
        {
            get; internal set;
        }
        public string Unit
        {
            get; internal set;
        }
        public string Status => Error ?? (Dirty ? (Checked ? "待应用" : "草稿") : Problems().Any() ? "待核对 / 补签" : "");
        internal string ByPurpose(string p) => Get(Spec.Tag(p));
        internal bool CanWrap(string tag) => tag != null && Multiline.Contains(tag);
        internal string Get(string tag) => tag != null && Values.TryGetValue(tag, out var s) ? s : "";
        internal void Set(string tag, string value)
        {
            value = FrameNameLayout.Normalize(value);
            if (!CanWrap(tag) && value.Contains("\n")) value = value.Replace('\n', ' ');
            if (tag == null || !Values.ContainsKey(tag) || Get(tag) == (value ?? ""))
                return;
            Values[tag] = value ?? "";
            ClearChoices(tag);
            foreach (var field in Spec.Fields.Where(f => f.Tag == tag && f.TradeSlot > 0 && f.Kind.StartsWith("专业")))
                foreach (var sign in Spec.Fields.Where(f => f.Kind == "会签" && f.TradeSlot == field.TradeSlot))
                    TradeConfirmed.Remove(sign.Tag);
            Changed();
        }
        internal void ClearChoices(string tag)
        {
            foreach (var k in Library.Keys.Where(k => k == tag || k.StartsWith(tag + "\n", StringComparison.Ordinal)).ToList())
                Library.Remove(k);
        }
        internal void Changed()
        {
            Error = null;
            Notify();
            Edited?.Invoke();
        }
        internal IEnumerable<string> Modified => Values.Keys.Where(k => Values[k] != Source.OriginalAttributes[k] || WidthChanged(k));
        internal bool Dirty => Upgrading || TradeConfirmed.Count > 0 || Modified.Any() || Size != OriginalSize || Unit != OriginalUnit || Commands.Count > 0 || UpdateLayout;
        internal IEnumerable<FrameStamp> Problems() => FramePeople.ReviewItems(Spec, Get).Where(x =>
            !string.IsNullOrEmpty(x.Status) || FramePeople.Different(Spec, x.Tag, Get) || FramePeople.ChangedTrade(Spec, x, Get));
        internal Dictionary<string, string> SignTasks()
        {
            var result = new Dictionary<string, string>(Commands);
            foreach (var signed in Spec.Stamps)
                if (!Upgrading && !result.ContainsKey(signed.Tag) && FramePeople.Different(Spec, signed.Tag, Get))
                    result.Add(signed.Tag, "换签");
            return result;
        }
        internal IEnumerable<string> Changes()
        {
            if (UpdateLayout)
                yield return "同步图库的属性字体和长名称换行区域";
            if (Size != OriginalSize)
                yield return "图幅 → " + Size;
            if (Unit != OriginalUnit)
                yield return "设计单位 → " + Unit;
            foreach (string key in Modified)
            {
                if (Get(key) != Source.OriginalAttributes[key])
                    yield return key + " · " + Source.OriginalAttributes[key] + " → " + Get(key);
                if (WidthChanged(key))
                    yield return key + $" · 宽度因子 {OriginalWidths[key]:0.########} → {Widths[key]:0.########}";
            }
            foreach (var c in SignTasks())
                yield return c.Key + " · " + c.Value + " " + Get(c.Key);
        }
        internal void Accept(FrameRow other)
        {
            if (UpdateLayout || Upgrading)
                NewLayout = null;
            RequestLayout = false;
            UpgradeFile = null;
            TradeConfirmed.Clear();
            Sizes = other.Sizes;
            Units = other.Units;
            Spec = other.Spec;
            Source = other.Source;
            Size = OriginalSize = other.Size;
            Unit = OriginalUnit = other.Unit;
            Commands.Clear();
            Library.Clear();
            Error = null;
            Widths = other.Widths;
            OriginalWidths = other.OriginalWidths;
            Multiline = other.Multiline;
            Values.Clear();
            foreach (var kv in other.Values)
                Values[kv.Key] = kv.Value;
            Notify();
        }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));
    }

    internal static class FrameEditing
    {
        internal static FrameRow Capture(Database db, string path, string layout, BlockReference br, Transaction tr, bool external,
            List<TitleBlockRecognitionRule> rules)
        {
            var spec = FrameTemplate.Read(br, tr);
            var name = AttributeMappingService.EffectiveName(br, tr);
            var rule = spec == null ? rules.FirstOrDefault(x => TitleBlockRecognitionSettings.MatchesBlockName(x, name)) : null;
            if (rule == null && spec == null)
                return null;
            var r = AttributeMappingService.Capture(db, path, layout, br, tr);
            spec?.ReadShared(br, tr, r.OriginalAttributes);
            var attrs = AttributeMappingService.ReadAttributes(br, tr);
            if (spec != null)
            {
                foreach (var identity in spec.Identities)
                    if (r.OriginalAttributes.TryGetValue(identity.Tag, out var printed))
                        r.OriginalAttributes[identity.Tag] = FramePeople.Restore(printed, identity.Value);
            }
            if (r.OriginalAttributes.Count == 0)
                return null;
            if (external)
            {
                r.OpenDatabase = null;
                r.ObjectId = ObjectId.Null;
            }
            bool externalBlock = spec == null;
            if (externalBlock)
                spec = new FrameTemplate { Name = name, Id = null, Dynamic = false };
            // An explicit tag always wins. Unknown attributes remain independently editable,
            // including extra attributes added to a plugin block later in CAD.
            var map = !externalBlock ? null : new Dictionary<string, string> { { "图纸名称", rule.DrawTitleTags },
                { "图纸编号", rule.DrawNumTags }, { "图纸比例", rule.DrawScaleTags }, { "当前版本", rule.VersionTags },
                { "出图日期", rule.DateTags }, { "目录备注", rule.RemarksTags } };
            foreach (var tag in r.OriginalAttributes.Keys)
            {
                if (spec.Fields.Any(f => string.Equals(f.Tag, tag, StringComparison.OrdinalIgnoreCase))) continue;
                string purpose = map?.FirstOrDefault(x => TitleBlockRecognitionSettings.SplitNames(x.Value)
                    .Contains(tag, StringComparer.OrdinalIgnoreCase)).Key;
                spec.Fields.Add(new FrameField { Tag = tag, Purpose = purpose });
            }
            var row = new FrameRow { Source = r, Spec = spec, Sizes = FrameTemplate.Choices(br, "图幅"), Units = FrameTemplate.Choices(br, "设计单位") };
            foreach (var a in attrs.Values)
                row.CaptureFormat(a, externalBlock, tr);
            if (spec.CompactProperties)
            {
                var master = (BlockTableRecord)tr.GetObject(br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord, OpenMode.ForRead);
                foreach (var a in spec.SharedAttributes(master, tr))
                    row.CaptureFormat(a, false, tr);
            }
            row.Size = row.OriginalSize = FrameTemplate.State(br, "图幅", spec.Sheets.FirstOrDefault()?.Size ?? TitleFrameLibrary.ReadPaper(br, name));
            row.Unit = row.OriginalUnit = FrameTemplate.State(br, "设计单位");
            foreach (var pair in r.OriginalAttributes)
                row.Values.Add(pair.Key, pair.Value);
            return row;
        }
        internal static List<FrameRow> Scan(Database db, string path, bool external, string scope, List<string> issues)
        {
            return ScanWithSamples(db, path, external, scope, issues, Array.Empty<string>());
        }
        internal static List<FrameRow> ScanWithSamples(Database db, string path, bool external, string scope, List<string> issues,
            IEnumerable<string> blockNames)
        {
            var rules = TitleBlockRecognitionSettings.GetActiveRules();
            foreach (string name in blockNames)
                IncludeSample(rules, name);
            var result = new List<FrameRow>();
            using (new FrameDatabaseScope(db))
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var layouts = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                foreach (DBDictionaryEntry entry in layouts)
                {
                    var layout = (Layout)tr.GetObject(entry.Value, OpenMode.ForRead);
                    if (scope == "模型" && !layout.ModelType || scope == "布局" && layout.ModelType)
                        continue;
                    foreach (ObjectId id in (BlockTableRecord)tr.GetObject(layout.BlockTableRecordId, OpenMode.ForRead))
                    {
                        try
                        {
                            if (!(tr.GetObject(id, OpenMode.ForRead) is BlockReference br) || br.AttributeCollection.Count == 0)
                                continue;
                            var row = Capture(db, path, layout.LayoutName, br, tr, external, rules);
                            if (row != null)
                                result.Add(row);
                        }
                        catch (Exception e) { issues.Add(Path.GetFileName(path) + " / " + layout.LayoutName + " / " + id.Handle + " · " + e.Message); }
                    }
                }
                tr.Commit();
            }
            return result;
        }
        static void IncludeSample(List<TitleBlockRecognitionRule> rules, string name)
        {
            if (!rules.Any(x => TitleBlockRecognitionSettings.MatchesBlockName(x, name)))
                rules.Add(new TitleBlockRecognitionRule { Enabled = true, BlockNamePrefix = name, ExactBlockName = true });
        }
        internal static List<FrameRow> Pending(IEnumerable<FrameRow> rows) => rows.Where(x => x.Checked && x.Dirty).ToList();
        static int WrittenCount(List<FrameRow> items, List<FrameRow> saved)
        {
            // An explicit retry may resolve to the same signature or the same missing
            // library. No reference is replaced and no other change needs saving.
            return items.Where((r, i) => r.Modified.Any() || r.Size != r.OriginalSize || r.Unit != r.OriginalUnit ||
                r.Handle != saved[i].Handle).Count();
        }
        internal static List<string> Write(IEnumerable<FrameRow> rows, IEnumerable<string> libraries = null)
        {
            var documents = Application.DocumentManager;
            var initial = documents.MdiActiveDocument;
            var report = new List<string>();
            try { WriteBatch(Pending(rows), libraries, report); }
            finally
            {
                if (initial != null && documents.MdiActiveDocument != initial)
                {
                    try { documents.MdiActiveDocument = initial; }
                    catch (Exception ex) { report.Add("无法切回原图纸 · " + ex.Message); }
                }
            }
            return report;
        }

        static void WriteBatch(List<FrameRow> todo, IEnumerable<string> libraries, List<string> report)
        {
            using (var signatures = new FrameSignatures(todo.Any(x => x.SignTasks().Count > 0) ? libraries : Array.Empty<string>()))
            {
                report.AddRange(signatures.Warnings);
                foreach (var group in todo.GroupBy(x => Path.GetFullPath(x.Source.FilePath), StringComparer.OrdinalIgnoreCase))
                {
                    var items = group.ToList();
                    string file = group.Key, label = Path.GetFileName(file) + " · " + items.Count + " 张";
                    try
                    {
                        var open = AttributeMappingService.FindOpen(items[0].Source);
                        List<FrameRow> saved;
                        if (open != null)
                        {
                            // Native font metrics and the display list also depend on the active
                            // editor. WorkingDatabase alone is insufficient for an open MDI tab.
                            var documents = Application.DocumentManager;
                            if (documents.MdiActiveDocument != open)
                            {
                                documents.MdiActiveDocument = open;
                                if (documents.MdiActiveDocument != open)
                                    throw new InvalidOperationException("无法激活目标图纸，已跳过。");
                            }
                            using (open.LockDocument())
                                saved = Process(open.Database, items, false, signatures);
                            int changed = WrittenCount(items, saved);
                            if (changed == 0)
                                report.Add(label + " 无需更改");
                            else
                            {
                                report.Add(Path.GetFileName(file) + " · " + changed + " 张已更新，等待保存");
                                try
                                {
                                    open.Editor.Regen();
                                }
                                catch (Exception ex) { report.Add("需手动重生成 · " + ex.Message); }
                            }
                        }
                        else
                        {
                            if (items.Any(x => x.Source.OpenDatabase != null))
                                throw new IOException("已打开的图纸已关闭，请重新提取。");
                            if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0)
                                throw new IOException("文件只读。");
                            using (var db = new Database(false, true))
                            {
                                db.ReadDwgFile(file, FileOpenMode.OpenForReadAndWriteNoShare, true, "");
                                var version = db.OriginalFileVersion;
                                db.CloseInput(true);
                                saved = Process(db, items, true, signatures);
                                int changed = WrittenCount(items, saved);
                                if (changed == 0)
                                    report.Add(label + " 无需更改");
                                else
                                {
                                    string backup = file + ".XYDBackup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".bak";
                                    File.Copy(file, backup, false);
                                    report.Add("已备份 " + backup);
                                    using (new FrameDatabaseScope(db))
                                        db.SaveAs(file, version);
                                    report.Add(Path.GetFileName(file) + " · " + changed + " 张已保存");
                                }
                            }
                        }
                        for (int i = 0; i < items.Count; i++)
                        {
                            items[i].Accept(saved[i]);
                            foreach (var x in saved[i].Problems())
                                report.Add(saved[i].Drawing + " / " + saved[i].Number + " / " + x.Tag + " / " + x.Person + " · " + x.Status);
                        }
                    }
                    catch (Exception e)
                    {
                        report.Add(label + " 写入失败 · " + e.Message);
                        foreach (var item in items)
                        {
                            item.Error = e.Message;
                            item.Notify();
                        }
                    }
                }
            }
        }

        internal static List<FrameRow> Process(Database db, List<FrameRow> rows, bool external, FrameSignatures signatures, bool directoryOnly = false)
        {
            using (new FrameDatabaseScope(db))
            {
                // Only catalog entries can be shared across documents. Release native
                // geometry before restoring the active drawing or closing a side DWG.
                try { return WriteDrawing(db, rows, external, signatures, directoryOnly); }
                finally { signatures.ReleaseGeometry(); }
            }
        }

        static List<FrameRow> WriteDrawing(Database db, List<FrameRow> rows, bool external, FrameSignatures signatures, bool directoryOnly)
        {
            var result = new List<FrameRow>();
            var rules = TitleBlockRecognitionSettings.GetActiveRules();
            var superseded = new List<FrameTemplate>();
            var reusable = new Dictionary<string, ObjectId>();
            var written = new HashSet<ObjectId>();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var row in Pending(rows))
                {
                    var source = row.Source;
                    var br = (BlockReference)tr.GetObject(AttributeMappingService.Resolve(db, source), OpenMode.ForRead);
                    var layout = (Layout)tr.GetObject(((BlockTableRecord)tr.GetObject(br.OwnerId, OpenMode.ForRead)).LayoutId, OpenMode.ForRead);
                    if (row.Spec.Id == null) IncludeSample(rules, source.BlockName);
                    var current = Capture(db, source.FilePath, layout.LayoutName, br, tr, external, rules);
                    if (current == null || current.Layout != source.Layout || current.Source.BlockName != source.BlockName ||
                        current.Spec.Id != row.Spec.Id || current.Size != row.OriginalSize || current.Unit != row.OriginalUnit ||
                        current.Values.Count != source.OriginalAttributes.Count || !row.SameFormatting(current) ||
                        current.Values.Any(kv => !source.OriginalAttributes.TryGetValue(kv.Key, out var text) || text != kv.Value))
                        throw new InvalidOperationException("图框已改变，请重新提取。" + source.Handle);
                    var tasks = directoryOnly ? new Dictionary<string, string>() : row.SignTasks();
                    var shared = new HashSet<string>(row.Spec.Fields.Where(row.Spec.IsShared).Select(f => f.Tag), StringComparer.OrdinalIgnoreCase);
                    BlockReference original = null;
                    if (tasks.Count > 0 || row.UpdateLayout || shared.Overlaps(row.Modified) || row.Upgrading ||
                        row.TradeConfirmed.Count > 0 || row.Spec.Fields.Any(f => (f.Kind == "岗位" || f.TradeSlot > 0) && row.Modified.Contains(f.Tag)))
                    {
                        var next = signatures.Variant(db, br, row, tasks, reusable);
                        if ((br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord) != next)
                        {
                            if (!br.IsWriteEnabled)
                                br.UpgradeOpen();
                            // Changing a dynamic INSERT's definition directly leaves stale evaluation
                            // data in its extension dictionary. Start with a fresh native INSERT.
                            var owner = (BlockTableRecord)tr.GetObject(br.OwnerId, OpenMode.ForWrite);
                            var replacement = FrameBuilder.Insert(owner, tr, next, Autodesk.AutoCAD.Geometry.Point3d.Origin);
                            replacement.SetPropertiesFrom(br);
                            replacement.TransformBy(br.BlockTransform);
                            if (current.Source.Restrictions.Count > 0)
                                throw new InvalidOperationException("图框含锁定或字段控制属性，已保留原图框。");
                            original = br;
                            replacement.Visible = br.Visible;
                            if (current.Source.BlockName.StartsWith("XYD$FRAME_", StringComparison.Ordinal))
                                superseded.Add(current.Spec);
                            br = replacement;
                        }
                    }
                    if (br.Handle.ToString() == source.Handle && !row.Modified.Any() && row.Size == row.OriginalSize && row.Unit == row.OriginalUnit)
                    {
                        result.Add(current);
                        continue;
                    }
                    if (!br.IsWriteEnabled)
                        br.UpgradeOpen();
                    if (row.Sizes.Length > 0)
                        FrameTemplate.Set(br, "图幅", row.Size);
                    if (row.Units.Length > 0)
                        FrameTemplate.Set(br, "设计单位", row.Unit);
                    var attrs = AttributeMappingService.ReadAttributes(br, tr);
                    var target = original != null ? FrameTemplate.Read(br, tr) : row.Spec;
                    var keys = original != null ? attrs.Keys.Where(row.Values.ContainsKey) : row.Modified;
                    var keep = original != null && !row.Upgrading && !row.UpdateLayout &&
                        row.Size == current.Size && row.Unit == current.Unit
                        ? AttributeMappingService.ReadAttributes(original, tr) : null;
                    foreach (string key in keys)
                    {
                        if (current.Source.Restrictions.TryGetValue(key, out var reason))
                            throw new InvalidOperationException(key + " · " + reason);
                        if (!row.Upgrading && shared.Contains(key)) continue;
                        // Adding ink must not re-fit unchanged MText or move hand-adjusted labels.
                        if (keep != null && keep.TryGetValue(key, out var old) && row.Get(key) == current.Get(key) && !row.WidthChanged(key))
                        {
                            var attr = attrs[key];
                            if (!attr.IsWriteEnabled) attr.UpgradeOpen();
                            attr.CopyFrom(old);
                            // Inactive editors may measure fonts differently. Preserve both
                            // points unless the old writer left the text origin at its centre.
                            if (!attr.IsMTextAttribute && attr.HorizontalMode == TextHorizontalMode.TextCenter &&
                                !string.IsNullOrEmpty(attr.TextString) && attr.Position.IsEqualTo(attr.AlignmentPoint))
                                attr.AdjustAlignment(db);
                            continue;
                        }
                        var field = target.Fields.FirstOrDefault(f => f.Tag == key);
                        FrameNameLayout.Write(attrs[key], row.Get(key), field, target, br, db, row.WidthFor(key));
                    }
                    br.RecordGraphicsModified(true);
                    var saved = Capture(db, source.FilePath, layout.LayoutName, br, tr, external, rules);
                    if (saved == null || saved.Size != row.Size || saved.Unit != row.Unit)
                        throw new InvalidOperationException("动态状态写入后校验失败。" + source.Handle);
                    foreach (var entry in row.Values)
                    {
                        var k = entry.Key;
                        if (saved.Get(k) != entry.Value)
                            throw new InvalidOperationException("属性写入后校验失败。" + source.Handle + " / " + k);
                        if (row.WidthChanged(k) && Math.Abs(row.WidthFor(k) - saved.WidthFor(k)) >
                            (saved.CanWrap(k) ? .00005001 : 1e-6))
                            throw new InvalidOperationException($"宽度因子写入后校验失败。{source.Handle} / {k}，预期 {row.WidthFor(k)}，读回 {saved.WidthFor(k)}。");
                    }
                    if (original != null)
                    {
                        if (br.OwnerId != original.OwnerId || br.LayerId != original.LayerId || br.Visible != original.Visible ||
                            !br.BlockTransform.IsEqualTo(original.BlockTransform, new Autodesk.AutoCAD.Geometry.Tolerance(1e-8, 1e-5)) ||
                            !written.Add(br.ObjectId))
                            throw new InvalidOperationException("图框位置、图层或实例校验失败，已取消写入。" + source.Handle);
                        original.Erase();
                    }
                    result.Add(saved);
                }
                if (superseded.Count > 0)
                    FrameSignatures.PurgeReplaced(db, tr, superseded);
                if (written.Any(id => !id.IsValid || id.IsErased || id.IsEffectivelyErased))
                    throw new InvalidOperationException("加签后的图框不完整，已取消写入。");
                tr.Commit();
            }
            return result;
        }
    }
}
