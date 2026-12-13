using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Outline;

namespace FileManagerTool.Services
{
    public enum PdfToDocxMode { EditableLayout, TextOnly }

    public sealed class PdfConversionProgress
    {
        public int CurrentPage { get; private set; }
        public int TotalPages { get; private set; }
        public int Percent => TotalPages == 0 ? 0 : (int)Math.Round(CurrentPage * 100.0 / TotalPages);
        public PdfConversionProgress(int currentPage, int totalPages) { CurrentPage = currentPage; TotalPages = totalPages; }
    }

    /// <summary>Converts selectable PDF text into an editable, self-contained DOCX.</summary>
    public static class PdfToDocxService
    {
        public const long MaximumInputBytes = 300L * 1024 * 1024;

        public static string Convert(string inputPath, string outputPath = null, PdfToDocxMode mode = PdfToDocxMode.EditableLayout, IProgress<PdfConversionProgress> progress = null)
        {
            if (string.IsNullOrWhiteSpace(inputPath)) throw new ArgumentException("请选择 PDF 文件。", nameof(inputPath));
            var input = new FileInfo(inputPath);
            if (!input.Exists) throw new FileNotFoundException("找不到 PDF 文件。", inputPath);
            if (!string.Equals(input.Extension, ".pdf", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("请选择 PDF 文件。" );
            if (input.Length == 0) throw new InvalidDataException("PDF 文件为空。" );
            if (input.Length > MaximumInputBytes) throw new InvalidDataException("PDF 文件超过 300 MiB，暂不支持转换。" );

            outputPath = string.IsNullOrWhiteSpace(outputPath) ? GetUniqueOutputPath(input.FullName) : Path.GetFullPath(outputPath);
            if (!string.Equals(Path.GetExtension(outputPath), ".docx", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("输出文件名必须以 .docx 结尾。" );
            if (string.Equals(input.FullName, outputPath, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("输出文件不能覆盖源 PDF。" );
            if (File.Exists(outputPath) || Directory.Exists(outputPath)) throw new IOException("目标 DOCX 已存在，请选择其他文件名。" );
            if (!Directory.Exists(Path.GetDirectoryName(outputPath))) throw new DirectoryNotFoundException("输出文件夹不存在。" );
            string temporaryPath = outputPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var pdf = PdfDocument.Open(input.FullName))
                {
                    if (pdf.NumberOfPages == 0) throw new InvalidDataException("PDF 中没有可转换的页面。" );
                    using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
                    {
                        WriteTextEntry(archive, "[Content_Types].xml", ContentTypes);
                        WriteTextEntry(archive, "_rels/.rels", PackageRelationships);
                        WriteTextEntry(archive, "word/styles.xml", BuildStyles());
                        WriteDocument(archive, pdf, mode, progress);
                    }
                }
                File.Move(temporaryPath, outputPath);
                return outputPath;
            }
            catch
            {
                try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch (IOException) { }
                throw;
            }
        }

        private static string GetUniqueOutputPath(string inputPath)
        {
            string directory = Path.GetDirectoryName(inputPath);
            string name = Path.GetFileNameWithoutExtension(inputPath);
            string candidate = Path.Combine(directory, name + ".docx");
            for (int suffix = 2; File.Exists(candidate) || Directory.Exists(candidate); suffix++)
                candidate = Path.Combine(directory, name + " (" + suffix + ").docx");
            return candidate;
        }

        private static void WriteDocument(ZipArchive archive, PdfDocument pdf, PdfToDocxMode mode, IProgress<PdfConversionProgress> progress)
        {
            var entry = archive.CreateEntry("word/document.xml", CompressionLevel.Optimal);
            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false, Indent = false };
            var media = new List<MediaItem>();
            var relationships = new List<string>();
            var bookmarks = ReadBookmarks(pdf);
            int imageNumber = 0;
            using (var stream = entry.Open())
            using (var xml = XmlWriter.Create(stream, settings))
            {
                xml.WriteStartDocument();
                xml.WriteStartElement("w", "document", W);
                xml.WriteAttributeString("xmlns", "r", null, R);
                xml.WriteStartElement("w", "body", W);
                int pageIndex = 0;
                Page firstPage = null;
                foreach (var page in pdf.GetPages())
                {
                    if (firstPage == null) firstPage = page;
                    var lines = GetLines(page);
                    var images = mode == PdfToDocxMode.TextOnly ? new List<MediaItem>() : page.GetImages().Select(image => CreateMediaItem(image, page, ++imageNumber)).Where(image => image != null).ToList();
                    var tables = mode == PdfToDocxMode.TextOnly ? new List<TableData>() : FindTables(page, lines);
                    if (pageIndex++ > 0) WritePageBreak(xml);
                    double medianSize = Median(lines.Select(line => line.FontSize));
                    var pageItems = new List<PageItem>();
                    pageItems.AddRange(lines.Select(line => new PageItem { Top = line.Top, Line = FilterTableLetters(line, tables) }).Where(item => item.Line.Letters.Count > 0));
                    pageItems.AddRange(images.Select(image => new PageItem { Top = image.Top, Media = image }));
                    pageItems.AddRange(tables.Select(table => new PageItem { Top = table.Top, Table = table }));
                    double previousBottom = page.Height - 36;
                    foreach (var item in pageItems.OrderByDescending(item => item.Top))
                    {
                        double gap = Math.Max(0, previousBottom - item.Top);
                        if (gap > 2) WriteVerticalSpacer(xml, gap);
                        if (item.Table != null) WriteTable(xml, item.Table);
                        else if (item.Media != null)
                        {
                            media.Add(item.Media);
                            relationships.Add("<Relationship Id=\"" + item.Media.RelationshipId + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/" + item.Media.FileName + "\"/>");
                            WriteImageParagraph(xml, item.Media);
                        }
                        else
                        {
                            string style = BookmarkStyle(bookmarks, page.Number, item.Line) ?? InferHeadingStyle(item.Line, medianSize);
                            WriteParagraph(xml, item.Line, style);
                        }
                        double itemHeight = item.Table != null ? item.Table.Top - item.Table.Bottom : item.Media != null ? item.Media.HeightEmu / 12700.0 : Math.Max(8, item.Line.FontSize * 1.2);
                        previousBottom = item.Top - itemHeight;
                    }
                    if (progress != null) progress.Report(new PdfConversionProgress(page.Number, pdf.NumberOfPages));
                }
                xml.WriteStartElement("w", "sectPr", W);
                WritePageSize(xml, firstPage.Width, firstPage.Height);
                WriteMargins(xml);
                xml.WriteEndElement();
                xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndDocument();
            }
            foreach (var item in media)
            {
                var imageEntry = archive.CreateEntry("word/media/" + item.FileName, CompressionLevel.Optimal);
                using (var imageStream = imageEntry.Open()) imageStream.Write(item.Bytes, 0, item.Bytes.Length);
            }
            WriteTextEntry(archive, "word/_rels/document.xml.rels", BuildDocumentRelationships(relationships));
        }

        private static System.Collections.Generic.List<TextLine> GetLines(Page page)
        {
            var lines = new System.Collections.Generic.List<TextLine>();
            foreach (var letter in page.Letters.Where(item => !string.IsNullOrEmpty(item.Value)).OrderByDescending(item => item.GlyphRectangle.Top).ThenBy(item => item.GlyphRectangle.Left))
            {
                double top = letter.GlyphRectangle.Top;
                var line = lines.LastOrDefault(item => Math.Abs(item.Top - top) <= Math.Max(2.0, letter.FontSize * 0.22));
                if (line == null) { line = new TextLine { Top = top }; lines.Add(line); }
                line.Letters.Add(letter);
            }
            foreach (var line in lines)
            {
                line.Letters.Sort((left, right) => left.GlyphRectangle.Left.CompareTo(right.GlyphRectangle.Left));
                line.FontSize = Median(line.Letters.Select(letter => letter.FontSize));
                line.Bold = line.Letters.Count > 0 && line.Letters.Count(letter => IsBold(letter.FontName)) >= line.Letters.Count * 0.6;
                line.Italic = line.Letters.Count > 0 && line.Letters.Count(letter => IsItalic(letter.FontName)) >= line.Letters.Count * 0.6;
            }
            return lines.OrderByDescending(line => line.Top).ToList();
        }

        private static void WriteParagraph(XmlWriter xml, TextLine line, string style)
        {
            xml.WriteStartElement("w", "p", W);
            if (!string.IsNullOrEmpty(style))
            {
                xml.WriteStartElement("w", "pPr", W); xml.WriteStartElement("w", "pStyle", W); xml.WriteAttributeString("w", "val", W, style); xml.WriteEndElement(); xml.WriteEndElement();
            }
            Letter previous = null;
            foreach (var letter in line.Letters)
            {
                if (previous != null)
                {
                    double gap = letter.GlyphRectangle.Left - previous.GlyphRectangle.Right;
                    if (!string.IsNullOrWhiteSpace(letter.Value) && !string.IsNullOrWhiteSpace(previous.Value) && gap > Math.Max(1.0, Math.Min(letter.FontSize, previous.FontSize) * 0.25)) WriteTextRun(xml, " ", letter, false);
                }
                WriteTextRun(xml, letter.Value, letter, true);
                previous = letter;
            }
            xml.WriteEndElement();
        }

        private static List<BookmarkInfo> ReadBookmarks(PdfDocument pdf)
        {
            Bookmarks bookmarks;
            var result = new List<BookmarkInfo>();
            if (!pdf.TryGetBookmarks(out bookmarks) || bookmarks == null) return result;
            foreach (var root in bookmarks.Roots) AddBookmark(root, result);
            return result;
        }

        private static void AddBookmark(BookmarkNode node, List<BookmarkInfo> result)
        {
            var documentNode = node as DocumentBookmarkNode;
            if (documentNode != null && documentNode.PageNumber > 0 && !string.IsNullOrWhiteSpace(node.Title))
                result.Add(new BookmarkInfo { Page = documentNode.PageNumber, Title = NormalizeTitle(node.Title), Level = Math.Max(1, Math.Min(9, node.Level + 1)) });
            foreach (var child in node.Children) AddBookmark(child, result);
        }

        private static string BookmarkStyle(List<BookmarkInfo> bookmarks, int page, TextLine line)
        {
            string text = NormalizeTitle(string.Concat(line.Letters.Select(letter => letter.Value)));
            string original = string.Concat(line.Letters.Select(letter => letter.Value));
            if (text.Length == 0 || IsContentsEntry(original)) return null;
            var match = bookmarks.Where(item => item.Page == page && item.Title.Length > 0)
                .Select(item => new { Info = item, Score = TitleSimilarity(text, item.Title) })
                .Where(item => item.Score >= 0.82)
                .OrderByDescending(item => item.Score).ThenByDescending(item => item.Info.Title.Length)
                .Select(item => item.Info).FirstOrDefault();
            return match == null ? null : "Heading" + match.Level.ToString(CultureInfo.InvariantCulture);
        }

        private static string InferHeadingStyle(TextLine line, double medianSize)
        {
            string text = string.Concat(line.Letters.Select(letter => letter.Value)).Trim();
            if (text.Length == 0 || text.Length > 140 || IsContentsEntry(text)) return null;
            var number = Regex.Match(text, @"^(\d{1,3}(?:\.\d{1,3}){0,8})[\.、．]?\s+\S");
            if (number.Success) return "Heading" + Math.Max(1, Math.Min(9, number.Groups[1].Value.Count(character => character == '.') + 1)).ToString(CultureInfo.InvariantCulture);
            if (Regex.IsMatch(text, @"^第[一二三四五六七八九十百零〇\d]{1,8}[章节篇部卷]") || Regex.IsMatch(text, @"^[一二三四五六七八九十]+[、．.]\s*\S")) return "Heading1";
            if (line.Bold && medianSize > 0 && line.FontSize >= medianSize * 1.25) return line.FontSize >= medianSize * 1.55 ? "Heading1" : "Heading2";
            return null;
        }

        private static bool IsContentsEntry(string text) => Regex.IsMatch(text ?? "", @"(?:\.{3,}|…{2,}|·{3,})\s*\d+\s*$");

        private static double TitleSimilarity(string text, string title)
        {
            if (string.Equals(text, title, StringComparison.OrdinalIgnoreCase)) return 1;
            if (text.Length < 5 || title.Length < 5) return 0;
            string shorter = text.Length <= title.Length ? text : title;
            string longer = text.Length > title.Length ? text : title;
            if (longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase) && shorter.Length >= longer.Length * 0.7) return (double)shorter.Length / longer.Length;
            if (text.Length > 180 || title.Length > 180 || Math.Abs(text.Length - title.Length) > Math.Max(text.Length, title.Length) * 0.25) return 0;
            int distance = LevenshteinDistance(text, title);
            return 1.0 - (double)distance / Math.Max(text.Length, title.Length);
        }

        private static int LevenshteinDistance(string left, string right)
        {
            var previous = Enumerable.Range(0, right.Length + 1).ToArray();
            var current = new int[right.Length + 1];
            for (int i = 1; i <= left.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= right.Length; j++) current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
                var swap = previous; previous = current; current = swap;
            }
            return previous[right.Length];
        }

        private static string NormalizeTitle(string value)
        {
            return new string((value ?? "").Where(char.IsLetterOrDigit).ToArray());
        }

        private static MediaItem CreateMediaItem(IPdfImage image, Page page, int number)
        {
            if (image.WidthInSamples <= 0 || image.HeightInSamples <= 0) throw new InvalidDataException("PDF 中包含尺寸无效的图片，无法安全转换。" );
            byte[] png;
            bool hasPng = image.TryGetPng(out png) && png != null && png.Length > 0;
            if (!hasPng)
            {
                try { png = image.RawMemory.ToArray(); }
                catch (Exception exception) { throw new InvalidDataException("PDF 第 " + page.Number + " 页包含无法读取的图片，转换已取消以免遗漏内容。", exception); }
                if (png == null || png.Length == 0) throw new InvalidDataException("PDF 第 " + page.Number + " 页包含无法解码的图片，转换已取消以免遗漏内容。" );
            }
            long pixels = (long)image.WidthInSamples * image.HeightInSamples;
            int rotation = InferQuarterTurn(image.WidthInSamples, image.HeightInSamples, image.Bounds.Width, image.Bounds.Height);
            if (pixels > 12000000L || rotation != 0 || !hasPng)
            {
                try
                {
                    using (var input = new MemoryStream(png))
                    using (var source = new Bitmap(input))
                    {
                        if (rotation != 0) source.RotateFlip(RotateFlipType.Rotate90FlipNone);
                        double factor = pixels > 12000000L ? Math.Sqrt(12000000.0 / pixels) : 1.0;
                        int width = Math.Max(1, (int)Math.Round(source.Width * factor));
                        int height = Math.Max(1, (int)Math.Round(source.Height * factor));
                        using (var resized = new Bitmap(width, height, PixelFormat.Format32bppArgb))
                        using (var graphics = Graphics.FromImage(resized))
                        using (var output = new MemoryStream())
                        {
                            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            graphics.DrawImage(source, 0, 0, width, height);
                            resized.Save(output, ImageFormat.Png);
                            png = output.ToArray();
                        }
                    }
                }
                catch (Exception exception) { throw new InvalidDataException("PDF 第 " + page.Number + " 页包含当前系统无法转换的图片格式，转换已取消以免遗漏内容。", exception); }
            }
            double maxWidth = Math.Max(72, page.Width - 72);
            double maxHeight = Math.Max(72, page.Height - 72);
            double scale = Math.Min(1.0, Math.Min(maxWidth / Math.Max(1, image.Bounds.Width), maxHeight / Math.Max(1, image.Bounds.Height)));
            return new MediaItem
            {
                Bytes = png,
                FileName = "image" + number.ToString(CultureInfo.InvariantCulture) + ".png",
                RelationshipId = "rIdImage" + number.ToString(CultureInfo.InvariantCulture),
                Top = image.Bounds.Top,
                WidthEmu = (long)Math.Max(1, image.Bounds.Width * scale * 12700),
                HeightEmu = (long)Math.Max(1, image.Bounds.Height * scale * 12700),
                Number = number
            };
        }

        private static int InferQuarterTurn(int sourceWidth, int sourceHeight, double boundsWidth, double boundsHeight)
        {
            double sourceAspect = (double)sourceWidth / Math.Max(1, sourceHeight);
            double targetAspect = boundsWidth / Math.Max(1, boundsHeight);
            double directError = Math.Abs(Math.Log(sourceAspect / targetAspect));
            double rotatedError = Math.Abs(Math.Log((1 / sourceAspect) / targetAspect));
            return rotatedError + 0.08 < directError ? 90 : 0;
        }

        private static void WriteImageParagraph(XmlWriter xml, MediaItem image)
        {
            xml.WriteStartElement("w", "p", W);
            xml.WriteStartElement("w", "pPr", W);
            xml.WriteStartElement("w", "jc", W); xml.WriteAttributeString("w", "val", W, "center"); xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteStartElement("w", "r", W); xml.WriteStartElement("w", "drawing", W);
            xml.WriteStartElement("wp", "inline", WP);
            foreach (var side in new[] { "distT", "distB", "distL", "distR" }) xml.WriteAttributeString(side, "0");
            xml.WriteStartElement("wp", "extent", WP); xml.WriteAttributeString("cx", image.WidthEmu.ToString(CultureInfo.InvariantCulture)); xml.WriteAttributeString("cy", image.HeightEmu.ToString(CultureInfo.InvariantCulture)); xml.WriteEndElement();
            xml.WriteStartElement("wp", "docPr", WP); xml.WriteAttributeString("id", image.Number.ToString(CultureInfo.InvariantCulture)); xml.WriteAttributeString("name", image.FileName); xml.WriteEndElement();
            xml.WriteStartElement("wp", "cNvGraphicFramePr", WP); xml.WriteStartElement("a", "graphicFrameLocks", A); xml.WriteAttributeString("noChangeAspect", "1"); xml.WriteEndElement(); xml.WriteEndElement();
            xml.WriteStartElement("a", "graphic", A); xml.WriteStartElement("a", "graphicData", A); xml.WriteAttributeString("uri", PIC);
            xml.WriteStartElement("pic", "pic", PIC);
            xml.WriteStartElement("pic", "nvPicPr", PIC); xml.WriteStartElement("pic", "cNvPr", PIC); xml.WriteAttributeString("id", image.Number.ToString(CultureInfo.InvariantCulture)); xml.WriteAttributeString("name", image.FileName); xml.WriteEndElement(); xml.WriteElementString("pic", "cNvPicPr", PIC, ""); xml.WriteEndElement();
            xml.WriteStartElement("pic", "blipFill", PIC); xml.WriteStartElement("a", "blip", A); xml.WriteAttributeString("r", "embed", R, image.RelationshipId); xml.WriteEndElement(); xml.WriteStartElement("a", "stretch", A); xml.WriteElementString("a", "fillRect", A, ""); xml.WriteEndElement(); xml.WriteEndElement();
            xml.WriteStartElement("pic", "spPr", PIC); xml.WriteStartElement("a", "xfrm", A); xml.WriteStartElement("a", "off", A); xml.WriteAttributeString("x", "0"); xml.WriteAttributeString("y", "0"); xml.WriteEndElement(); xml.WriteStartElement("a", "ext", A); xml.WriteAttributeString("cx", image.WidthEmu.ToString(CultureInfo.InvariantCulture)); xml.WriteAttributeString("cy", image.HeightEmu.ToString(CultureInfo.InvariantCulture)); xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteStartElement("a", "prstGeom", A); xml.WriteAttributeString("prst", "rect"); xml.WriteElementString("a", "avLst", A, ""); xml.WriteEndElement(); xml.WriteEndElement();
            xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement();
        }

        private static void WriteVerticalSpacer(XmlWriter xml, double points)
        {
            int height = Math.Max(1, ToTwips(points));
            xml.WriteStartElement("w", "p", W); xml.WriteStartElement("w", "pPr", W);
            xml.WriteStartElement("w", "spacing", W); xml.WriteAttributeString("w", "before", W, "0"); xml.WriteAttributeString("w", "after", W, "0"); xml.WriteAttributeString("w", "line", W, height.ToString(CultureInfo.InvariantCulture)); xml.WriteAttributeString("w", "lineRule", W, "exact"); xml.WriteEndElement();
            xml.WriteEndElement(); xml.WriteStartElement("w", "r", W); xml.WriteStartElement("w", "t", W); xml.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve"); xml.WriteString(" "); xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement();
        }

        private static List<TableData> FindTables(Page page, List<TextLine> lines)
        {
            var segments = new List<GeometryLine>();
            foreach (var path in page.ExperimentalAccess.Paths.Where(path => path.IsStroked))
            {
                foreach (var subpath in path)
                {
                    var bounds = subpath.GetBoundingRectangle();
                    if (!bounds.HasValue) continue;
                    var rectangle = bounds.Value;
                    if (subpath.IsDrawnAsRectangle && rectangle.Width > 20 && rectangle.Height > 15)
                    {
                        AddHorizontal(segments, rectangle.Bottom, rectangle.Left, rectangle.Right);
                        AddHorizontal(segments, rectangle.Top, rectangle.Left, rectangle.Right);
                        AddVertical(segments, rectangle.Left, rectangle.Bottom, rectangle.Top);
                        AddVertical(segments, rectangle.Right, rectangle.Bottom, rectangle.Top);
                    }
                    else if (rectangle.Width >= 8 && rectangle.Height <= 2.5)
                        AddHorizontal(segments, (rectangle.Top + rectangle.Bottom) / 2, rectangle.Left, rectangle.Right);
                    else if (rectangle.Height >= 8 && rectangle.Width <= 2.5)
                        AddVertical(segments, (rectangle.Left + rectangle.Right) / 2, rectangle.Bottom, rectangle.Top);
                }
            }
            if (segments.Count < 4 || segments.Count > 1200) return new List<TableData>();
            var parent = Enumerable.Range(0, segments.Count).ToArray();
            for (int i = 0; i < segments.Count; i++)
                for (int j = i + 1; j < segments.Count; j++)
                    if (Connected(segments[i], segments[j])) Union(parent, i, j);
            var result = new List<TableData>();
            foreach (var component in Enumerable.Range(0, segments.Count).GroupBy(index => Find(parent, index)))
            {
                var items = component.Select(index => segments[index]).ToList();
                var xs = Cluster(items.Where(item => item.Vertical).Select(item => item.Position), 2.0);
                var ys = Cluster(items.Where(item => !item.Vertical).Select(item => item.Position), 2.0);
                if (xs.Count < 2 || ys.Count < 2 || xs.Count > 40 || ys.Count > 100 || (xs.Count - 1) * (ys.Count - 1) < 2) continue;
                double left = xs.First(), right = xs.Last(), bottom = ys.First(), top = ys.Last();
                if ((right - left) * (top - bottom) < 2500) continue;
                var table = new TableData { Left = left, Right = right, Bottom = bottom, Top = top, X = xs, Y = ys, Geometry = items };
                table.Cells = new List<List<List<TextLine>>>();
                for (int row = 0; row < ys.Count - 1; row++)
                {
                    var cells = new List<List<TextLine>>();
                    for (int column = 0; column < xs.Count - 1; column++) cells.Add(new List<TextLine>());
                    table.Cells.Add(cells);
                }
                foreach (var line in lines)
                {
                    var byCell = line.Letters.Where(letter => CenterX(letter) >= left && CenterX(letter) <= right && CenterY(letter) >= bottom && CenterY(letter) <= top)
                        .GroupBy(letter => CellIndex(table, CenterX(letter), CenterY(letter)));
                    foreach (var cell in byCell)
                    {
                        if (cell.Key.Row < 0 || cell.Key.Column < 0) continue;
                        table.Cells[cell.Key.Row][cell.Key.Column].Add(CreateLine(cell.ToList(), line.Top));
                    }
                }
                int populatedCells = table.Cells.SelectMany(row => row).Count(cell => cell.Count > 0);
                int completeCells = 0;
                for (int row = 0; row < table.Cells.Count; row++)
                {
                    double cellBottom = ys[ys.Count - 2 - row], cellTop = ys[ys.Count - 1 - row];
                    for (int column = 0; column < xs.Count - 1; column++)
                    {
                        if (HasBoundary(items, true, xs[column], cellBottom, cellTop) && HasBoundary(items, true, xs[column + 1], cellBottom, cellTop) &&
                            HasBoundary(items, false, cellBottom, xs[column], xs[column + 1]) && HasBoundary(items, false, cellTop, xs[column], xs[column + 1])) completeCells++;
                    }
                }
                // Conservative fallback: don't turn decorative boxes or charts into editable tables.
                if (populatedCells < 2 || completeCells < 1 || completeCells * 2 < table.Cells.Count * table.Cells[0].Count) continue;
                result.Add(table);
            }
            return result.OrderByDescending(table => table.Top).ToList();
        }

        private static TextLine FilterTableLetters(TextLine line, List<TableData> tables)
        {
            var letters = line.Letters.Where(letter => !tables.Any(table => CenterX(letter) >= table.Left && CenterX(letter) <= table.Right && CenterY(letter) >= table.Bottom && CenterY(letter) <= table.Top)).ToList();
            return CreateLine(letters, line.Top);
        }

        private static TextLine CreateLine(List<Letter> letters, double top)
        {
            var line = new TextLine { Top = top };
            line.Letters.AddRange(letters.OrderBy(letter => letter.GlyphRectangle.Left));
            line.FontSize = Median(line.Letters.Select(letter => letter.FontSize));
            line.Bold = line.Letters.Count > 0 && line.Letters.Count(letter => IsBold(letter.FontName)) >= line.Letters.Count * 0.6;
            line.Italic = line.Letters.Count > 0 && line.Letters.Count(letter => IsItalic(letter.FontName)) >= line.Letters.Count * 0.6;
            return line;
        }

        private static void WriteTable(XmlWriter xml, TableData table)
        {
            xml.WriteStartElement("w", "tbl", W);
            xml.WriteStartElement("w", "tblPr", W);
            xml.WriteStartElement("w", "tblW", W); xml.WriteAttributeString("w", "w", W, "0"); xml.WriteAttributeString("w", "type", W, "auto"); xml.WriteEndElement();
            xml.WriteStartElement("w", "tblBorders", W);
            foreach (var edge in new[] { "top", "left", "bottom", "right", "insideH", "insideV" }) { xml.WriteStartElement("w", edge, W); xml.WriteAttributeString("w", "val", W, "single"); xml.WriteAttributeString("w", "sz", W, "4"); xml.WriteAttributeString("w", "color", W, "A0A0A0"); xml.WriteEndElement(); }
            xml.WriteEndElement(); xml.WriteEndElement();
            xml.WriteStartElement("w", "tblGrid", W);
            for (int column = 0; column < table.X.Count - 1; column++) { xml.WriteStartElement("w", "gridCol", W); xml.WriteAttributeString("w", "w", W, Math.Max(1, ToTwips(table.X[column + 1] - table.X[column])).ToString(CultureInfo.InvariantCulture)); xml.WriteEndElement(); }
            xml.WriteEndElement();
            var spans = BuildCellSpans(table);
            for (int row = 0; row < table.Cells.Count; row++)
            {
                xml.WriteStartElement("w", "tr", W);
                for (int column = 0; column < table.X.Count - 1; column++)
                {
                    var span = spans[row, column];
                    if (span.OwnerColumn != column) continue;
                    xml.WriteStartElement("w", "tc", W);
                    xml.WriteStartElement("w", "tcPr", W);
                    xml.WriteStartElement("w", "tcW", W); xml.WriteAttributeString("w", "w", W, Math.Max(1, ToTwips(table.X[column + span.ColumnSpan] - table.X[column])).ToString(CultureInfo.InvariantCulture)); xml.WriteAttributeString("w", "type", W, "dxa"); xml.WriteEndElement();
                    if (span.ColumnSpan > 1) { xml.WriteStartElement("w", "gridSpan", W); xml.WriteAttributeString("w", "val", W, span.ColumnSpan.ToString(CultureInfo.InvariantCulture)); xml.WriteEndElement(); }
                    if (span.OwnerRow < row) { xml.WriteStartElement("w", "vMerge", W); xml.WriteAttributeString("w", "val", W, "continue"); xml.WriteEndElement(); }
                    else if (span.RowSpan > 1) { xml.WriteStartElement("w", "vMerge", W); xml.WriteAttributeString("w", "val", W, "restart"); xml.WriteEndElement(); }
                    xml.WriteEndElement();
                    var cellLines = new List<TextLine>();
                    if (span.OwnerRow == row)
                        for (int r = row; r < row + span.RowSpan; r++)
                            for (int c = column; c < column + span.ColumnSpan; c++) cellLines.AddRange(table.Cells[r][c]);
                    cellLines = cellLines.OrderByDescending(line => line.Top).ToList();
                    if (cellLines.Count == 0) { xml.WriteStartElement("w", "p", W); xml.WriteEndElement(); }
                    else foreach (var line in cellLines) WriteParagraph(xml, line, null);
                    xml.WriteEndElement();
                }
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }

        private static CellSpan[,] BuildCellSpans(TableData table)
        {
            int rows = table.Cells.Count, columns = table.X.Count - 1;
            var spans = new CellSpan[rows, columns];
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    if (spans[row, column] != null) continue;
                    int columnSpan = 1;
                    double cellBottom = table.Y[table.Y.Count - 2 - row];
                    double cellTop = table.Y[table.Y.Count - 1 - row];
                    while (column + columnSpan < columns && !HasBoundary(table.Geometry, true, table.X[column + columnSpan], cellBottom, cellTop)) columnSpan++;
                    int rowSpan = 1;
                    while (row + rowSpan < rows)
                    {
                        double boundaryY = table.Y[table.Y.Count - 1 - row - rowSpan];
                        if (HasBoundary(table.Geometry, false, boundaryY, table.X[column], table.X[column + columnSpan])) break;
                        rowSpan++;
                    }
                    var span = new CellSpan { OwnerRow = row, OwnerColumn = column, RowSpan = rowSpan, ColumnSpan = columnSpan };
                    for (int r = row; r < row + rowSpan; r++)
                        for (int c = column; c < column + columnSpan; c++) spans[r, c] = span;
                }
            }
            return spans;
        }

