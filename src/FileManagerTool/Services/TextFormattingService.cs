using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace FileManagerTool.Services
{
    public static class TextFormattingService
    {
        public static string FormatJson(string text, string newline = "\r\n") => new JsonFormatter(text, newline).Format();

        public static string FormatXml(string text, string newline = "\r\n")
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16 * 1024 * 1024 };
            using (var reader = XmlReader.Create(new StringReader(text), settings))
                while (reader.Read())
                    if (reader.Depth > 128) throw new FormatException("XML 层级超过 128 层，未修改原文。");
            XDocument document;
            using (var reader = XmlReader.Create(new StringReader(text), settings)) document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            foreach (var whitespace in document.Nodes().OfType<XText>().Where(node => string.IsNullOrWhiteSpace(node.Value)).ToArray()) whitespace.Remove();
            NormalizeIndentation(document.Root, false);
            var builder = new StringBuilder();
            using (var writer = XmlWriter.Create(builder, new XmlWriterSettings
            {
                Indent = true, IndentChars = "    ", NewLineChars = newline,
                NewLineHandling = NewLineHandling.Entitize, OmitXmlDeclaration = true
            })) document.Save(writer);
            return (document.Declaration == null ? "" : document.Declaration + newline) + builder;
        }

        private static void NormalizeIndentation(XElement element, bool preserve)
        {
            string space = (string)element.Attribute(XNamespace.Xml + "space");
            if (space != null) preserve = space == "preserve";
            bool mixed = element.Nodes().OfType<XText>().Any(text => text is XCData || !string.IsNullOrWhiteSpace(text.Value));
            if (!preserve && !mixed && element.Elements().Any())
                foreach (var text in element.Nodes().OfType<XText>().Where(text => string.IsNullOrWhiteSpace(text.Value)).ToArray()) text.Remove();
            foreach (var child in element.Elements()) NormalizeIndentation(child, preserve);
        }

        private sealed class JsonFormatter
        {
            private readonly string _text, _newline;
            private readonly StringBuilder _output = new StringBuilder();
            private int _position;
            private static readonly Regex Number = new Regex(@"\G-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));

            public JsonFormatter(string text, string newline) { _text = text; _newline = newline; }
            public string Format()
            {
                Value(0);
                WhiteSpace();
                if (_position != _text.Length) Fail();
                return _output.ToString();
            }

            private void Value(int depth)
            {
                if (depth > 128) throw new FormatException("JSON 层级超过 128 层，未修改原文。");
                WhiteSpace();
                if (_position >= _text.Length) Fail();
                char token = _text[_position];
                if (token == '{' || token == '[') Container(depth, token == '{');
                else if (token == '"') String();
                else if (token == 't') Literal("true");
                else if (token == 'f') Literal("false");
                else if (token == 'n') Literal("null");
                else
                {
                    var match = Number.Match(_text, _position);
                    if (!match.Success) Fail();
                    _output.Append(match.Value);
                    _position += match.Length;
                }
            }

            private void Container(int depth, bool objectValue)
            {
                char close = objectValue ? '}' : ']';
                _output.Append(_text[_position++]);
                WhiteSpace();
                if (Take(close)) { _output.Append(close); return; }
                while (true)
                {
                    Line(depth + 1);
                    if (objectValue)
                    {
                        WhiteSpace();
                        if (_position >= _text.Length || _text[_position] != '"') Fail();
                        String();
                        WhiteSpace();
                        if (!Take(':')) Fail();
                        _output.Append(": ");
                    }
                    Value(depth + 1);
                    WhiteSpace();
                    if (Take(close)) { Line(depth); _output.Append(close); return; }
                    if (!Take(',')) Fail();
                    _output.Append(',');
                    WhiteSpace();
                }
            }

            private void String()
            {
                int start = _position++;
                while (_position < _text.Length)
                {
                    char character = _text[_position++];
                    if (character == '"') { _output.Append(_text, start, _position - start); return; }
                    if (character < 32) Fail();
                    if (character != '\\') continue;
                    if (_position >= _text.Length) Fail();
                    character = _text[_position++];
                    if (character == 'u')
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            if (_position >= _text.Length || !Uri.IsHexDigit(_text[_position])) Fail();
                            _position++;
                        }
                    }
                    else if ("\"\\/bfnrt".IndexOf(character) < 0) Fail();
                }
                Fail();
            }

            private void Literal(string value)
            {
                if (_position + value.Length > _text.Length || string.CompareOrdinal(_text, _position, value, 0, value.Length) != 0) Fail();
                _output.Append(value); _position += value.Length;
            }

            private void WhiteSpace() { while (_position < _text.Length && " \t\r\n".IndexOf(_text[_position]) >= 0) _position++; }
            private bool Take(char value) { if (_position >= _text.Length || _text[_position] != value) return false; _position++; return true; }
            private void Line(int depth) { _output.Append(_newline).Append(' ', depth * 4); }
            private void Fail() { throw new FormatException("JSON 格式无效，位置 " + (_position + 1) + " 附近。未修改原文。"); }
        }
    }
}
