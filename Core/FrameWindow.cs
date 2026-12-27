using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;

namespace XYDSignTool
{
    internal abstract class FrameWindow : Window
    {
        protected readonly DockPanel Root = new DockPanel { Margin = new Thickness(16) };
        protected static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(27, 51, 75));
        protected static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(21, 96, 164));
        protected static readonly Brush Pale = new SolidColorBrush(Color.FromRgb(241, 246, 251));
        protected FrameWindow(string name)
        {
            Title = name + "    /    XYD  " + typeof(FrameWindow).Assembly.GetName().Version.ToString(3);
            Content = Root;
            Width = Math.Min(1240, SystemParameters.WorkArea.Width - 36);
            Height = Math.Min(820, SystemParameters.WorkArea.Height - 50);
            MinWidth = 820;
            MinHeight = 525;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Background = Brushes.White;
            Foreground = Ink;
        }
        protected static T Docked<T>(DockPanel parent, T child, Dock dock) where T : UIElement
        {
            DockPanel.SetDock(child, dock);
            parent.Children.Add(child);
            return child;
        }
        protected static T Add<T>(Panel p, T c) where T : UIElement
        {
            p.Children.Add(c);
            return c;
        }
        protected static WrapPanel Bar(Panel p) => Add(p, new WrapPanel { Margin = new Thickness(0, 2, 0, 2) });
        protected static TextBlock Label(Panel panel, string text, double width = double.NaN, bool strong = false) =>
            Add(panel, new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 5, 5, 5),
                Width = width,
                Foreground = strong ? Blue : Ink,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal
            });
        protected static TextBox Input(Panel parent, string text, double width, Action<string> edit = null)
        {
            var box = Add(parent, new TextBox
            {
                Width = width,
                Text = text ?? "",
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(3),
                VerticalContentAlignment = VerticalAlignment.Center
            });
            if (edit != null)
                box.TextChanged += (o, e) => edit(box.Text);
            return box;
        }
        protected static ComboBox Combo(Panel panel, string[] options, string value, double width, Action<string> edit)
        {
            var combo = Add(panel, new ComboBox
            {
                ItemsSource = options,
                SelectedItem = value,
                Width = width,
                Padding = new Thickness(6, 5, 6, 5),
                Margin = new Thickness(3)
            });
            combo.SelectionChanged += (o, e) => { if (combo.SelectedItem is string v) edit(v); };
            return combo;
        }
        protected Button ButtonFor(Panel panel, string text, Action action, bool primary = false)
        {
            var button = Add(panel, new Button
            {
                Content = text,
                Margin = new Thickness(3),
                Padding = new Thickness(11, 5, 11, 5),
                BorderThickness = new Thickness(0),
                Background = primary ? Blue : Pale,
                Foreground = primary ? Brushes.White : Ink
            });
            button.Click += (o, e) => Guard(action);
            return button;
        }
        protected void Guard(Action operation)
        {
            try
            {
                operation();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
        protected static DataGrid Table() => new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            RowHeight = 31,
            ColumnHeaderHeight = 32,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = Brushes.Gainsboro,
            AlternatingRowBackground = Pale,
            Background = Brushes.White,
            BorderBrush = Brushes.LightGray,
            Margin = new Thickness(2, 6, 2, 6),
            SelectionMode = DataGridSelectionMode.Single
        };
        protected static void Column(DataGrid table, string text, string key, int width, bool editable = false)
        {
            table.Columns.Add(new DataGridTextColumn
            {
                Header = text,
                Width = width,
                IsReadOnly = !editable,
                Binding = new Binding(key)
                {
                    Mode = editable ? BindingMode.TwoWay : BindingMode.OneWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                }
            });
        }
        protected static StackPanel Page(TabControl tabs, string title)
        {
            var panel = new StackPanel { Margin = new Thickness(8) };
            tabs.Items.Add(new TabItem
            {
                Header = title,
                Padding = new Thickness(14, 7, 14, 7),
                Content = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });
            return panel;
        }
        protected bool Report(string title, string body, bool ask = false, string confirm = "确认应用")
        {
            var panel = new DockPanel { Margin = new Thickness(14) };
            var w = new Window
            {
                Owner = this,
                Title = title,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = panel,
                Width = Math.Min(850, Width - 36),
                Height = Math.Min(560, Height - 36),
                FontFamily = FontFamily,
                FontSize = 13
            };
            var buttons = Docked(panel, new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }, Dock.Bottom);
            ButtonFor(buttons, ask ? "返回编辑" : "关闭", w.Close);
            if (ask)
                ButtonFor(buttons, confirm, () => w.DialogResult = true, true);
            Add(panel, new TextBox
            {
                Text = body,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                Padding = new Thickness(12),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            return w.ShowDialog() == true;
        }
    }
}
