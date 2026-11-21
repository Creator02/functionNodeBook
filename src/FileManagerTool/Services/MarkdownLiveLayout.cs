using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace FileManagerTool.Services
{
    public sealed class MarkdownConcealment
    {
        public int Start { get; set; }
        public int Length { get; set; }
        public string Replacement { get; set; }
        public string ImageUrl { get; set; }
        public string ImageAlt { get; set; }
    }

    public sealed class MarkdownTextStyle
    {
        public int Start { get; set; }
        public int Length { get; set; }
        public string Kind { get; set; }
        public int HeadingLevel { get; set; }
    }

    // These offsets describe presentation only. The editor's source document remains intact.
    public sealed class MarkdownLiveLayout
    {
        private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseAutoLinks().Build();
        private static readonly Regex HeadingPrefix = new Regex(@"^ {0,3}#{1,6}[\t ]+", RegexOptions.Compiled);
        private static readonly Regex HeadingSuffix = new Regex(@"[\t ]+#+[\t ]*$", RegexOptions.Compiled);
        public List<MarkdownConcealment> Concealments { get; } = new List<MarkdownConcealment>();
        public List<MarkdownTextStyle> Styles { get; } = new List<MarkdownTextStyle>();
        private readonly string _source;

        private MarkdownLiveLayout(string source) { _source = source; }

        public static MarkdownLiveLayout Parse(string source)
        {
            var layout = new MarkdownLiveLayout(source);
            foreach (var block in Markdown.Parse(source, Pipeline)) layout.VisitBlock(block);
            layout.Concealments.Sort((left, right) => left.Start.CompareTo(right.Start));
            return layout;
        }

        private void VisitBlock(Block block)
        {
            if (block is CodeBlock || block is HtmlBlock)
            {
                AddStyle(block.Span.Start, block.Span.Length, "code");
                return;
            }
            var heading = block as HeadingBlock;
            if (heading != null)
            {
                int start = LineStart(heading.Span.Start);
                string line = LineText(start);
                var prefix = HeadingPrefix.Match(line);
                AddStyle(start, line.Length, "heading", heading.Level);
                if (prefix.Success)
                {
                    Hide(start, prefix.Length);
                    var suffix = HeadingSuffix.Match(line);
                    if (suffix.Success && suffix.Index >= prefix.Length) Hide(start + suffix.Index, suffix.Length);
                }
                else
                {
                    int next = start + line.Length;
                    while (next < _source.Length && (_source[next] == '\r' || _source[next] == '\n')) next++;
                    string underline = LineText(next);
                    if (Regex.IsMatch(underline, @"^ {0,3}(=+|-+)[\t ]*$")) Hide(next, underline.Length);
                }
            }
            var listItem = block as ListItemBlock;
            if (listItem != null)
            {
                int start = LineStart(listItem.Span.Start);
                var marker = Regex.Match(LineText(start), @"^([\t ]*)[-+*][\t ]+");
                if (marker.Success) Hide(start + marker.Groups[1].Length, marker.Length - marker.Groups[1].Length, "• ");
            }
            var quote = block as QuoteBlock;
            if (quote != null)
            {
                int start = LineStart(quote.Span.Start);
                while (start <= quote.Span.End && start < _source.Length)
                {
                    string line = LineText(start);
                    var marker = Regex.Match(line, @"^ {0,3}>[\t ]?");
                    if (marker.Success) Hide(start, marker.Length, "│ ");
                    start += line.Length;
                    while (start < _source.Length && (_source[start] == '\r' || _source[start] == '\n')) start++;
                }
            }
            var leaf = block as LeafBlock;
            if (leaf?.Inline != null) VisitInline(leaf.Inline);
            var container = block as ContainerBlock;
            if (container != null) foreach (var child in container) VisitBlock(child);
        }

        private void VisitInline(ContainerInline container)
        {
            foreach (var inline in container)
            {
                var emphasis = inline as EmphasisInline;
                if (emphasis != null)
                {
                    int delimiters = emphasis.DelimiterCount;
                    Hide(emphasis.Span.Start, delimiters);
                    Hide(emphasis.Span.End - delimiters + 1, delimiters);
                    AddStyle(emphasis.Span.Start, emphasis.Span.Length, emphasis.DelimiterChar == '~' ? "strike" : delimiters >= 2 ? "bold" : "italic");
                }
                var code = inline as CodeInline;
                if (code != null)
                {
                    int count = 0;
                    while (code.Span.Start + count < _source.Length && _source[code.Span.Start + count] == '`') count++;
                    Hide(code.Span.Start, count);
                    Hide(code.Span.End - count + 1, count);
                    AddStyle(code.Span.Start, code.Span.Length, "code");
                }
                var link = inline as LinkInline;
                if (link?.IsImage == true && link.Span.Start >= 0 && link.Span.End < _source.Length &&
                    _source.Substring(link.Span.Start, link.Span.Length).IndexOfAny(new[] { '\r', '\n' }) < 0)
                {
                    string alt = link.FirstChild != null && link.LastChild != null ? _source.Substring(link.FirstChild.Span.Start, link.LastChild.Span.End - link.FirstChild.Span.Start + 1) : "";
                    if (!Concealments.Any(token => link.Span.Start < token.Start + token.Length && token.Start <= link.Span.End))
                        Concealments.Add(new MarkdownConcealment { Start = link.Span.Start, Length = link.Span.Length, ImageUrl = link.Url ?? "", ImageAlt = alt });
                    continue;
                }
                if (link?.FirstChild != null && link.LastChild != null && link.Span.Start >= 0 && link.Span.End < _source.Length)
                {
                    if (_source[link.Span.Start] == '[' || _source[link.Span.Start] == '!')
                    {
                        Hide(link.Span.Start, link.FirstChild.Span.Start - link.Span.Start, link.IsImage ? "[图片] " : "");
                        Hide(link.LastChild.Span.End + 1, link.Span.End - link.LastChild.Span.End);
                    }
                    AddStyle(link.Span.Start, link.Span.Length, "link");
                }
                var nested = inline as ContainerInline;
                if (nested != null) VisitInline(nested);
            }
        }

        private int LineStart(int offset)
        {
            offset = Math.Max(0, Math.Min(offset, _source.Length));
            while (offset > 0 && _source[offset - 1] != '\n' && _source[offset - 1] != '\r') offset--;
            return offset;
        }

        private string LineText(int start)
        {
            int end = start;
            while (end < _source.Length && _source[end] != '\n' && _source[end] != '\r') end++;
            return _source.Substring(start, end - start);
        }

        private void Hide(int start, int length, string replacement = "")
        {
            if (start < 0 || length <= 0 || start + length > _source.Length) return;
            if (_source.Substring(start, length).IndexOfAny(new[] { '\r', '\n' }) >= 0) return;
            if (Concealments.Any(token => start < token.Start + token.Length && token.Start < start + length)) return;
            Concealments.Add(new MarkdownConcealment { Start = start, Length = length, Replacement = replacement });
        }

        private void AddStyle(int start, int length, string kind, int headingLevel = 0)
        {
            if (start >= 0 && length > 0) Styles.Add(new MarkdownTextStyle { Start = start, Length = length, Kind = kind, HeadingLevel = headingLevel });
        }
    }
}
