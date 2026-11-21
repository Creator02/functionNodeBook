using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FileManagerTool.Models;

namespace FileManagerTool.Services
{
    public sealed class FileWatchService : IDisposable
    {
        private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();
        public event Action<string, string> Renamed;
        public event Action Changed;

        public void Reset(IEnumerable<FileItem> files, IEnumerable<GroupNode> groups)
        {
            Dispose();
            var directories = files.Select(file => Path.GetDirectoryName(file.Path))
                .Concat(files.Where(file => file.IsDirectory).Select(file => file.Path))
                .Concat(groups.Select(group => group.SourcePath))
                .Concat(groups.Where(group => !string.IsNullOrEmpty(group.SourcePath)).Select(group => Path.GetDirectoryName(group.SourcePath.TrimEnd('\\'))))
                .Where(path => !string.IsNullOrEmpty(path) && Directory.Exists(path))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string directory in directories)
            {
                try
                {
                    var watcher = new FileSystemWatcher(directory) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite, IncludeSubdirectories = false };
                    watcher.Renamed += (sender, args) => { Renamed?.Invoke(args.OldFullPath, args.FullPath); Changed?.Invoke(); };
                    watcher.Deleted += (sender, args) => Changed?.Invoke();
                    watcher.Created += (sender, args) => Changed?.Invoke();
                    watcher.Changed += (sender, args) => Changed?.Invoke();
                    watcher.Error += (sender, args) => Changed?.Invoke();
                    _watchers.Add(watcher);
                    watcher.EnableRaisingEvents = true;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public void Dispose()
        {
            foreach (var watcher in _watchers) watcher.Dispose();
            _watchers.Clear();
        }
    }
}
