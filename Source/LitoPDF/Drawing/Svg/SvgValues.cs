using System;
using System.Collections.Generic;
using System.Globalization;
using LitoPDF.Drawing.Vector;
using SkiaSharp;

namespace LitoPDF.Drawing.Svg
{
    /// <summary>
    /// Reads the numbers of SVG attribute values (SVG 1.1 section 4.2 and the path data grammar of section 8.3.9): an optional
    /// sign, digits with an optional fraction, an optional exponent; separated by whitespace and at most one comma, or by
    /// nothing when the next number starts with a sign or a second decimal point (<c>0.5.5</c> is two numbers).
    /// </summary>
    internal ref struct SvgScanner
    {
        private readonly ReadOnlySpan<char> _text;
        private int _position;

        public SvgScanner(ReadOnlySpan<char> text)
        {
            _text = text;
            _position = 0;
        }

        public bool AtEnd
        {
            get
            {
                SkipWhitespace();
                return _position >= _text.Length;
            }
        }

        public char Peek()
        {
            SkipWhitespace();
            return _position < _text.Length ? _text[_position] : '\0';
        }

        public void Advance() => _position++;

        public void SkipWhitespace()
        {
            while (_position < _text.Length && IsWhitespace(_text[_position]))
                _position++;
        }

        /// <summary>Skips whitespace and at most one comma (with whitespace around it).</summary>
        public void SkipSeparator()
        {
            SkipWhitespace();

            if (_position < _text.Length && _text[_position] == ',')
            {
                _position++;
                SkipWhitespace();
            }
        }

        public static bool IsWhitespace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

        /// <summary>Reads a number; false (position unchanged) when none starts here or it is not finite.</summary>
        public bool TryReadNumber(out float value)
        {
            SkipWhitespace();
            var start = _position;
            var i = _position;
            value = 0;

            if (i < _text.Length && _text[i] is '+' or '-')
                i++;

            var digits = 0;
            while (i < _text.Length && char.IsAsciiDigit(_text[i]))
            {
                i++;
                digits++;
            }

            if (i < _text.Length && _text[i] == '.')
            {
                var fractionStart = i + 1;
                var j = fractionStart;
                while (j < _text.Length && char.IsAsciiDigit(_text[j]))
                    j++;

                if (j > fractionStart || digits > 0)
                {
                    digits += j - fractionStart;
                    i = j;
                }
            }

            if (digits == 0)
                return false;

            // an exponent only when digits follow (so "1em" is the number 1 and the unit em)
            if (i < _text.Length && _text[i] is 'e' or 'E')
            {
                var j = i + 1;
                if (j < _text.Length && _text[j] is '+' or '-')
                    j++;

                var exponentStart = j;
                while (j < _text.Length && char.IsAsciiDigit(_text[j]))
                    j++;

                if (j > exponentStart)
                    i = j;
            }

            if (!double.TryParse(_text[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                return false;

            var single = (float)number;
            if (!float.IsFinite(single))
                return false;

            value = single;
            _position = i;
            return true;
        }

        /// <summary>Reads an arc flag: exactly one character 0 or 1, which may be followed directly by the next number.</summary>
        public bool TryReadFlag(out bool flag)
        {
            SkipWhitespace();
            flag = false;

            if (_position >= _text.Length || _text[_position] is not ('0' or '1'))
                return false;

            flag = _text[_position] == '1';
            _position++;
            return true;
        }

        /// <summary>Reads the letters (and <c>%</c>) of a unit directly after a number.</summary>
        public ReadOnlySpan<char> ReadUnit()
        {
            var start = _position;
            while (_position < _text.Length && (char.IsAsciiLetter(_text[_position]) || _text[_position] == '%'))
                _position++;

            return _text[start.._position];
        }

        /// <summary>Reads an identifier (letters, digits, '-'), e.g. a transform function name.</summary>
        public ReadOnlySpan<char> ReadIdentifier()
        {
            SkipWhitespace();
            var start = _position;
            while (_position < _text.Length && (char.IsAsciiLetterOrDigit(_text[_position]) || _text[_position] == '-'))
                _position++;

            return _text[start.._position];
        }
    }

    internal enum SvgLengthUnit : byte
    {
        Number,
        Percent,
        Em,
        Ex,
    }

    /// <summary>
    /// A length of SVG (section 7.10 of SVG 1.1, CSS Values 3): absolute units are converted to user units (px) when read,
    /// percentages and font-relative units are kept until the viewport or the font size is known.
    /// </summary>
    internal readonly record struct SvgLength(float Value, SvgLengthUnit Unit = SvgLengthUnit.Number)
    {
        public static readonly SvgLength Zero = new(0);

        public bool IsPercent => Unit == SvgLengthUnit.Percent;

        /// <summary>CSS absolute units per user unit (1 px): 96 px per inch.</summary>
        public static bool TryParse(string? text, out SvgLength length)
        {
            length = Zero;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var scanner = new SvgScanner(text);
            if (!scanner.TryReadNumber(out var value))
                return false;

            var unit = scanner.ReadUnit();
            if (!scanner.AtEnd)
                return false;

            return TryCreate(value, unit, out length);
        }

        public static bool TryCreate(float value, ReadOnlySpan<char> unit, out SvgLength length)
        {
            length = Zero;

            float? factor = unit.Length == 0 ? 1
                : unit.Equals("px", StringComparison.OrdinalIgnoreCase) ? 1
                : unit.Equals("pt", StringComparison.OrdinalIgnoreCase) ? 96f / 72
                : unit.Equals("pc", StringComparison.OrdinalIgnoreCase) ? 16
                : unit.Equals("in", StringComparison.OrdinalIgnoreCase) ? 96
                : unit.Equals("cm", StringComparison.OrdinalIgnoreCase) ? 96 / 2.54f
                : unit.Equals("mm", StringComparison.OrdinalIgnoreCase) ? 96 / 25.4f
                : unit.Equals("q", StringComparison.OrdinalIgnoreCase) ? 96 / 101.6f
                : null;

            if (factor is { } f)
            {
                length = new SvgLength(value * f);
                return float.IsFinite(length.Value);
            }

            if (unit is "%")
                length = new SvgLength(value, SvgLengthUnit.Percent);
            else if (unit.Equals("em", StringComparison.OrdinalIgnoreCase) || unit.Equals("rem", StringComparison.OrdinalIgnoreCase))
                length = new SvgLength(value, SvgLengthUnit.Em);
            else if (unit.Equals("ex", StringComparison.OrdinalIgnoreCase))
                length = new SvgLength(value, SvgLengthUnit.Ex);
            else
                return false;

            return true;
        }

        /// <summary>The length in user units: a percentage of <paramref name="reference"/>, em and ex of the font size.</summary>
        public float Resolve(float reference, float fontSize) => Unit switch
        {
            SvgLengthUnit.Percent => Value / 100 * reference,
            SvgLengthUnit.Em => Value * fontSize,
            SvgLengthUnit.Ex => Value * fontSize / 2,
            _ => Value,
        };
    }

    /// <summary><c>preserveAspectRatio</c> (SVG 1.1 section 7.8): the alignment and whether the viewBox meets or slices the viewport.</summary>
    internal readonly record struct SvgAspectRatio(int AlignX, int AlignY, bool None, bool Slice)
    {
        /// <summary>The default <c>xMidYMid meet</c>.</summary>
        public static readonly SvgAspectRatio Default = new(1, 1, false, false);

        public static SvgAspectRatio Parse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Default;

            var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var index = 0;

            if (parts.Length > 0 && parts[0] == "defer")
                index++;

            if (index >= parts.Length)
                return Default;

            var align = parts[index++];
            var slice = index < parts.Length && parts[index] == "slice";

            if (align == "none")
                return new SvgAspectRatio(0, 0, true, false);

            if (align.Length != 8 || !align.StartsWith('x') || align[4] != 'Y')
                return Default;

            var x = Axis(align.AsSpan(1, 3));
            var y = Axis(align.AsSpan(5, 3));

            return x < 0 || y < 0 ? Default : new SvgAspectRatio(x, y, false, slice);

            static int Axis(ReadOnlySpan<char> value) => value switch
            {
                "Min" => 0,
                "Mid" => 1,
                "Max" => 2,
                _ => -1,
            };
        }

        /// <summary>
        /// The transformation of the viewBox to the viewport (SVG 2 section 8.2, "the viewBox to viewport transformation"):
        /// scale per axis (equal for meet and slice), then the alignment inside the viewport.
        /// </summary>
        public SKMatrix ViewBoxTransform(SKRect viewBox, SKRect viewport)
        {
            var scaleX = viewport.Width / viewBox.Width;
            var scaleY = viewport.Height / viewBox.Height;

            if (!None)
            {
                var scale = Slice ? Math.Max(scaleX, scaleY) : Math.Min(scaleX, scaleY);
                scaleX = scaleY = scale;
            }

            var translateX = viewport.Left - viewBox.Left * scaleX;
            var translateY = viewport.Top - viewBox.Top * scaleY;

            translateX += AlignX * (viewport.Width - viewBox.Width * scaleX) / 2;
            translateY += AlignY * (viewport.Height - viewBox.Height * scaleY) / 2;

            return new SKMatrix(scaleX, 0, translateX, 0, scaleY, translateY, 0, 0, 1);
        }
    }

    /// <summary>Parsers of SVG attribute values.</summary>
    internal static class SvgValues
    {
        /// <summary>A list of numbers (viewBox, points, stroke-dasharray without units); null when the list is malformed.</summary>
        public static List<float>? ParseNumbers(string? text)
        {
            var result = new List<float>();
            if (text == null)
                return result;

            var scanner = new SvgScanner(text);

            while (!scanner.AtEnd)
            {
                if (!scanner.TryReadNumber(out var value))
                    return null;

                result.Add(value);
                scanner.SkipSeparator();
            }

            return result;
        }

        /// <summary>The viewBox: four numbers, width and height positive; null otherwise (the attribute is then ignored).</summary>
        public static SKRect? ParseViewBox(string? text)
        {
            if (text == null)
                return null;

            var numbers = ParseNumbers(text);
            if (numbers is not { Count: 4 } || numbers[2] <= 0 || numbers[3] <= 0)
                return null;

            return SKRect.Create(numbers[0], numbers[1], numbers[2], numbers[3]);
        }

        /// <summary>
        /// The <c>points</c> of a polyline or polygon (SVG 1.1 section 9.7.1): pairs of coordinates; an odd last number is
        /// ignored, and reading stops at the first error, keeping the points before it.
        /// </summary>
        public static List<SKPoint> ParsePoints(string? text)
        {
            var result = new List<SKPoint>();
            if (text == null)
                return result;

            var scanner = new SvgScanner(text);

            while (true)
            {
                if (!scanner.TryReadNumber(out var x))
                    break;
                scanner.SkipSeparator();
                if (!scanner.TryReadNumber(out var y))
                    break;
                scanner.SkipSeparator();
                result.Add(new SKPoint(x, y));
            }

            return result;
        }

        /// <summary>A list of lengths (stroke-dasharray): separated by commas and/or whitespace; null when malformed.</summary>
        public static List<SvgLength>? ParseLengths(string text)
        {
            var result = new List<SvgLength>();
            var scanner = new SvgScanner(text);

            while (!scanner.AtEnd)
            {
                if (!scanner.TryReadNumber(out var value))
                    return null;

                if (!SvgLength.TryCreate(value, scanner.ReadUnit(), out var length))
                    return null;

                result.Add(length);
                scanner.SkipSeparator();
            }

            return result;
        }

        /// <summary>
        /// A transform list (SVG 1.1 section 7.6): <c>matrix</c>, <c>translate</c>, <c>scale</c>, <c>rotate</c> (with an
        /// optional centre), <c>skewX</c>, <c>skewY</c>, applied from right to left. Null when the list is malformed (the
        /// attribute is then ignored, as an invalid value).
        /// </summary>
        public static SKMatrix? ParseTransform(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            var result = SKMatrix.Identity;
            var scanner = new SvgScanner(text);
            Span<float> args = stackalloc float[6];

            while (!scanner.AtEnd)
            {
                var name = scanner.ReadIdentifier();
                if (name.IsEmpty || scanner.Peek() != '(')
                    return null;

                var nameText = name.ToString();
                scanner.Advance();

                var count = 0;
                while (scanner.Peek() != ')')
                {
                    if (count == 6 || !scanner.TryReadNumber(out args[count]))
                        return null;

                    count++;
                    scanner.SkipSeparator();
                }

                scanner.Advance();
                scanner.SkipSeparator();

                SKMatrix matrix;
                switch (nameText)
                {
                    case "matrix" when count == 6:
                        matrix = new SKMatrix(args[0], args[2], args[4], args[1], args[3], args[5], 0, 0, 1);
                        break;
                    case "translate" when count is 1 or 2:
                        matrix = SKMatrix.CreateTranslation(args[0], count == 2 ? args[1] : 0);
                        break;
                    case "scale" when count is 1 or 2:
                        matrix = SKMatrix.CreateScale(args[0], count == 2 ? args[1] : args[0]);
                        break;
                    case "rotate" when count is 1:
                        matrix = SKMatrix.CreateRotationDegrees(args[0]);
                        break;
                    case "rotate" when count is 3:
                        matrix = SKMatrix.CreateRotationDegrees(args[0], args[1], args[2]);
                        break;
                    case "skewX" when count == 1:
                        matrix = SKMatrix.CreateSkew((float)Math.Tan(args[0] * Math.PI / 180), 0);
                        break;
                    case "skewY" when count == 1:
                        matrix = SKMatrix.CreateSkew(0, (float)Math.Tan(args[0] * Math.PI / 180));
                        break;
                    default:
                        return null;
                }

                result = result.PreConcat(matrix);
            }

            return result;
        }

        /// <summary>
        /// Path data (SVG 1.1 section 8.3, SVG 2 section 9.3): every command in absolute and relative form (M, L, H, V, C, S,
        /// Q, T, A, Z), implicit repetitions, the reflected control points of S and T. As the specification asks, a path
        /// with an error is drawn up to the last complete command before it. Returns the number of segments added.
        /// </summary>
        public static int AppendPathData(VectorPath path, string? data, int maxSegments)
        {
            if (string.IsNullOrEmpty(data))
                return 0;

            var scanner = new SvgScanner(data);
            var command = '\0';
            var current = new SKPoint();
            var subpathStart = new SKPoint();
            SKPoint? lastCubicControl = null;
            SKPoint? lastQuadControl = null;
            var segments = 0;
            var started = false;
            var a = new float[7];

            while (!scanner.AtEnd)
            {
                if (segments >= maxSegments)
                    throw new SvgLimitException($"The SVG has more than {SvgCompiler.MaxPathSegments} path segments.");

                var next = scanner.Peek();

                if (char.IsAsciiLetter(next))
                {
                    command = next;
                    scanner.Advance();
                }
                else if (command == '\0')
                {
                    break;
                }
                else if (command is 'M')
                {
                    command = 'L';
                }
                else if (command is 'm')
                {
                    command = 'l';
                }
                else if (command is 'Z' or 'z')
                {
                    // numbers after a close path are an error
                    break;
                }

                // the first command must be a move
                if (!started && command is not ('M' or 'm'))
                    break;

                var relative = char.IsAsciiLetterLower(command);
                var origin = relative ? current : default;

                switch (char.ToUpperInvariant(command))
                {
                    case 'M':
                        if (!Read(ref scanner, a, 2))
                            return segments;
                        current = new SKPoint(origin.X + a[0], origin.Y + a[1]);
                        path.MoveTo(current.X, current.Y);
                        subpathStart = current;
                        started = true;
                        lastCubicControl = lastQuadControl = null;
                        break;

                    case 'L':
                        if (!Read(ref scanner, a, 2))
                            return segments;
                        current = new SKPoint(origin.X + a[0], origin.Y + a[1]);
                        path.LineTo(current.X, current.Y);
                        lastCubicControl = lastQuadControl = null;
                        break;

                    case 'H':
                        if (!Read(ref scanner, a, 1))
                            return segments;
                        current = new SKPoint(origin.X + a[0], current.Y);
                        path.LineTo(current.X, current.Y);
                        lastCubicControl = lastQuadControl = null;
                        break;

                    case 'V':
                        if (!Read(ref scanner, a, 1))
                            return segments;
                        current = new SKPoint(current.X, (relative ? origin.Y : 0) + a[0]);
                        path.LineTo(current.X, current.Y);
                        lastCubicControl = lastQuadControl = null;
                        break;

                    case 'C':
                    {
                        if (!Read(ref scanner, a, 6))
                            return segments;
                        var c1 = new SKPoint(origin.X + a[0], origin.Y + a[1]);
                        var c2 = new SKPoint(origin.X + a[2], origin.Y + a[3]);
                        current = new SKPoint(origin.X + a[4], origin.Y + a[5]);
                        path.CubicTo(c1.X, c1.Y, c2.X, c2.Y, current.X, current.Y);
                        lastCubicControl = c2;
                        lastQuadControl = null;
                        break;
                    }

                    case 'S':
                    {
                        if (!Read(ref scanner, a, 4))
                            return segments;
                        var c1 = lastCubicControl is { } previous ? new SKPoint(2 * current.X - previous.X, 2 * current.Y - previous.Y) : current;
                        var c2 = new SKPoint(origin.X + a[0], origin.Y + a[1]);
                        current = new SKPoint(origin.X + a[2], origin.Y + a[3]);
                        path.CubicTo(c1.X, c1.Y, c2.X, c2.Y, current.X, current.Y);
                        lastCubicControl = c2;
                        lastQuadControl = null;
                        break;
                    }

                    case 'Q':
                    {
                        if (!Read(ref scanner, a, 4))
                            return segments;
                        var c = new SKPoint(origin.X + a[0], origin.Y + a[1]);
                        current = new SKPoint(origin.X + a[2], origin.Y + a[3]);
                        path.QuadTo(c.X, c.Y, current.X, current.Y);
                        lastQuadControl = c;
                        lastCubicControl = null;
                        break;
                    }

                    case 'T':
                    {
                        if (!Read(ref scanner, a, 2))
                            return segments;
                        var c = lastQuadControl is { } previous ? new SKPoint(2 * current.X - previous.X, 2 * current.Y - previous.Y) : current;
                        current = new SKPoint(origin.X + a[0], origin.Y + a[1]);
                        path.QuadTo(c.X, c.Y, current.X, current.Y);
                        lastQuadControl = c;
                        lastCubicControl = null;
                        break;
                    }

                    case 'A':
                    {
                        if (!scanner.TryReadNumber(out a[0]))
                            return segments;
                        scanner.SkipSeparator();
                        if (!scanner.TryReadNumber(out a[1]))
                            return segments;
                        scanner.SkipSeparator();
                        if (!scanner.TryReadNumber(out a[2]))
                            return segments;
                        scanner.SkipSeparator();
                        if (!scanner.TryReadFlag(out var largeArc))
                            return segments;
                        scanner.SkipSeparator();
                        if (!scanner.TryReadFlag(out var sweep))
                            return segments;
                        scanner.SkipSeparator();
                        if (!scanner.TryReadNumber(out a[3]))
                            return segments;
                        scanner.SkipSeparator();
                        if (!scanner.TryReadNumber(out a[4]))
                            return segments;
                        scanner.SkipSeparator();

                        current = new SKPoint(origin.X + a[3], origin.Y + a[4]);
                        path.ArcTo(a[0], a[1], a[2], largeArc, sweep, current.X, current.Y);
                        lastCubicControl = lastQuadControl = null;
                        break;
                    }

                    case 'Z':
                        path.Close();
                        current = subpathStart;
                        lastCubicControl = lastQuadControl = null;
                        scanner.SkipSeparator();
                        break;

                    default:
                        return segments;
                }

                segments++;
            }

            return segments;

            static bool Read(ref SvgScanner scanner, float[] values, int count)
            {
                for (var i = 0; i < count; i++)
                {
                    if (!scanner.TryReadNumber(out values[i]))
                        return false;
                    scanner.SkipSeparator();
                }

                return true;
            }
        }
    }

    /// <summary>A limit that protects the process from a hostile or broken SVG was exceeded.</summary>
    internal sealed class SvgLimitException(string message) : Exception(message);
}