        private static bool HasBoundary(List<GeometryLine> geometry, bool vertical, double position, double start, double end)
        {
            var intervals = geometry.Where(line => line.Vertical == vertical && Math.Abs(line.Position - position) <= 2 && line.End >= start - 2 && line.Start <= end + 2)
                .Select(line => new { Start = Math.Max(start, line.Start), End = Math.Min(end, line.End) }).OrderBy(line => line.Start).ToList();
            double covered = start;
            foreach (var interval in intervals)
            {
                if (interval.Start > covered + 2) return false;
                covered = Math.Max(covered, interval.End);
                if (covered >= end - 2) return true;
            }
            return false;
        }

        private static void AddHorizontal(List<GeometryLine> list, double y, double x1, double x2) { list.Add(new GeometryLine { Vertical = false, Position = y, Start = Math.Min(x1, x2), End = Math.Max(x1, x2) }); }
        private static void AddVertical(List<GeometryLine> list, double x, double y1, double y2) { list.Add(new GeometryLine { Vertical = true, Position = x, Start = Math.Min(y1, y2), End = Math.Max(y1, y2) }); }

        private static bool Connected(GeometryLine a, GeometryLine b)
        {
            if (a.Vertical == b.Vertical && Math.Abs(a.Position - b.Position) <= 2) return a.Start <= b.End + 2 && b.Start <= a.End + 2;
            var horizontal = a.Vertical ? b : a; var vertical = a.Vertical ? a : b;
            return horizontal.Position >= vertical.Start - 2 && horizontal.Position <= vertical.End + 2 && vertical.Position >= horizontal.Start - 2 && vertical.Position <= horizontal.End + 2;
        }

