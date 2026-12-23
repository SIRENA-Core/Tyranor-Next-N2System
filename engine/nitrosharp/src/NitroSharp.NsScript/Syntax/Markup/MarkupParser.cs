using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using NitroSharp.Common;

namespace NitroSharp.NsScript.Syntax.Markup
{
    internal sealed class MarkupParser(string sourceText) : TextScanner(sourceText)
    {
        /// <summary>
        /// Names of tags that were seen but are not understood. The caller decides how
        /// to report them; the parser itself keeps the element content.
        /// </summary>
        public HashSet<string> UnsupportedTags { get; } = new(StringComparer.OrdinalIgnoreCase);

        public MarkupContent Parse()
        {
            return ParseContent(rootElementName: null);
        }

        private MarkupContent ParseContent(string? rootElementName)
        {
            var children = ImmutableArray.Create<MarkupNode>();
            ImmutableArray<MarkupNode>.Builder? builder = null;
            while (PeekChar() != EofCharacter)
            {
                if (IsEndTag())
                {
                    MarkupTag endTag = ParseTag();
                    // Tag names are matched case-insensitively: the scripts mix
                    // <FONT> with </Font>.
                    if (rootElementName is not null
                        && endTag.Name.Equals(rootElementName, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }

                MarkupNode? node = ParseNode();
                if (node is null) { continue; }
                if (children.Length == 0)
                {
                    children = [node];
                }
                else
                {
                    Debug.Assert(children.Length == 1);
                    if (builder is null)
                    {
                        builder = ImmutableArray.CreateBuilder<MarkupNode>();
                        builder.Add(children[0]);
                    }
                    builder.Add(node);
                }
            }

            ImmutableArray<MarkupNode> array = builder?.ToImmutable() ?? children;
            return new MarkupContent(array);
        }

        private MarkupNode? ParseNode()
        {
            SkipTrivia();
            StartScanning();
            char peek = PeekChar();
            return peek == '<' ? ParseElement() : ParsePlainText();
        }

        private MarkupNode? ParseElement()
        {
            MarkupTag startTag = ParseTag();
            MarkupNode? node;
            switch (startTag.Name.ToUpperInvariant())
            {
                case "FONT":
                    node = ParseFontElement(startTag);
                    break;
                case "SPAN":
                    node = ParseSpan(startTag);
                    break;
                case "RUBY":
                    node = ParseRubyElement(startTag);
                    break;
                case "PRE":
                    node = ParsePreformattedText();
                    break;
                case "VOICE":
                    node = ParseVoiceElement(startTag);
                    break;
                case "K":
                    return new HaltElement();
                case "?":
                    return new NoLinebreaksElement();
                case "BR":
                    return new LinebreakElement();
                case "I":
                    MarkupContent content = ParseContent(startTag.Name);
                    return new ItalicElement(content);
                case "U":
                    return ParseContent(startTag.Name);
                default:
                    // Tags the engine does not know (for example <VALUE name=$x>).
                    // Keep the element content so the surrounding text still reads
                    // correctly, and record the name for a single warning.
                    UnsupportedTags.Add(startTag.Name);
                    return ParseContent(startTag.Name);
            }
            return node;
        }

        private SpanElement? ParseSpan(in MarkupTag tag)
        {
            MarkupContent content = ParseContent(tag.Name);
            AttributeList attrs = tag.Attributes;
            if (attrs.Get("value") is { } strValue && uint.TryParse(strValue, out uint value))
            {
                return new SpanElement(value, content);
            }

            return null;
        }

        private VoiceElement? ParseVoiceElement(in MarkupTag tag)
        {
            AttributeList attrs = tag.Attributes;
            if (attrs.Get("name") is { } characterName && attrs.Get("src") is { } fileName)
            {
                bool stop = attrs.Get("mode") is "off";
                var action = stop ? NsVoiceAction.Stop : NsVoiceAction.Play;
                ScanEndOfLineSequence();
                return new VoiceElement(action, characterName, fileName);
            }

            return null;
        }

        private FontElement ParseFontElement(in MarkupTag startTag)
        {
            uint? size = null;
            NsColor? color = null, outlineColor = null;

            AttributeList attributes = startTag.Attributes;
            if (attributes.Get("size") is { } strSize && uint.TryParse(strSize, out uint parsedSize))
            {
                size = parsedSize;
            }
            if (attributes.Get("incolor") is { } strColor)
            {
                color = NsColor.TryFromString(strColor);
            }
            if (attributes.Get("outcolor") is { } strOutlineColor)
            {
                outlineColor = NsColor.TryFromString(strOutlineColor);
            }

            MarkupContent content = ParseContent(startTag.Name);
            return new FontElement(size, color, outlineColor, content);
        }

        private RubyElement? ParseRubyElement(in MarkupTag startTag)
        {
            if (startTag.Attributes.Get("text") is { } rubyText)
            {
                MarkupContent rubyBase = ParseContent("RUBY");
                return new RubyElement(rubyBase, rubyText);
            }

            return null;
        }

        private MarkupText ParsePreformattedText()
        {
            StartScanning();
            var sb = new StringBuilder();
            char c;
            while ((c = PeekChar()) != EofCharacter && !Match("</PRE>", ignoreCase: true))
            {
                AdvanceChar();
                sb.Append(c);
            }

            AdvanceChar("</pre>".Length);
            return new MarkupText(sb.ToString());
        }

        private MarkupText ParsePlainText()
        {
            StartScanning();
            var sb = new StringBuilder();

            char c;
            while ((c = PeekChar()) != '<' && c != EofCharacter)
            {
                char next = PeekChar(1);
                switch (c)
                {
                    case '/' when next == '/':
                        ScanToEndOfLine();
                        ScanEndOfLineSequence();
                        continue;
                    case '&' or '\\' when next is '.' or ',':
                        AdvanceChar(2);
                        sb.Append(next);
                        continue;
                    default:
                        sb.Append(c);
                        AdvanceChar();
                        break;
                }
            }

            string processedText = sb.ToString();
            return new MarkupText(processedText);
        }

        private bool IsEndTag() => PeekChar() == '<' && PeekChar(1) == '/';

        private void SkipTrivia()
        {
            StartScanning();
            bool trivia = true;
            do
            {
                char character = PeekChar();
                if (character == '/' && PeekChar(1) == '/')
                {
                    ScanToEndOfLine();
                    ScanEndOfLineSequence();
                }
                else
                {
                    trivia = false;
                }
            } while (trivia);
        }

        private MarkupTag ParseTag()
        {
            while (PeekChar() == '<' || PeekChar() == '/')
            {
                EatChar(PeekChar());
            }

            StartScanning();
            char c;
            while (!SyntaxFacts.IsWhitespace(c = PeekChar())
                && !SyntaxFacts.IsNewLine(c) && c != '>')
            {
                AdvanceChar();
            }

            TextSpan span = CurrentLexemeSpan;
            string name = Text.Substring(span.Start, span.Length);
            var attributes = new AttributeListBuilder();
            while ((c = PeekChar()) != '>' && c != EofCharacter)
            {
                if (c == ' ' || SyntaxFacts.IsNewLine(c))
                {
                    AdvanceChar();
                }
                else
                {
                    attributes.Add(ParseXmlAttribute());
                }
            }

            EatChar('>');
            return new MarkupTag(name, attributes.Build());
        }

        private (string key, string value) ParseXmlAttribute()
        {
            char c;
            StartScanning();
            while ((c = PeekChar()) != '=' && c != '>' && c != EofCharacter)
            {
                AdvanceChar();
            }
            TextSpan span = CurrentLexemeSpan;
            string key = Text.Substring(span.Start, span.Length);

            // Shipped text has stray words inside tags; they are attributes with no value.
            if (PeekChar() != '=') { return (key, ""); }
            EatChar('=');
            bool quoted = PeekChar() == '"';
            TryEatChar('"');

            StartScanning();
            // A quoted value may contain spaces: <RUBY text="law and justice">.
            while ((c = PeekChar()) != '"' && c != '>' && c != EofCharacter && (quoted || c != ' '))
            {
                AdvanceChar();
            }
            span = CurrentLexemeSpan;
            string value = Text.Substring(span.Start, span.Length);
            TryEatChar('"');
            return (key, value);
        }

        private readonly ref struct MarkupTag(string name, AttributeList attributes)
        {
            public string Name { get; } = name;
            public AttributeList Attributes { get; } = attributes;
        }

        private struct AttributeListBuilder
        {
            private SmallList<(string, string)> _attributes;

            public void Add((string key, string value) attribute)
            {
                if (Get(attribute.key) is not null)
                {
                    throw new Exception($"Attribute '{attribute.key}' specified more than once.");
                }
                _attributes.Add(attribute);
            }

            public AttributeList Build()
            {
                var list = new AttributeList(_attributes);
                _attributes = default;
                return list;
            }

            private string? Get(string key) => AttributeList.Get(_attributes, key);
        }

        private readonly ref struct AttributeList(SmallList<(string, string)> attributes)
        {
            public string? Get(string key) => Get(attributes, key);

            public static string? Get(SmallList<(string, string)> list, string key)
            {
                foreach ((string k, string v) in list.AsSpan())
                {
                    if (k.Equals(key, StringComparison.OrdinalIgnoreCase))
                    {
                        return v;
                    }
                }

                return null;
            }
        }
    }
}
