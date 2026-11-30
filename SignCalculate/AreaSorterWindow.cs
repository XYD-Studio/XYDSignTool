using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace XYDSignTool
{
    public class AreaSorterWindow : Window
    {
        private readonly ObservableCollection<string> _installTypes = new ObservableCollection<string>();
        private readonly Dictionary<string, ObservableCollection<string>> _regionalOrders =
            new Dictionary<string, ObservableCollection<string>>(StringComparer.Ordinal);
        private readonly ILookup<string, string> _typesByArea;
        private readonly OrderList _areaList;
        private readonly OrderList _regionalList;
        private readonly TextBlock _regionStatus;
        private readonly Button _resetRegion;

        public ObservableCollection<string> Areas { get; }
        public bool IsConfirmed { get; private set; }

        public AreaSorterWindow(List<string> rawAreas) : this(rawAreas, null) { }

        internal AreaSorterWindow(List<SignItem> signs) : this(signs.Select(sign => sign.Area), signs) { }

        private AreaSorterWindow(IEnumerable<string> rawAreas, List<SignItem> signs)
        {
            Areas = new ObservableCollection<string>(rawAreas.Select(SignSortOrder.AreaKey).Distinct().OrderBy(AreaScore));
            Title = "调整标识清单顺序 - XYD";
            Width = Math.Min(signs == null ? 350 : 790, SystemParameters.WorkArea.Width);
            Height = Math.Min(420, SystemParameters.WorkArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Background = new SolidColorBrush(Color.FromRgb(245, 245, 245));

            var root = new DockPanel { Margin = new Thickness(15), Background = Background };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 15, 0, 0)
            };
            var ok = new Button { Content = "确定", Width = 80, Height = 28, Margin = new Thickness(0, 0, 12, 0), IsDefault = true };
            ok.Click += (sender, args) => { IsConfirmed = true; Close(); };
            var cancel = new Button { Content = "取消", Width = 80, Height = 28, IsCancel = true };
            cancel.Click += (sender, args) => Close();
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            _areaList = new OrderList("AreaOrderList");
            _areaList.SetValues(Areas);
            var areaGroup = new GroupBox { Header = "标识区域", Content = _areaList };
            if (signs == null)
            {
                root.Children.Add(areaGroup);
                Content = root;
                return;
            }

            foreach (var type in SignSortOrder.DefaultInstallTypes(signs.Select(sign => sign.InstallType)))
                _installTypes.Add(type);
            _typesByArea = signs.ToLookup(sign => SignSortOrder.AreaKey(sign.Area),
                sign => SignSortOrder.InstallTypeKey(sign.InstallType), StringComparer.Ordinal);

            var globalList = new OrderList("GlobalInstallOrderList");
            globalList.SetValues(_installTypes);
            globalList.OrderChanged += ShowSelectedRegion;
            _regionalList = new OrderList("RegionalInstallOrderList");
            _regionalList.OrderChanged += SaveRegionOrder;

            _regionStatus = new TextBlock { Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
            _resetRegion = new Button
            {
                Content = "恢复通用顺序",
                Height = 28,
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 8, 0, 0)
            };
            _resetRegion.Click += (sender, args) =>
            {
                if (_areaList.SelectedValue is string area)
                {
                    _regionalOrders.Remove(area);
                    ShowSelectedRegion();
                }
            };
            var regionalPanel = new DockPanel { Margin = new Thickness(6) };
            DockPanel.SetDock(_regionStatus, Dock.Top);
            DockPanel.SetDock(_resetRegion, Dock.Bottom);
            regionalPanel.Children.Add(_regionStatus);
            regionalPanel.Children.Add(_resetRegion);
            regionalPanel.Children.Add(_regionalList);

            globalList.Margin = new Thickness(6);
            var tabs = new TabControl();
            tabs.Items.Add(new TabItem { Header = "通用顺序", Content = globalList });
            tabs.Items.Add(new TabItem { Header = "区域单独设置", Content = regionalPanel });
            tabs.SelectedIndex = 0;

            areaGroup.Margin = new Thickness(0, 0, 12, 0);
            var lists = new Grid();
            lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            var installGroup = new GroupBox { Header = "安装方式", Content = tabs };
            Grid.SetColumn(installGroup, 1);
            lists.Children.Add(areaGroup);
            lists.Children.Add(installGroup);
            root.Children.Add(lists);
            Content = root;
            _areaList.SelectionChanged += ShowSelectedRegion;
            ShowSelectedRegion();
        }

        internal SignSortOrder CreateOrder(IEnumerable<SignItem> signs)
        {
            var regionalOrders = _regionalOrders.ToDictionary(pair => pair.Key, pair => (IEnumerable<string>)pair.Value);
            return new SignSortOrder(Areas, _installTypes, regionalOrders, signs);
        }

        private void ShowSelectedRegion()
        {
            var area = _areaList.SelectedValue;
            if (area == null)
            {
                _regionalList.SetValues(new ObservableCollection<string>());
                _regionStatus.Text = "请先选择标识区域。";
                _resetRegion.IsEnabled = false;
                return;
            }

            bool customized = _regionalOrders.TryGetValue(area, out var order);
            if (!customized)
            {
                var types = new HashSet<string>(_typesByArea[area], SignSortOrder.InstallTypeComparer);
                order = new ObservableCollection<string>(_installTypes.Where(types.Contains));
            }
            _regionalList.SetValues(order);
            UpdateRegionStatus(area, customized);
        }

        private void SaveRegionOrder()
        {
            if (_areaList.SelectedValue is string area)
            {
                _regionalOrders[area] = _regionalList.Values;
                UpdateRegionStatus(area, true);
            }
        }

        private void UpdateRegionStatus(string area, bool customized)
        {
            _regionStatus.Text = (area.Length == 0 ? "（未填写区域）" : area) + (customized ? " · 单独设置" : " · 使用通用顺序");
            _resetRegion.IsEnabled = customized;
        }

        private static int AreaScore(string area)
        {
            if (area.Contains("站名")) return 10;
            if (area.Contains("站房")) return 20;
            if (area.Contains("地道")) return 30;
            if (area.Contains("天桥")) return 40;
            if (area.Contains("站台")) return 50;
            return 90;
        }

        private sealed class OrderList : DockPanel
        {
            private readonly ListBox _list;
            private readonly Button _up;
            private readonly Button _down;

            internal event Action SelectionChanged;
            internal event Action OrderChanged;
            internal ObservableCollection<string> Values { get; private set; }
            internal string SelectedValue => _list.SelectedItem as string;

            internal OrderList(string name)
            {
                _list = new ListBox { Name = name, ItemTemplate = CreateItemTemplate() };
                _up = new Button { Content = "▲ 上移", Height = 32, Margin = new Thickness(0, 0, 0, 8) };
                _down = new Button { Content = "▼ 下移", Height = 32 };
                _up.Click += (sender, args) => Move(-1);
                _down.Click += (sender, args) => Move(1);
                _list.SelectionChanged += (sender, args) =>
                {
                    UpdateButtons();
                    SelectionChanged?.Invoke();
                };
                var buttons = new StackPanel { Width = 72, Margin = new Thickness(8, 0, 0, 0) };
                buttons.Children.Add(_up);
                buttons.Children.Add(_down);
                SetDock(buttons, Dock.Right);
                Children.Add(buttons);
                Children.Add(_list);
                UpdateButtons();
            }

            internal void SetValues(ObservableCollection<string> values)
            {
                if (ReferenceEquals(Values, values)) return;
                Values = values;
                _list.ItemsSource = values;
                _list.SelectedIndex = values.Count == 0 ? -1 : 0;
                UpdateButtons();
            }

            private void Move(int delta)
            {
                int from = _list.SelectedIndex;
                int to = from + delta;
                if (from < 0 || to < 0 || to >= Values.Count) return;
                Values.Move(from, to);
                _list.SelectedIndex = to;
                _list.ScrollIntoView(_list.SelectedItem);
                UpdateButtons();
                OrderChanged?.Invoke();
            }

            private void UpdateButtons()
            {
                int index = _list.SelectedIndex;
                _up.IsEnabled = index > 0;
                _down.IsEnabled = index >= 0 && index < _list.Items.Count - 1;
            }

            private static DataTemplate CreateItemTemplate()
            {
                var text = new FrameworkElementFactory(typeof(TextBlock), "OrderLabel");
                text.SetBinding(TextBlock.TextProperty, new Binding());
                var template = new DataTemplate { VisualTree = text };
                var empty = new DataTrigger { Binding = new Binding(), Value = "" };
                empty.Setters.Add(new Setter(TextBlock.TextProperty, "（未填写）", "OrderLabel"));
                template.Triggers.Add(empty);
                return template;
            }
        }
    }
}
