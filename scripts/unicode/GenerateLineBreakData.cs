// Generates Source/LitoPDF/Drawing/LineBreakData.g.cs, the line-break property table of LitoPDF's UAX #14
// implementation, from the Unicode Character Database.
//
//   dotnet run --file scripts/unicode/GenerateLineBreakData.cs [-- <ucd cache folder>]
//
// (run from the repository root; .NET 10 SDK, file-based app). The UCD files of the pinned version are downloaded from
// unicode.org into the cache folder (default: artifacts/ucd-<version> under the repository root, git-ignored) and
// checked against the SHA-256 hashes below; the generated file is deterministic. The UCD data files are under the
// Unicode License v3 (NOTICE.md).
//
// One byte per code point: bits 0-5 the line-break class after the default resolution of UAX #14 rule LB1
// (AI, SG, XX → AL; SA → CM for General_Category Mn/Mc, else AL; CJ → NS), with QU split by General_Category
// (Pi, Pf, other) for rules LB15a, LB15b and LB19; bit 6 East_Asian_Width F, W or H (the $EastAsian set of LB19a and
// LB30); bit 7 Extended_Pictographic and General_Category Cn (LB30b). Stored as a two-stage table: an index of blocks
// and the distinct blocks.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

const string Version = "18.0.0";

var files = new (string Path, string Sha256)[]
{
    ("LineBreak.txt", "ae8cf1970c73f3f1a12d77852df96c4b2b1723ca8b388e36bb5739250c6849de"),
    ("EastAsianWidth.txt", "a0cf29eacd00cfcaec4381c6b7c281685f18dbb4e7ff82b4076ccb342ca839aa"),
    ("emoji/emoji-data.txt", "80d00f8e616a0ef27fd6b8de3b758c06383b5d917e2977709578e68baf733bf1"),
    ("extracted/DerivedGeneralCategory.txt", "d6b151d2d40ee9b1876d26f417980f45ffae47b6055ccf7203cb31f07a030f94"),
};

var root = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(root, "NOTICE.md")))
    throw new InvalidOperationException("Run from the repository root.");

var cache = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(root, "artifacts", $"ucd-{Version}");
Directory.CreateDirectory(cache);

using (var http = new HttpClient())
{
    foreach (var (path, sha) in files)
    {
        var local = Path.Combine(cache, Path.GetFileName(path));

        if (!File.Exists(local))
        {
            Console.WriteLine($"downloading {path}");
            var bytes = await http.GetByteArrayAsync($"https://www.unicode.org/Public/{Version}/ucd/{path}");
            await File.WriteAllBytesAsync(local, bytes);
        }

        var actual = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(local)));
        if (actual != sha)
            throw new InvalidOperationException($"{path}: SHA-256 {actual}, expected {sha}");
    }
}

string Ucd(string name) => Path.Combine(cache, name);

// classes in the order of the generated enum; the names follow UAX #14
string[] classes =
[
    "AL", "BK", "CR", "LF", "NL", "CM", "ZWJ", "WJ", "ZW", "GL", "SP",
    "B2", "BA", "BB", "HY", "HH", "CB", "CL", "CP", "EX", "IN", "NS", "OP",
    "QU", "QU_Pi", "QU_Pf", "IS", "NU", "PO", "PR", "SY",
    "AK", "AP", "AS", "VF", "VI", "EB", "EM", "H2", "H3", "HL", "ID", "JL", "JV", "JT", "RI"
];
var classIndex = classes.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => (byte)x.i);

const int Size = 0x110000;
var lineBreak = new string[Size];
var generalCategory = new string[Size];
var eastAsian = new bool[Size];
var extendedPictographic = new bool[Size];

// the default of every code point not listed (the @missing line of LineBreak.txt; the defaults its header names for
// unassigned CJK, plane 2/3 and currency code points are listed explicitly), then the explicit lines
Fill(lineBreak, 0, Size - 1, "XX");
foreach (var (first, last, value) in Read(Ucd("LineBreak.txt")))
    Fill(lineBreak, first, last, value);

// East_Asian_Width: the @missing default, then the explicit lines (they list the header's W defaults too)
var eastAsianValues = new string[Size];
Fill(eastAsianValues, 0, Size - 1, "N");
foreach (var (first, last, value) in Read(Ucd("EastAsianWidth.txt")))
    Fill(eastAsianValues, first, last, value);
for (var cp = 0; cp < Size; cp++)
    eastAsian[cp] = eastAsianValues[cp] is "F" or "W" or "H";

Fill(generalCategory, 0, Size - 1, "Cn");
foreach (var (first, last, value) in Read(Ucd("DerivedGeneralCategory.txt")))
    Fill(generalCategory, first, last, value);

foreach (var (first, last, value) in Read(Ucd("emoji-data.txt")))
{
    if (value == "Extended_Pictographic")
        for (var cp = first; cp <= last; cp++)
            extendedPictographic[cp] = true;
}

var data = new byte[Size];
for (var cp = 0; cp < Size; cp++)
{
    var cls = lineBreak[cp] switch
    {
        "AI" or "SG" or "XX" => "AL",
        "SA" => generalCategory[cp] is "Mn" or "Mc" ? "CM" : "AL",
        "CJ" => "NS",
        "QU" when generalCategory[cp] == "Pi" => "QU_Pi",
        "QU" when generalCategory[cp] == "Pf" => "QU_Pf",
        var other => other
    };

    if (!classIndex.TryGetValue(cls, out var index))
        throw new InvalidOperationException($"U+{cp:X4}: unknown line break class {cls}");

    var value = index;
    if (eastAsian[cp])
        value |= 0x40;
    if (extendedPictographic[cp] && generalCategory[cp] == "Cn")
        value |= 0x80;

    data[cp] = (byte)value;
}

