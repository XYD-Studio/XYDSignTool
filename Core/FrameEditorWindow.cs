using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool
{
    internal sealed partial class FrameEditorWindow : FrameWindow
    {
        readonly ObservableCollection<FrameRow> rows = new ObservableCollection<FrameRow>();
        readonly DataGrid grid = Table();
        readonly HashSet<string> samples = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<Tuple<AttributeSource, string>> opened = new List<Tuple<AttributeSource, string>>();
        readonly TabControl tabs = new TabControl();
        readonly TextBlock counts, preview;
        bool batching;
        List<FrameRow> pendingWrite;
        string writeReport;
        Rect editorBounds;
        int resumeTab;
        internal bool HasPendingWrite => pendingWrite != null;
        List<FrameRow> Selected => rows.Where(x => x.Checked).ToList();
        internal bool OpenLegacy;
        internal FrameEditorWindow() : base("图框编辑")
        {
            var header = Docked(Root, new WrapPanel(), Dock.Top);
            ButtonFor(header, "添加打开的图纸 / 本地 DWG", Sources, true);
            ButtonFor(header, "点选图框样本", PickSample).ToolTip = "仅在本次选入的图纸中识别同名属性块";
            ButtonFor(header, "全选", () => Select(x => true));
            ButtonFor(header, "仅勾选当前行", () => Select(x => x == grid.SelectedItem));
            ButtonFor(header, "仅勾选同一图纸", () =>
            {
                if (grid.SelectedItem is FrameRow active)
                    Select(x => AttributeMappingService.SamePath(x.Source.FilePath, active.Source.FilePath));
            });
            ButtonFor(header, "全不选", () => Select(x => false));
            ButtonFor(header, "当前图名换行", EditTitle);
            ButtonFor(header, "升级图框", Upgrade);
            ButtonFor(header, "原有图框映射", () => { OpenLegacy = true; Close(); if (IsVisible) OpenLegacy = false; });
            var actions = Docked(Root, new WrapPanel(), Dock.Bottom);
            counts = Label(actions, "", 370, true);
            ButtonFor(actions, "全部加签", () => Queue(null, "加签"));
            ButtonFor(actions, "补签异常位置", Retry);
            ButtonFor(actions, "预览修改", () => Apply(false));
            ButtonFor(actions, "应用修改", () => Apply(true), true);
            ButtonFor(actions, "关闭", Close);
            var split = Add(Root, new Grid());
            split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30, GridUnitType.Star), MinHeight = 93 });
            split.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(70, GridUnitType.Star), MinHeight = 155 });
            Add(split, grid);
            grid.ItemsSource = rows;
            grid.MinRowHeight = 31;
            grid.RowHeight = double.NaN;
            grid.PreparingCellForEdit += (o, e) =>
            {
                if (e.EditingElement is TextBox box && e.Row.Item is FrameRow row &&
                    row.CanWrap(row.Spec.Tag((string)e.Column.Header))) AllowBreak(box);
            };
            grid.Columns.Add(new DataGridCheckBoxColumn
            {
                Header = "应用",
                Width = 54,
                Binding = new System.Windows.Data.Binding("Checked")
                {
                    UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged
                }
            });
            Column(grid, "图纸", "Drawing", 157);
            Column(grid, "空间", "Layout", 68);
            Column(grid, "模板", "Template", 135);
            Column(grid, "图纸编号", "Number", 124, true);
            Column(grid, "图纸名称", "Title", 200, true);
            Column(grid, "图纸比例", "Scale", 92, true);
            Column(grid, "图幅", "Size", 84);
            Column(grid, "设计单位", "Unit", 136);
            Column(grid, "状态", "Status", 136);
            Column(grid, "句柄", "Handle", 81);
            grid.BeginningEdit += (o, e) =>
            {
                if (e.Column is DataGridCheckBoxColumn)
                    return;
                var r = (FrameRow)e.Row.Item;
                var tag = r.Spec.Tag((string)e.Column.Header);
                e.Cancel = tag == null || !r.Values.ContainsKey(tag) || r.Source.Restrictions.ContainsKey(tag);
            };
            grid.PreviewMouseLeftButtonDown += (o, e) =>
            {
                DependencyObject obj = e.OriginalSource as DependencyObject;
                while (obj is Visual && !(obj is DataGridCell))
                    obj = VisualTreeHelper.GetParent(obj);
                if (obj is DataGridCell cell && cell.Column is DataGridCheckBoxColumn && cell.DataContext is FrameRow row)
                {
                    Commit();
                    grid.SelectedItem = row;
                    row.Checked = !row.Checked;
                    e.Handled = true;
                }
            };
            grid.SelectionChanged += (o, e) => Update();
            var grip = Add(split, new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Pale });
            Grid.SetRow(grip, 1);
            var detail = Add(split, new DockPanel { Margin = new Thickness(0, 8, 0, 8) });
            Grid.SetRow(detail, 2);
            var side = Docked(detail, new ScrollViewer
            {
                Width = 248,
                Background = Pale,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            }, Dock.Right);
            preview = new TextBlock { Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap, LineHeight = 23 };
            side.Content = preview;
            Add(detail, tabs);
            Closing += (o, e) =>
            {
                if (!HasPendingWrite && rows.Any(x => x.Dirty) && MessageBox.Show(this, "仍有未应用的草稿。放弃草稿并关闭？", "图框编辑",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    e.Cancel = true;
            };
            Loaded += (o, e) => Guard(() =>
            {
                if (writeReport != null)
                {
                    var message = writeReport;
                    writeReport = null;
                    RefreshPages();
                    tabs.SelectedIndex = Selected.Any(x => x.Problems().Any()) ? tabs.Items.Count - 1 :
                        Math.Min(resumeTab, tabs.Items.Count - 1);
                    if (grid.SelectedItem != null) grid.ScrollIntoView(grid.SelectedItem);
                    Report("应用结果", message);
                    return;
                }
                var doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                    Load(new[] { new AttributeSource { Document = doc, Path = doc.Name } }, "全部");
                else
                    RefreshPages();
            });
        }

        void Commit()
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }
        void Sources()
        {
            Commit();
            var selector = new AttributeSourceWindow(false) { Owner = this };
            selector.ShowDialog();
            if (selector.Accepted)
                Load(selector.Sources.Where(x => x.Selected), selector.Scope);
        }
        void PickSample()
        {
            Commit();
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) throw new InvalidOperationException("请先打开图框所在的图纸。");
            string name;
            using (doc.LockDocument())
            using (doc.Editor.StartUserInteraction(this))
            {
                var options = new PromptEntityOptions("\n选择要识别的图框属性块：");
                options.SetRejectMessage("\n请选择带属性的图块。");
                options.AddAllowedClass(typeof(BlockReference), true);
                var selected = doc.Editor.GetEntity(options);
                if (selected.Status != PromptStatus.OK) return;
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    var br = (BlockReference)tr.GetObject(selected.ObjectId, OpenMode.ForRead);
                    if (br.AttributeCollection.Count == 0)
                        throw new InvalidOperationException("所选图块不含属性。");
                    name = AttributeMappingService.EffectiveName(br, tr);
                    tr.Commit();
                }
            }
            samples.Add(name);
            int before = rows.Count;
            foreach (var group in opened.GroupBy(item => item.Item2).ToArray())
                Load(group.Select(item => item.Item1), group.Key);
            MessageBox.Show(this, $"样本 {name}，已新增 {rows.Count - before} 个图框。已有的选择和草稿已保留。", "图框识别");
        }
        void Load(IEnumerable<AttributeSource> sources, string scope)
        {
            var issues = new List<string>();
            var layouts = new Dictionary<string, FrameTemplate>();
            foreach (var s in sources)
            {
                try
                {
                    if (!opened.Any(item => item.Item2 == scope && AttributeMappingService.SamePath(s.Path, item.Item1.Path)))
                        opened.Add(Tuple.Create(s, scope));
                    List<FrameRow> data;
                    if (s.Document != null)
                        using (s.Document.LockDocument())
                            data = FrameEditing.ScanWithSamples(s.Document.Database, s.Document.Name, false, scope, issues, samples);
                    else
                        using (var db = new Database(false, true))
                        {
                            db.ReadDwgFile(s.Path, FileShare.Read, true, "");
                            data = FrameEditing.ScanWithSamples(db, s.Path, true, scope, issues, samples);
                        }
                    foreach (var r in data)
                    {
                        if (rows.Any(x => x.Handle == r.Handle && AttributeMappingService.SamePath(x.Source.FilePath, r.Source.FilePath)))
                            continue;
                        if (r.Spec.CompactProperties && !string.IsNullOrEmpty(r.Spec.Id) &&
                            !r.Spec.Sheets.Any(sh => sh.Points.Any(p => p.HasWrapBox)))
                        {
                            if (!layouts.TryGetValue(r.Spec.Id, out var newer))
                                layouts[r.Spec.Id] = newer = FrameLayoutUpdate.Find(r.Spec);
                            r.NewLayout = newer;
                        }
                        // Existing rows (including manual exclusions) were skipped above.
                        r.Checked = true;
                        Attach(r);
                    }
                }
                catch (Exception ex) { issues.Add(s.Path + " · " + ex.Message); }
            }
            if (grid.SelectedItem == null && rows.Count > 0)
                grid.SelectedIndex = 0;
            RefreshPages();
            if (issues.Count > 0)
                Report("提取提示", string.Join("\n", issues));
        }
        void Attach(FrameRow row)
        {
            row.SelectionChanged = () => { if (!batching) RefreshPages(); };
            row.Edited = Update;
            rows.Add(row);
        }

        // AutoCAD disables MDI switches inside ShowModalWindow. Return to the
        // session command before changing tabs, then reuse the drafts and selection.
        internal FrameEditorWindow WriteAndResume()
        {
            string report;
            try { report = string.Join("\n", FrameEditing.Write(pendingWrite)); }
            catch (Exception ex) { report = "写入中断，请核对图纸。\n" + ex.Message; }
            var next = new FrameEditorWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = editorBounds.Left, Top = editorBounds.Top,
                Width = editorBounds.Width, Height = editorBounds.Height,
                WindowState = WindowState, writeReport = report, resumeTab = tabs.SelectedIndex
            };
            next.samples.UnionWith(samples);
            next.opened.AddRange(opened);
            foreach (var row in rows) next.Attach(row);
            next.grid.SelectedItem = grid.SelectedItem;
            return next;
        }
        void Select(Func<FrameRow, bool> match)
        {
            Commit();
            batching = true;
            foreach (var row in rows)
                row.Checked = match(row);
            batching = false;
            RefreshPages();
        }
        void Update()
        {
            if (batching)
                return;
            counts.Text = $"共 {rows.Count} 张    勾选 {Selected.Count}    待应用 {FrameEditing.Pending(rows).Count}    未勾选草稿 {rows.Count(d => !d.Checked && d.Dirty)}";
            var r = grid.SelectedItem as FrameRow ?? Selected.FirstOrDefault();
            if (r == null)
            {
                preview.Text = "未找到图框。可添加图纸，或点击“点选图框样本”识别其他单位的同名属性块。";
                return;
            }
            preview.Text = "当前行图签    " + (r.Checked ? "已勾选" : "未勾选") + "\n" + r.Drawing + " / " + r.Layout +
                "\n" + r.Size + "    " + r.Unit + "\n\n" + string.Join("\n", r.Spec.Fields.Where(f => f.Kind == "文字" || f.IsSign || f.Kind.StartsWith("专业"))
                    .Select(f => f.Tag + "    " + r.Get(f.Tag) + (f.IsSign ? "  " + State(r, f.Tag) : ""))) +
                "\n\n" + string.Join("\n", r.Changes());
        }
        static string State(FrameRow r, string key)
        {
            if (r.SignTasks().TryGetValue(key, out var task))
                return "待" + task;
            if (r.Problems().Any(s => s.Tag == key)) return "待核对";
            return r.Spec.Stamps.Any(s => s.Tag == key) ? "已签" : "未签";
        }
        static string Common(IEnumerable<string> source)
        {
            var values = source.Distinct().Take(2).ToList();
            return values.Count == 1 ? values[0] : "〈多值〉";
        }
        // A control edits the selection captured when its page was built. Changing the
        // selection rebuilds controls from the per-row drafts without propagating defaults.
        void Edit(Panel line, List<FrameRow> set, Func<FrameRow, string> key, int width, bool wrap = false)
        {
            var targets = set.Where(x => key(x) != null && x.Values.ContainsKey(key(x)) && !x.Source.Restrictions.ContainsKey(key(x))).ToList();
            var distinct = targets.Select(x => x.Get(key(x))).Distinct().Take(2).ToList();
            var input = Input(line, targets.Count > 0 ? (distinct.Count == 1 ? distinct[0] : "") : "—", width, txt =>
            {
                batching = true;
                foreach (var x in targets)
                    x.Set(key(x), txt);
                batching = false;
                Update();
            });
            input.IsEnabled = targets.Count > 0;
            if (targets.Count == 0)
            {
                var reasons = set.Where(r => key(r) != null && r.Source.Restrictions.ContainsKey(key(r)))
                    .Select(r => r.Source.Restrictions[key(r)]).Distinct().ToArray();
                if (reasons.Length > 0)
                {
                    input.IsEnabled = true;
                    input.IsReadOnly = true;
                    input.Text = Common(set.Where(r => key(r) != null).Select(r => r.Get(key(r))));
                    input.ToolTip = string.Join("、", reasons);
                    Label(line, "只读 · " + input.ToolTip, 210);
                    return;
                }
            }
            if (wrap)
            {
                input.TextWrapping = TextWrapping.Wrap;
                input.MaxLines = 5;
                input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            if (distinct.Count > 1)
            {
                // The hint is never part of the editable value, including on paste or IME composition.
                line.Children.Remove(input);
                var overlay = Add(line, new Grid());
                Add(overlay, input);
                var hint = Add(overlay, new TextBlock
                {
                    Text = "〈多值〉",
                    Foreground = Brushes.SlateGray,
                    Margin = new Thickness(9, 0, 0, 0),
                    IsHitTestVisible = false,
                    VerticalAlignment = VerticalAlignment.Center
                });
                input.TextChanged += (o, e) => hint.Visibility = System.Windows.Visibility.Collapsed;
                input.PreviewKeyDown += (o, e) =>
                {
                    if (hint.Visibility == System.Windows.Visibility.Visible && e.Key == System.Windows.Input.Key.Delete)
                    {
                        hint.Visibility = System.Windows.Visibility.Collapsed;
                        foreach (var x in targets)
                            x.Set(key(x), "");
                    }
                };
            }
            if (wrap && targets.Count > 0 && targets.All(r => r.CanWrap(key(r))))
            {
                AllowBreak(input);
                ButtonFor(line, "插入换行", () => InsertBreak(input));
                ButtonFor(line, "自动换行", () =>
                {
                    foreach (var r in targets) r.Set(key(r), r.Get(key(r)).Replace("\n", ""));
                    RefreshPages();
                });
            }
            input.ToolTip = "可修改 " + targets.Count + " / " + set.Count + " 张，清空文字将清空对应属性。";
        }
        void Dynamic(Panel p, List<FrameRow> set, bool size)
        {
            var supported = set.Where(x => (size ? x.Sizes : x.Units).Length > 0).ToList();
            if (supported.Count == 0)
                return;
            var options = supported.Select(x => size ? x.Sizes : x.Units).Aggregate((a, b) => a.Intersect(b).ToArray());
            var line = Bar(p);
            Label(line, size ? "批量更改图幅" : "统一设计单位", 116);
            var value = Common(supported.Select(x => size ? x.Size : x.Unit));
            string keep = "保留各自原值";
            while (options.Contains(keep))
                keep += " ";
            var combo = Combo(line, new[] { keep }.Concat(options).ToArray(), options.Contains(value) ? value : keep, 260, v =>
            {
                batching = true;
                foreach (var r in supported)
                {
                    if (size)
                        r.Size = v == keep ? r.OriginalSize : v;
                    else
                        r.Unit = v == keep ? r.OriginalUnit : v;
                    r.Changed();
                }
                batching = false;
                Update();
            });
            combo.IsEnabled = options.Length > 0;
            Label(line, options.Length == 0 ? "无共同选项，请分组勾选" : "可改 " + supported.Count + " 张");
        }
        void WidthPage(List<FrameRow> set)
        {
            var page = Page(tabs, "文字宽度");
            Label(page, "按属性名修改勾选图框的宽度因子。只选一张可单独调整。保留“〈多值〉”时各图沿用原值。", double.NaN, true);
            var head = Bar(page);
            Label(head, "属性名", 195, true);
            Label(head, "宽度因子", 105, true);
            Label(head, "可修改", 116, true);
            Label(head, "当前内容", 310, true);
            foreach (var tag in set.SelectMany(r => r.Widths.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var matches = set.Where(r => r.Widths.ContainsKey(tag)).ToList();
                var edit = matches.Where(r => !r.Source.Restrictions.ContainsKey(tag)).ToList();
                var line = Bar(page);
                Label(line, tag, 195);
                string Current() => Common((edit.Count > 0 ? edit : matches).Select(r => r.WidthFor(tag).ToString("0.########")));
                var input = Input(line, Current(), 109);
                input.IsEnabled = edit.Count > 0;
                input.GotKeyboardFocus += (o, e) => input.SelectAll();
                input.LostKeyboardFocus += (o, e) =>
                {
                    if (input.Text == Current()) return;
                    if (!double.TryParse(input.Text, out var factor) || !FrameTemplate.ValidFactor(factor))
                    {
                        input.Text = Current();
                        MessageBox.Show("宽度因子须为 0.01 到 100 的数字，已保留原值。");
                        return;
                    }
                    batching = true;
                    try { foreach (var r in edit) r.SetWidth(tag, factor); }
                    finally { batching = false; }
                    input.Text = Current();
                    Update();
                };
                Label(line, $"{edit.Count} / {set.Count} 张", 116);
                string ContentText() => Common(matches.Select(r => r.Get(tag)));
                var value = Label(line, ContentText(), 338);
                page.IsVisibleChanged += (sender, args) => { if (page.IsVisible) value.Text = ContentText(); };
                ButtonFor(line, "还原", () =>
                {
                    foreach (var r in edit) r.SetWidth(tag, r.OriginalWidths[tag]);
                    input.Text = Current();
                });
            }
        }
        void RefreshPages()
        {
            int current = Math.Max(0, tabs.SelectedIndex);
            tabs.Items.Clear();
            var set = Selected;
            var info = Page(tabs, "图签信息");
            Update();
            if (set.Count == 0)
            {
                Label(info, "请勾选图框。清单中的图号、图名和比例可以逐张编辑。");
                return;
            }
            Label(info, "只修改勾选的图框。保留〈多值〉即可沿用各自原值。图号、图名和比例可在上方逐张编辑。", double.NaN, true);
            var older = set.Where(r => r.NewLayout != null).ToList();
            if (older.Count > 0)
            {
                var sync = Add(info, new CheckBox
                {
                    Content = $"同步新版字体和换行区域（{older.Count} 张旧图框）    修改项目名称或建设单位时自动同步",
                    IsChecked = older.All(r => r.RequestLayout) ? true : older.Any(r => r.RequestLayout) ? (bool?)null : false,
                    Margin = new Thickness(5)
                });
                sync.Click += (sender, args) =>
                {
                    batching = true;
                    foreach (var r in older)
                    {
                        r.RequestLayout = sync.IsChecked == true;
                        r.Changed();
                    }
                    batching = false;
                    Update();
                };
            }
            Dynamic(info, set, false);
            Dynamic(info, set, true);
            if (set.Any(r => r.Multiline.Count > 0))
                Label(info, "换行属性支持 Alt+Enter 手动分行。字高保持不变，在“文字宽度”中调整宽度因子。");
            if (set.Any(r => r.Sizes.Length > 1))
                Label(info, "只改设计单位时，各图幅保持不变。单张切换图幅可在 CAD 中选中图框，点击下边线上的下拉夹点。");
            var fields = set.SelectMany(x => x.Spec.Fields).ToList();
            foreach (var tag in fields.Where(x => x.Kind == "文字").Select(x => x.Tag).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var matches = set.Where(r => r.Widths.ContainsKey(tag) &&
                    !FrameTemplate.SheetFields.Any(role => string.Equals(r.Spec.Tag(role), tag, StringComparison.OrdinalIgnoreCase))).ToList();
                if (matches.Count == 0) continue;
                var line = Bar(info);
                Label(line, tag, 162);
                bool wrap = matches.All(r => r.CanWrap(tag));
                Edit(line, matches, r => tag, wrap ? 368 : 330, wrap);
                Label(line, $"可改 {matches.Count(r => !r.Source.Restrictions.ContainsKey(tag))} / {set.Count} 张");
            }
            WidthPage(set);
            foreach (string kind in new[] { "岗位", "会签" })
            {
                var page = Page(tabs, kind == "岗位" ? "岗位手签" : "专业会签");
                var head = Bar(page);
                ButtonFor(head, "本栏全部加签", () => Queue(kind, "加签"));
                ButtonFor(head, "本栏移除手签", () => Queue(kind, "移除"));
                if (kind == "会签")
                {
                    var date = Input(head, "", 122);
                    ButtonFor(head, "统一会签日期", () =>
                    {
                        if (date.Text.Length == 0)
                            throw new InvalidOperationException("请填写统一日期。");
                        foreach (var r in set)
                            foreach (var f in r.Spec.Fields.Where(x => x.Kind == "会签日期"))
                                if (NamedTrade(r, f)) r.Set(f.Tag, date.Text);
                        RefreshPages();
                    });
                }
                Label(page, kind == "岗位" ? "多人用逗号、分号或顿号分隔。空格保留，末尾人员编号仅用于匹配。已签位置换人后自动换签。" : "图面只显示手签和日期，姓名用于匹配手签。");
                var columns = Bar(page);
                Label(columns, kind == "岗位" ? "岗位" : "专业", 104, true);
                Label(columns, kind == "岗位" ? "机打姓名" : "会签人", 130, true);
                if (kind == "会签")
                    Label(columns, "会签日期", 117, true);
                Label(columns, "状态", 76, true);
                Label(columns, "操作", 110, true);
                foreach (string tag in fields.Where(x => x.Kind == kind).Select(x => x.Tag).Distinct())
                {
                    var line = Bar(page);
                    int slot = fields.Where(f => f.Kind == kind && f.Tag == tag).Max(f => f.TradeSlot);
                    Label(line, slot > 0 && fields.Any(p => p.TradeSlot == slot && p.Kind == "专业中文") ? "会签 " + slot : tag, 104);
                    var matches = set.Where(r => r.Spec.Fields.Any(f => f.Kind == kind && f.Tag == tag)).ToList();
                    Edit(line, matches, r => tag, 134);
                    if (kind == "会签")
                        Edit(line, matches, r => r.Spec.DateFor(r.Spec.Fields.First(a => a.Tag == tag))?.Tag, 121);
                    Label(line, Common(matches.Select(x => State(x, tag))), 76);
                    ButtonFor(line, "加签", () => Queue(kind, "加签", tag));
                    ButtonFor(line, "移除", () => Queue(kind, "移除", tag));
                    ButtonFor(line, "选手签", () => PickGroup(matches, tag));
                    ButtonFor(line, "撤销操作", () => Queue(kind, null, tag));
                    if (slot > 0 && matches.Any(r => LabelTag(r, slot, "专业中文") != null))
                    {
                        var labels = Bar(page);
                        Label(labels, "专业中文", 104);
                        Edit(labels, matches, r => LabelTag(r, slot, "专业中文"), 134);
                        Label(labels, "英文", 48);
                        Edit(labels, matches, r => LabelTag(r, slot, "专业英文"), 203);
                        ButtonFor(labels, "恢复标准", () =>
                        {
                            foreach (var row in matches)
                                foreach (var f in row.Spec.Fields.Where(f => f.TradeSlot == slot && f.Kind.StartsWith("专业")))
                                    row.Set(f.Tag, f.Value);
                            RefreshPages();
                        });
                    }
                }
                if (kind == "会签")
                    foreach (string tag in fields.Where(x => x.Kind == "会签日期").Select(x => x.Tag).Distinct())
                    {
                        var matches = set.Where(r => r.Spec.Fields.Any(f => f.Kind == "会签日期" && f.Tag == tag) &&
                            !r.Spec.Fields.Any(f => f.Kind == "会签" && r.Spec.DateFor(f)?.Tag == tag)).ToList();
                        if (matches.Count == 0) continue;
                        var line = Bar(page);
                        Label(line, tag, 104);
                        Edit(line, matches, r => tag, 121);
                    }
            }
            var rev = Page(tabs, "版本记录");
            Label(rev, "独立于标题栏的当前版本和出图日期。超出版面容量的行仍然保存。", double.NaN, true);
            var header = Bar(rev);
            Label(header, "行", 44);
            Label(header, "版本号", 96, true);
            Label(header, "日期", 144, true);
            Label(header, "备注", 246, true);
            foreach (int n in fields.Where(f => f.Kind == "修订").Select(f => f.Row).Distinct().OrderBy(x => x))
            {
                var line = Bar(rev);
                Label(line, n.ToString(), 44);
                foreach (string col in FrameTemplate.RevisionColumns)
                    Edit(line, set, x => x.Spec.RevisionTag(col, n), col == "备注" ? 284 : col == "日期" ? 148 : 100);
            }
            var problems = Page(tabs, "异常与补签");
            Label(problems, "同名手签可预览后选择。更换会签专业请先核对签名与日期。补充缺少的手签后，点击“补签异常位置”，再预览并应用。", double.NaN, true);
            foreach (var r in set)
                foreach (var item in r.Problems())
                {
                    var line = Bar(problems);
                    Label(line, r.Drawing + " / " + r.Layout + " / " + r.Number + " / " + item.Tag + " / " + r.Get(item.Tag), 352);
                    Label(line, FramePeople.ChangedTrade(r.Spec, item, r.Get) ? "专业有变更" : item.Status ?? "姓名已改变", 180);
                    if (FramePeople.ChangedTrade(r.Spec, item, r.Get))
                        ButtonFor(line, "核对专业", () => ConfirmTrades(set));
                    else ButtonFor(line, "选手签", () => PickGroup(new List<FrameRow> { r }, item.Tag));
                }
            tabs.SelectedIndex = Math.Min(current, tabs.Items.Count - 1);
        }

        void Queue(string kind, string action, string tag = null)
        {
            foreach (var row in Selected)
            {
                foreach (var field in row.Spec.Fields.Where(x => x.IsSign && (kind == null || x.Kind == kind) && (tag == null || x.Tag == tag)))
                {
                    if (action == null)
                    {
                        row.Commands.Remove(field.Tag);
                        row.ClearChoices(field.Tag);
                    }
                    else if (action != "加签" || row.Get(field.Tag).Trim().Length > 0 || tag != null)
                        row.Commands[field.Tag] = action;
                }
                row.Changed();
            }
            RefreshPages();
        }
        void Retry()
        {
            foreach (var row in Selected)
            {
                foreach (var x in row.Problems().Where(s => !FramePeople.ChangedTrade(row.Spec, s, row.Get)))
                    row.Commands[x.Tag] = "补签";
                row.Changed();
            }
            RefreshPages();
        }
        void Apply(bool write)
        {
            Commit();
            var targets = FrameEditing.Pending(rows);
            if (targets.Count == 0)
            {
                Report("预览修改", "勾选项中没有待应用的修改。");
                return;
            }
            if (write)
            {
                if (!ConfirmTrades(targets)) return;
                ResolvePeople(targets);
                targets = FrameEditing.Pending(rows);
            }
            string summary = string.Join("\n\n", targets.Select(r => r.Source.FilePath + " / " + r.Layout + " / " + r.Number + "  #" + r.Handle +
                (r.Source.OpenDatabase == null ? "    备份后保存" : "    更新内存，等待保存") + "\n    " + string.Join("\n    ", r.Changes())));
            if (targets.Any(x => x.SignTasks().Count > 0))
                summary = "手签按姓名匹配。缺签或未选择的位置列入补签，同一人员已有的原签会保留。\n\n" + summary;
            var warnings = FrameRow.CheckLayouts(targets);
            if (warnings.Count > 0)
                summary = "文字区域检查　" + warnings.Count + " 项\n" + string.Join("\n", warnings) +
                    "\n\n可返回调整断行或宽度因子。确认继续将保留当前字高、字宽和断行，超框内容可能压线。\n\n" + summary;
            if (!Report("预览修改   /   " + targets.Count + " 张", summary, write, warnings.Count > 0 ? "保留排版并继续写入" : "确认应用") || !write)
                return;
            var active = Application.DocumentManager.MdiActiveDocument;
            if (targets.Any(row => AttributeMappingService.FindOpen(row.Source) is Autodesk.AutoCAD.ApplicationServices.Document doc && doc != active))
            {
                pendingWrite = targets;
                editorBounds = RestoreBounds;
                Close();
                return;
            }
            var details = FrameEditing.Write(targets);
            RefreshPages();
            if (Selected.Any(x => x.Problems().Any()))
                tabs.SelectedIndex = tabs.Items.Count - 1;
            Report("应用结果", string.Join("\n", details));
        }
    }
}
