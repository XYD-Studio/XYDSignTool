using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Microsoft.Win32;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool
{
    internal sealed class FrameWizard : FrameWindow
    {
        readonly Document doc;
        readonly TabControl pages = new TabControl();
        readonly TextBox name, pattern;
        readonly ComboBox mode;
        readonly TextBlock status;
        readonly CheckBox register;
        FrameTemplate spec;
        int sheetIndex, fieldIndex;
        string zoomTag;
        bool refreshing;

        internal FrameWizard() : base("制作属性图框")
        {
            doc = Application.DocumentManager.MdiActiveDocument;
            spec = new FrameTemplate { Name = "自定义属性图框", Source = doc.Name, LayoutVersion = 3, SignaturePattern = "--{姓名}-手签" };
            var head = Docked(Root, new WrapPanel(), Dock.Top);
            Label(head, "图块名");
            name = Input(head, spec.Name, 195, x => spec.Name = x.Trim());
            mode = Combo(head, new[] { "多规格动态块", "分规格独立块" }, "多规格动态块", 148, s => spec.Dynamic = s == "多规格动态块");
            Label(head, "手签块名");
            pattern = Input(head, spec.SignaturePattern, 163, x => spec.SignaturePattern = x);
            ButtonFor(head, "打开设置", Open);
            ButtonFor(head, "保存设置", Save);
            var foot = Docked(Root, new WrapPanel(), Dock.Bottom);
            status = Label(foot, "", 372, true);
            ButtonFor(foot, "上一步", () => pages.SelectedIndex = Math.Max(0, pages.SelectedIndex - 1));
            ButtonFor(foot, "下一步", () => pages.SelectedIndex = Math.Min(3, pages.SelectedIndex + 1), true);
            register = Add(foot, new CheckBox { Content = "加入自定义图库", IsChecked = true, Margin = new Thickness(10), VerticalAlignment = VerticalAlignment.Center });
            ButtonFor(foot, "生成图库 DWG", Export, true);
            pages.Margin = new Thickness(0, 10, 0, 8);
            Add(Root, pages);
            Refresh(0);
            pages.SelectionChanged += (o, e) =>
            {
                if (!refreshing && e.OriginalSource == pages && pages.SelectedIndex >= 0)
                    Dispatcher.BeginInvoke(new Action(() => Guard(() => Refresh())));
            };
        }

        void Refresh(int page = -1)
        {
            if (refreshing)
                return;
            refreshing = true;
            try
            {
                if (page < 0)
                    page = Math.Max(0, pages.SelectedIndex);
                sheetIndex = Math.Max(0, Math.Min(sheetIndex, spec.Sheets.Count - 1));
                fieldIndex = Math.Max(0, Math.Min(fieldIndex, spec.Fields.Count - 1));
                spec.ResolvePositions(doc.Database);
                pages.Items.Clear();
                var samples = Page(pages, "1   选取样板");
                var fields = Page(pages, "2   设置属性");
                var points = Page(pages, "3   定位文字与手签");
                var review = Page(pages, "4   预览与检查");
                Samples(samples);
                Fields(fields);
                if (spec.Sheets.Count > 0 && spec.Fields.Count > 0)
                {
                    if (page == 2)
                        Locate(points);
                    if (page == 3)
                        Preview(review);
                }
                else
                {
                    Label(points, "请先选取样板并添加属性。");
                    Label(review, "请先选取样板并添加属性。");
                }
                pages.SelectedIndex = page;
                status.Text = spec.Sheets.Count + " 个图幅    " + spec.Fields.Count + " 个属性    " + spec.Fields.Count(x => x.IsSign) + " 个手签位置";
            }
            finally { refreshing = false; }
        }
        void InDrawing(Action<Editor> pick)
        {
            Hide();
            try
            {
                using (doc.LockDocument())
                    pick(doc.Editor);
            }
            finally { Show(); Activate(); Refresh(); }
        }
        static bool Box(Editor ed, string label, out Point3d low, out Point3d high)
        {
            low = high = Point3d.Origin;
            var a = ed.GetPoint("\n" + label + "，第一角点：");
            if (a.Status != PromptStatus.OK)
                return false;
            var b = ed.GetCorner(new PromptCornerOptions("\n另一角点：", a.Value));
            if (b.Status != PromptStatus.OK)
                return false;
            low = new Point3d(Math.Min(a.Value.X, b.Value.X), Math.Min(a.Value.Y, b.Value.Y), 0);
            high = new Point3d(Math.Max(a.Value.X, b.Value.X), Math.Max(a.Value.Y, b.Value.Y), 0);
            if (high.X - low.X < 1e-7 || high.Y - low.Y < 1e-7)
                throw new InvalidOperationException("矩形的长宽都应大于零。");
            return true;
        }
        void Samples(Panel panel)
        {
            Label(panel, "选择一个规格的完整样板，再点取外框对角和插入基点。每种规格重复一次。原图中的散线和文字保持原样。", double.NaN, true);
            var line = Bar(panel);
            Label(line, "图幅名称");
            var size = Input(line, "", 150);
            ButtonFor(line, "回到 CAD 选取样板", () =>
            {
                string format = size.Text.Trim();
                if (format.Length == 0 || spec.Sheets.Any(s => s.Size.Equals(format, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("请填写唯一的图幅名，例如 A1。");
                InDrawing(ed =>
                {
                    var selection = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n选择该规格的全部线条、图块和原文字：" });
                    if (selection.Status != PromptStatus.OK || !Box(ed, "指定实际打印外框", out var min, out var max))
                        return;
                    var pt = ed.GetPoint(new PromptPointOptions("\n选取插入基点 <右下角>：") { AllowNone = true });
                    if (pt.Status != PromptStatus.OK && pt.Status != PromptStatus.None)
                        return;
                    double x = pt.Status == PromptStatus.None ? max.X : pt.Value.X, y = pt.Status == PromptStatus.None ? min.Y : pt.Value.Y;
                    var sheet = new FrameSheet
                    {
                        Size = format,
                        BaseX = x,
                        BaseY = y,
                        Left = min.X - x,
                        Bottom = min.Y - y,
                        Width = max.X - min.X,
                        Height = max.Y - min.Y,
                        Handles = selection.Value.GetObjectIds().Select(id => id.Handle.ToString()).ToList()
                    };
                    spec.Sheets.Add(sheet);
                    var standard = FrameTemplate.StandardSize(format);
                    if (standard != null)
                        spec.Link(sheet, spec.Sheets.FirstOrDefault(candidate => candidate.SourceSize == null &&
                            string.Equals(candidate.Size, standard, StringComparison.OrdinalIgnoreCase)));
                    else
                        foreach (var child in spec.Sheets.Where(candidate => candidate.SourceSize == null && candidate.Points.Count == 0 &&
                            string.Equals(FrameTemplate.StandardSize(candidate.Size), format, StringComparison.OrdinalIgnoreCase)))
                            spec.Link(child, sheet);
                    sheetIndex = spec.Sheets.Count - 1;
                });
            }, true);
            Label(panel, "各规格请使用相同的相对基点。A2+0.5 等会自动选择 A2，也可手动指定。选择独立定位会保留已继承的位置。");
            foreach (var sheet in spec.Sheets)
            {
                var entry = Bar(panel);
                var sizeBox = Input(entry, sheet.Size, 132);
                sizeBox.LostFocus += (o, e) =>
                {
                    var next = sizeBox.Text.Trim();
                    if (next == "" || spec.Sheets.Any(x => x != sheet && string.Equals(x.Size, next, StringComparison.OrdinalIgnoreCase)))
                    {
                        sizeBox.Text = sheet.Size;
                        MessageBox.Show("图幅名称不能为空或重复。");
                        return;
                    }
                    if (sheet.Size == next) return;
                    foreach (var child in spec.Sheets.Where(x => spec.ParentOf(x) == sheet))
                        child.SourceSize = next;
                    sheet.Size = next;
                    Dispatcher.BeginInvoke(new Action(() => Guard(() => Refresh())));
                };
                Label(entry, $"{sheet.Width:0.##} × {sheet.Height:0.##}    {sheet.Handles.Count} 个图元    定位 {sheet.Points.Count} 项", 320);
                Label(entry, "继承来源");
                const string none = "独立定位";
                var standards = spec.Sheets.Where(x => x != sheet && string.IsNullOrEmpty(x.SourceSize)).ToList();
                Combo(entry, new[] { none }.Concat(standards.Select(x => x.Size)).ToArray(), sheet.SourceSize ?? none, 136, v =>
                {
                    spec.Link(sheet, standards.FirstOrDefault(x => x.Size == v));
                    Refresh();
                }).IsEnabled = !spec.Sheets.Any(x => spec.ParentOf(x) == sheet);
                ButtonFor(entry, "定位", () => { sheetIndex = spec.Sheets.IndexOf(sheet); Refresh(2); });
                ButtonFor(entry, "重选图元", () => InDrawing(ed =>
                {
                    var selected = ed.GetSelection(new PromptSelectionOptions
                    {
                        MessageForAdding = "\n重新选择 " + sheet.Size + " 原位的全部样板图元，含框线、标识和原文字："
                    });
                    if (selected.Status != PromptStatus.OK) return;
                    FrameBuilder.ReplaceSelection(sheet, selected.Value.GetObjectIds().Select(id => id.Handle.ToString()));
                    sheetIndex = spec.Sheets.IndexOf(sheet);
                    var first = sheet.Points.FirstOrDefault(p => p.NeedsReview);
                    if (first != null) fieldIndex = spec.Fields.FindIndex(f => f.Tag == first.Tag);
                })).ToolTip = "重新选取原位置的完整样板，保留基点、外框、全部属性及手签定位。";
                ButtonFor(entry, "移除样板", () =>
                {
                    foreach (var child in spec.Sheets.Where(x => spec.ParentOf(x) == sheet).ToList())
                        spec.Link(child, null);
                    spec.Sheets.Remove(sheet);
                    Refresh();
                });
            }
        }

        void Fields(Panel panel)
        {
            Label(panel, "整框等比例缩放。所有属性均可在 CAD 中编辑，图名、图号和图纸比例置顶。");
            var song = Add(panel, new CheckBox
            {
                Content = "属性文字统一使用宋体，保留原图中的固定文字和标识",
                IsChecked = spec.UseSongFont,
                Margin = new Thickness(6)
            });
            song.Click += (s, e) => spec.UseSongFont = song.IsChecked == true;
            Label(panel, "属性名用于读写，请保持唯一。文字可勾选允许换行，再到定位页框选文字区域。", double.NaN, true);
            Label(panel, "同栏的会签和日期使用相同栏号。可编辑专业还需配齐专业中文、专业英文。默认固定专业可保留 0。");
            var quick = Bar(panel);
            void Create(string tag, string kind = "文字", string purpose = null, int row = 0)
            {
                if (!spec.Fields.Any(f => string.Equals(f.Tag, tag, StringComparison.OrdinalIgnoreCase) ||
                    f.Kind == kind && f.Row == row && f.Purpose == (purpose ?? tag)))
                    spec.Fields.Add(new FrameField { Tag = tag, Kind = kind, Purpose = purpose ?? tag, Row = row });
            }
            ButtonFor(quick, "添加基本属性", () => { foreach (var s in FrameTemplate.BaseFields) Create(s); Refresh(); });
            ButtonFor(quick, "添加常用岗位", () => { foreach (var s in FrameTemplate.Jobs) Create(s, "岗位"); Refresh(); });
            ButtonFor(quick, "添加专业会签", () => { foreach (var s in FrameTemplate.Trades) { Create(s + "会签", "会签", s); Create(s + "会签日期", "会签日期", s); } Refresh(); });
            ButtonFor(quick, "增加修订行", () =>
            {
                int n = spec.Fields.Select(f => f.Row).DefaultIfEmpty().Max() + 1;
                foreach (var s in FrameTemplate.RevisionColumns)
                    Create("修订" + n + s, "修订", s, n);
                Refresh();
            });
            ButtonFor(quick, "自定义属性", () =>
            {
                string tag = "属性";
                int n = 1;
                while (spec.Fields.Any(x => x.Tag == tag))
                    tag = "属性" + n++;
                spec.Fields.Insert(0, new FrameField { Tag = tag });
                Refresh();
            }, true);
            var labels = Bar(panel);
            Label(labels, "属性名", 155);
            Label(labels, "类型", 102);
            Label(labels, "行/栏号", 62);
            Label(labels, "默认值", 129);
            Label(labels, "字高", 63);
            Label(labels, "宽度因子", 78);
            Label(labels, "允许换行", 78);
            foreach (var f in spec.Fields)
            {
                var line = Bar(panel);
                var tag = Input(line, f.Tag, 159);
                tag.LostFocus += (o, e) =>
                {
                    string next = tag.Text.Trim();
                    if (next == f.Tag)
                        return;
                    if (next == "" || spec.Fields.Any(x => x != f && string.Equals(x.Tag, next, StringComparison.OrdinalIgnoreCase)))
                    {
                        tag.Text = f.Tag;
                        MessageBox.Show("属性名不能为空或重复。");
                        return;
                    }
                    foreach (var sheet in spec.Sheets)
                    {
                        var p = sheet.Find(f.Tag);
                        if (p != null)
                            p.Tag = next;
                    }
                    f.Tag = next;
                };
                var choices = new[] { "文字", "岗位", "会签", "会签日期", "专业中文", "专业英文" }
                    .Concat(FrameTemplate.RevisionColumns.Select(c => "修订" + c)).ToArray();
                Combo(line, choices, f.Kind == "修订" ? "修订" + f.Purpose : f.Kind, 106, v =>
                {
                    bool revision = v.StartsWith("修订");
                    f.Kind = revision ? "修订" : v;
                    f.Purpose = revision ? v.Substring(2) : null;
                    if (f.Kind != "文字") DisableWrap(f);
                    f.Row = revision ? Math.Max(1, f.Row) : 0;
                    if (!v.StartsWith("专业") && !v.StartsWith("会签")) f.TradeSlot = 0;
                    Refresh(1);
                });
                bool trade = f.Kind.StartsWith("会签") || f.Kind.StartsWith("专业");
                Input(line, (trade ? f.TradeSlot : f.Row).ToString(), 64, v =>
                {
                    int.TryParse(v, out var row);
                    if (trade) f.TradeSlot = row;
                    else f.Row = row;
                }).IsEnabled = trade || f.Kind == "修订";
                Input(line, f.Value, 133, v => f.Value = v);
                NumberBox(line, f.Height, 67, v => { f.Height = v; f.HeightSpecifiedByUser = true; }, v => v > 0 && !double.IsInfinity(v));
                NumberBox(line, f.WidthFactor, 82, v => { f.WidthFactor = v; f.WidthSpecifiedByUser = true; },
                    FrameTemplate.ValidFactor);
                var wrap = Add(line, new CheckBox { IsChecked = f.AllowWrap, IsEnabled = f.Kind == "文字",
                    Width = 68, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
                wrap.Click += (o, e) =>
                {
                    if (wrap.IsChecked == true) f.AllowWrap = true;
                    else DisableWrap(f);
                };
                ButtonFor(line, "定位", () => { fieldIndex = spec.Fields.IndexOf(f); Refresh(2); });
                ButtonFor(line, "删除", () =>
                {
                    foreach (var sheet in spec.Sheets)
                        sheet.Points.RemoveAll(p => p.Tag == f.Tag);
                    spec.Fields.Remove(f);
                    Refresh();
                });
            }
        }
        static void NumberBox(Panel panel, double value, int width, Action<double> update, Func<double, bool> valid)
        {
            var box = Input(panel, value.ToString("0.########"), width);
            box.LostFocus += (o, e) =>
            {
                if (!double.TryParse(box.Text, out var n) || !valid(n))
                {
                    box.Text = value.ToString("0.########");
                    MessageBox.Show("请输入有效的正数，宽度因子范围为 0.01 到 100。");
                }
                else if (n != value) { value = n; update(n); }
            };
        }

        void DisableWrap(FrameField field)
        {
            field.AllowWrap = false;
            foreach (var p in spec.Sheets.Select(sh => sh.Find(field.Tag)).Where(p => p != null))
                p.WrapWidth = p.WrapHeight = 0;
        }
        void SheetPicker(Panel parent, int step)
        {
            var line = Bar(parent);
            Label(line, "当前规格");
            Combo(line, spec.Sheets.Select(x => x.Size).ToArray(), spec.Sheets[sheetIndex].Size, 158, s =>
            {
                sheetIndex = spec.Sheets.FindIndex(x => x.Size == s);
                Refresh(step);
            });
        }
        void Locate(Panel panel)
        {
            var s = spec.Sheets[sheetIndex];
            SheetPicker(panel, 2);
            var f = spec.Fields[fieldIndex];
            var parent = spec.ParentOf(s);
            bool inherited = s.Find(f.Tag)?.Inherited == true;
            Label(panel, parent == null ? "勾选已定位项目的“位置固定”，同系列加长图幅将跟随文字、换行区域和手签位置。" :
                "继承自 " + parent.Size + "。需要单独调整时先解除本项继承。橙色项目需核对本样板要替换的原文字。", double.NaN, true);
            var bar = Bar(panel);
            Label(bar, "当前属性");
            Combo(bar, spec.Fields.Select(x => x.Tag).ToArray(), f.Tag, 168, v => { fieldIndex = spec.Fields.FindIndex(x => x.Tag == v); Refresh(2); });
            ButtonFor(bar, "点选原文字", () => InDrawing(ed => PickText(ed, s, f)), !inherited).IsEnabled = !inherited;
            ButtonFor(bar, "点选空白文字位置", () => InDrawing(ed =>
            {
                var q = ed.GetPoint("\n指定文字中心：");
                if (q.Status != PromptStatus.OK)
                    return;
                var p = Position(s, f);
                p.X = q.Value.X - s.BaseX;
                p.Y = q.Value.Y - s.BaseY;
                p.TextHandle = null;
                p.NeedsReview = false;
                p.Hidden = false;
            })).IsEnabled = !inherited;
            ButtonFor(bar, "指定手签区域", () => InDrawing(ed => Signature(ed, s, f))).IsEnabled = f.IsSign && !inherited;
            ButtonFor(bar, "下一属性", () => { fieldIndex = (fieldIndex + 1) % spec.Fields.Count; Refresh(); });
            var options = Bar(panel);
            ButtonFor(options, "依次点选余下文字", () => InDrawing(ed =>
            {
                for (int i = fieldIndex; i < spec.Fields.Count; i++)
                {
                    var next = spec.Fields[i];
                    if (next.Kind == "会签" || s.Find(next.Tag) != null)
                        continue;
                    fieldIndex = i;
                    if (!PickText(ed, s, next))
                        break;
                }
            }));
            ButtonFor(options, "清除本项定位", () => { s.Points.RemoveAll(p => p.Tag == f.Tag); Refresh(); }).IsEnabled = !inherited;
            ButtonFor(options, "此规格隐藏本项", () =>
            {
                var point = Position(s, f);
                FrameTemplate.Detach(point);
                point.Hidden = true;
                point.NeedsReview = false;
                Refresh();
            });
            if (f.CanWrap)
            {
                ButtonFor(options, "框选换行区域", () => InDrawing(ed =>
                {
                    if (!Box(ed, "框选 " + f.Tag + " 的文字净空，避开栏名和边线", out var lo, out var hi))
                        return;
                    var p = Position(s, f);
                    p.X = (lo.X + hi.X) / 2 - s.BaseX;
                    p.Y = (lo.Y + hi.Y) / 2 - s.BaseY;
                    p.WrapWidth = hi.X - lo.X;
                    p.WrapHeight = hi.Y - lo.Y;
                    p.Hidden = false;
                    f.CenterInWrapBox();
                }), !inherited).IsEnabled = !inherited;
                Label(panel, inherited ? "换行区域继承自 " + parent.Size + "，请在该规格中框选填写格。单独调整时可解除继承。" :
                    "点选原文字后，请用“框选换行区域”指定填写格内侧的两个对角。生成时自动水平居中，无需修改原文字。");
            }
            Label(panel, "点选框内新增或复制的 TEXT、MTEXT 会自动补入样板。首次点选沿用原样式，保留手动设置的字高和宽度因子。会签只需指定手签区域。");
            foreach (var field in spec.Fields)
            {
                var p = s.Find(field.Tag);
                var entry = Bar(panel);
                Label(entry, field.Tag, 158, field == f);
                var state = Label(entry, p == null ? "待定位" : p.Hidden ? "本规格隐藏" :
                    p.NeedsReview ? "需核对原文字" : (p.Inherited ? "已继承" : "独立定位") + $"    {p.X:0.##}, {p.Y:0.##}", 204);
                if (p?.NeedsReview == true) state.Foreground = Brushes.DarkOrange;
                else if (p?.Inherited == true) state.Foreground = Brushes.Teal;
                if (field.CanWrap && p != null && !p.Hidden)
                {
                    bool fits = s.FitsWrapBox(p);
                    var boxStatus = Label(entry, fits ? $"换行 {p.WrapWidth:0.##} × {p.WrapHeight:0.##}" :
                        p.HasWrapBox ? "换行区域超出外框" : "待框选换行区域", 167);
                    if (!fits) boxStatus.Foreground = Brushes.DarkOrange;
                }
                else
                    Label(entry, !field.IsSign ? "" : p == null || p.Width <= 0 ? "需指定手签区域" : $"手签 {p.Width:0.##} × {p.Height:0.##}", 167);
                if (parent == null)
                {
                    var box = Add(entry, new CheckBox { IsChecked = p?.Fixed == true, Content = "位置固定",
                        IsEnabled = p != null && !p.Hidden, Margin = new Thickness(9, 0, 15, 0), VerticalAlignment = VerticalAlignment.Center });
                    box.Click += (o, e) => Guard(() =>
                    {
                        p.Fixed = box.IsChecked == true;
                        spec.ResolvePositions(doc.Database);
                    });
                }
                else if (p?.Inherited == true)
                {
                    ButtonFor(entry, "解除继承", () => { FrameTemplate.Detach(p); Refresh(); });
                }
                else if (parent.Find(field.Tag)?.Fixed == true)
                    ButtonFor(entry, "恢复继承", () =>
                    {
                        if (p != null && MessageBox.Show(this, "用标准规格的位置替换当前定位？", field.Tag, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                        s.Points.Remove(p);
                        Refresh();
                    });
                if (p?.NeedsReview == true)
                {
                    ButtonFor(entry, "指定原文字", () => InDrawing(ed => PickText(ed, s, field, true)), true);
                    ButtonFor(entry, "确认空白", () => { p.NeedsReview = false; p.TextHandle = null; Refresh(); });
                }
                ButtonFor(entry, "选中", () => { fieldIndex = spec.Fields.IndexOf(field); Refresh(); });
            }
        }
        static FramePosition Position(FrameSheet sheet, FrameField f)
        {
            var p = sheet.Find(f.Tag);
            if (p == null)
            {
                p = new FramePosition { Tag = f.Tag };
                sheet.Points.Add(p);
            }
            return p;
        }
        bool PickText(Editor ed, FrameSheet s, FrameField f, bool handleOnly = false)
        {
            var options = new PromptEntityOptions("\n点选「" + f.Tag + "」对应的原文字：");
            options.SetRejectMessage("\n请选单行或多行文字。");
            options.AddAllowedClass(typeof(DBText), true);
            options.AddAllowedClass(typeof(MText), true);
            var picked = ed.GetEntity(options);
            if (picked.Status != PromptStatus.OK)
                return false;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var text = (Entity)tr.GetObject(picked.ObjectId, OpenMode.ForRead);
                BindText(spec, s, f, text, tr, handleOnly);
                tr.Commit();
            }
            return true;
        }

        // The original selection is a snapshot. COPY creates a new handle, even for
        // a copy in the same cell. Only enroll the particular text the user picked.
        static void BindText(FrameTemplate spec, FrameSheet s, FrameField f, Entity text, Transaction tr, bool handleOnly)
        {
            var handle = text.Handle.ToString();
            if (s.Points.Any(point => string.Equals(point.TextHandle, handle, StringComparison.OrdinalIgnoreCase) && point.Tag != f.Tag))
                throw new InvalidOperationException("该文字已绑定其他属性。");

            bool add = !s.Handles.Contains(handle, StringComparer.OrdinalIgnoreCase);
            bool readStyle = !handleOnly && !spec.Sheets.Any(other => other != s && other.Find(f.Tag)?.TextHandle != null);
            var anchor = FrameTemplate.Anchor(text);
            if (!handleOnly && !readStyle && text is DBText t && f.Justification != (int)t.Justify)
            {
                var ext = text.GeometricExtents;
                anchor = ext.MinPoint + (ext.MaxPoint - ext.MinPoint) * .5;
            }
            double x = anchor.X - s.BaseX, y = anchor.Y - s.BaseY;
            if (add)
            {
                if (!s.ContainsLocalPoint(x, y))
                    throw new InvalidOperationException("文字定位点在 " + s.Size + " 外框之外，请核对当前规格及样板外框。");
                // Coincident coordinates on different layouts do not belong to the same sample.
                if (SampleOwner(s, text.Database, tr) != text.OwnerId)
                    throw new InvalidOperationException("请在 " + s.Size + " 样板所在的模型空间或布局中点选文字。");
                s.Handles.Add(handle);
            }

            var p = Position(s, f);
            p.TextHandle = handle;
            p.NeedsReview = false;
            if (handleOnly) return;
            // Rebinding the source must not move a previously drawn wrap rectangle.
            bool boxed = f.CanWrap && p.HasWrapBox;
            if (!boxed)
            {
                p.X = x;
                p.Y = y;
            }
            p.Hidden = false;
            if (readStyle)
            {
                f.Layer = text.Layer;
                if (text is DBText a)
                {
                    if (!f.HeightSpecifiedByUser) f.Height = a.Height;
                    f.Rotation = a.Rotation;
                    if (!f.WidthSpecifiedByUser) f.WidthFactor = a.WidthFactor;
                    f.Style = a.TextStyleName;
                    f.Justification = (int)a.Justify;
                }
                else if (text is MText m)
                {
                    if (!f.HeightSpecifiedByUser) f.Height = m.TextHeight;
                    if (!f.WidthSpecifiedByUser) f.WidthFactor = FrameNameLayout.Factor(m);
                    f.Rotation = m.Rotation;
                    f.Style = m.TextStyleName;
                    f.Justification = (int)AttachmentPoint.MiddleCenter;
                }
            }
            if (boxed) f.CenterInWrapBox();
        }

        static ObjectId SampleOwner(FrameSheet sheet, Database db, Transaction tr)
        {
            foreach (string handle in sheet.Handles)
            {
                var id = FrameBuilder.Resolve(db, handle);
                if (!id.IsNull && tr.GetObject(id, OpenMode.ForRead) is Entity sample)
                    return sample.OwnerId;
            }
            throw new InvalidOperationException("无法找到原样板图元，请核对是否打开了原始样板图。");
        }
        static void Signature(Editor ed, FrameSheet sheet, FrameField f)
        {
            if (!Box(ed, "框选 " + f.Tag + " 的手签区域", out var lo, out var hi))
                return;
            if (f.Kind != "会签" && sheet.Find(f.Tag) == null)
                throw new InvalidOperationException("请先定位机打姓名。");
            var p = Position(sheet, f);
            p.SignX = (hi.X + lo.X) / 2 - sheet.BaseX;
            p.SignY = (hi.Y + lo.Y) / 2 - sheet.BaseY;
            p.Width = hi.X - lo.X;
            p.Height = hi.Y - lo.Y;
            p.Hidden = false;
            p.Rotation = 0;
            if (p.Width < p.Height)
            {
                double w = p.Width;
                p.Width = p.Height;
                p.Height = w;
                p.Rotation = Math.PI / 2;
            }
            if (f.Kind == "会签")
            {
                p.X = p.SignX;
                p.Y = p.SignY;
            }
        }
        void Preview(Panel panel)
        {
            SheetPicker(panel, 3);
            var s = spec.Sheets[sheetIndex];
            if (!(s.Width > 0 && s.Height > 0))
            {
                Label(panel, "样板范围无效，请重新选择。");
                return;
            }
            var toolbar = Bar(panel);
            Label(toolbar, "放大查看");
            var focus = s.Points.FirstOrDefault(p => !p.Hidden && p.Tag == zoomTag);
            var options = new[] { "整幅" }.Concat(s.Points.Where(p => !p.Hidden).Select(p => p.Tag)).ToArray();
            Combo(toolbar, options, focus?.Tag ?? "整幅", 174, v => { zoomTag = v == "整幅" ? null : v; Refresh(3); });
            Label(toolbar, "蓝点为属性，橙框为手签。点击定位点可返回修改。", double.NaN, true);
            var canvas = new Canvas { Width = 800, Height = 410, Background = Pale, ClipToBounds = true };
            double scale = Math.Min(770 / s.Width, 380 / s.Height);
            double cx = s.Left + s.Width / 2, cy = s.Bottom + s.Height / 2;
            if (focus != null)
            {
                var height = spec.Fields.First(x => x.Tag == focus.Tag).Height;
                scale = Math.Max(scale, Math.Min(770 / Math.Max(34 * height, 1.4 * (Math.Abs(focus.SignX - focus.X) + focus.Width) * (focus.Width > 0 ? 1 : 0)), 380 / Math.Max(18 * height, focus.Height * 2)));
                cx = focus.Width > 0 ? (focus.X + focus.SignX) / 2 : focus.X;
                cy = focus.Width > 0 ? (focus.Y + focus.SignY) / 2 : focus.Y;
            }
            double X(double x) => 400 + (x - cx) * scale;
            double Y(double y) => 205 - (y - cy) * scale;
            void Place(FrameworkElement shape, double x, double y)
            {
                Canvas.SetLeft(shape, x);
                Canvas.SetTop(shape, y);
                canvas.Children.Add(shape);
            }
            Place(new System.Windows.Shapes.Rectangle { Width = s.Width * scale, Height = s.Height * scale, Stroke = Ink, Fill = Brushes.White }, X(s.Left), Y(s.Bottom + s.Height));
            var drawing = new StreamGeometry();
            int missing = 0;
            using (var geometry = drawing.Open())
            using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                Point Project(Point3d pt) => new Point(X(pt.X - s.BaseX), Y(pt.Y - s.BaseY));
                foreach (string handle in s.Handles)
                {
                    try
                    {
                        var id = FrameBuilder.Resolve(doc.Database, handle);
                        if (id.IsNull) { missing++; continue; }
                        var item = tr.GetObject(id, OpenMode.ForRead);
                        if (item is Line line)
                        {
                            geometry.BeginFigure(Project(line.StartPoint), false, false);
                            geometry.LineTo(Project(line.EndPoint), true, false);
                        }
                        else if (item is Polyline poly && poly.NumberOfVertices > 1)
                        {
                            geometry.BeginFigure(Project(poly.GetPoint3dAt(0)), false, poly.Closed);
                            for (int i = 1; i < poly.NumberOfVertices; i++)
                                geometry.LineTo(Project(poly.GetPoint3dAt(i)), true, false);
                        }
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception) { missing++; }
                }
            }
            drawing.Freeze();
            Place(new System.Windows.Shapes.Path { Data = drawing, Stroke = Brushes.SlateGray, StrokeThickness = .7 }, 0, 0);
            if (missing > 0)
                Label(panel, $"{s.Size} 有 {missing} 个图元无法读取。点击“检查全部规格”核对，或在“选取样板”页重选图元。", double.NaN, true);
            foreach (var p in s.Points.Where(pt => !pt.Hidden))
            {
                if (p.HasWrapBox && (spec.CompactProperties || spec.LayoutVersion >= 3))
                    Place(new System.Windows.Shapes.Rectangle
                    {
                        Stroke = Brushes.Teal, Width = p.WrapWidth * scale, Height = p.WrapHeight * scale,
                        ToolTip = p.Tag + " 换行区域"
                    }, X(p.X - p.WrapWidth / 2), Y(p.Y + p.WrapHeight / 2));
                if (p.Width > 0)
                {
                    var w = p.Width * scale;
                    var h = p.Height * scale;
                    Place(new System.Windows.Shapes.Rectangle
                    {
                        Stroke = Brushes.DarkOrange,
                        Width = w,
                        Height = h,
                        ToolTip = p.Tag + " 手签",
                        RenderTransformOrigin = new Point(.5, .5),
                        RenderTransform = new RotateTransform(-p.Rotation * 180 / Math.PI)
                    }, X(p.SignX) - w / 2, Y(p.SignY) - h / 2);
                }
                var dot = new System.Windows.Shapes.Ellipse { Fill = Blue, Width = 7, Height = 7, ToolTip = p.Tag, Cursor = System.Windows.Input.Cursors.Hand };
                dot.MouseLeftButtonDown += (o, e) => { fieldIndex = spec.Fields.FindIndex(f => f.Tag == p.Tag); Refresh(2); };
                Place(dot, X(p.X) - 3.5, Y(p.Y) - 3.5);
                if (focus != null)
                    Place(new TextBlock { Text = p.Tag, Background = Brushes.White, Foreground = Blue, IsHitTestVisible = false }, X(p.X) + 6, Y(p.Y) - 9);
            }
            var button = Bar(panel);
            ButtonFor(button, "检查全部规格", () =>
            {
                CheckTemplate();
                var reviewed = ReviewSources();
                if (reviewed == null) return;
                if (reviewed != spec) { spec = reviewed; Refresh(3); }
                Report("检查结果", "全部规格的底图、属性、文字及手签区域定位通过检查。");
            }, true);
            Label(button, $"{s.Size}    {s.Width:0.##} × {s.Height:0.##}    已定位 {s.Points.Count} / {spec.Fields.Count}");
            Add(panel, canvas);
        }
        void Open()
        {
            var dialog = new OpenFileDialog { Filter = "图框制作设置 (*.xml)|*.xml" };
            if (dialog.ShowDialog(this) != true)
                return;
            FrameTemplate loaded;
            using (var stream = File.OpenRead(dialog.FileName))
                loaded = FrameTemplate.Load(stream);
            if (!AttributeMappingService.SamePath(loaded.Source, doc.Name) && MessageBox.Show(this,
                "设置来自另一文件。只有同一源图的副本才能沿用图元句柄，确认当前图纸是该副本？", "核对源图", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            spec = loaded;
            spec.CompactProperties = false;
            spec.LayoutVersion = 3;
            spec.RestoreWrapSettings();
            spec.Source = doc.Name;
            name.Text = spec.Name;
            pattern.Text = spec.SignaturePattern;
            mode.SelectedIndex = spec.Dynamic ? 0 : 1;
            fieldIndex = sheetIndex = 0;
            Refresh(0);
        }
        void Save()
        {
            spec.ResolvePositions(doc.Database);
            var dialog = new SaveFileDialog { FileName = spec.Name + ".xml", Filter = "图框制作设置 (*.xml)|*.xml" };
            if (dialog.ShowDialog(this) == true)
                using (var stream = File.Create(dialog.FileName))
                    FrameTemplate.Serializer.Serialize(stream, spec);
        }
        void CheckTemplate()
        {
            spec.ResolvePositions(doc.Database);
            spec.ValidateForExport((sheet, field) =>
            {
                sheetIndex = spec.Sheets.IndexOf(sheet);
                fieldIndex = spec.Fields.IndexOf(field);
                Refresh(2);
            });
        }

        FrameTemplate ReviewSources() => FrameBuilder.ReviewSources(doc.Database, spec, message =>
            Report("核对失效的样板图元", message, true, "忽略失效引用并继续"));

        void Export()
        {
            CheckTemplate();
            var reviewed = ReviewSources();
            if (reviewed == null) return;
            var dialog = new SaveFileDialog { FileName = spec.Name + ".dwg", Filter = "自定义图库 (*.dwg)|*.dwg", OverwritePrompt = false };
            if (dialog.ShowDialog(this) != true)
                return;
            var file = dialog.FileName;
            var xml = Path.ChangeExtension(file, ".xml");
            if (File.Exists(xml) || File.Exists(file))
                throw new IOException("已有同名图库或制作设置，请另选新文件名。");
            using (doc.LockDocument())
                FrameBuilder.Export(doc.Database, reviewed, file);
            using (var stream = new FileStream(xml, FileMode.CreateNew))
                FrameTemplate.Serializer.Serialize(stream, reviewed);
            if (reviewed != spec) { spec = reviewed; Refresh(); }
            if (register.IsChecked == true)
            {
                var catalog = CustomBlockLibraryStore.Load();
                var entry = new CustomBlockLibraryEntry { FilePath = file };
                CustomBlockLibraryStore.RefreshEntry(entry, true);
                if (!entry.IsAvailable)
                    throw new IOException("图库已生成，加载失败。" + entry.Status);
                if (!CustomBlockLibraryStore.ContainsPath(catalog, file))
                    catalog.Libraries.Add(entry);
                CustomBlockLibraryStore.Save(catalog);
            }
            Report("图库已生成", file + "\n" + xml + "\n\n可从自定义图库插入。后续在原始样板图中打开 XML 设置即可继续编辑。");
        }
    }
}
