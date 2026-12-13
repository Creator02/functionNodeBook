using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace FileManagerTool.Services
{
    public sealed class PreviewData
    {
        public string Kind { get; set; }
        public string Text { get; set; }
        public string Notice { get; set; }
        public BitmapSource Image { get; set; }
        public DataTable Table { get; set; }
        public List<string> Sheets { get; set; }
        public List<DocumentParagraph> Paragraphs { get; set; }
    }

    public sealed class DocumentParagraph
    {
        public string Text { get; set; }
        public bool Heading { get; set; }
    }

    public static class PreviewService
    {
        private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const int RowLimit = 2000;

        public static Task<PreviewData> LoadAsync(string path, int sheet = 0)
        {
            return Task.Run(() => Load(path, sheet));
        }

        private static PreviewData Load(string path, int sheet)
        {
            if (Directory.Exists(path))
            {
                var table = new DataTable();
                table.Columns.Add("名称"); table.Columns.Add("类型");
                foreach (string entry in Directory.EnumerateFileSystemEntries(path).Take(RowLimit)) table.Rows.Add(Path.GetFileName(entry), Directory.Exists(entry) ? "文件夹" : Path.GetExtension(entry));
                return new PreviewData { Kind = "table", Table = table, Notice = "文件夹预览，最多显示 2000 项。可右键选择“用此文件夹新建分组”，添加到左侧列表。" };
            }
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico" }.Contains(extension))
            {
                using (var stream = File.OpenRead(path))
                {
                    int pixelWidth = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).PixelWidth;
                    stream.Position = 0;
                    var image = new BitmapImage();
                    image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = Math.Min(2400, pixelWidth); image.StreamSource = stream; image.EndInit(); image.Freeze();
                    return new PreviewData { Kind = "image", Image = image, Notice = "图片适应窗口显示，GIF 显示首帧。" };
                }
            }
            if (new[] { ".mp4", ".wmv", ".avi", ".mov", ".mkv", ".mp3", ".wav", ".m4a", ".wma" }.Contains(extension)) return new PreviewData { Kind = "media", Notice = "部分音视频可能无法在这里播放。可选择“用其他程序打开”，使用电脑上的播放器。" };
            if (extension == ".docx") return ReadWord(path);
            if (extension == ".xlsx") return ReadExcel(path, sheet);
            if (new[] { ".txt", ".md", ".markdown", ".json", ".xml", ".log", ".csv", ".tsv", ".ini", ".yml", ".yaml", ".cs", ".js", ".py", ".html", ".css", ".sql", ".ps1" }.Contains(extension))
            {
                string text = ReadText(path);
                return new PreviewData { Kind = extension == ".md" || extension == ".markdown" ? "markdown" : "text", Text = text, Notice = new FileInfo(path).Length > 1024 * 1024 ? "大文件仅预览前约 100 万字符。" : "" };
            }
            return new PreviewData { Kind = "message", Text = extension == ".doc" || extension == ".xls" ? "旧版 Office 格式请使用外部程序打开，或转换为 DOCX / XLSX 后预览。" : "此格式可通过“用其他程序打开”查看。" };
        }

        private static string ReadText(string path)
        {
            try { return ReadCharacters(path, new UTF8Encoding(false, true)); }
            catch (DecoderFallbackException) { return ReadCharacters(path, Encoding.GetEncoding(54936)); }
        }

        private static string ReadCharacters(string path, Encoding encoding)
        {
            using (var reader = new StreamReader(path, encoding, true))
            {
                var buffer = new char[1024 * 1024];
                int count = 0, read;
                while (count < buffer.Length && (read = reader.Read(buffer, count, buffer.Length - count)) > 0) count += read;
                return new string(buffer, 0, count);
            }
        }

        private static XDocument ReadXml(ZipArchive archive, string entryName)
        {
            var entry = archive.GetEntry(entryName);
            if (entry == null) throw new InvalidDataException("文档结构缺少 " + entryName);
            if (entry.Length > 32 * 1024 * 1024) throw new InvalidDataException("此文档内部数据过大，请使用外部程序打开。");
            using (var stream = entry.Open())
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 32 * 1024 * 1024 })) return XDocument.Load(reader);
        }

        private static PreviewData ReadWord(string path)
        {
            using (var archive = ZipFile.OpenRead(path))
            {
                var document = ReadXml(archive, "word/document.xml");
                var blocks = new List<DocumentParagraph>();
                foreach (var element in document.Descendants(Word + "body").Elements().Take(10000))
                {
                    if (element.Name == Word + "p")
                    {
                        var style = (string)element.Element(Word + "pPr")?.Element(Word + "pStyle")?.Attribute(Word + "val") ?? "";
                        string text = string.Concat(element.Descendants().Where(node => node.Name == Word + "t" || node.Name == Word + "tab" || node.Name == Word + "br").Select(node => node.Name == Word + "tab" ? "\t" : node.Name == Word + "br" ? "\n" : node.Value));
                        blocks.Add(new DocumentParagraph { Text = text, Heading = style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) || style.StartsWith("标题") });
                    }
                    if (element.Name == Word + "tbl")
                    {
                        foreach (var row in element.Elements(Word + "tr").Take(RowLimit)) blocks.Add(new DocumentParagraph { Text = string.Join("    |    ", row.Elements(Word + "tc").Select(cell => string.Join(" ", cell.Descendants(Word + "t").Select(text => text.Value)))) });
                    }
                }
                return new PreviewData { Kind = "document", Paragraphs = blocks, Notice = "DOCX 内容预览，显示正文、标题及表格文本。图片、页眉页脚和复杂排版请使用外部程序查看。" };
            }
        }

        private static PreviewData ReadExcel(string path, int sheetIndex)
        {
            using (var archive = ZipFile.OpenRead(path))
            {
                var workbook = ReadXml(archive, "xl/workbook.xml");
                var sheets = workbook.Descendants(Spreadsheet + "sheet").ToList();
                if (sheets.Count == 0) throw new InvalidDataException("工作簿没有可预览的工作表。");
                sheetIndex = Math.Max(0, Math.Min(sheetIndex, sheets.Count - 1));
                XNamespace relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                var relationshipId = (string)sheets[sheetIndex].Attribute(relationships + "id");
                var relationshipsDocument = ReadXml(archive, "xl/_rels/workbook.xml.rels");
                var relationship = relationshipsDocument.Root.Elements().FirstOrDefault(node => (string)node.Attribute("Id") == relationshipId);
                if (relationship == null || (string)relationship.Attribute("TargetMode") == "External") throw new InvalidDataException("工作表关联不可用。");
                string target = (string)relationship.Attribute("Target");
                if (string.IsNullOrEmpty(target)) throw new InvalidDataException("工作表路径不可用。");
                var sheetUri = new Uri(new Uri("https://document.local/xl/workbook.xml"), target);
                string entry = Uri.UnescapeDataString(sheetUri.AbsolutePath.TrimStart('/'));
                var worksheet = ReadXml(archive, entry);
                var shared = archive.GetEntry("xl/sharedStrings.xml") == null ? new List<string>() : ReadXml(archive, "xl/sharedStrings.xml").Descendants(Spreadsheet + "si").Select(item => string.Concat(item.Descendants(Spreadsheet + "t").Select(text => text.Value))).ToList();
                var rows = worksheet.Descendants(Spreadsheet + "row").Take(RowLimit).ToList();
                int columnCount = Math.Min(256, Math.Max(1, rows.SelectMany(row => row.Elements(Spreadsheet + "c")).Select(cell => ColumnIndex((string)cell.Attribute("r")) + 1).DefaultIfEmpty(1).Max()));
                var table = new DataTable();
                table.Columns.Add("行");
                for (int column = 0; column < columnCount; column++) table.Columns.Add(ColumnName(column));
                var dateStyles = ReadDateStyles(archive);
                bool date1904 = (string)workbook.Root.Element(Spreadsheet + "workbookPr")?.Attribute("date1904") == "1";
                foreach (var row in rows)
                {
                    var values = new object[columnCount + 1];
                    values[0] = (string)row.Attribute("r");
                    foreach (var cell in row.Elements(Spreadsheet + "c"))
                    {
                        int column = ColumnIndex((string)cell.Attribute("r"));
                        if (column < 0 || column >= columnCount) continue;
                        string type = (string)cell.Attribute("t");
                        string value = (string)cell.Element(Spreadsheet + "v") ?? "";
                        int index;
                        if (type == "s") value = int.TryParse(value, out index) && index >= 0 && index < shared.Count ? shared[index] : "";
                        else if (type == "inlineStr") value = string.Concat(cell.Descendants(Spreadsheet + "t").Select(text => text.Value));
                        else if (type == "b") value = value == "1" ? "TRUE" : "FALSE";
                        else
                        {
                            double serial;
                            int style;
                            if (int.TryParse((string)cell.Attribute("s"), out style) && dateStyles.Contains(style) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out serial))
                            {
                                try { value = DateTime.FromOADate(serial + (date1904 ? 1462 : serial < 60 ? 1 : 0)).ToString("yyyy-MM-dd HH:mm:ss"); }
                                catch (ArgumentException) { }
                            }
                        }
                        if (value.Length == 0 && cell.Element(Spreadsheet + "f") != null) value = "=" + cell.Element(Spreadsheet + "f").Value;
                        values[column + 1] = value;
                    }
                    table.Rows.Add(values);
                }
                return new PreviewData { Kind = "table", Table = table, Sheets = sheets.Select(item => (string)item.Attribute("name")).ToList(), Notice = "XLSX 数据预览，每张表最多显示 2000 行、256 列。公式显示已保存的结果，不执行重算；图表和合并样式请使用外部程序查看。" };
            }
        }

        private static HashSet<int> ReadDateStyles(ZipArchive archive)
        {
            var result = new HashSet<int>();
            if (archive.GetEntry("xl/styles.xml") == null) return result;
            var styles = ReadXml(archive, "xl/styles.xml");
            var formats = styles.Descendants(Spreadsheet + "numFmt").ToDictionary(item => (int)item.Attribute("numFmtId"), item => (string)item.Attribute("formatCode") ?? "");
            var cellFormats = styles.Root.Element(Spreadsheet + "cellXfs");
            if (cellFormats == null) return result;
            int index = 0;
            foreach (var format in cellFormats.Elements())
            {
                int number = (int?)format.Attribute("numFmtId") ?? 0;
                string custom;
                if ((number >= 14 && number <= 22) || (number >= 45 && number <= 47) || (formats.TryGetValue(number, out custom) && custom.IndexOf('y') >= 0 && custom.IndexOf('d') >= 0)) result.Add(index);
                index++;
            }
            return result;
        }

        private static int ColumnIndex(string reference)
        {
            if (string.IsNullOrEmpty(reference)) return -1;
            int column = 0;
            foreach (char character in reference)
            {
                if (character < 'A' || character > 'Z') break;
                column = column * 26 + character - 'A' + 1;
                if (column > 16384) return 16384;
            }
            return column - 1;
        }

        private static string ColumnName(int column)
        {
            string name = "";
            for (column++; column > 0; column = (column - 1) / 26) name = (char)('A' + (column - 1) % 26) + name;
            return name;
        }
    }
}
