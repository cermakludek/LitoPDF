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
        private int _lineCap;
        private int _lineJoin;
        private double _miterLimit;
        private double[]? _dash;
        private double _dashPhase;
        private bool _inText;

        // the tracked state saved by q and restored by Q (section 8.4.2: the text state parameters belong to the graphics state)
        private readonly System.Collections.Generic.Stack<TrackedState> _saved = new();

        private readonly record struct TrackedState(uint FillColor, uint StrokeColor, byte[]? GraphicsState, byte[]? Font,
            double FontSize, double HorizontalScaling, int RenderMode, double LineWidth, int LineCap, int LineJoin,
            double MiterLimit, double[]? Dash, double DashPhase);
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
            _lineCap = 0;
            _lineJoin = 0;
            _miterLimit = 10;
            _dash = null;
            _dashPhase = 0;
            _saved.Clear();
            _inText = false;
            _inGlyphArray = false;
            _inHexString = false;
        }

        /// <summary>
        /// Starts the content stream of a form XObject painted from another stream (a transparency group of
        /// <c>ICanvas.SaveLayer</c>): the form inherits the graphics and text state in effect at its <c>Do</c> (ISO 32000-1
        /// section 8.10.1), which this builder does not know, so every parameter counts as unknown and is written at its first
        /// use. Alpha constant, soft mask and blend mode start at their initial values in a transparency group (11.6.6), so the
        /// graphics state dictionary needs nothing.
        /// </summary>
        public void ResetForForm()
        {
            Reset();
            _fontSize = double.NaN;
            _horizontalScaling = double.NaN;
            _renderMode = -1;
            _lineWidth = double.NaN;
            _lineCap = -1;
            _lineJoin = -1;
            _miterLimit = double.NaN;
            _dashPhase = double.NaN;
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

        /// <summary>Line cap style (<c>J</c>, table 54): 0 butt, 1 round, 2 projecting square.</summary>
        public void SetLineCap(int cap)
        {
            if (cap == _lineCap)
                return;

            _lineCap = cap;
            _buffer.AppendInteger(cap).Append(" J\n");
        }

        /// <summary>Line join style (<c>j</c>, table 55): 0 miter, 1 round, 2 bevel.</summary>
        public void SetLineJoin(int join)
        {
            if (join == _lineJoin)
                return;

            _lineJoin = join;
            _buffer.AppendInteger(join).Append(" j\n");
        }

        /// <summary>Miter limit (<c>M</c>, section 8.4.3.5); the initial value is 10.</summary>
        public void SetMiterLimit(double limit)
        {
            if (limit == _miterLimit)
                return;

            _miterLimit = limit;
            _buffer.AppendReal(limit, 4).Append(" M\n");
        }

        /// <summary>Dash pattern (<c>d</c>, section 8.4.3.6) in page units; null or empty is a solid line (<c>[] 0 d</c>).</summary>
        public void SetDash(double[]? lengths, double phase)
        {
            if (lengths is { Length: 0 })
                lengths = null;

            if (lengths == null)
                phase = 0;

            if (phase == _dashPhase && (lengths == null ? _dash == null : _dash != null && lengths.AsSpan().SequenceEqual(_dash)))
                return;

            _dash = lengths;
            _dashPhase = phase;
            _buffer.Append((byte)'[');

            if (lengths != null)
            {
                for (var i = 0; i < lengths.Length; i++)
                {
                    if (i > 0)
                        _buffer.Space();
                    _buffer.AppendReal(lengths[i], CoordinateDecimals);
                }
            }

            _buffer.Append("] ").AppendReal(phase, CoordinateDecimals).Append(" d\n");
        }

        /// <summary>
        /// Saves the graphics state (<c>q</c>) together with the state this builder tracks, so that after <see cref="RestoreState"/>
        /// (<c>Q</c>) a colour, line width or graphics state dictionary is again written only when it differs from the restored one.
        /// </summary>
        public void SaveState()
        {
            EnsureOutsideText();
            _saved.Push(new TrackedState(_fillColor, _strokeColor, _graphicsState, _font, _fontSize, _horizontalScaling,
                _renderMode, _lineWidth, _lineCap, _lineJoin, _miterLimit, _dash, _dashPhase));
            _buffer.Append("q\n");
        }

        /// <summary>Restores the graphics state of the matching <see cref="SaveState"/> (<c>Q</c>).</summary>
        public void RestoreState()
        {
            EnsureOutsideText();

            if (_saved.Count == 0)
                throw new InvalidOperationException("Q without a matching q.");

            var state = _saved.Pop();
            _fillColor = state.FillColor;
            _strokeColor = state.StrokeColor;
            _graphicsState = state.GraphicsState;
            _font = state.Font;
            _fontSize = state.FontSize;
            _horizontalScaling = state.HorizontalScaling;
            _renderMode = state.RenderMode;
            _lineWidth = state.LineWidth;
            _lineCap = state.LineCap;
            _lineJoin = state.LineJoin;
            _miterLimit = state.MiterLimit;
            _dash = state.Dash;
            _dashPhase = state.DashPhase;
            _buffer.Append("Q\n");
        }

        /// <summary>The number of open <see cref="SaveState"/> calls.</summary>
        public int SavedStates => _saved.Count;

        /// <summary>Concatenates a matrix to the current transformation (<c>cm</c>); only inside a saved state.</summary>
        public void ConcatMatrix(PdfMatrix matrix)
        {
            AppendMatrix(matrix).Append(" cm\n");
        }

        /// <summary>Selects a shading pattern as the non-stroking colour (<c>/Pattern cs /Name scn</c>, section 8.7.3.3).</summary>
        public void SetFillPattern(byte[] resourceName)
        {
            _fillColor = NoColor;
            _buffer.Append("/Pattern cs /").Append(resourceName).Append(" scn\n");
        }

        /// <summary>Selects a shading pattern as the stroking colour (<c>/Pattern CS /Name SCN</c>).</summary>
        public void SetStrokePattern(byte[] resourceName)
        {
            _strokeColor = NoColor;
            _buffer.Append("/Pattern CS /").Append(resourceName).Append(" SCN\n");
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

        /// <summary>
        /// Writes the segments of a path (section 8.5.2: <c>m</c>, <c>l</c>, <c>c</c>, <c>h</c>), every point mapped through
        /// <paramref name="matrix"/>; a painting operator must follow.
        /// </summary>
        public void AppendPath(Drawing.Vector.VectorPath path, PdfMatrix matrix)
        {
            var points = path.Points;
            var index = 0;

            foreach (var verb in path.Verbs)
            {
                switch (verb)
                {
                    case Drawing.Vector.PathVerb.Move:
                        AppendPoint(Map(index++)).Append(" m\n");
                        break;
                    case Drawing.Vector.PathVerb.Line:
                        AppendPoint(Map(index++)).Append(" l\n");
                        break;
                    case Drawing.Vector.PathVerb.Cubic:
                        AppendPoint(Map(index)).Space();
                        AppendPoint(Map(index + 1)).Space();
                        AppendPoint(Map(index + 2)).Append(" c\n");
                        index += 3;
                        break;
                    case Drawing.Vector.PathVerb.Close:
                        _buffer.Append("h\n");
                        break;
                }
            }

            (double X, double Y) Map(int i) => matrix.Transform(points[i].X, points[i].Y);
        }

        /// <summary>Fills the current path (<c>f</c>, or <c>f*</c> by the even-odd rule).</summary>
        public void FillPath(bool evenOdd) => _buffer.Append(evenOdd ? "f*\n" : "f\n");

        /// <summary>Strokes the current path (<c>S</c>).</summary>
        public void StrokePath() => _buffer.Append("S\n");

        /// <summary>Intersects the clip with the current path and ends it without painting (<c>W n</c> or <c>W* n</c>).</summary>
        public void ClipPath(bool evenOdd) => _buffer.Append(evenOdd ? "W* n\n" : "W n\n");

        /// <summary>Paints a shading over the current clip (<c>/Name sh</c>, section 8.7.4.2).</summary>
        public void PaintShading(byte[] resourceName) => _buffer.Append((byte)'/').Append(resourceName).Append(" sh\n");

        /// <summary>Paints an image XObject through the given image matrix (unit square → page): <c>q … cm /Name Do Q</c>.</summary>
        public void DrawXObject(byte[] resourceName, PdfMatrix matrix)
        {
            _buffer.Append("q ");
            AppendMatrix(matrix).Append(" cm /").Append(resourceName).Append(" Do Q\n");
        }

        /// <summary>Paints a form XObject in the current space (<c>/Name Do</c>).</summary>
        public void PaintXObject(byte[] resourceName)
        {
            EnsureOutsideText();
            _buffer.Append((byte)'/').Append(resourceName).Append(" Do\n");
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

        /// <summary>
        /// Begins a span with replacement text (ISO 32000-1 section 14.9.4): <c>/Span &lt;&lt;/ActualText &lt;FEFF…&gt;&gt;&gt; BDC</c>,
        /// the text as a UTF-16BE string with byte order mark; text extraction reads it instead of the glyphs inside. Without
        /// an MCID, so it nests inside the marked content of a structure element. Only between text objects; ends with
        /// <see cref="EndMarkedContent"/>.
        /// </summary>
        public void BeginActualText(string text)
        {
            EnsureOutsideText();
            _buffer.Append("/Span <</ActualText <FEFF");

            foreach (var c in text)
                _buffer.AppendHex(c);

            _buffer.Append(">>> BDC\n");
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
