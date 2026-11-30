using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace XYDSignTool
{
    public partial class AttributeCenterWindow
    {
        private const string RowDragFormat = "XYD.SignRows";
        private readonly Dictionary<string, List<AttributeRecord>> _manualRegionOrders =
            new Dictionary<string, List<AttributeRecord>>(StringComparer.Ordinal);

        private Button _moveTo, _placeBefore, _placeAfter, _resetOrder;
        private List<AttributeRecord> _pendingRows, _dragRows;
        private Point? _dragStart;
        private string _dragRejection;
        private DropLine _dropLine;
        private AdornerLayer _dropLayer;

        private void InitializeRowOrdering(Panel tools)
        {
            _moveTo = AddMoveButton(tools, "移动到…", ToggleTargetSelection);
            _placeBefore = AddMoveButton(tools, "放在之前", () => PlacePendingRows(false));
            _placeAfter = AddMoveButton(tools, "放在之后", () => PlacePendingRows(true));
            _resetOrder = AddMoveButton(tools, "恢复自动排序", RestoreAutomaticOrder);
            SetPendingRows(null);
            _resetOrder.IsEnabled = false;

            var grip = new FrameworkElementFactory(typeof(TextBlock));
            grip.SetValue(TextBlock.TextProperty, "⋮⋮");
            grip.SetValue(FrameworkElement.CursorProperty, Cursors.SizeNS);
            grip.SetValue(FrameworkElement.ToolTipProperty, "拖动所选行到同一区域的其他行前后。按 Shift 可选择连续多行。");
            _grid.RowHeaderWidth = 28;
            _grid.RowHeaderTemplate = new DataTemplate { VisualTree = grip };
            _grid.AllowDrop = true;
            _grid.PreviewMouseLeftButtonDown += CaptureRowDragStart;
            _grid.PreviewMouseLeftButtonUp += (s, e) => _dragStart = null;
            _grid.PreviewMouseMove += StartRowDrag;
            _grid.PreviewDragOver += PreviewRowDrop;
            _grid.PreviewDragLeave += (s, e) => ClearDropLine();
            _grid.PreviewDrop += DropRows;
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape || _pendingRows == null) return;
                CancelRowMove();
                e.Handled = true;
            };
        }

        private Button AddMoveButton(Panel tools, string label, Action action)
        {
            var button = new Button { Content = label, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(3) };
            button.Click += (s, e) =>
            {
                try { action(); }
                catch (InvalidOperationException ex) { _status.Text = ex.Message; }
            };
            tools.Children.Add(button);
            return button;
        }

        private List<AttributeRecord> SelectedBlock()
        {
            var selected = new HashSet<AttributeRecord>(_grid.SelectedItems.Cast<AttributeRecord>());
            var visible = _grid.Items.Cast<AttributeRecord>().ToList();
            var block = visible.Where(selected.Contains).ToList();
            if (block.Count == 0) throw new InvalidOperationException("请先选中要移动的行。");
            if (visible.IndexOf(block[block.Count - 1]) - visible.IndexOf(block[0]) + 1 != block.Count)
                throw new InvalidOperationException("请选择一行或按 Shift 选择连续多行。");
            if (block.Any(row => SignSortOrder.AreaKey(row.Area) != SignSortOrder.AreaKey(block[0].Area)))
                throw new InvalidOperationException("请选择同一标识区域内的行。");
            return block;
        }

        private void ToggleTargetSelection()
        {
            if (_pendingRows != null)
            {
                CancelRowMove();
                return;
            }
            Commit();
            SetPendingRows(SelectedBlock());
            _status.Text = "已选 " + _pendingRows.Count + " 行。选中一行作为目标，再点「放在之前」或「放在之后」。按 Esc 取消。";
            _grid.Focus();
        }

        private void SetPendingRows(List<AttributeRecord> rows)
        {
            _pendingRows = rows;
            _moveTo.Content = rows == null ? "移动到…" : "取消移动";
            _placeBefore.Visibility = _placeAfter.Visibility = rows == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void CancelRowMove()
        {
            SetPendingRows(null);
            _status.Text = "已取消移动。";
        }

        private void PlacePendingRows(bool after)
        {
            if (_pendingRows == null) return;
            if (_grid.SelectedItems.Count != 1)
                throw new InvalidOperationException("请选择一行作为目标。");
            MoveRows(_pendingRows, (AttributeRecord)_grid.SelectedItem, after);
        }

        private void CaptureRowDragStart(object sender, MouseButtonEventArgs e)
        {
            _dragStart = null;
            var source = e.OriginalSource as DependencyObject;
            if (Keyboard.Modifiers != ModifierKeys.None || FindRowHeader(source) == null) return;
            var row = RowAt(source);
            if (row == null) return;
            _dragStart = e.GetPosition(_grid);
            if (row.IsSelected && _grid.SelectedItems.Count > 1)
                e.Handled = true;
        }

        private void StartRowDrag(object sender, MouseEventArgs e)
        {
            if (_dragStart == null || e.LeftButton != MouseButtonState.Pressed) return;
            var position = e.GetPosition(_grid);
            if (Math.Abs(position.X - _dragStart.Value.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(position.Y - _dragStart.Value.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragStart = null;

            try
            {
                Commit();
                _dragRows = SelectedBlock();
                SetPendingRows(null);
                e.Handled = true;
                _dragRejection = null;
                var data = new DataObject(RowDragFormat, true);
                if (DragDrop.DoDragDrop(_grid, data, DragDropEffects.Move) == DragDropEffects.None)
                    _status.Text = _dragRejection ?? "已取消拖动。";
            }
            catch (InvalidOperationException ex) { _status.Text = ex.Message; }
            finally
            {
                _dragRows = null;
                ClearDropLine();
            }
        }

        private void PreviewRowDrop(object sender, DragEventArgs e)
        {
            if (_dragRows == null || !e.Data.GetDataPresent(RowDragFormat)) return;
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            var row = RowAt(e.OriginalSource as DependencyObject);
            if (row == null)
            {
                ClearDropLine();
                return;
            }

            _dragRejection = MoveTargetError(_dragRows, (AttributeRecord)row.Item);
            if (_dragRejection != null)
            {
                ClearDropLine();
                _status.Text = _dragRejection;
                return;
            }

            e.Effects = DragDropEffects.Move;
            ShowDropLine(row, IsAfter(row, e));
        }

        private void DropRows(object sender, DragEventArgs e)
        {
            if (_dragRows == null || !e.Data.GetDataPresent(RowDragFormat)) return;
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            var row = RowAt(e.OriginalSource as DependencyObject);
            ClearDropLine();
            if (row == null) return;
            try
            {
                MoveRows(_dragRows, (AttributeRecord)row.Item, IsAfter(row, e));
                e.Effects = DragDropEffects.Move;
            }
            catch (InvalidOperationException ex) { _dragRejection = ex.Message; }
        }

        private static bool IsAfter(DataGridRow row, DragEventArgs e) => e.GetPosition(row).Y >= row.ActualHeight / 2;

        private DataGridRow RowAt(DependencyObject source)
        {
            return source == null ? null : ItemsControl.ContainerFromElement(_grid, source) as DataGridRow;
        }

        private static DataGridRowHeader FindRowHeader(DependencyObject source)
        {
            for (var current = source as Visual; current != null; current = VisualTreeHelper.GetParent(current) as Visual)
                if (current is DataGridRowHeader header) return header;
            return null;
        }

        private static string MoveTargetError(List<AttributeRecord> rows, AttributeRecord target)
        {
            if (target == null) return "请选择一行作为目标。";
            if (rows.Contains(target)) return "目标行在选中范围内，请选择其他行。";
            string area = SignSortOrder.AreaKey(target.Area);
            if (rows.Any(row => SignSortOrder.AreaKey(row.Area) != area))
                return "只能移动到同一标识区域的其他行前后。";
            return null;
        }

        private void MoveRows(List<AttributeRecord> rows, AttributeRecord target, bool after)
        {
            Commit();
            string error = MoveTargetError(rows, target);
            if (error != null) throw new InvalidOperationException(error);
            if (!MatchesFilter(target) || rows.Any(row => !MatchesFilter(row)))
                throw new InvalidOperationException("选中行或目标行已被筛掉，请重新选择。");

            string area = SignSortOrder.AreaKey(target.Area);
            var original = OrderedSignRows(_rows).Where(row => SignSortOrder.AreaKey(row.Area) == area).ToList();
            var selected = new HashSet<AttributeRecord>(rows);
            var remaining = original.Where(row => !selected.Contains(row)).ToList();
            remaining.InsertRange(remaining.IndexOf(target) + (after ? 1 : 0), rows);
            SetPendingRows(null);
            if (original.SequenceEqual(remaining))
            {
                _status.Text = "选中行已在该位置。";
                return;
            }

            _manualRegionOrders[area] = remaining;
            ApplySignRowOrder(rows);
            _resetOrder.IsEnabled = true;
            _status.Text = "已移动 " + rows.Count + " 行。";
        }

        private List<AttributeRecord> OrderedSignRows(IEnumerable<AttributeRecord> rows)
        {
            return _signSortOrder.SortRows(rows, _manualRegionOrders);
        }

        private void ApplySignRowOrder(List<AttributeRecord> selected)
        {
            _rows = OrderedSignRows(_rows);
            _grid.ItemsSource = _rows;
            ApplyFilter();
            foreach (var row in selected.Where(MatchesFilter)) _grid.SelectedItems.Add(row);
            if (_grid.SelectedItem != null) _grid.ScrollIntoView(_grid.SelectedItem);
        }

        private void RestoreAutomaticOrder()
        {
            Commit();
            var selected = _grid.SelectedItems.Cast<AttributeRecord>().ToList();
            _manualRegionOrders.Clear();
            SetPendingRows(null);
            ApplySignRowOrder(selected);
            _resetOrder.IsEnabled = false;
            _status.Text = "已恢复区域、安装方式和编号排序。";
        }

        private void ShowDropLine(DataGridRow row, bool after)
        {
            if (_dropLine?.AdornedElement == row && _dropLine.After == after) return;
            ClearDropLine();
            _dropLayer = AdornerLayer.GetAdornerLayer(row);
            if (_dropLayer == null) return;
            _dropLine = new DropLine(row, after);
            _dropLayer.Add(_dropLine);
        }

        private void ClearDropLine()
        {
            if (_dropLine != null) _dropLayer.Remove(_dropLine);
            _dropLine = null;
            _dropLayer = null;
        }

        private sealed class DropLine : Adorner
        {
            private static readonly Pen LinePen = new Pen(Brushes.DodgerBlue, 2);
            internal bool After { get; }

            internal DropLine(UIElement element, bool after) : base(element)
            {
                After = after;
                IsHitTestVisible = false;
            }

            protected override void OnRender(DrawingContext context)
            {
                var size = AdornedElement.RenderSize;
                double y = After ? size.Height - 1 : 1;
                context.DrawLine(LinePen, new Point(0, y), new Point(size.Width, y));
            }
        }
    }
}