// the block size with the smallest table
var best = (Shift: 0, Index: Array.Empty<ushort>(), Blocks: Array.Empty<byte>());
for (var shift = 4; shift <= 9; shift++)
{
    var blockSize = 1 << shift;
    var distinct = new Dictionary<string, ushort>();
    var blocks = new List<byte>();
    var index = new ushort[Size >> shift];

    for (var b = 0; b < index.Length; b++)
    {
        var block = data.AsSpan(b << shift, blockSize);
        var key = Convert.ToBase64String(block);

        if (!distinct.TryGetValue(key, out var id))
        {
            id = checked((ushort)distinct.Count);
            distinct[key] = id;
            blocks.AddRange(block.ToArray());
        }

        index[b] = id;
    }

    var total = index.Length * 2 + blocks.Count;
    Console.WriteLine($"shift {shift}: {distinct.Count} blocks, {total} bytes");

    if (best.Blocks.Length == 0 || total < best.Index.Length * 2 + best.Blocks.Length)
        best = (shift, index, blocks.ToArray());
}

// self-check
for (var cp = 0; cp < Size; cp++)
{
    if (best.Blocks[(best.Index[cp >> best.Shift] << best.Shift) + (cp & ((1 << best.Shift) - 1))] != data[cp])
        throw new InvalidOperationException("table check failed");
}

var output = new StringBuilder();
output.Append("// <auto-generated>\n");
output.Append($"// Generated by scripts/unicode/GenerateLineBreakData.cs from the Unicode Character Database {Version}\n");
output.Append("// (LineBreak.txt, EastAsianWidth.txt, emoji-data.txt, DerivedGeneralCategory.txt; Unicode License v3, see NOTICE.md).\n");
output.Append("// Do not edit; run the generator.\n");
output.Append("// </auto-generated>\n\n");
output.Append("using System;\n\n");
output.Append("namespace LitoPDF.Drawing\n{\n");
output.Append("    /// <summary>Line-break classes of UAX #14 after the default resolution of rule LB1, QU split by General_Category.</summary>\n");
output.Append("    internal enum LineBreakClass : byte\n    {\n");
output.Append(string.Join(",\n", classes.Select(c => $"        {c.Replace("_", "")}")));
output.Append("\n    }\n\n");
output.Append("    internal static class LineBreakData\n    {\n");
output.Append($"        /// <summary>The Unicode version of the data.</summary>\n");
output.Append($"        public const string UnicodeVersion = \"{Version}\";\n\n");
output.Append($"        private const int BlockShift = {best.Shift};\n\n");
output.Append("        /// <summary>Class (bits 0-5), East_Asian_Width F/W/H (bit 6), Extended_Pictographic unassigned (bit 7).</summary>\n");
output.Append("        public static byte Lookup(int codePoint)\n        {\n");
output.Append("            if ((uint)codePoint > 0x10FFFF)\n                return 0;\n\n");
output.Append("            return Blocks[(Index[codePoint >> BlockShift] << BlockShift) | (codePoint & ((1 << BlockShift) - 1))];\n        }\n\n");
AppendArray("Index", "ushort", best.Index.Select(x => (int)x).ToArray());
output.Append('\n');
AppendArray("Blocks", "byte", best.Blocks.Select(x => (int)x).ToArray());
output.Append("    }\n}\n");

var target = Path.Combine(root, "Source", "LitoPDF", "Drawing", "LineBreakData.g.cs");
await File.WriteAllTextAsync(target, output.ToString(), new UTF8Encoding(false));
Console.WriteLine($"wrote {target}: shift {best.Shift}, index {best.Index.Length} entries, blocks {best.Blocks.Length} bytes");

void AppendArray(string name, string type, int[] values)
{
    output.Append($"        private static ReadOnlySpan<{type}> {name} =>\n        [\n");
    for (var i = 0; i < values.Length; i += 32)
    {
        output.Append("            ");
        output.Append(string.Join(",", values.Skip(i).Take(32)));
        output.Append(i + 32 < values.Length ? ",\n" : "\n");
    }
    output.Append("        ];\n");
}

static void Fill(string[] array, int first, int last, string value)
{
    for (var cp = first; cp <= last; cp++)
        array[cp] = value;
}

static IEnumerable<(int First, int Last, string Value)> Read(string path)
{
    foreach (var raw in File.ReadLines(path))
    {
        var hash = raw.IndexOf('#');
        var line = (hash >= 0 ? raw[..hash] : raw).Trim();
        if (line.Length == 0)
            continue;

        var fields = line.Split(';');
        var range = fields[0].Trim();
        var value = fields[1].Trim();
        var dots = range.IndexOf("..", StringComparison.Ordinal);
        var first = int.Parse(dots < 0 ? range : range[..dots], NumberStyles.HexNumber);
        var last = dots < 0 ? first : int.Parse(range[(dots + 2)..], NumberStyles.HexNumber);
        yield return (first, last, value);
    }
}
