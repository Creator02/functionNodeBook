using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using FileManagerTool.Models;

namespace FileManagerTool.Services
{
    public sealed class LibraryRepository
    {
        private readonly AppPaths _paths;
        private readonly object _gate = new object();
        private readonly string _connectionString;

        public LibraryRepository(AppPaths paths)
        {
            _paths = paths;
            _connectionString = new SQLiteConnectionStringBuilder { DataSource = paths.Database, ForeignKeys = true, Pooling = false }.ToString();
            using (var connection = Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"
PRAGMA journal_mode=WAL;
CREATE TABLE IF NOT EXISTS Groups(Id TEXT PRIMARY KEY, ParentId TEXT REFERENCES Groups(Id) ON DELETE CASCADE, Name TEXT NOT NULL, SourcePath TEXT);
CREATE TABLE IF NOT EXISTS Files(Id TEXT PRIMARY KEY, Path TEXT NOT NULL COLLATE NOCASE UNIQUE, Identity TEXT, Managed INTEGER NOT NULL, IsDirectory INTEGER NOT NULL);
CREATE TABLE IF NOT EXISTS GroupFiles(GroupId TEXT REFERENCES Groups(Id) ON DELETE CASCADE, FileId TEXT REFERENCES Files(Id) ON DELETE CASCADE, PRIMARY KEY(GroupId,FileId));
CREATE TABLE IF NOT EXISTS GroupExclusions(GroupId TEXT REFERENCES Groups(Id) ON DELETE CASCADE, Path TEXT COLLATE NOCASE, PRIMARY KEY(GroupId,Path));
CREATE TABLE IF NOT EXISTS FileTags(FileId TEXT REFERENCES Files(Id) ON DELETE CASCADE, Tag TEXT NOT NULL COLLATE NOCASE, PRIMARY KEY(FileId,Tag));
CREATE TABLE IF NOT EXISTS GroupTags(GroupId TEXT REFERENCES Groups(Id) ON DELETE CASCADE, Tag TEXT NOT NULL COLLATE NOCASE, PRIMARY KEY(GroupId,Tag));
CREATE TABLE IF NOT EXISTS Settings(Key TEXT PRIMARY KEY, Value TEXT);
CREATE INDEX IF NOT EXISTS IX_Files_Identity ON Files(Identity);
CREATE INDEX IF NOT EXISTS IX_FileTags_Tag ON FileTags(Tag);
PRAGMA user_version=2;";
                command.ExecuteNonQuery();
            }
        }

        private SQLiteConnection Open()
        {
            var connection = new SQLiteConnection(_connectionString);
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
                command.ExecuteNonQuery();
            }
            return connection;
        }

