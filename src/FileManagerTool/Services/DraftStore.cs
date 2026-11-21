using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FileManagerTool.Services
{
    public sealed class NoteDraft
    {
        public string DocumentId { get; set; }
        public NoteSnapshot Original { get; set; }
        public string Text { get; set; }
        public int SelectionStart { get; set; }
        public int SelectionLength { get; set; }
        public int CaretOffset { get; set; }

        public static NoteDraft Capture(string documentId, NoteSnapshot original, string text, int start, int length, int caret)
        {
            return new NoteDraft
            {
                DocumentId = documentId, Text = text, SelectionStart = start, SelectionLength = length, CaretOffset = caret,
                Original = new NoteSnapshot
                {
                    Path = original.Path, Text = original.Text, Encoding = original.Encoding,
                    Hash = original.Hash.ToArray(), Preamble = original.Preamble.ToArray()
                }
            };
        }
    }

    public sealed class DraftStore
    {
        private readonly string _connectionString;
        private readonly object _queueGate = new object();
        private Task _pending = Task.CompletedTask;

        public DraftStore(AppPaths paths)
        {
            Directory.CreateDirectory(paths.State);
            _connectionString = new SQLiteConnectionStringBuilder { DataSource = Path.Combine(paths.State, "drafts.sqlite"), Pooling = false }.ToString();
            using (var connection = Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"PRAGMA journal_mode=WAL;
CREATE TABLE IF NOT EXISTS Drafts(DocumentId TEXT PRIMARY KEY, Path TEXT NOT NULL COLLATE NOCASE,
OriginalText BLOB NOT NULL, Text BLOB NOT NULL, Encoding INTEGER NOT NULL, Preamble BLOB NOT NULL, Hash BLOB NOT NULL,
SelectionStart INTEGER NOT NULL, SelectionLength INTEGER NOT NULL, CaretOffset INTEGER NOT NULL);";
                command.ExecuteNonQuery();
            }
        }

        private SQLiteConnection Open()
        {
            var connection = new SQLiteConnection(_connectionString);
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA busy_timeout=5000; PRAGMA synchronous=FULL;";
                command.ExecuteNonQuery();
            }
            return connection;
        }

        private Task<T> Enqueue<T>(Func<T> action)
        {
            lock (_queueGate)
            {
                var task = _pending.ContinueWith(previous =>
                {
                    // A failed write is reported to its caller; subsequent retry/delete operations must still run.
                    var observed = previous.Exception;
                    return action();
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                _pending = task;
                return task;
            }
        }

        public Task SaveAsync(NoteDraft draft)
        {
            return Enqueue(() =>
            {
                using (var connection = Open())
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"INSERT OR REPLACE INTO Drafts
(DocumentId,Path,OriginalText,Text,Encoding,Preamble,Hash,SelectionStart,SelectionLength,CaretOffset)
VALUES(@id,@path,@original,@text,@encoding,@preamble,@hash,@start,@length,@caret)";
                    command.Parameters.AddWithValue("@id", draft.DocumentId);
                    command.Parameters.AddWithValue("@path", draft.Original.Path);
                    command.Parameters.AddWithValue("@original", Encode(draft.Original.Text));
                    command.Parameters.AddWithValue("@text", Encode(draft.Text));
                    command.Parameters.AddWithValue("@encoding", draft.Original.Encoding.CodePage);
                    command.Parameters.AddWithValue("@preamble", draft.Original.Preamble);
                    command.Parameters.AddWithValue("@hash", draft.Original.Hash);
                    command.Parameters.AddWithValue("@start", draft.SelectionStart);
                    command.Parameters.AddWithValue("@length", draft.SelectionLength);
                    command.Parameters.AddWithValue("@caret", draft.CaretOffset);
                    return command.ExecuteNonQuery();
                }
            });
        }

        public Task DeleteAsync(string documentId)
        {
            return Enqueue(() =>
            {
                using (var connection = Open())
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "DELETE FROM Drafts WHERE DocumentId=@id";
                    command.Parameters.AddWithValue("@id", documentId);
                    return command.ExecuteNonQuery();
                }
            });
        }

        public Task<List<NoteDraft>> LoadAllAsync() => Enqueue(() => Read(null, null));
        public Task<NoteDraft> FindAsync(string documentId, string path) => Enqueue(() => Read(documentId, path).FirstOrDefault());

        private List<NoteDraft> Read(string documentId, string path)
        {
            using (var connection = Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT DocumentId,Path,OriginalText,Text,Encoding,Preamble,Hash,SelectionStart,SelectionLength,CaretOffset FROM Drafts";
                if (documentId != null)
                {
                    command.CommandText += " WHERE DocumentId=@id OR Path=@path ORDER BY CASE WHEN DocumentId=@id THEN 0 ELSE 1 END LIMIT 1";
                    command.Parameters.AddWithValue("@id", documentId);
                    command.Parameters.AddWithValue("@path", path);
                }
                else command.CommandText += " ORDER BY rowid";
                var result = new List<NoteDraft>();
                using (var reader = command.ExecuteReader())
                    while (reader.Read())
                        result.Add(new NoteDraft
                        {
                            DocumentId = reader.GetString(0), Text = Decode((byte[])reader[3]),
                            Original = new NoteSnapshot
                            {
                                Path = reader.GetString(1), Text = Decode((byte[])reader[2]),
                                Encoding = Encoding.GetEncoding(reader.GetInt32(4), EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
                                Preamble = (byte[])reader[5], Hash = (byte[])reader[6]
                            },
                            SelectionStart = reader.GetInt32(7), SelectionLength = reader.GetInt32(8), CaretOffset = reader.GetInt32(9)
                        });
                return result;
            }
        }

        private static byte[] Encode(string text)
        {
            // Preserve every UTF-16 code unit, including NUL and an unfinished surrogate while typing.
            var bytes = new byte[text.Length * 2];
            Buffer.BlockCopy(text.ToCharArray(), 0, bytes, 0, bytes.Length);
            return bytes;
        }

        private static string Decode(byte[] bytes)
        {
            if (bytes.Length % 2 != 0) throw new InvalidDataException("草稿内容损坏，请保留 state/drafts.sqlite 以便恢复。");
            var characters = new char[bytes.Length / 2];
            Buffer.BlockCopy(bytes, 0, characters, 0, bytes.Length);
            return new string(characters);
        }
    }
}
