using System;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Content
{
    /// <summary>
    /// Builds the content stream of one page (ISO 32000-1 sections 8 and 9): filled paths, images, colours, graphics state
    /// parameter dictionaries and text with glyph positioning. It tracks the graphics and text state it has set, so a
    /// colour, font or alpha is written only when it changes. All coordinates are final page coordinates (PDF space, origin
    /// bottom-left): the canvas folds its transformation into them, so the stream needs no <c>cm</c> except for images.
    /// </summary>
    internal sealed class ContentStreamBuilder
    {
        /// <summary>Decimal places of coordinates (1/1000 pt).</summary>
        public const int CoordinateDecimals = 3;

        /// <summary>Decimal places of the linear part of matrices (rotation, scale, skew).</summary>
        public const int MatrixDecimals = 6;

        /// <summary>Decimal places of glyph adjustments in TJ (thousandths of text space units).</summary>
        public const int AdjustmentDecimals = 2;

        private readonly PdfByteBuffer _buffer = new(64 * 1024);

        private const uint NoColor = uint.MaxValue;

        private uint _fillColor;
        private uint _strokeColor;
        private byte[]? _graphicsState;
        private byte[]? _font;
        private double _fontSize;
        private double _horizontalScaling;
        private int _renderMode;
        private double _lineWidth;
        private bool _inText;
        private bool _inGlyphArray;
        private bool _inHexString;

        public ContentStreamBuilder()
        {
            Reset();
        }

        public ReadOnlySpan<byte> Data => _buffer.Span;

        public int Length => _buffer.Length;

        /// <summary>Starts a new page: empty stream, the initial graphics state of section 8.4.1 (black, opaque, no font).</summary>
        public void Reset()
        {
            _buffer.Clear();
            // no colour counts as set: the first rg/RG of a page is always written, so colours are DeviceRGB and never the
            // implicit DeviceGray black of the initial graphics state (which PDF/A refuses without an output intent)
            _fillColor = NoColor;
            _strokeColor = NoColor;
            _graphicsState = null;
            _font = null;
            _fontSize = double.NaN;
            _horizontalScaling = 100;
            _renderMode = 0;
            _lineWidth = 1;
            _inText = false;
            _inGlyphArray = false;
            _inHexString = false;
        }

        #region Graphics state

        /// <summary>Sets the non-stroking DeviceRGB colour (<c>rg</c>); 0xRRGGBB.</summary>
        public void SetFillColor(uint rgb)
        {
            if (rgb == _fillColor)
                return;

            _fillColor = rgb;
            AppendRgb(rgb).Append(" rg\n");
        }

        /// <summary>Sets the stroking DeviceRGB colour (<c>RG</c>); 0xRRGGBB.</summary>
        public void SetStrokeColor(uint rgb)
        {
            if (rgb == _strokeColor)
                return;

            _strokeColor = rgb;
            AppendRgb(rgb).Append(" RG\n");
        }

        private PdfByteBuffer AppendRgb(uint rgb)
        {
            // three decimals keep every 8-bit component exact: round(v / 255, 3) * 255 is within 0.13 of v
            return _buffer
                .AppendReal(((rgb >> 16) & 0xFF) / 255.0, 3).Space()
                .AppendReal(((rgb >> 8) & 0xFF) / 255.0, 3).Space()
                .AppendReal((rgb & 0xFF) / 255.0, 3);
        }

        /// <summary>Applies a graphics state parameter dictionary (<c>/Name gs</c>) unless it is the current one.</summary>
        public void SetGraphicsState(byte[] resourceName)
        {
            if (ReferenceEquals(_graphicsState, resourceName))
                return;

            _graphicsState = resourceName;
            _buffer.Append((byte)'/').Append(resourceName).Append(" gs\n");
        }

        public void SetLineWidth(double width)
        {
            if (width == _lineWidth)
                return;

            _lineWidth = width;
            _buffer.AppendReal(width, CoordinateDecimals).Append(" w\n");
        }

        #endregion

        #region Paths and images

        /// <summary>Fills an axis-aligned rectangle given by two opposite corners in page coordinates (<c>re f</c>).</summary>
        public void FillRectangle(double x1, double y1, double x2, double y2)
        {
            var left = Math.Min(x1, x2);
            var bottom = Math.Min(y1, y2);

            _buffer
                .AppendReal(left, CoordinateDecimals).Space()
                .AppendReal(bottom, CoordinateDecimals).Space()
                .AppendReal(Math.Max(x1, x2) - left, CoordinateDecimals).Space()
                .AppendReal(Math.Max(y1, y2) - bottom, CoordinateDecimals)
                .Append(" re f\n");
        }

        /// <summary>
        /// Strokes an axis-aligned rectangle given by two opposite corners in page coordinates (<c>re S</c>) with the current
        /// line width; the default miter join gives square corners.
        /// </summary>
        public void StrokeRectangle(double x1, double y1, double x2, double y2)
        {
            var left = Math.Min(x1, x2);
            var bottom = Math.Min(y1, y2);

            _buffer
                .AppendReal(left, CoordinateDecimals).Space()
                .AppendReal(bottom, CoordinateDecimals).Space()
                .AppendReal(Math.Max(x1, x2) - left, CoordinateDecimals).Space()
                .AppendReal(Math.Max(y1, y2) - bottom, CoordinateDecimals)
                .Append(" re S\n");
        }

        /// <summary>Strokes the closed quadrilateral of four page points in order (a rotated rectangle).</summary>
        public void StrokeQuadrilateral((double X, double Y) p1, (double X, double Y) p2, (double X, double Y) p3, (double X, double Y) p4)
        {
            AppendPoint(p1).Append(" m ");
            AppendPoint(p2).Append(" l ");
            AppendPoint(p3).Append(" l ");
            AppendPoint(p4).Append(" l s\n");
        }

        /// <summary>Fills the quadrilateral of four page points in order (a rotated or skewed rectangle).</summary>
        public void FillQuadrilateral((double X, double Y) p1, (double X, double Y) p2, (double X, double Y) p3, (double X, double Y) p4)
        {
            AppendPoint(p1).Append(" m ");
            AppendPoint(p2).Append(" l ");
            AppendPoint(p3).Append(" l ");
            AppendPoint(p4).Append(" l h f\n");
        }

        private PdfByteBuffer AppendPoint((double X, double Y) point) => _buffer
            .AppendReal(point.X, CoordinateDecimals).Space()
            .AppendReal(point.Y, CoordinateDecimals);

        /// <summary>Paints an image XObject through the given image matrix (unit square → page): <c>q … cm /Name Do Q</c>.</summary>
        public void DrawXObject(byte[] resourceName, PdfMatrix matrix)
        {
            _buffer.Append("q ");
            AppendMatrix(matrix).Append(" cm /").Append(resourceName).Append(" Do Q\n");
        }

        private PdfByteBuffer AppendMatrix(PdfMatrix matrix) => _buffer
            .AppendReal(matrix.A, MatrixDecimals).Space()
            .AppendReal(matrix.B, MatrixDecimals).Space()
            .AppendReal(matrix.C, MatrixDecimals).Space()
            .AppendReal(matrix.D, MatrixDecimals).Space()
            .AppendReal(matrix.E, CoordinateDecimals).Space()
            .AppendReal(matrix.F, CoordinateDecimals);

        #endregion

        #region Text

        public void BeginText()
        {
            if (_inText)
                throw new InvalidOperationException("A text object is already open.");

            _inText = true;
            _buffer.Append("BT\n");
        }

        public void EndText()
        {
            EndGlyphs();
            _inText = false;
            _buffer.Append("ET\n");
        }

        /// <summary>Selects a font resource and size (<c>Tf</c>); text state persists between text objects (9.3.1).</summary>
        public void SetFont(byte[] resourceName, double size)
        {
            if (ReferenceEquals(_font, resourceName) && size == _fontSize)
                return;

            EndGlyphs();
            _font = resourceName;
            _fontSize = size;
            _buffer.Append((byte)'/').Append(resourceName).Space().AppendReal(size, 4).Append(" Tf\n");
        }

        /// <summary>Horizontal scaling in percent (<c>Tz</c>), from <c>SKFont.ScaleX</c>.</summary>
        public void SetHorizontalScaling(double percent)
        {
            if (percent == _horizontalScaling)
                return;

            EndGlyphs();
            _horizontalScaling = percent;
            _buffer.AppendReal(percent, 4).Append(" Tz\n");
        }

        /// <summary>Text rendering mode (<c>Tr</c>): 0 fill, 2 fill and stroke (fake bold).</summary>
        public void SetTextRenderMode(int mode)
        {
            if (mode == _renderMode)
                return;

            EndGlyphs();
            _renderMode = mode;
            _buffer.AppendInteger(mode).Append(" Tr\n");
        }

        /// <summary>Sets the text matrix and the text line matrix (<c>Tm</c>).</summary>
        public void SetTextMatrix(PdfMatrix matrix)
        {
            EndGlyphs();
            AppendMatrix(matrix).Append(" Tm\n");
        }

        /// <summary>Adds a glyph (two-byte code = glyph ID) to the current <c>TJ</c> array, opening it when needed.</summary>
        public void ShowGlyph(ushort glyph)
        {
            if (!_inGlyphArray)
            {
                _buffer.Append((byte)'[');
                _inGlyphArray = true;
            }

            if (!_inHexString)
            {
                _buffer.Append((byte)'<');
                _inHexString = true;
            }

            _buffer.AppendHex(glyph);
        }

        /// <summary>
        /// Adds a position adjustment to the current <c>TJ</c> array, in thousandths of a text space unit (9.4.3): a positive
        /// value moves the next glyph to the left.
        /// </summary>
        public void Adjust(double thousandths)
        {
            if (!_inGlyphArray)
            {
                _buffer.Append((byte)'[');
                _inGlyphArray = true;
            }

            if (_inHexString)
            {
                _buffer.Append((byte)'>');
                _inHexString = false;
            }
            else
            {
                _buffer.Space();
            }

            _buffer.AppendReal(thousandths, AdjustmentDecimals);
        }

        /// <summary>Closes the current <c>TJ</c> array, if any.</summary>
        public void EndGlyphs()
        {
            if (!_inGlyphArray)
                return;

            if (_inHexString)
            {
                _buffer.Append((byte)'>');
                _inHexString = false;
            }

            _buffer.Append("]TJ\n");
            _inGlyphArray = false;
        }

        #endregion

        #region Marked content

        /// <summary>
        /// Begins a marked-content sequence of a structure element (ISO 32000-1 sections 14.6 and 14.7.4.2):
        /// <c>/Tag &lt;&lt;/MCID n&gt;&gt; BDC</c>. Only between text objects.
        /// </summary>
        public void BeginMarkedContent(byte[] tag, int mcid)
        {
            EnsureOutsideText();
            _buffer.Append((byte)'/').Append(tag).Append(" <</MCID ").AppendInteger(mcid).Append(">> BDC\n");
        }

        /// <summary>Begins an artifact (section 14.8.2.2): <c>/Artifact BMC</c>, or with a property list of its type.</summary>
        public void BeginArtifact(Tagging.ArtifactKind kind)
        {
            EnsureOutsideText();
            _buffer.Append(kind switch
            {
                Tagging.ArtifactKind.PageHeader => "/Artifact <</Type /Pagination /Subtype /Header>> BDC\n",
                Tagging.ArtifactKind.PageFooter => "/Artifact <</Type /Pagination /Subtype /Footer>> BDC\n",
                Tagging.ArtifactKind.Pagination => "/Artifact <</Type /Pagination>> BDC\n",
                _ => "/Artifact BMC\n"
            });
        }

        public void EndMarkedContent()
        {
            EnsureOutsideText();
            _buffer.Append("EMC\n");
        }

        private void EnsureOutsideText()
        {
            if (_inText)
                throw new InvalidOperationException("A marked-content sequence cannot begin or end inside a text object.");
        }

        #endregion
    }
}