        private static SQLiteCommand Command(SQLiteConnection connection, string sql, params object[] parameters)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            for (int i = 0; i < parameters.Length; i++) command.Parameters.AddWithValue("@p" + i, parameters[i] ?? DBNull.Value);
            return command;
        }

        public List<GroupNode> GetGroups()
        {
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, "SELECT Id,ParentId,Name,SourcePath FROM Groups ORDER BY rowid"))
            using (var reader = command.ExecuteReader())
            {
                var result = new List<GroupNode>();
                while (reader.Read()) result.Add(new GroupNode { Id = reader.GetString(0), ParentId = reader.IsDBNull(1) ? null : reader.GetString(1), Name = reader.GetString(2), SourcePath = reader.IsDBNull(3) ? null : reader.GetString(3) });
                return result;
            }
        }

        public void HideLegacyRoot()
        {
            if (GetSetting("navigation.rootMigration") != null) return;
            // Preserve the old root's memberships and tags; only its presentation is flattened.
            var legacy = GetGroups().FirstOrDefault(group => group.ParentId == null && group.Name == "我的文件" && group.SourcePath == null);
            SetSetting("navigation.hiddenRoot", legacy?.Id);
            SetSetting("navigation.rootMigration", "1");
        }

        public string AddGroup(string name, string parentId = null, string sourcePath = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("请输入分组名称。");
            string id = Guid.NewGuid().ToString("N");
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, "INSERT INTO Groups(Id,ParentId,Name,SourcePath) VALUES(@p0,@p1,@p2,@p3)", id, parentId, name.Trim(), sourcePath)) command.ExecuteNonQuery();
            return id;
        }

        public void RenameGroup(string id, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("请输入分组名称。");
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, "UPDATE Groups SET Name=@p0 WHERE Id=@p1", name.Trim(), id)) command.ExecuteNonQuery();
        }

        public void DeleteGroup(string id)
        {
            DeleteGroups(new[] { id });
        }

        public void DeleteGroups(IEnumerable<string> ids)
        {
            lock (_gate)
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                var affected = new HashSet<string>();
                foreach (string id in ids.Distinct())
                {
                    using (var command = Command(connection, "WITH RECURSIVE subtree(Id) AS (SELECT Id FROM Groups WHERE Id=@p0 UNION ALL SELECT g.Id FROM Groups g JOIN subtree s ON g.ParentId=s.Id) SELECT FileId FROM GroupFiles WHERE GroupId IN (SELECT Id FROM subtree)", id))
                    using (var reader = command.ExecuteReader()) while (reader.Read()) affected.Add(reader.GetString(0));
                    using (var command = Command(connection, "DELETE FROM Groups WHERE Id=@p0", id)) command.ExecuteNonQuery();
                }
                foreach (string id in affected)
                    using (var command = Command(connection, "DELETE FROM Files WHERE Id=@p0 AND NOT EXISTS(SELECT 1 FROM GroupFiles WHERE FileId=Files.Id)", id)) command.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        public void DeleteReferences(IEnumerable<NavigationNode> selected)
        {
            var targets = selected.Where(node => node.File != null || node.Group != null).GroupBy(node => node.Key).Select(group => group.First()).ToArray();
            lock (_gate)
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                foreach (var node in targets.Where(node => node.File != null))
                {
                    string path; bool directory;
                    using (var command = Command(connection, "SELECT f.Path,f.IsDirectory FROM Files f JOIN GroupFiles gf ON gf.FileId=f.Id WHERE f.Id=@p0 AND gf.GroupId=@p1", node.File.Id, node.GroupId))
                    using (var reader = command.ExecuteReader())
                    {
                        if (!reader.Read()) continue;
                        path = reader.GetString(0); directory = reader.GetInt32(1) != 0;
                    }
                    using (var command = Command(connection, "INSERT OR IGNORE INTO GroupExclusions(GroupId,Path) VALUES(@p0,@p1)", node.GroupId, path.TrimEnd('\\'))) command.ExecuteNonQuery();
                    using (var command = Command(connection, @"DELETE FROM GroupFiles WHERE GroupId=@p0 AND FileId IN
(SELECT Id FROM Files WHERE Path=@p1 COLLATE NOCASE OR (@p2=1 AND substr(Path,1,length(@p1)+1)=@p1||'\' COLLATE NOCASE))", node.GroupId, path.TrimEnd('\\'), directory ? 1 : 0)) command.ExecuteNonQuery();
                }
                foreach (var node in targets.Where(node => node.Group != null))
                    using (var command = Command(connection, "DELETE FROM Groups WHERE Id=@p0", node.Group.Id)) command.ExecuteNonQuery();
                // Keep detached file metadata/tags for a future explicit re-add; only memberships are removed.
                transaction.Commit();
            }
        }

        public void ForgetDeletedPaths(IReadOnlyList<DeletionTarget> deleted)
        {
            lock (_gate)
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                foreach (var target in deleted)
                {
                    if (target.IsDirectory)
                        using (var command = Command(connection, @"DELETE FROM Groups WHERE SourcePath=@p0 COLLATE NOCASE OR substr(SourcePath,1,length(@p0)+1)=@p0||'\' COLLATE NOCASE", target.Path)) command.ExecuteNonQuery();
                    using (var command = Command(connection, @"DELETE FROM Files WHERE Path=@p0 COLLATE NOCASE OR (@p1=1 AND substr(Path,1,length(@p0)+1)=@p0||'\' COLLATE NOCASE)", target.Path, target.IsDirectory ? 1 : 0)) command.ExecuteNonQuery();
                }
                transaction.Commit();
            }
        }

        public string AddPath(string groupId, string path, bool managed = false, bool fromSourceDirectory = false)
        {
            path = Path.GetFullPath(path);
            bool isDirectory = Directory.Exists(path);
            if (!isDirectory && !File.Exists(path)) throw new FileNotFoundException("找不到文件或文件夹。", path);
            if (managed && !path.StartsWith(_paths.Data.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("保存在程序中的文件必须放在 data 文件夹内。");
            string identity = FileIdentity.Read(path);
            lock (_gate)
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                if (fromSourceDirectory)
                {
                    using (var excluded = Command(connection, @"SELECT 1 FROM GroupExclusions WHERE GroupId=@p0 AND (Path=@p1 COLLATE NOCASE OR substr(@p1,1,length(Path)+1)=Path||'\' COLLATE NOCASE)", groupId, path))
                        if (excluded.ExecuteScalar() != null) return null;
                }
                else
                {
                    using (var clearExclusion = Command(connection, "DELETE FROM GroupExclusions WHERE GroupId=@p0 AND Path=@p1", groupId, path)) clearExclusion.ExecuteNonQuery();
                }
                string id;
                using (var command = Command(connection, "SELECT Id FROM Files WHERE Path=@p0", path)) id = command.ExecuteScalar() as string;
                if (id == null)
                {
                    id = Guid.NewGuid().ToString("N");
                    using (var command = Command(connection, "INSERT INTO Files(Id,Path,Identity,Managed,IsDirectory) VALUES(@p0,@p1,@p2,@p3,@p4)", id, path, identity, managed ? 1 : 0, isDirectory ? 1 : 0)) command.ExecuteNonQuery();
                }
                else
                    using (var command = Command(connection, "UPDATE Files SET Identity=@p0,IsDirectory=@p1,Managed=CASE WHEN @p2=1 THEN 1 ELSE Managed END WHERE Id=@p3", identity, isDirectory ? 1 : 0, managed ? 1 : 0, id)) command.ExecuteNonQuery();
                using (var command = Command(connection, "INSERT OR IGNORE INTO GroupFiles(GroupId,FileId) VALUES(@p0,@p1)", groupId, id)) command.ExecuteNonQuery();
                transaction.Commit();
                return id;
            }
        }

        public List<FileItem> GetFiles(string groupId = null, string search = "")
        {
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, @"
SELECT f.Id,f.Path,f.Identity,f.Managed,f.IsDirectory,
 COALESCE((SELECT group_concat(Tag, ', ') FROM FileTags WHERE FileId=f.Id),''),
 COALESCE((SELECT group_concat(g.Name, ', ') FROM GroupFiles gf JOIN Groups g ON g.Id=gf.GroupId WHERE gf.FileId=f.Id),'')
FROM Files f WHERE EXISTS(SELECT 1 FROM GroupFiles WHERE FileId=f.Id)
AND (@p0 IS NULL OR EXISTS(SELECT 1 FROM GroupFiles WHERE FileId=f.Id AND GroupId=@p0))
AND (@p1='' OR instr(lower(f.Path),lower(@p1))>0 OR EXISTS(SELECT 1 FROM FileTags WHERE FileId=f.Id AND instr(lower(Tag),lower(@p1))>0)
 OR EXISTS(SELECT 1 FROM GroupFiles gf JOIN GroupTags gt ON gt.GroupId=gf.GroupId WHERE gf.FileId=f.Id AND instr(lower(gt.Tag),lower(@p1))>0))
ORDER BY f.IsDirectory DESC,f.Path COLLATE NOCASE", groupId, search ?? ""))
            using (var reader = command.ExecuteReader())
            {
                var result = new List<FileItem>();
                while (reader.Read()) result.Add(new FileItem { Id = reader.GetString(0), Path = reader.GetString(1), Identity = reader.IsDBNull(2) ? null : reader.GetString(2), Managed = reader.GetInt32(3) != 0, IsDirectory = reader.GetInt32(4) != 0, Tags = reader.GetString(5), GroupName = reader.GetString(6) });
                return result;
            }
        }

        public void SetTags(string fileId, string tags)
        {
            var normalized = NormalizeTags(tags);
            lock (_gate)
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = Command(connection, "DELETE FROM FileTags WHERE FileId=@p0", fileId)) command.ExecuteNonQuery();
                foreach (string tag in normalized)
                    using (var command = Command(connection, "INSERT INTO FileTags(FileId,Tag) VALUES(@p0,@p1)", fileId, tag)) command.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        private static List<string> NormalizeTags(string tags)
        {
            return (tags ?? "").Split(new[] { ',', '，', ';', '；', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(tag => tag.Trim()).Where(tag => tag.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public List<string> GetTags(string id, bool group = false)
        {
            string table = group ? "GroupTags" : "FileTags";
            string column = group ? "GroupId" : "FileId";
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, "SELECT Tag FROM " + table + " WHERE " + column + "=@p0 ORDER BY Tag COLLATE NOCASE", id))
            using (var reader = command.ExecuteReader())
            {
                var tags = new List<string>();
                while (reader.Read()) tags.Add(reader.GetString(0));
                return tags;
            }
        }

        public void AddTags(string id, string tags, bool group = false)
        {
            ChangeTags(id, NormalizeTags(tags), group, false);
        }

        public void RemoveTags(string id, IEnumerable<string> tags, bool group = false)
        {
            ChangeTags(id, tags, group, true);
        }

        private void ChangeTags(string id, IEnumerable<string> tags, bool group, bool remove)
        {
            string table = group ? "GroupTags" : "FileTags";
            string column = group ? "GroupId" : "FileId";
            string sql = remove ? "DELETE FROM " + table + " WHERE " + column + "=@p0 AND Tag=@p1" : "INSERT OR IGNORE INTO " + table + "(" + column + ",Tag) VALUES(@p0,@p1)";
            lock (_gate)
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                foreach (string tag in tags)
                    using (var command = Command(connection, sql, id, tag)) command.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        public void Relink(string fileId, string path)
        {
            path = Path.GetFullPath(path);
            bool isDirectory = Directory.Exists(path);
            if (!isDirectory && !File.Exists(path)) throw new FileNotFoundException("找不到所选文件，请检查文件位置。", path);
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, "UPDATE Files SET Path=@p0,Identity=@p1,IsDirectory=@p2,Managed=@p4 WHERE Id=@p3", path, FileIdentity.Read(path), isDirectory ? 1 : 0, fileId, path.StartsWith(_paths.Data.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? 1 : 0)) command.ExecuteNonQuery();
        }

        public void TrackRename(string oldPath, string newPath)
        {
            var files = GetFiles();
            foreach (var file in files)
            {
                string replacement = null;
                if (string.Equals(file.Path, oldPath, StringComparison.OrdinalIgnoreCase)) replacement = newPath;
                else if (file.Path.StartsWith(oldPath.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) replacement = newPath.TrimEnd('\\') + file.Path.Substring(oldPath.TrimEnd('\\').Length);
                // A live rename event identifies the old path even after an editor's atomic-save replacement.
                // Offline recovery uses the persisted identity instead of inferring from filenames.
                if (replacement != null && (File.Exists(replacement) || Directory.Exists(replacement)))
                {
                    try { Relink(file.Id, replacement); }
                    catch (SQLiteException) { /* Keep the previous association when the target already has a record. */ }
                    catch (IOException) { /* A subsequent move may have occurred before the watcher callback. */ }
                }
            }
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, "UPDATE Groups SET SourcePath=@p0 WHERE SourcePath=@p1 COLLATE NOCASE", newPath, oldPath)) command.ExecuteNonQuery();
        }

        public int RecoverNearbyFiles()
        {
            int recovered = 0;
            foreach (var file in GetFiles().Where(file => !file.Exists && !string.IsNullOrEmpty(file.Identity)))
            {
                string parent = Path.GetDirectoryName(file.Path);
                if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) continue;
                try
                {
                    foreach (string candidate in Directory.EnumerateFileSystemEntries(parent).Take(10000))
                    {
                        if (FileIdentity.Read(candidate) != file.Identity) continue;
                        Relink(file.Id, candidate);
                        recovered++;
                        break;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return recovered;
        }

        public string GetSetting(string key)
        {
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, "SELECT Value FROM Settings WHERE Key=@p0", key)) return command.ExecuteScalar() as string;
        }

        public void SetSetting(string key, string value)
        {
            lock (_gate)
            using (var connection = Open())
            using (var command = Command(connection, "INSERT OR REPLACE INTO Settings(Key,Value) VALUES(@p0,@p1)", key, value)) command.ExecuteNonQuery();
        }

        public void SetSettings(IDictionary<string, string> values)
        {
            lock (_gate)
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                foreach (var value in values)
                    using (var command = Command(connection, "INSERT OR REPLACE INTO Settings(Key,Value) VALUES(@p0,@p1)", value.Key, value.Value))
                    {
                        command.Transaction = transaction;
                        command.ExecuteNonQuery();
                    }
                transaction.Commit();
            }
        }
    }
}
