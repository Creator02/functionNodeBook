using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using FileManagerTool.Services;

namespace FileManagerTool.Views
{
    public sealed class OverflowTabPanel : Panel
    {
        public static readonly RoutedEvent OverflowChangedEvent = EventManager.RegisterRoutedEvent("OverflowChanged", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(OverflowTabPanel));
        public event RoutedEventHandler OverflowChanged { add { AddHandler(OverflowChangedEvent, value); } remove { RemoveHandler(OverflowChangedEvent, value); } }
        public IReadOnlyList<TabItem> HiddenTabs { get; private set; } = new TabItem[0];
        private TabControl _owner;
        private int _end = -1, _count;
        public OverflowTabPanel()
        {
            ClipToBounds = true;
            Loaded += (sender, args) =>
            {
                _owner = ItemsControl.GetItemsOwner(this) as TabControl;
                if (_owner != null) _owner.SelectionChanged += OnSelectionChanged;
                InvalidateMeasure();
            };
            Unloaded += (sender, args) => { if (_owner != null) _owner.SelectionChanged -= OnSelectionChanged; _owner = null; };
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs args) { if (args.Source == _owner) InvalidateMeasure(); }

        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (UIElement child in InternalChildren) child.Measure(new Size(240, 36));
            double width = double.IsInfinity(availableSize.Width) ? InternalChildren.Cast<UIElement>().Sum(child => HeaderWidth(child)) : availableSize.Width;
            return new Size(width, InternalChildren.Count == 0 ? 0 : 36);
        }

        private static double HeaderWidth(UIElement child) => Math.Max(110, Math.Min(240, child.DesiredSize.Width));

        protected override Size ArrangeOverride(Size finalSize)
        {
            int count = InternalChildren.Count;
            if (count == 0) { SetHidden(new TabItem[0]); return finalSize; }
            if (_count != count || _end < 0) _end = count - 1;
            _count = count;
            var widths = InternalChildren.Cast<UIElement>().Select(HeaderWidth).ToArray();
            if (widths.Sum() <= finalSize.Width) _end = count - 1;
            int start = TabLayoutService.VisibleStart(widths, finalSize.Width, _end);
            int selected = _owner?.SelectedIndex ?? -1;
            if (selected >= 0 && (selected < start || selected > _end))
            {
                _end = selected;
                start = TabLayoutService.VisibleStart(widths, finalSize.Width, _end);
            }
            double used = 0;
            for (int i = start; i <= _end; i++) used += widths[i];
            while (_end + 1 < count && used + widths[_end + 1] <= finalSize.Width) used += widths[++_end];
            double left = 0;
            var hidden = new List<TabItem>();
            for (int i = 0; i < count; i++)
            {
                var child = InternalChildren[i];
                bool visible = i >= start && i <= _end;
                child.Opacity = visible ? 1 : 0;
                child.IsHitTestVisible = visible;
                if (visible)
                {
                    double width = Math.Min(widths[i], Math.Max(0, finalSize.Width - left));
                    child.Arrange(new Rect(left, 0, width, finalSize.Height));
                    left += width;
                }
                else
                {
                    child.Arrange(new Rect(0, 0, 0, 0));
                    if (child is TabItem item) hidden.Add(item);
                }
            }
            SetHidden(hidden);
            return finalSize;
        }

        private void SetHidden(IReadOnlyList<TabItem> hidden)
        {
            if (HiddenTabs.SequenceEqual(hidden)) return;
            HiddenTabs = hidden;
            RaiseEvent(new RoutedEventArgs(OverflowChangedEvent));
        }
    }
}
