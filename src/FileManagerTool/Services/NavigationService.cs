using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FileManagerTool.Models;

namespace FileManagerTool.Services
{
    public sealed class NavigationService
    {
        private readonly LibraryRepository _repository;
        public NavigationService(LibraryRepository repository) { _repository = repository; }

        public void SynchronizeDirectory(string groupId, string path)
        {
            if (!Directory.Exists(path)) return;
            var known = new HashSet<string>(_repository.GetFiles(groupId).Select(file => file.Path), StringComparer.OrdinalIgnoreCase);
            foreach (string entry in Directory.EnumerateFileSystemEntries(path).Take(10000))
            {
                if (known.Contains(entry)) continue;
                try { _repository.AddPath(groupId, entry, false, true); }
                catch (FileNotFoundException) { }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }

        public List<NavigationNode> Build(string search, string scopeGroupId)
        {
            var groups = _repository.GetGroups();
            var lookup = groups.ToDictionary(group => group.Id, group => new NavigationNode { Group = group, GroupId = group.Id, IsExpanded = true });
            foreach (var group in groups)
            {
                var files = _repository.GetFiles(group.Id);
                var nodes = BuildFiles(group.Id, files);
                if (!string.IsNullOrEmpty(search))
                {
                    var matches = new HashSet<string>(_repository.GetFiles(group.Id, search).Select(file => file.Id));
                    nodes = nodes.Where(node => KeepFileSearchNode(node, matches)).ToList();
                }
                foreach (var node in nodes)
                    if (scopeGroupId == null || scopeGroupId == group.Id || string.IsNullOrEmpty(search)) lookup[group.Id].Children.Add(node);
            }
            var roots = new List<NavigationNode>();
            foreach (var group in groups)
            {
                NavigationNode parent;
                if (group.ParentId != null && lookup.TryGetValue(group.ParentId, out parent)) parent.Children.Insert(0, lookup[group.Id]);
                else roots.Add(lookup[group.Id]);
            }
            string hiddenRoot = _repository.GetSetting("navigation.hiddenRoot");
            roots = roots.SelectMany(node => node.GroupId == hiddenRoot ? node.Children.ToList() : new List<NavigationNode> { node }).ToList();
            if (!string.IsNullOrEmpty(search)) roots = roots.Where(node => KeepSearchNode(node, search)).ToList();
            return roots;
        }

        private static bool KeepFileSearchNode(NavigationNode node, HashSet<string> matches)
        {
            foreach (var child in node.Children.ToList())
                if (child.IsPlaceholder || !KeepFileSearchNode(child, matches)) node.Children.Remove(child);
            bool matched = node.File != null && matches.Contains(node.File.Id);
            node.NeedsDirectoryLoad = matched && node.File.IsDirectory;
            if (node.Children.Count > 0) node.IsExpanded = true;
            return matched || node.Children.Count > 0;
        }

        private static bool KeepSearchNode(NavigationNode node, string search)
        {
            foreach (var child in node.Children.Where(child => child.Group != null).ToList())
                if (!KeepSearchNode(child, search)) node.Children.Remove(child);
            return node.Children.Count > 0 || node.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static List<NavigationNode> BuildFiles(string groupId, IList<FileItem> files)
        {
            var lookup = files.ToDictionary(file => file.Path.TrimEnd('\\'), file => CreateFileNode(groupId, file), StringComparer.OrdinalIgnoreCase);
            var roots = new List<NavigationNode>();
            foreach (var file in files)
            {
                NavigationNode parent = null;
                string directory = Path.GetDirectoryName(file.Path.TrimEnd('\\'));
                while (!string.IsNullOrEmpty(directory))
                {
                    if (lookup.TryGetValue(directory.TrimEnd('\\'), out parent) && parent.File.IsDirectory) break;
                    parent = null; directory = Path.GetDirectoryName(directory);
                }
                var node = lookup[file.Path.TrimEnd('\\')];
                if (parent == null) roots.Add(node);
                else
                {
                    foreach (var placeholder in parent.Children.Where(child => child.IsPlaceholder).ToList()) parent.Children.Remove(placeholder);
                    parent.Children.Add(node);
                }
            }
            return roots;
        }

        private static NavigationNode CreateFileNode(string groupId, FileItem file)
        {
            var node = new NavigationNode { GroupId = groupId, File = file, NeedsDirectoryLoad = file.IsDirectory && file.Exists };
            if (node.NeedsDirectoryLoad) node.Children.Add(new NavigationNode { IsPlaceholder = true });
            return node;
        }

        public List<NavigationNode> LoadDirectory(NavigationNode node)
        {
            SynchronizeDirectory(node.GroupId, node.File.Path);
            return _repository.GetFiles(node.GroupId)
                .Where(file => string.Equals(Path.GetDirectoryName(file.Path.TrimEnd('\\'))?.TrimEnd('\\'), node.File.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                .Select(file => CreateFileNode(node.GroupId, file)).ToList();
        }
    }
}
