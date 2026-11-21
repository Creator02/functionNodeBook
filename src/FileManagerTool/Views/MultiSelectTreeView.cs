using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FileManagerTool.Models;
using FileManagerTool.Services;

namespace FileManagerTool.Views
{
    public sealed class NavigationSelectionChangedEventArgs : EventArgs
    {
        public NavigationNode Primary { get; set; }
        public bool OpenRequested { get; set; }
    }

    public sealed class MultiSelectTreeView : TreeView
    {
        private readonly NavigationSelectionService _selection = new NavigationSelectionService();
        private bool _applying;
        public event EventHandler<NavigationSelectionChangedEventArgs> SelectionSetChanged;
        public string SelectionAnchor => _selection.AnchorKey;
        public IReadOnlyList<NavigationNode> SelectedNodes => AllNodes().Where(node => node.IsMultiSelected).ToArray();
        public NavigationNode PrimaryNode => AllNodes().FirstOrDefault(node => node.Key == _selection.PrimaryKey);

        private IEnumerable<NavigationNode> AllNodes() => Flatten(Items.OfType<NavigationNode>());
        private static IEnumerable<NavigationNode> Flatten(IEnumerable<NavigationNode> roots)
        {
            foreach (var node in roots)
            {
                if (!node.IsPlaceholder) yield return node;
                foreach (var child in Flatten(node.Children)) yield return child;
            }
        }

        public void SelectNode(NavigationNode node, bool control = false, bool shift = false, bool open = false)
        {
            var visible = NavigationSelectionService.VisibleNodes(Items.OfType<NavigationNode>()).ToList();
            _selection.Select(visible, node, control, shift);
            Synchronize(open);
        }

        public void ActivateNode(NavigationNode node)
        {
            if (node == null) return;
            var keys = _selection.Keys.ToArray();
            bool selected = keys.Contains(node.Key);
            _selection.Restore(selected ? keys : new[] { node.Key }, AllNodes(), selected ? _selection.AnchorKey ?? node.Key : node.Key, node.Key);
            Synchronize(false);
        }

        public void RestoreSelection(IEnumerable<string> keys, string anchor, string primary)
        {
            _selection.Restore(keys, AllNodes(), anchor, primary);
            Synchronize(false);
        }

        public void ClearSelection() => RestoreSelection(new string[0], null, null);

        private void Synchronize(bool open)
        {
            _applying = true;
            try
            {
                var keys = new HashSet<string>(_selection.Keys);
                foreach (var node in AllNodes())
                {
                    node.IsMultiSelected = keys.Contains(node.Key);
                    node.IsSelected = node.Key == _selection.PrimaryKey;
                }
            }
            finally { _applying = false; }
            SelectionSetChanged?.Invoke(this, new NavigationSelectionChangedEventArgs { Primary = PrimaryNode, OpenRequested = open });
        }

        protected override void OnSelectedItemChanged(RoutedPropertyChangedEventArgs<object> args)
        {
            base.OnSelectedItemChanged(args);
            if (_applying || !(args.NewValue is NavigationNode node) || node.Key == _selection.PrimaryKey) return;
            ActivateNode(node);
        }

        private static TreeViewItem FindItem(DependencyObject source, out bool expander)
        {
            expander = false;
            while (source != null && !(source is TreeViewItem))
            {
                if (source is ToggleButton) expander = true;
                source = source is FrameworkContentElement content ? content.Parent : source is Visual || source is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
            }
            return source as TreeViewItem;
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs args)
        {
            bool expander;
            var item = FindItem(args.OriginalSource as DependencyObject, out expander);
            if (expander) { base.OnPreviewMouseLeftButtonDown(args); return; }
            if (item?.DataContext is NavigationNode node && !node.IsPlaceholder)
            {
                bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                // Focus can trigger TreeView's native single-selection; keep it inside the synchronization guard.
                _applying = true;
                try { item.Focus(); } finally { _applying = false; }
                SelectNode(node, control, shift, !control && !shift);
                if (args.ClickCount == 2 && !control && !shift && node.Children.Count > 0) node.IsExpanded = !node.IsExpanded;
                args.Handled = true;
                return;
            }
            ClearSelection();
            base.OnPreviewMouseLeftButtonDown(args);
        }

        protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs args)
        {
            bool expander;
            var item = FindItem(args.OriginalSource as DependencyObject, out expander);
            if (item?.DataContext is NavigationNode node && !node.IsPlaceholder) ActivateNode(node);
            else ClearSelection();
            base.OnPreviewMouseRightButtonDown(args);
        }

        protected override void OnPreviewKeyDown(KeyEventArgs args)
        {
            var visible = NavigationSelectionService.VisibleNodes(Items.OfType<NavigationNode>()).ToList();
            if (args.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
            {
                RestoreSelection(visible.Select(node => node.Key), _selection.AnchorKey, _selection.PrimaryKey);
                args.Handled = true; return;
            }
            if ((args.Key == Key.Up || args.Key == Key.Down) && (Keyboard.Modifiers & ModifierKeys.Shift) != 0 && visible.Count > 0)
            {
                int current = visible.FindIndex(node => node.Key == _selection.PrimaryKey);
                int next = Math.Max(0, Math.Min(visible.Count - 1, current + (args.Key == Key.Up ? -1 : 1)));
                SelectNode(visible[next], (Keyboard.Modifiers & ModifierKeys.Control) != 0, true);
                args.Handled = true; return;
            }
            if (args.Key == Key.Enter && PrimaryNode != null)
            {
                SelectionSetChanged?.Invoke(this, new NavigationSelectionChangedEventArgs { Primary = PrimaryNode, OpenRequested = true });
                args.Handled = true; return;
            }
            base.OnPreviewKeyDown(args);
        }
    }
}
