#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// Reads the logical structure of an uncompressed PDF written by LitoPDF's writer (<c>PdfCompression.None</c>): the
    /// objects, the structure elements with their kids, the pages with their content streams and the parent tree. Small on
    /// purpose: it understands exactly the syntax the writer produces.
    /// </summary>
    internal sealed class TaggedPdfReader
    {
        private static readonly Regex ObjectPattern = new(@"(?<=\n|^)(\d+) 0 obj\n(.*?)\nendobj\n", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        private static readonly Regex KidPattern = new(@"<<(?:(?!>>).)*>>|\d+ 0 R|\d+", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        public TaggedPdfReader(byte[] pdf)
        {
            Text = Encoding.Latin1.GetString(pdf);

            foreach (Match match in ObjectPattern.Matches(Text))
                Objects[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)] = match.Groups[2].Value;

            Catalog = Objects.Values.Single(x => x.StartsWith("<</Type /Catalog", StringComparison.Ordinal));

            Pages = Objects
                .Where(x => x.Value.StartsWith("<</Type /Page ", StringComparison.Ordinal))
                .OrderBy(x => x.Key)
                .Select(x => x.Key)
                .ToList();

            Elements = Objects
                .Where(x => x.Value.StartsWith("<</Type /StructElem", StringComparison.Ordinal))
                .ToDictionary(x => x.Key, x => new Element(x.Key, x.Value));
        }

        public string Text { get; }
        public Dictionary<int, string> Objects { get; } = new();
        public string Catalog { get; }

        /// <summary>Page object numbers in document order (the writer numbers pages in drawing order).</summary>
        public List<int> Pages { get; }

        public Dictionary<int, Element> Elements { get; }

        public Element Document => Elements.Values.Single(x => x.Type == "Document");

        public static int Reference(string dictionary, string key)
        {
            var match = Regex.Match(dictionary, "/" + key + @" (\d+) 0 R");
            if (!match.Success)
                throw new InvalidOperationException($"No /{key} reference in {dictionary}");
            return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        /// <summary>The uncompressed content stream of a page.</summary>
        public string Content(int page)
        {
            var contents = Reference(Objects[page], "Contents");
            var text = Objects[contents];
            var start = text.IndexOf("\nstream\n", StringComparison.Ordinal) + "\nstream\n".Length;
            var end = text.LastIndexOf("\nendstream", StringComparison.Ordinal);
            return text.Substring(start, end - start);
        }

        /// <summary>The MCIDs of the marked-content sequences of a page with the tag of each, in content order.</summary>
        public List<(string Tag, int Mcid)> MarkedContent(int page) => Regex
            .Matches(Content(page), @"/(\w+) <</MCID (\d+)>> BDC")
            .Select(x => (x.Groups[1].Value, int.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture)))
            .ToList();

        /// <summary>The parent tree entries: key → the referenced object (an MCID array or a structure element).</summary>
        public Dictionary<int, int> ParentTree()
        {
            var root = Objects.Values.Single(x => x.StartsWith("<</Type /StructTreeRoot", StringComparison.Ordinal));
            var tree = Objects[Reference(root, "ParentTree")];
            var nums = Regex.Matches(tree, @"(\d+) (\d+) 0 R");
            return nums.ToDictionary(x => int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture), x => int.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture));
        }

        public static List<int> References(string array) => Regex.Matches(array, @"(\d+) 0 R")
            .Select(x => int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();

        /// <summary>The tree as text, e.g. <c>Document(H1 P Table(THead(TR(TH TH)) TBody(...)))</c>; MCRs and OBJRs left out.</summary>
        public string Describe(Element? element = null)
        {
            element ??= Document;
            var children = element.Kids.Where(x => x.Element != null).Select(x => Describe(Elements[x.Element!.Value])).ToList();
            return children.Count == 0 ? element.Type : $"{element.Type}({string.Join(" ", children)})";
        }

        public IEnumerable<Element> All(string type) => Elements.Values.Where(x => x.Type == type).OrderBy(x => x.Number);

        public sealed class Element
        {
            public Element(int number, string dictionary)
            {
                Number = number;
                Dictionary = dictionary;
                Type = Regex.Match(dictionary, @"/S /(\w+)").Groups[1].Value;
                Parent = Reference(dictionary, "P");
                var page = Regex.Match(dictionary, @"/Pg (\d+) 0 R");
                Page = page.Success ? int.Parse(page.Groups[1].Value, CultureInfo.InvariantCulture) : null;

                var k = dictionary.Substring(dictionary.IndexOf("/K [", StringComparison.Ordinal) + 4);
                k = k.Substring(0, k.LastIndexOf(']'));

                foreach (Match kid in KidPattern.Matches(k))
                {
                    var value = kid.Value;
                    if (value.StartsWith("<<", StringComparison.Ordinal))
                    {
                        var pg = Reference(value, "Pg");
                        if (value.Contains("/Type /OBJR", StringComparison.Ordinal))
                            Kids.Add(new Kid(null, null, pg, Reference(value, "Obj")));
                        else
                            Kids.Add(new Kid(null, int.Parse(Regex.Match(value, @"/MCID (\d+)").Groups[1].Value, CultureInfo.InvariantCulture), pg, null));
                    }
                    else if (value.EndsWith(" 0 R", StringComparison.Ordinal))
                    {
                        Kids.Add(new Kid(int.Parse(value.Split(' ')[0], CultureInfo.InvariantCulture), null, null, null));
                    }
                    else
                    {
                        Kids.Add(new Kid(null, int.Parse(value, CultureInfo.InvariantCulture), Page, null));
                    }
                }
            }

            public int Number { get; }
            public string Dictionary { get; }
            public string Type { get; }
            public int Parent { get; }
            public int? Page { get; }
            public List<Kid> Kids { get; } = [];

            public override string ToString() => $"{Number}: {Type}";
        }

        /// <param name="Element">A child structure element (object number).</param>
        /// <param name="Mcid">A marked-content reference.</param>
        /// <param name="Page">The page of an MCID or OBJR.</param>
        /// <param name="Object">The annotation of an object reference.</param>
        public sealed record Kid(int? Element, int? Mcid, int? Page, int? Object);
    }
}