        private static int Find(int[] parent, int item) { while (parent[item] != item) { parent[item] = parent[parent[item]]; item = parent[item]; } return item; }
        private static void Union(int[] parent, int a, int b) { int rootA = Find(parent, a), rootB = Find(parent, b); if (rootA != rootB) parent[rootB] = rootA; }
        private static List<double> Cluster(IEnumerable<double> values, double tolerance)
        {
            var result = new List<double>();
            foreach (double value in values.OrderBy(value => value))
            {
                if (result.Count == 0 || value - result[result.Count - 1] > tolerance) result.Add(value);
                else result[result.Count - 1] = (result[result.Count - 1] + value) / 2;
            }
            return result;
        }

        private static double CenterX(Letter letter) => (letter.GlyphRectangle.Left + letter.GlyphRectangle.Right) / 2;
        private static double CenterY(Letter letter) => (letter.GlyphRectangle.Bottom + letter.GlyphRectangle.Top) / 2;
        private static CellAddress CellIndex(TableData table, double x, double y)
        {
            int column = Enumerable.Range(0, table.X.Count - 1).FirstOrDefault(index => x >= table.X[index] && x <= table.X[index + 1]);
            int row = Enumerable.Range(0, table.Y.Count - 1).FirstOrDefault(index => y >= table.Y[index] && y <= table.Y[index + 1]);
            return new CellAddress { Column = column, Row = table.Cells.Count - 1 - row };
        }

