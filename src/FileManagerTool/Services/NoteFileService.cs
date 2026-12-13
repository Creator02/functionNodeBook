using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace FileManagerTool.Services
{
    public sealed class NoteSnapshot
    {
        public string Path { get; set; }
        public string Text { get; internal set; }
        public Encoding Encoding { get; internal set; }
        internal byte[] Hash { get; set; }
        internal byte[] Preamble { get; set; }
    }

    public static class NoteFileService
    {
        public static bool CanEdit(string path)
        {
            return new[] { ".txt", ".md", ".markdown", ".json", ".xml" }.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());
        }

        public static bool IsMarkdown(string path) => new[] { ".md", ".markdown" }.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

        public static NoteSnapshot Load(string path)
        {
            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > 8 * 1024 * 1024) throw new InvalidDataException("超过 8 MB 的文本请使用外部编辑器打开。");
                using (var memory = new MemoryStream()) { stream.CopyTo(memory); bytes = memory.ToArray(); }
            }
            Encoding encoding;
            int offset = 0;
            if (StartsWith(bytes, new byte[] { 0xff, 0xfe, 0, 0 })) { encoding = new UTF32Encoding(false, true, true); offset = 4; }
            else if (StartsWith(bytes, new byte[] { 0, 0, 0xfe, 0xff })) { encoding = new UTF32Encoding(true, true, true); offset = 4; }
            else if (StartsWith(bytes, new byte[] { 0xef, 0xbb, 0xbf })) { encoding = new UTF8Encoding(true, true); offset = 3; }
            else if (StartsWith(bytes, new byte[] { 0xff, 0xfe })) { encoding = new UnicodeEncoding(false, true, true); offset = 2; }
            else if (StartsWith(bytes, new byte[] { 0xfe, 0xff })) { encoding = new UnicodeEncoding(true, true, true); offset = 2; }
            else
            {
                encoding = new UTF8Encoding(false, true);
                try { encoding.GetString(bytes); }
                catch (DecoderFallbackException) { encoding = Encoding.GetEncoding(54936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback); }
            }
            return new NoteSnapshot { Path = System.IO.Path.GetFullPath(path), Text = encoding.GetString(bytes, offset, bytes.Length - offset), Encoding = encoding, Preamble = bytes.Take(offset).ToArray(), Hash = Hash(bytes) };
        }

        private static bool StartsWith(byte[] bytes, byte[] prefix) { return bytes.Length >= prefix.Length && bytes.Take(prefix.Length).SequenceEqual(prefix); }
        private static byte[] Hash(byte[] bytes) { using (var hash = SHA256.Create()) return hash.ComputeHash(bytes); }

        public static void Save(NoteSnapshot snapshot, string text)
        {
            if (!File.Exists(snapshot.Path) || !Hash(File.ReadAllBytes(snapshot.Path)).SequenceEqual(snapshot.Hash))
                throw new IOException("文件已在外部修改或移动。请先保留当前内容，再重新加载文件，避免覆盖其他修改。");
            byte[] bytes = snapshot.Preamble.Concat(snapshot.Encoding.GetBytes(text)).ToArray();
            string temporary = snapshot.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string backup = temporary + ".bak";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                File.Replace(temporary, snapshot.Path, backup);
                if (!Hash(File.ReadAllBytes(backup)).SequenceEqual(snapshot.Hash))
                {
                    if (Hash(File.ReadAllBytes(snapshot.Path)).SequenceEqual(Hash(bytes))) File.Replace(backup, snapshot.Path, null);
                    throw new IOException("保存时检测到外部修改。当前编辑内容仍保留在标签页中，请重新加载后合并修改。");
                }
                snapshot.Text = text; snapshot.Hash = Hash(bytes);
                File.Delete(backup);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public static NoteSnapshot SaveAs(NoteSnapshot source, string text, string destination)
        {
            destination = Path.GetFullPath(destination);
            if (!CanEdit(destination)) throw new ArgumentException("文本请另存为 .md、.markdown、.txt、.json 或 .xml。");
            if (string.Equals(source.Path, destination, StringComparison.OrdinalIgnoreCase)) { Save(source, text); return source; }
            if (File.Exists(destination))
            {
                var target = Load(destination);
                target.Encoding = source.Encoding; target.Preamble = source.Preamble;
                Save(target, text); return target;
            }
            byte[] bytes = source.Preamble.Concat(source.Encoding.GetBytes(text)).ToArray();
            using (var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
            return new NoteSnapshot { Path = destination, Text = text, Encoding = source.Encoding, Preamble = source.Preamble, Hash = Hash(bytes) };
        }
    }
}
