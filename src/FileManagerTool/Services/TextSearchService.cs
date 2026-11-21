using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FileManagerTool.Services
{
    public enum TextSearchMode { Normal, Extended, Regex }

    public sealed class TextSearchOptions
    {
        public string Pattern { get; set; }
        public bool MatchCase { get; set; }
        public bool WholeWord { get; set; }
        public bool MatchNewline { get; set; }
        public TextSearchMode Mode { get; set; }
    }

    public sealed class TextSearchMatch
    {
        public int Offset { get; set; }
        public int Length { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public string Preview { get; set; }
        public string Replacement { get; set; }
    }

    public static class TextSearchService
    {
        public sealed class SearchLocation
        {
            public int DocumentIndex { get; set; }
            public TextSearchMatch Match { get; set; }
        }

        public static SearchLocation FindNext(IList<List<TextSearchMatch>> documents, int currentIndex, int start, bool reverse, bool wrap, bool skipEmpty = false)
        {
            var current = documents[currentIndex];
            var match = reverse ? current.LastOrDefault(item => item.Offset < start) :
                current.FirstOrDefault(item => item.Offset >= start && !(skipEmpty && item.Length == 0 && item.Offset == start));
            if (match != null) return new SearchLocation { DocumentIndex = currentIndex, Match = match };
            int step = reverse ? -1 : 1;
            for (int i = currentIndex + step; i >= 0 && i < documents.Count; i += step)
            {
                match = reverse ? documents[i].LastOrDefault() : documents[i].FirstOrDefault();
                if (match != null) return new SearchLocation { DocumentIndex = i, Match = match };
            }
            if (wrap)
                for (int i = reverse ? documents.Count - 1 : 0; reverse ? i >= currentIndex : i <= currentIndex; i += step)
                {
                    match = reverse ? documents[i].LastOrDefault() : documents[i].FirstOrDefault();
                    if (match != null) return new SearchLocation { DocumentIndex = i, Match = match };
                }
            return null;
        }

        public static List<TextSearchMatch> FindAll(string text, TextSearchOptions options, string replacement = null)
        {
            if (string.IsNullOrEmpty(options.Pattern)) throw new ArgumentException("请输入查找内容。");
            string pattern = options.Mode == TextSearchMode.Extended ? DecodeEscapes(options.Pattern) : options.Pattern;
            if (options.Mode != TextSearchMode.Regex) pattern = Regex.Escape(pattern);
            if (options.WholeWord) pattern = @"(?<![\p{L}\p{N}\p{M}_])(?:" + pattern + @")(?![\p{L}\p{N}\p{M}_])";
            var flags = RegexOptions.CultureInvariant | RegexOptions.Multiline;
            if (!options.MatchCase) flags |= RegexOptions.IgnoreCase;
            if (options.MatchNewline) flags |= RegexOptions.Singleline;
            var regex = new Regex(pattern, flags, TimeSpan.FromMilliseconds(500));
            string value = replacement == null ? null : options.Mode == TextSearchMode.Extended ? DecodeEscapes(replacement) : replacement;
            var result = new List<TextSearchMatch>();
            int line = 1, lineStart = 0, scanned = 0;
            foreach (Match match in regex.Matches(text))
            {
                if (result.Count >= 100000) throw new ArgumentException("匹配超过 100000 处，请缩小查找范围或调整关键词。");
                while (scanned < match.Index)
                {
                    char character = text[scanned++];
                    if (character == '\n' || character == '\r' && (scanned >= text.Length || text[scanned] != '\n')) { line++; lineStart = scanned; }
                }
                int previewStart = Math.Max(lineStart, match.Index - 40);
                int previewLength = Math.Min(120, text.Length - previewStart);
                result.Add(new TextSearchMatch
                {
                    Offset = match.Index, Length = match.Length, Line = line, Column = match.Index - lineStart + 1,
                    Preview = text.Substring(previewStart, previewLength).Replace("\r", " ").Replace("\n", " "),
                    Replacement = value == null ? null : options.Mode == TextSearchMode.Regex ? match.Result(value) : value
                });
            }
            return result;
        }

        public static string DecodeEscapes(string value)
        {
            // Extended mode decodes only text escapes; regular-expression tokens remain literal.
            return Regex.Replace(value, @"\\(?:[nrt0\\]|x[0-9a-fA-F]{2}|u[0-9a-fA-F]{4})", match =>
            {
                switch (match.Value[1])
                {
                    case 'n': return "\n";
                    case 'r': return "\r";
                    case 't': return "\t";
                    case '0': return "\0";
                    case '\\': return "\\";
                    default: return ((char)Convert.ToInt32(match.Value.Substring(2), 16)).ToString();
                }
            });
        }
    }
}