        private static string BuildDocumentRelationships(List<string> images)
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rIdStyles\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" + string.Join("", images) + "</Relationships>";
        }

        private static string BuildStyles()
        {
            var styles = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:eastAsia=\"Microsoft YaHei\"/><w:sz w:val=\"22\"/></w:rPr></w:rPrDefault></w:docDefaults><w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>");
            for (int level = 1; level <= 9; level++)
            {
                int size = Math.Max(20, 34 - level * 2);
                styles.Append("<w:style w:type=\"paragraph\" w:styleId=\"Heading").Append(level).Append("\"><w:name w:val=\"heading ").Append(level).Append("\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:outlineLvl w:val=\"").Append(level - 1).Append("\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"").Append(size).Append("\"/></w:rPr></w:style>");
            }
            return styles.Append("</w:styles>").ToString();
        }

        private static void WriteTextRun(XmlWriter xml, string text, Letter letter, bool preserve)
        {
            xml.WriteStartElement("w", "r", W);
            xml.WriteStartElement("w", "rPr", W);
            if (IsBold(letter.FontName)) xml.WriteElementString("w", "b", W, "");
            if (IsItalic(letter.FontName)) xml.WriteElementString("w", "i", W, "");
            if (letter.FontSize > 0) { xml.WriteStartElement("w", "sz", W); xml.WriteAttributeString("w", "val", W, Math.Max(2, Math.Min(144, (int)Math.Round(letter.FontSize * 2))).ToString(CultureInfo.InvariantCulture)); xml.WriteEndElement(); }
            xml.WriteEndElement();
            xml.WriteStartElement("w", "t", W);
            if (preserve || text.StartsWith(" ", StringComparison.Ordinal) || text.EndsWith(" ", StringComparison.Ordinal)) xml.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
            xml.WriteString(text);
            xml.WriteEndElement(); xml.WriteEndElement();
        }

        private static void WritePageSize(XmlWriter xml, double width, double height)
        {
            xml.WriteStartElement("w", "pgSz", W);
            xml.WriteAttributeString("w", "w", W, ToTwips(width).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("w", "h", W, ToTwips(height).ToString(CultureInfo.InvariantCulture));
            xml.WriteEndElement();
        }

        private static void WritePageBreak(XmlWriter xml)
        {
            xml.WriteStartElement("w", "p", W); xml.WriteStartElement("w", "r", W);
            xml.WriteStartElement("w", "br", W); xml.WriteAttributeString("w", "type", W, "page"); xml.WriteEndElement();
            xml.WriteEndElement(); xml.WriteEndElement();
        }

        private static void WriteMargins(XmlWriter xml)
        {
            xml.WriteStartElement("w", "pgMar", W);
            foreach (var item in new[] { "top", "right", "bottom", "left", "header", "footer", "gutter" }) xml.WriteAttributeString("w", item, W, item == "header" || item == "footer" ? "360" : item == "gutter" ? "0" : "720");
            xml.WriteEndElement();
        }

        private static int ToTwips(double points) => (int)Math.Max(1, Math.Min(31680, Math.Round(points * 20)));
        private static bool IsBold(string name) => name != null && (name.IndexOf("bold", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("black", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("heavy", StringComparison.OrdinalIgnoreCase) >= 0);
        private static bool IsItalic(string name) => name != null && (name.IndexOf("italic", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("oblique", StringComparison.OrdinalIgnoreCase) >= 0);
        private static double Median(System.Collections.Generic.IEnumerable<double> values)
        {
            var sorted = values.Where(value => value > 0 && !double.IsNaN(value) && !double.IsInfinity(value)).OrderBy(value => value).ToArray();
            if (sorted.Length == 0) return 0;
            int middle = sorted.Length / 2;
            return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[middle];
        }

        private static void WriteTextEntry(ZipArchive archive, string name, string text)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false))) writer.Write(text);
        }

        private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string WP = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string PIC = "http://schemas.openxmlformats.org/drawingml/2006/picture";
        private const string ContentTypes = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/></Types>";
        private const string PackageRelationships = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>";

        private sealed class PageItem { public double Top; public TextLine Line; public MediaItem Media; public TableData Table; }
        private sealed class BookmarkInfo { public int Page; public string Title; public int Level; }
        private sealed class MediaItem { public byte[] Bytes; public string FileName; public string RelationshipId; public long WidthEmu; public long HeightEmu; public double Top; public int Number; }
        private sealed class GeometryLine { public bool Vertical; public double Position; public double Start; public double End; }
        private sealed class TableData { public double Left; public double Right; public double Bottom; public double Top; public List<double> X; public List<double> Y; public List<GeometryLine> Geometry; public List<List<List<TextLine>>> Cells; }
        private sealed class CellAddress { public int Row; public int Column; }
        private sealed class CellSpan { public int OwnerRow; public int OwnerColumn; public int RowSpan; public int ColumnSpan; }

        private sealed class TextLine
        {
            public double Top;
            public double FontSize;
            public bool Bold;
            public bool Italic;
            public readonly System.Collections.Generic.List<Letter> Letters = new System.Collections.Generic.List<Letter>();
        }
    }
}
