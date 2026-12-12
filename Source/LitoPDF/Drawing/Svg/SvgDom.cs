using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;

namespace LitoPDF.Drawing.Svg
{
    /// <summary>An element of the SVG document (or a text node, <see cref="IsText"/>), as read by <see cref="SvgDomReader"/>.</summary>
    internal sealed class SvgNode
    {
        public SvgNode(string name, SvgNode? parent)
        {
            Name = name;
            Parent = parent;
        }

        /// <summary>The local name of the element; <c>#text</c> for character data.</summary>
        public string Name { get; }

        public SvgNode? Parent { get; }

        public bool IsText => Name == "#text";

        /// <summary>The character data of a text node.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// The attributes without namespace by local name, plus <c>href</c> from the XLink namespace (when the element has no
        /// plain <c>href</c>) and <c>xml:space</c>. Attributes of other namespaces are left out.
        /// </summary>
        public Dictionary<string, string> Attributes { get; } = new(StringComparer.Ordinal);

        public List<SvgNode> Children { get; } = [];

        /// <summary>The class names of the <c>class</c> attribute.</summary>
        public string[] Classes { get; set; } = [];

        /// <summary>The specified style properties after the cascade (presentation attributes, style sheet, style attribute).</summary>
        public Dictionary<string, string> Specified { get; set; } = null!;

        public string? Attribute(string name) => Attributes.TryGetValue(name, out var value) ? value : null;

        public string? Id => Attribute("id");
    }

    /// <summary>
    /// Reads an SVG document into <see cref="SvgNode"/>s with a hardened XML reader: no DTD processing (a document type
    /// declaration is skipped, so no entity of an internal subset is ever expanded: billion-laughs and external entities are
    /// impossible), no resolver (nothing is fetched), a size limit and limits of nesting depth and element count. Elements of
    /// other namespaces (editor metadata, <c>foreignObject</c> content) are skipped with their content.
    /// </summary>
    internal static class SvgDomReader
    {
        public const string SvgNamespace = "http://www.w3.org/2000/svg";
        private const string XLinkNamespace = "http://www.w3.org/1999/xlink";
        private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

        /// <summary>The largest document read, in characters.</summary>
        public const long MaxCharacters = 64L * 1024 * 1024;

        /// <summary>The deepest nesting of elements read.</summary>
        public const int MaxDepth = 256;

        /// <summary>The most elements (and text nodes) of one document.</summary>
        public const int MaxNodes = 250_000;

        // elements whose character data is kept: text content and style sheets
        private static readonly HashSet<string> TextContainers = ["text", "tspan", "style", "title"];

        public static SvgNode Read(TextReader text)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = MaxCharacters,
                MaxCharactersFromEntities = 1024,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = false,
                CloseInput = false,
            };

            try
            {
                using var reader = XmlReader.Create(text, settings);
                return Read(reader);
            }
            catch (XmlException exception)
            {
                throw new ArgumentException($"The SVG is not well-formed XML: {exception.Message}", exception);
            }
        }

        private static SvgNode Read(XmlReader reader)
        {
            SvgNode? root = null;
            var stack = new Stack<SvgNode>();
            var nodes = 0;
            var moved = reader.Read();

            while (moved)
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                    {
                        if (reader.Depth >= MaxDepth)
                            throw new ArgumentException($"The SVG nests elements deeper than {MaxDepth} levels.");

                        if (++nodes > MaxNodes)
                            throw new ArgumentException($"The SVG has more than {MaxNodes} elements.");

                        var isSvg = reader.NamespaceURI is SvgNamespace or "";

                        if (root == null)
                        {
                            if (!isSvg || reader.LocalName != "svg")
                                throw new ArgumentException("The SVG document must have an <svg> root element in the SVG namespace (or in none).");
                        }
                        else if (!isSvg || stack.Count == 0)
                        {
                            // another vocabulary (metadata of an editor, XHTML inside foreignObject): skipped whole
                            reader.Skip();
                            moved = !reader.EOF;
                            continue;
                        }

                        var parent = stack.Count > 0 ? stack.Peek() : null;
                        var node = new SvgNode(reader.LocalName, parent);
                        ReadAttributes(reader, node);

                        if (root == null)
                            root = node;
                        else
                            parent!.Children.Add(node);

                        if (!reader.IsEmptyElement)
                            stack.Push(node);
                        break;
                    }

                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        if (stack.Count > 0 && TextContainers.Contains(stack.Peek().Name))
                        {
                            if (++nodes > MaxNodes)
                                throw new ArgumentException($"The SVG has more than {MaxNodes} elements.");

                            var parent = stack.Peek();
                            parent.Children.Add(new SvgNode("#text", parent) { Text = reader.Value });
                        }

                        break;

                    case XmlNodeType.EndElement:
                        if (stack.Count > 0)
                            stack.Pop();
                        break;
                }

                moved = reader.Read();
            }

            return root ?? throw new ArgumentException("The SVG document has no root element.");
        }

        private static void ReadAttributes(XmlReader reader, SvgNode node)
        {
            string? xlinkHref = null;

            if (reader.MoveToFirstAttribute())
            {
                do
                {
                    switch (reader.NamespaceURI)
                    {
                        case "":
                            node.Attributes[reader.LocalName] = reader.Value;
                            break;
                        case XLinkNamespace when reader.LocalName == "href":
                            xlinkHref = reader.Value;
                            break;
                        case XmlNamespace:
                            node.Attributes["xml:" + reader.LocalName] = reader.Value;
                            break;
                    }
                }
                while (reader.MoveToNextAttribute());

                reader.MoveToElement();
            }

            // SVG 2: href wins over xlink:href
            if (xlinkHref != null)
                node.Attributes.TryAdd("href", xlinkHref);

            if (node.Attributes.TryGetValue("class", out var classes))
                node.Classes = classes.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>The text of an SVG given as bytes: the XML encoding declaration or byte order mark decides, UTF-8 otherwise.</summary>
        public static SvgNode Read(Stream stream)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = MaxCharacters,
                MaxCharactersFromEntities = 1024,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = false,
                CloseInput = false,
            };

            try
            {
                using var reader = XmlReader.Create(stream, settings);
                return Read(reader);
            }
            catch (XmlException exception)
            {
                throw new ArgumentException($"The SVG is not well-formed XML: {exception.Message}", exception);
            }
            catch (DecoderFallbackException exception)
            {
                throw new ArgumentException($"The SVG is not well-formed XML: {exception.Message}", exception);
            }
        }
    }
}
