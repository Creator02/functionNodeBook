using System.Collections.Generic;
using System.Linq;
using FileManagerTool.Models;

namespace FileManagerTool.Services
{
    public sealed class NavigationSelectionService
    {
        private readonly HashSet<string> _keys = new HashSet<string>();
        public IEnumerable<string> Keys => _keys.ToArray();
        public string AnchorKey { get; private set; }
        public string PrimaryKey { get; private set; }

        public static IEnumerable<NavigationNode> VisibleNodes(IEnumerable<NavigationNode> roots)
        {
            foreach (var node in roots.Where(node => !node.IsPlaceholder))
            {
                yield return node;
                if (node.IsExpanded)
                    foreach (var child in VisibleNodes(node.Children)) yield return child;
            }
        }

        public void Select(IList<NavigationNode> visible, NavigationNode target, bool control, bool shift)
        {
            if (target == null || target.IsPlaceholder) return;
            int end = visible.IndexOf(target);
            if (end < 0) return;
            int anchor = visible.ToList().FindIndex(node => node.Key == AnchorKey);
            if (shift && anchor >= 0)
            {
                if (!control) _keys.Clear();
                for (int i = System.Math.Min(anchor, end); i <= System.Math.Max(anchor, end); i++) _keys.Add(visible[i].Key);
            }
            else
            {
                if (!control) _keys.Clear();
                if (!control || !_keys.Remove(target.Key)) _keys.Add(target.Key);
                AnchorKey = target.Key;
            }
            PrimaryKey = _keys.Contains(target.Key) ? target.Key : visible.LastOrDefault(node => _keys.Contains(node.Key))?.Key;
        }

        public void Restore(IEnumerable<string> keys, IEnumerable<NavigationNode> all, string anchor, string primary)
        {
            var nodes = all.Where(node => !node.IsPlaceholder).ToArray();
            var valid = new HashSet<string>(nodes.Select(node => node.Key));
            _keys.Clear();
            foreach (var key in keys.Where(valid.Contains)) _keys.Add(key);
            AnchorKey = anchor != null && valid.Contains(anchor) ? anchor : null;
            PrimaryKey = primary != null && _keys.Contains(primary) ? primary : nodes.FirstOrDefault(node => _keys.Contains(node.Key))?.Key;
        }
    }
}
