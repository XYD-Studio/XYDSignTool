using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace XYDSignTool
{
    internal sealed partial class FrameEditorWindow
    {
        void EditTitle()
        {
            Commit();
            if (!(grid.SelectedItem is FrameRow row)) throw new InvalidOperationException("请先在清单中选择一行。");
            var tag = row.Spec.Tag("图纸名称");
            if (!row.CanWrap(tag) || !row.Values.ContainsKey(tag) || row.Source.Restrictions.ContainsKey(tag))
                throw new InvalidOperationException("当前图框没有可编辑的多行图名。请先升级图框或在制作向导中设置图名换行区域。");
            var panel = new DockPanel();
            var w = Dialog("当前图纸名称", panel, 620, 320);
            var top = Docked(panel, new StackPanel(), Dock.Top);
            Label(top, row.Drawing + "   /   " + row.Layout + "   " + row.Number + "    #" + row.Handle, double.NaN, true);
            Label(top, "仅修改当前行。按 Alt+Enter 指定断行，勾选该行并应用后写入图纸。");
            var bottom = Docked(panel, new WrapPanel(), Dock.Bottom);
            var box = Input(panel, row.Title, double.NaN);
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.VerticalContentAlignment = VerticalAlignment.Top;
            AllowBreak(box);
            ButtonFor(bottom, "插入换行", () => InsertBreak(box));
            ButtonFor(bottom, "自动换行", () => box.Text = FrameNameLayout.Normalize(box.Text).Replace("\n", ""));
            ButtonFor(bottom, "保存到草稿", () => w.DialogResult = true, true);
            ButtonFor(bottom, "取消", w.Close);
            if (w.ShowDialog() == true) row.Title = box.Text;
        }

        static void InsertBreak(TextBox input)
        {
            input.Focus();
            int start = input.SelectionStart;
            input.SelectedText = Environment.NewLine;
            input.Select(start + Environment.NewLine.Length, 0);
        }
        static void AllowBreak(TextBox box)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.PreviewKeyDown += (sender, e) =>
            {
                if ((e.Key == Key.System ? e.SystemKey : e.Key) != Key.Enter ||
                    (Keyboard.Modifiers & ModifierKeys.Alt) == 0) return;
                e.Handled = true;
                InsertBreak(box);
            };
        }

        static string LabelTag(FrameRow row, int slot, string kind) =>
            row.Spec.Fields.FirstOrDefault(f => f.TradeSlot == slot && f.Kind == kind)?.Tag;
        static bool NamedTrade(FrameRow row, FrameField f) =>
            f.TradeSlot == 0 || LabelTag(row, f.TradeSlot, "专业中文") == null ||
            row.Spec.Fields.Any(p => p.TradeSlot == f.TradeSlot &&
                p.Kind.StartsWith("专业") && !string.IsNullOrWhiteSpace(row.Get(p.Tag)));

        Window Dialog(string title, DockPanel content, double width, double height)
        {
            content.Margin = new Thickness(16);
            return new Window { Title = title, Owner = this, Content = content, Width = width, Height = height,
                MaxHeight = SystemParameters.WorkArea.Height, MaxWidth = SystemParameters.WorkArea.Width,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontSize = FontSize, Background = Brushes.White };
        }

        bool ConfirmTrades(List<FrameRow> targets)
        {
            var panel = new DockPanel();
            var w = Dialog("核对会签专业", panel, 770, 476);
            var top = Docked(panel, new StackPanel(), Dock.Top);
            Label(top, "更换专业会清除原会签人、手签和原日期。仅修正名称会保留这些内容。", double.NaN, true);
            var bottom = Docked(panel, new WrapPanel(), Dock.Bottom);
            var list = new StackPanel();
            Add(panel, new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var decisions = new List<Action>();
            var choices = new Dictionary<string,ComboBox>();
            foreach (var r in targets)
                foreach (var field in r.Spec.Fields.Where(f => f.Kind == "会签" && f.TradeSlot > 0))
                {
                    string tag = field.Tag, date = LabelTag(r, field.TradeSlot, "会签日期");
                    if (r.TradeConfirmed.Contains(tag)) continue;
                    var ink = r.Spec.Stamps.FirstOrDefault(s => s.Tag == tag);
                    string Original(string k) => k != null && r.Source.OriginalAttributes.TryGetValue(k, out var text) ? text : "";
                    string before = ink?.Specialty ?? r.Spec.TradeLabels.Find(x => x.Tag == tag)?.Value ??
                        FramePeople.Specialty(r.Spec, tag, Original);
                    string after = FramePeople.Specialty(r.Spec, tag, r.Get);
                    if (before == after || ink == null && Original(tag).Length == 0 && Original(date).Length == 0) continue;
                    string key = "会签 " + field.TradeSlot + "    " + before + "  →  " + after;
                    if (!choices.TryGetValue(key, out var choice))
                    {
                        var line = Bar(list);
                        Label(line, key, 426, true);
                        choices[key] = choice = Combo(line, new[] { "请选择", "仅修正名称", "更换专业" }, "请选择", 166, v => { });
                    }
                    Label(list, "    " + r.Drawing + "   " + r.Layout + "   " + r.Number + "   #" + r.Handle +
                        "    " + Original(tag) + "    " + Original(date));
                    decisions.Add(() =>
                    {
                        if (choice.SelectedIndex == 2)
                        {
                            bool newPerson = r.Get(tag) != Original(tag) && r.Get(tag).Length != 0;
                            if (!newPerson) r.Set(tag, "");
                            if (r.Get(date) == Original(date)) r.Set(date, "");
                            r.Commands[tag] = newPerson && NamedTrade(r, field) ? "加签" : "移除";
                        }
                        r.TradeConfirmed.Add(tag);
                        r.Changed();
                    });
                }
            if (decisions.Count == 0) return true;
            ButtonFor(bottom, "确认处理方式", () =>
            {
                if (choices.Values.Any(c => c.SelectedIndex < 1)) throw new InvalidOperationException("请为各组会签选择处理方式。");
                w.DialogResult = true;
            }, true);
            ButtonFor(bottom, "返回编辑", () => w.DialogResult = false);
            if (w.ShowDialog() != true) return false;
            foreach (var action in decisions) action();
            RefreshPages();
            return true;
        }

        FrameCandidate Choose(FrameSignatures catalog, List<FrameCandidate> candidates, string prompt)
        {
            var panel = new DockPanel();
            var w = Dialog("选择手签", panel, 734, 544);
            var top = Docked(panel, new StackPanel(), Dock.Top);
            Label(top, prompt, double.NaN, true);
            Label(top, "虚线框为 20 × 8 mm。编号用于区分人员，不显示在机打姓名中。");
            var bottom = Docked(panel, new StackPanel(), Dock.Bottom);
            var remember = Add(bottom, new CheckBox { Content = "记住该人员的手签版本，可通过“选手签”更改",
                IsChecked = true, Margin = new Thickness(6, 10, 0, 6) });
            var actions = Bar(bottom);
            var list = Add(panel, new ListBox { BorderBrush = Brushes.LightGray });
            foreach (var candidate in candidates)
            {
                var card = new WrapPanel { Margin = new Thickness(4) };
                try
                {
                    var image = FrameSignaturePreview.Draw(catalog.Prepare(candidate));
                    Add(card, new Image { Width = 200, Height = 88, Source = image, Stretch = Stretch.Uniform });
                }
                catch (Exception e) { Label(card, "无法预览 · " + e.Message, 200); }
                var text = Add(card, new StackPanel());
                Label(text, candidate.Identity + "     " + candidate.Block, 380, true);
                Add(text, new TextBlock { Text = candidate.File, TextWrapping = TextWrapping.Wrap, Width = 380,
                    Margin = new Thickness(5), Foreground = Brushes.SlateGray });
                list.Items.Add(new ListBoxItem { Content = card, Tag = candidate });
            }
            ButtonFor(actions, "使用所选手签", () =>
            {
                if (list.SelectedItem == null) throw new InvalidOperationException("请先选择一个手签。");
                w.DialogResult = true;
            }, true);
            ButtonFor(actions, "跳过，稍后补签", () => w.DialogResult = false);
            if (w.ShowDialog() != true) return null;
            var result = (FrameCandidate)((ListBoxItem)list.SelectedItem).Tag;
            if (remember.IsChecked == true) catalog.Remember(result);
            return result;
        }

        void PickGroup(List<FrameRow> targets, string tag)
        {
            if (!targets.Any(r => FramePeople.Keys(r.Get(tag)).Any()))
                throw new InvalidOperationException("请先输入姓名。");
            ResolvePeople(targets, tag);
            RefreshPages();
        }
        void ResolvePeople(List<FrameRow> targets, string explicitTag = null)
        {
            if (explicitTag == null && !targets.Any(r => r.SignTasks().Values.Any(v => v != "移除"))) return;
            using (var catalog = new FrameSignatures())
            {
                var answers = new Dictionary<string, FrameCandidate>();
                foreach (var r in targets)
                {
                    var tasks = r.SignTasks();
                    var tags = explicitTag != null ? new[] { explicitTag } :
                        tasks.Where(k => k.Value != "移除").Select(k => k.Key).ToArray();
                    foreach (var tag in tags)
                    {
                        var value = r.Get(tag);
                        var names = FramePeople.Keys(value);
                        var tokens = new Dictionary<string,string>();
                        for (int i = 0; i < names.Length; i++)
                        {
                            string slot = FrameSignatures.Slot(tag, i), name = names[i];
                            if (explicitTag == null && !r.Library.ContainsKey(slot) &&
                                (tasks[tag] == "补签" || tasks[tag] == "换签") &&
                                r.Spec.Stamps.Count(s => s.Tag == tag) == names.Length &&
                                r.Spec.Stamps.Any(s => s.Tag == tag && s.Index == i && FramePeople.Key(s.Person) == name &&
                                    !string.IsNullOrEmpty(s.Definition) && string.IsNullOrEmpty(s.Status))) continue;
                            var items = catalog.Candidates(r.Spec, name);
                            if (items.Count == 0)
                            {
                                if (explicitTag != null) catalog.Warnings.Add(name + " · 图库缺少手签");
                                continue;
                            }
                            r.Library.TryGetValue(slot, out var saved);
                            var chosen = explicitTag == null ? catalog.Selection(items, name, saved) : null;
                            if (chosen == null)
                            {
                                bool numbered = items.Any(c => c.Identity != name);
                                var key = name + (numbered ? "\n" + slot : "") + "\n" + string.Join("\n", items.Select(x => x.Token));
                                if (!answers.TryGetValue(key, out chosen))
                                    answers[key] = chosen = Choose(catalog, items, tag + "  ·  " + name +
                                        (numbered ? "    选择将用于本批次同岗位、同顺序的未编号姓名" : ""));
                                if (chosen == null) continue;
                            }
                            tokens[slot] = chosen.Token;
                            if (chosen.Identity != name) value = FramePeople.Replace(value, i, chosen.Identity);
                        }
                        if (tokens.Count == 0) continue;
                        r.Set(tag, value);
                        foreach (var t in tokens) r.Library[t.Key] = t.Value;
                        if (explicitTag != null) r.Commands[tag] = "加签";
                        r.Changed();
                    }
                }
                if (catalog.Warnings.Count > 0) Report("图库提示", string.Join("\n", catalog.Warnings.Distinct()));
            }
        }

        void Upgrade()
        {
            Commit();
            var requested = Selected;
            if (requested.Any(x => x.Dirty)) throw new InvalidOperationException("请先应用勾选图框的草稿，或取消勾选有草稿的图框。");
            var report = new List<string>();
            var ready = new Dictionary<FrameRow,string>();
            var files = new Dictionary<string,string>();
            foreach (var r in requested)
            {
                var id = r.Spec.Id;
                if (string.IsNullOrEmpty(id) || r.Spec.LayoutVersion >= 3) continue;
                if (!files.TryGetValue(id, out var file)) files[id] = file = FrameUpgrade.Find(r);
                if (file != null) ready.Add(r, file);
                else report.Add(r.Drawing + "  #" + r.Handle + "  " + (r.Error ?? "未加载匹配的升级模板"));
            }
            if (ready.Count == 0)
            {
                Report("升级图框", "勾选项中没有可升级的旧图框。\n" + string.Join("\n", report));
                return;
            }
            var panel = new DockPanel();
            var w = Dialog("升级图框", panel, 690, 430);
            var top = Docked(panel, new StackPanel(), Dock.Top);
            Label(top, $"将升级 {ready.Count} 张已勾选图框，保留属性、图幅、设计单位和已有手签。", double.NaN, true);
            Label(top, "打开的图纸等待手动保存。本地 DWG 备份后保存。非等比图框将跳过。");
            var reflow = Add(top, new CheckBox { Content = "按新版规则重新排版手签，无法匹配时保留原签", Margin = new Thickness(5,10,5,10) });
            var bottom = Docked(panel, new WrapPanel(), Dock.Bottom);
            ButtonFor(bottom, "升级已勾选图框", () => w.DialogResult = true, true);
            ButtonFor(bottom, "取消", () => w.DialogResult = false);
            Add(panel, new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Text = string.Join("\n", ready.Select(p => p.Key.Drawing + " / " + p.Key.Layout + " / " + p.Key.Number +
                    "    #" + p.Key.Handle + "    " + p.Key.Size).Concat(report)) });
            if (w.ShowDialog() != true) return;
            try
            {
                foreach (var pair in ready)
                {
                    var r = pair.Key;
                    r.UpgradeFile = pair.Value;
                    if (reflow.IsChecked == true)
                        foreach (var stamp in r.Spec.Stamps.Where(x => !string.IsNullOrEmpty(x.Definition)))
                            if (!FramePeople.Different(r.Spec, stamp.Tag, r.Get)) r.Commands[stamp.Tag] = "重新排版";
                            else report.Add(r.Drawing + " #" + r.Handle + " " + stamp.Tag + " 姓名有变，保留原签，请核对。");
                }
                ResolvePeople(ready.Keys.ToList());
                foreach (var r in ready.Keys) report.AddRange(FrameEditing.Write(new[] { r }));
            }
            finally
            {
                foreach (var r in ready.Keys.Where(r => r.Upgrading))
                {
                    r.UpgradeFile = null;
                    r.Commands.Clear();
                    r.Library.Clear();
                    r.Values.Clear();
                    foreach (var v in r.Source.OriginalAttributes) r.Values.Add(v.Key, v.Value);
                    r.Notify();
                }
                RefreshPages();
            }
            Report("升级结果", string.Join("\n", report));
        }
    }
}
