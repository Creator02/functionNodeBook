using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FileManagerTool.Models;

namespace FileManagerTool.Services
{
    public sealed class DeletionTarget
    {
        public string Path { get; internal set; }
        public bool IsDirectory { get; internal set; }
        internal string Identity { get; set; }
        internal bool ExistedAtPlanning { get; set; }
        public string Display => (IsDirectory ? "文件夹（含全部内容）：" : "文件：") + Path;
    }

    public sealed class DeletionResult
    {
        public List<DeletionTarget> Deleted { get; } = new List<DeletionTarget>();
        public List<string> Errors { get; } = new List<string>();
    }

    public sealed class FileDeletionService
    {
        private readonly AppPaths _paths;
        public FileDeletionService(AppPaths paths) { _paths = paths; }
        public static string Normalize(string path) => System.IO.Path.GetFullPath(path).TrimEnd('\\', '/');
        public static bool Within(string path, string directory)
        {
            string full = Normalize(path), parent = Normalize(directory);
            return full.Equals(parent, StringComparison.OrdinalIgnoreCase) || full.StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);
        }
        public static bool Matches(string path, DeletionTarget target) => target.IsDirectory ? Within(path, target.Path) : Normalize(path).Equals(target.Path, StringComparison.OrdinalIgnoreCase);

        public IReadOnlyList<DeletionTarget> Plan(IEnumerable<FileItem> files)
        {
            var targets = new List<DeletionTarget>();
            foreach (var file in files)
            {
                string path = Normalize(file.Path);
                Validate(path);
                var attributes = Attributes(path);
                if (attributes.HasValue && ((attributes.Value & FileAttributes.Directory) != 0) != file.IsDirectory)
                    throw new IOException("项目类型已变化，请刷新后重新选择：" + path);
                targets.Add(new DeletionTarget { Path = path, IsDirectory = file.IsDirectory, Identity = FileIdentity.Read(path), ExistedAtPlanning = attributes.HasValue });
            }
            var distinct = targets.GroupBy(target => target.Path, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToArray();
            return distinct.Where(target => !distinct.Any(parent => parent != target && parent.IsDirectory && Within(target.Path, parent.Path))).ToArray();
        }

        private void Validate(string path)
        {
            if (string.Equals(path, System.IO.Path.GetPathRoot(path).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("不能永久删除整个磁盘或共享文件夹的根目录。");
            if (Within(_paths.Root, path) || Within(path, _paths.State) || Within(path, _paths.Cache) || Within(path, _paths.Root) && !Within(path, _paths.Data))
                throw new InvalidOperationException("不能永久删除程序所在的文件夹、设置、缓存或包含程序的上级文件夹：" + path);
        }

        public DeletionResult Delete(IReadOnlyList<DeletionTarget> approvedTargets)
        {
            var result = new DeletionResult();
            // Validate the entire approved selection before deleting the first item.
            foreach (var target in approvedTargets) Validate(target.Path);
            foreach (var target in approvedTargets)
            {
                try
                {
                    string identity = FileIdentity.Read(target.Path);
                    var attributes = Attributes(target.Path);
                    if (attributes.HasValue && (!target.ExistedAtPlanning || ((attributes.Value & FileAttributes.Directory) != 0) != target.IsDirectory))
                        throw new IOException("项目在确认后已新建或改变类型，未删除，请重新选择。");
                    if (target.Identity != null && identity != null && target.Identity != identity)
                        throw new IOException("项目在确认后已被替换，未删除，请重新选择。");
                    DeleteEntry(target.Path, target.Path);
                    result.Deleted.Add(target);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    result.Errors.Add(target.Path + "：" + exception.Message);
                }
            }
            return result;
        }

        private static void DeleteEntry(string path, string approvedRoot)
        {
            if (!Within(path, approvedRoot)) throw new IOException("删除范围越界，已停止。");
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            if ((attributes & FileAttributes.Directory) != 0)
            {
                // Remove a junction/symlink itself; never recurse into its target.
                if ((attributes & FileAttributes.ReparsePoint) == 0)
                    foreach (string child in Directory.GetFileSystemEntries(path)) DeleteEntry(child, approvedRoot);
                Directory.Delete(path, false);
            }
            else File.Delete(path);
        }

        private static FileAttributes? Attributes(string path)
        {
            try { return File.GetAttributes(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }
    }
}
