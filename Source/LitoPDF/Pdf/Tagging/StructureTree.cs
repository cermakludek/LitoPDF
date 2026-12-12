using System;
using System.Collections.Generic;
using LitoPDF.Pdf.Content;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Tagging
{
    /// <summary>What a piece of page content is, for marking it (<see cref="StructureTree.MarkContent"/>).</summary>
    internal enum ContentKind : byte
    {
        Text,
        Image,

        /// <summary>A filled shape: a background, border, line, underline. Decoration unless it is part of a figure.</summary>
        Shape,
    }

    /// <summary>The <c>/Scope</c> of a table header cell (ISO 32000-1 section 14.8.5.7, table 349).</summary>
    internal enum HeaderScope : byte
    {
        None,
        Column,
        Row,
    }

    /// <summary>
    /// The logical structure of a tagged PDF (ISO 32000-1 sections 14.6 to 14.8), built while the pages are drawn.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Elements open and close structure scopes in drawing order (<see cref="Begin"/>, <see cref="End"/>). A scope is
    /// identified by a key, normally the layout element itself: when the element continues on the next page (a paragraph,
    /// a table, a cell), the scope with the same key continues the same structure element, so a table over ten pages is
    /// one <c>Table</c>. A structure element is created lazily, when the first content or child element arrives, so
    /// elements that draw nothing leave no empty tags; children are ordered by the arrival of their first content, which
    /// is the logical reading order of the layout. Rows and cells may arrive out of order (row spans, z-index), so the
    /// children of table sections and rows are sorted by their row and column.
    /// </para>
    /// <para>
    /// Content is marked by <see cref="MarkContent"/> before it is written: consecutive content of the same structure
    /// element shares one marked-content sequence (<c>/Tag &lt;&lt;/MCID n&gt;&gt; BDC … EMC</c>), and decoration (shapes
    /// outside figures, everything inside an artifact scope) is enclosed in <c>/Artifact</c> sequences. Sequences never
    /// nest and never cross a text object or a page. Per page the MCIDs map to their structure elements in an array of the
    /// parent tree (<c>/StructParents</c>); every link annotation gets its own parent tree entry (<c>/StructParent</c>)
    /// and an object reference (<c>OBJR</c>) in its <c>Link</c> element. All structure objects go into compressed object
    /// streams (<see cref="PdfFileWriter.WritePackedObject(PdfReference, PdfObject)"/>): a table of thousands of cells
    /// adds tens of thousands of small objects.
    /// </para>
    /// </remarks>
    internal sealed class StructureTree
    {
        private readonly PdfFileWriter _writer;
        private readonly bool _requireAlternativeText;

        private readonly PdfReference _rootReference;
        private readonly Node _document;
        private readonly List<Node> _nodes = [];
        private readonly Dictionary<object, Node> _nodesByKey = new(ReferenceEqualityComparer.Instance);
        private readonly List<PdfReference> _pages = [];

        // the parent tree (section 14.7.4.4): keys in increasing order, each a page's MCID array or an annotation's element
        private readonly List<KeyValuePair<int, PdfReference>> _parentTree = [];
        private int _nextKey;

        // open structure scopes; frame objects are reused, so opening a scope allocates nothing
        private readonly List<Frame> _frames = [];
        private int _depth;

        private readonly List<ArtifactKind> _artifacts = [];

        // requested levels of the headings on the path to the last one, and the type each heading got
        private readonly List<int> _headingPath = [];
        private readonly Dictionary<object, StructureType> _headingTypes = new(ReferenceEqualityComparer.Instance);

        // the page being drawn, and the content stream marked now: the page's, or a form XObject's painted on it
        // (BeginStream); each stream numbers its MCIDs from 0 and has its own parent tree entry
        private int _pageIndex = -1;
        private List<Node> _pageMcids = [];
        private PdfReference? _stream;
        private Sequence _open;
        private ArtifactKind _openArtifact;
        private Node? _openNode;
        private readonly List<StreamContext> _outerStreams = [];

        public StructureTree(PdfFileWriter writer, bool requireAlternativeText)
        {
            _writer = writer;
            _requireAlternativeText = requireAlternativeText;

            _rootReference = writer.Reserve();
            _document = new Node(StructureType.Document, null, writer.Reserve());
            _nodes.Add(_document);

            _frames.Add(new Frame { Type = StructureType.Document, Node = _document });
            _depth = 1;
        }

        /// <summary>Whether content drawn now is an artifact (inside a page header, a decorative element …).</summary>
        public bool InArtifact => _artifacts.Count > 0;

        /// <summary>PDF/UA: every image needs an alternative text and every form field an accessible name (<c>/TU</c>).</summary>
        public bool RequiresAlternativeText => _requireAlternativeText;

        #region Structure scopes

        /// <summary>
        /// Opens a structure scope of <paramref name="type"/> identified by <paramref name="key"/>. Returns false when the
        /// scope adds no element — inside an artifact, inside a figure (whose content is the figure), or a paragraph inside
        /// an element that holds its text itself — and then <see cref="End"/> must not be called.
        /// </summary>
        /// <param name="key">Identifies the structure element across pages, normally the layout element.</param>
        /// <param name="type">The standard structure type.</param>
        /// <param name="scope">The scope of a table header cell.</param>
        /// <param name="rowSpan">Rows spanned by a table cell.</param>
        /// <param name="columnSpan">Columns spanned by a table cell.</param>
        /// <param name="text">The alternative text of a figure (<c>/Alt</c>), the description of a link (its annotation's <c>/Contents</c>).</param>
        /// <param name="order">Sort position among its siblings when the parent sorts its children (row of a table row, column of a cell).</param>
        public bool Begin(object key, StructureType type, string? text = null, int order = 0,
            HeaderScope scope = HeaderScope.None, int rowSpan = 1, int columnSpan = 1)
        {
            if (_artifacts.Count > 0)
                return false;

            var parent = _frames[_depth - 1].Type;

            if (parent == StructureType.Figure)
                return false;

            if (type == StructureType.P && parent.HoldsText())
                return false;

            if (type == StructureType.Figure && text == null && _requireAlternativeText)
            {
                throw new InvalidOperationException(
                    "PDF/UA requires an alternative text for every image and figure. Describe it with " +
                    ".AlternativeText(\"…\") or exclude it from the content with .Decorative().");
            }

            if (type is >= StructureType.H1 and <= StructureType.H6)
                type = HeadingType(key, type);

            if (_depth == _frames.Count)
                _frames.Add(new Frame());

            var frame = _frames[_depth++];
            frame.Key = key;
            frame.Type = type;
            frame.Text = text;
            frame.Order = order;
            frame.Scope = scope;
            frame.RowSpan = rowSpan;
            frame.ColumnSpan = columnSpan;
            frame.Node = null;
            return true;
        }

        /// <summary>
        /// The structure type of a heading: its level in the heading hierarchy, which follows the same rule as the outline
        /// (a heading nests under the nearest preceding heading of a lower requested level). A document whose levels skip
        /// (a level-3 heading right under a level-1 heading) or that starts below level 1 thus gets H1 first and no skipped
        /// level, as PDF/UA-1 section 7.4.2 requires for numbered headings; consistent levels are kept as they are.
        /// </summary>
        private StructureType HeadingType(object key, StructureType requested)
        {
            if (_headingTypes.TryGetValue(key, out var known))
                return known;

            var level = requested - StructureType.H1 + 1;

            while (_headingPath.Count > 0 && _headingPath[^1] >= level)
                _headingPath.RemoveAt(_headingPath.Count - 1);

            _headingPath.Add(level);
            var type = (StructureType)((int)StructureType.H1 + _headingPath.Count - 1);
            _headingTypes.Add(key, type);
            return type;
        }

        public void End()
        {
            if (_depth <= 1)
                throw new InvalidOperationException("There is no structure scope to end.");

            var frame = _frames[--_depth];
            frame.Key = null;
            frame.Node = null;
            frame.Text = null;
        }

        /// <summary>
        /// Makes sure the innermost open scope has its structure element even when no content is drawn in it, so an empty
        /// table cell still gives a TD and its row keeps its column count (PDF/UA-1 rule 7.2-43).
        /// </summary>
        public void Ensure()
        {
            if (_artifacts.Count == 0)
                Materialize(_depth - 1);
        }

        public void BeginArtifact(ArtifactKind kind) => _artifacts.Add(kind);

        public void EndArtifact()
        {
            if (_artifacts.Count == 0)
                throw new InvalidOperationException("There is no artifact to end.");

            _artifacts.RemoveAt(_artifacts.Count - 1);
        }

        /// <summary>The structure element of an open scope, created (with its ancestors) when it is first needed.</summary>
        private Node Materialize(int index)
        {
            var frame = _frames[index];

            if (frame.Node != null)
                return frame.Node;

            if (_nodesByKey.TryGetValue(frame.Key!, out var existing))
                return frame.Node = existing;

            var parent = ContainerFor(Materialize(index - 1), frame.Type);
            var node = new Node(frame.Type, parent, _writer.Reserve())
            {
                Text = frame.Text,
                Order = frame.Order,
                Scope = frame.Scope,
                RowSpan = frame.RowSpan,
                ColumnSpan = frame.ColumnSpan
            };

            parent.Kids.Add(new Kid(node));
            _nodes.Add(node);
            _nodesByKey.Add(frame.Key!, node);
            return frame.Node = node;
        }

        /// <summary>
        /// A list item contains only its label and body (section 14.8.4.3.3): anything else placed directly in a list item
        /// goes into the item's body, created when first needed.
        /// </summary>
        private Node ContainerFor(Node parent, StructureType child)
        {
            if (parent.Type != StructureType.LI || child is StructureType.Lbl or StructureType.LBody)
                return parent;

            if (parent.ImplicitBody == null)
            {
                parent.ImplicitBody = new Node(StructureType.LBody, parent, _writer.Reserve());
                parent.Kids.Add(new Kid(parent.ImplicitBody));
                _nodes.Add(parent.ImplicitBody);
            }

            return parent.ImplicitBody;
        }

        #endregion

        #region Siblings painted out of their logical order

        // open reorder scopes (z-index); objects are reused
        private readonly List<Reorder> _reorders = [];
        private int _reorderDepth;

        /// <summary>
        /// Begins the painting of siblings in an order other than their logical one (a z-index): each sibling is painted
        /// between <see cref="BeginSlot"/> and <see cref="EndSlot"/> with its logical position, and <see cref="EndReorder"/>
        /// puts what the siblings added to the innermost structure element back into their logical order, so the reading
        /// order does not follow the paint order. Content of different siblings never shares a marked-content sequence.
        /// </summary>
        public void BeginReorder()
        {
            if (_reorderDepth == _reorders.Count)
                _reorders.Add(new Reorder());

            var reorder = _reorders[_reorderDepth++];
            reorder.Ranges.Clear();
            reorder.Active = _artifacts.Count == 0;
            reorder.Frame = _depth - 1;

            // a structure element continued from an earlier page: its kids so far stay where they are
            var frame = _frames[reorder.Frame];
            if (reorder.Active && frame.Node == null && frame.Key != null && _nodesByKey.TryGetValue(frame.Key, out var existing))
                frame.Node = existing;
        }

        /// <summary>Begins the painting of the sibling at <paramref name="logicalIndex"/>.</summary>
        public void BeginSlot(int logicalIndex)
        {
            var reorder = _reorders[_reorderDepth - 1];
            reorder.Slot = logicalIndex;
            reorder.Start = KidCount(reorder);
            _openNode = null;
        }

        public void EndSlot()
        {
            var reorder = _reorders[_reorderDepth - 1];
            reorder.Ranges.Add((reorder.Slot, reorder.Start, KidCount(reorder)));
            _openNode = null;
        }

        public void EndReorder()
        {
            if (_reorderDepth == 0)
                throw new InvalidOperationException("There is no reorder scope to end.");

            var reorder = _reorders[--_reorderDepth];
            var node = _frames[reorder.Frame].Node;
            var ranges = reorder.Ranges;

            if (!reorder.Active || node == null || ranges.Count < 2)
                return;

            // the kids the siblings added are consecutive (each sibling is painted as a whole)
            for (var i = 1; i < ranges.Count; i++)
            {
                if (ranges[i].Start != ranges[i - 1].End)
                    return;
            }

            var first = ranges[0].Start;
            var count = ranges[^1].End - first;

            if (count < 2)
                return;

            var painted = node.Kids.GetRange(first, count);

            // stable insertion sort of the ranges by logical position
            for (var i = 1; i < ranges.Count; i++)
            {
                var current = ranges[i];
                var j = i - 1;

                while (j >= 0 && ranges[j].Slot > current.Slot)
                {
                    ranges[j + 1] = ranges[j];
                    j--;
                }

                ranges[j + 1] = current;
            }

            var index = first;
            foreach (var (_, start, end) in ranges)
            {
                for (var k = start; k < end; k++)
                    node.Kids[index++] = painted[k - first];
            }
        }

        private int KidCount(Reorder reorder) => reorder.Active ? _frames[reorder.Frame].Node?.Kids.Count ?? 0 : 0;

        private sealed class Reorder
        {
            public bool Active;
            public int Frame;
            public int Slot;
            public int Start;
            public readonly List<(int Slot, int Start, int End)> Ranges = [];
        }

        #endregion

        #region Pages and content

        public void BeginPage(int pageIndex, PdfReference page)
        {
            _pageIndex = pageIndex;
            _pages.Add(page);
            _pageMcids.Clear();
            _open = Sequence.None;
            _openNode = null;
        }

        /// <summary>
        /// Encloses the content about to be written in the right marked-content sequence: an artifact, or the structure
        /// element of the innermost scope with a new MCID. Called by the canvas before every drawing operation.
        /// </summary>
        public void MarkContent(ContentStreamBuilder content, ContentKind kind)
        {
            if (_artifacts.Count > 0)
            {
                OpenArtifact(content, _artifacts[^1]);
                return;
            }

            var index = _depth - 1;

            if (kind == ContentKind.Shape && _frames[index].Type != StructureType.Figure)
            {
                OpenArtifact(content, ArtifactKind.Plain);
                return;
            }

            var node = ContainerFor(Materialize(index), StructureType.P);

            if (_open == Sequence.Content && ReferenceEquals(_openNode, node))
                return;

            Close(content);

            var mcid = _pageMcids.Count;
            _pageMcids.Add(node);
            node.Page ??= _pageIndex;
            node.Kids.Add(new Kid(_pageIndex, mcid, _stream));

            content.BeginMarkedContent(StructureTypes.NameBytesOf(node.Type), mcid);
            _open = Sequence.Content;
            _openNode = node;
        }

        private void OpenArtifact(ContentStreamBuilder content, ArtifactKind kind)
        {
            if (_open == Sequence.Artifact && _openArtifact == kind)
                return;

            Close(content);
            content.BeginArtifact(kind);
            _open = Sequence.Artifact;
            _openArtifact = kind;
        }

        /// <summary>
        /// Ends the open marked-content sequence, if any, so that a graphics state operator that follows (<c>q</c>, <c>Q</c>)
        /// stands between sequences: marked content and saved graphics states then nest properly. The next content opens a
        /// new sequence.
        /// </summary>
        public void EndSequence(ContentStreamBuilder content) => Close(content);

        private void Close(ContentStreamBuilder content)
        {
            if (_open == Sequence.None)
                return;

            content.EndMarkedContent();
            _open = Sequence.None;
            _openNode = null;
        }

        /// <summary>
        /// Ends the marked content of the page and writes its parent tree array; returns the page's <c>/StructParents</c>
        /// key, or null when the page has no tagged content (only artifacts).
        /// </summary>
        public int? EndPage(ContentStreamBuilder content)
        {
            Close(content);

            if (_outerStreams.Count > 0)
                throw new InvalidOperationException("A page ends inside the content stream of a form XObject.");

            return WriteMcids();
        }

        private int? WriteMcids()
        {
            if (_pageMcids.Count == 0)
                return null;

            var array = new PdfArray();
            foreach (var node in _pageMcids)
                array.Add(node.Reference);

            var key = _nextKey++;
            _parentTree.Add(new KeyValuePair<int, PdfReference>(key, _writer.WritePackedObject(array)));
            _pageMcids.Clear();
            return key;
        }

        /// <summary>
        /// Continues marking in the content stream of the form XObject <paramref name="form"/>, painted once on the current page
        /// (a transparency group): its marked-content sequences get MCIDs of their own, from 0, referenced by marked-content
        /// reference dictionaries with <c>/Stm</c> (ISO 32000-1 section 14.7.4.3, table 324). The caller has ended the open
        /// sequence of the outer stream (<see cref="EndSequence"/>) before, so the form is painted outside marked content and
        /// its own sequences are the content items.
        /// </summary>
        public void BeginStream(PdfReference form)
        {
            if (_open != Sequence.None)
                throw new InvalidOperationException("A form XObject cannot begin inside a marked-content sequence.");

            _outerStreams.Add(new StreamContext(_pageMcids, _stream));
            _pageMcids = [];
            _stream = form;
        }

        /// <summary>
        /// Ends the content stream of the form begun by <see cref="BeginStream"/>: closes its last sequence and writes its parent
        /// tree array. Returns the form's <c>/StructParents</c> key, or null when it holds no tagged content.
        /// </summary>
        public int? EndStream(ContentStreamBuilder content)
        {
            if (_outerStreams.Count == 0)
                throw new InvalidOperationException("There is no form XObject to end.");

            Close(content);
            var key = WriteMcids();

            var outer = _outerStreams[^1];
            _outerStreams.RemoveAt(_outerStreams.Count - 1);
            (_pageMcids, _stream) = (outer.Mcids, outer.Stream);
            return key;
        }

        /// <summary>
        /// Adds a form field widget to the structure (ISO 32000-1 section 14.8.4.4.3, PDF/UA-1 section 7.18.4): a <c>Form</c>
        /// element of its own in the innermost scope, whose only kid is the widget (an object reference). The field's
        /// <c>/TU</c> is its accessible name; the label next to the field stays ordinary tagged content. Returns the widget's
        /// <c>/StructParent</c> key.
        /// </summary>
        public int AddWidgetAnnotation(PdfReference annotation)
        {
            var parent = ContainerFor(Materialize(_depth - 1), StructureType.Form);
            var form = new Node(StructureType.Form, parent, _writer.Reserve());
            parent.Kids.Add(new Kid(form));
            _nodes.Add(form);

            form.Page = _pageIndex;
            form.Kids.Add(new Kid(annotation, _pageIndex));

            var key = _nextKey++;
            _parentTree.Add(new KeyValuePair<int, PdfReference>(key, form.Reference));
            return key;
        }

        /// <summary>
        /// Adds a link annotation to the structure (section 14.7.4.4 and 14.8.4.4.2): to the <c>Link</c> element of the
        /// innermost scope, or — for a link in an artifact, or outside a link scope — to a <c>Link</c> element of its own.
        /// Returns the annotation's <c>/StructParent</c> key; <paramref name="description"/> is the link's description, if
        /// the scope has one.
        /// </summary>
        public int AddLinkAnnotation(PdfReference annotation, out string? description)
        {
            Node link;
            var top = _frames[_depth - 1];

            if (_artifacts.Count == 0 && top.Type == StructureType.Link)
            {
                link = Materialize(_depth - 1);
                description = link.Text;
            }
            else
            {
                var parent = ContainerFor(Materialize(_depth - 1), StructureType.Link);
                link = new Node(StructureType.Link, parent, _writer.Reserve());
                parent.Kids.Add(new Kid(link));
                _nodes.Add(link);
                description = null;
            }

            link.Page ??= _pageIndex;
            link.Kids.Add(new Kid(annotation, _pageIndex));

            var key = _nextKey++;
            _parentTree.Add(new KeyValuePair<int, PdfReference>(key, link.Reference));
            return key;
        }

        #endregion

        #region Writing

        /// <summary>Writes every structure element, the parent tree and the structure tree root; returns the root.</summary>
        public PdfReference Write()
        {
            foreach (var node in _nodes)
            {
                if (node.Type == StructureType.Table)
                    UnwrapSectionsWithoutBody(node);
            }

            foreach (var node in _nodes)
            {
                // a table section removed by UnwrapSectionsWithoutBody keeps its object number: a null object fills it
                _writer.WritePackedObject(node.Reference, node.Removed ? PdfNull.Instance : BuildElement(node));
            }

            var nums = new PdfArray();
            foreach (var entry in _parentTree)
            {
                nums.Add(new PdfInteger(entry.Key));
                nums.Add(entry.Value);
            }

            var parentTree = _writer.WritePackedObject(new PdfDictionary().Set("Nums", nums));

            _writer.WritePackedObject(_rootReference, new PdfDictionary()
                .SetName("Type", "StructTreeRoot")
                .Set("K", _document.Reference)
                .Set("ParentTree", parentTree)
                .Set("ParentTreeNextKey", new PdfInteger(_nextKey)));

            return _rootReference;
        }

        /// <summary>
        /// A table with header or footer rows but no body rows (an empty export) has no TBody, and a THead or TFoot needs
        /// one (PDF/UA-1 and ISO 32000-1 section 14.8.4.3.4 group rows into all three or none): its rows become rows of
        /// the table directly; header cells stay TH with their scope.
        /// </summary>
        private static void UnwrapSectionsWithoutBody(Node table)
        {
            var hasBody = false;
            var hasSection = false;

            foreach (var kid in table.Kids)
            {
                hasBody |= kid.Node?.Type == StructureType.TBody;
                hasSection |= kid.Node?.Type is StructureType.THead or StructureType.TFoot;
            }

            if (hasBody || !hasSection)
                return;

            var kids = new List<Kid>(table.Kids.Count);

            foreach (var kid in table.Kids)
            {
                if (kid.Node?.Type is not (StructureType.THead or StructureType.TFoot))
                {
                    kids.Add(kid);
                    continue;
                }

                var section = kid.Node;
                if (section.Kids.Count > 1)
                    SortByOrder(section.Kids);

                foreach (var row in section.Kids)
                {
                    if (row.Node != null)
                        row.Node.Parent = table;
                    kids.Add(row);
                }

                section.Removed = true;
            }

            table.Kids.Clear();
            table.Kids.AddRange(kids);
        }

        private PdfDictionary BuildElement(Node node)
        {
            var element = new PdfDictionary()
                .SetName("Type", "StructElem")
                .SetName("S", node.Type.Name())
                .Set("P", node.Parent?.Reference ?? _rootReference);

            if (node.Page is { } page)
                element.Set("Pg", _pages[page]);

            if (node.Type == StructureType.Figure && node.Text != null)
                element.Set("Alt", PdfString.FromText(node.Text));

            if (node.Scope != HeaderScope.None || node.RowSpan > 1 || node.ColumnSpan > 1)
            {
                var attributes = new PdfDictionary().SetName("O", "Table");

                if (node.Scope != HeaderScope.None)
                    attributes.SetName("Scope", node.Scope == HeaderScope.Column ? "Column" : "Row");

                if (node.RowSpan > 1)
                    attributes.Set("RowSpan", new PdfInteger(node.RowSpan));

                if (node.ColumnSpan > 1)
                    attributes.Set("ColSpan", new PdfInteger(node.ColumnSpan));

                element.Set("A", attributes);
            }

            // rows and cells can be drawn out of their logical order (row spans, z-index): sort them by row and column
            if (node.Type is StructureType.THead or StructureType.TBody or StructureType.TFoot or StructureType.TR && node.Kids.Count > 1)
                SortByOrder(node.Kids);

            var kids = new PdfArray();
            foreach (var kid in node.Kids)
                kids.Add(BuildKid(node, kid));

            return element.Set("K", kids);
        }

        private PdfObject BuildKid(Node parent, Kid kid)
        {
            if (kid.Node != null)
                return kid.Node.Reference;

            if (kid.Object != null)
            {
                return new PdfDictionary()
                    .SetName("Type", "OBJR")
                    .Set("Pg", _pages[kid.Page])
                    .Set("Obj", kid.Object);
            }

            // a marked-content reference: the MCID alone on the element's own page, otherwise with its page (14.7.4.2); content
            // of a form XObject names the form's stream (/Stm), and its page as the page it is painted on
            if (kid.Page == parent.Page && kid.Stream == null)
                return new PdfInteger(kid.Mcid);

            return new PdfDictionary()
                .SetName("Type", "MCR")
                .Set("Pg", _pages[kid.Page])
                .Set("Stm", kid.Stream)
                .Set("MCID", new PdfInteger(kid.Mcid));
        }

        private static void SortByOrder(List<Kid> kids)
        {
            // a stable insertion sort: the children are nearly sorted already
            for (var i = 1; i < kids.Count; i++)
            {
                var current = kids[i];
                var order = current.Node?.Order ?? int.MaxValue;
                var j = i - 1;

                while (j >= 0 && (kids[j].Node?.Order ?? int.MaxValue) > order)
                {
                    kids[j + 1] = kids[j];
                    j--;
                }

                kids[j + 1] = current;
            }
        }

        #endregion

        private enum Sequence : byte
        {
            None,
            Content,
            Artifact,
        }

        private sealed class Frame
        {
            public object? Key;
            public StructureType Type;
            public string? Text;
            public int Order;
            public HeaderScope Scope;
            public int RowSpan;
            public int ColumnSpan;
            public Node? Node;
        }

        /// <summary>A structure element (section 14.7.2, table 323).</summary>
        private sealed class Node(StructureType type, Node? parent, PdfReference reference)
        {
            public StructureType Type { get; } = type;
            public Node? Parent { get; set; } = parent;
            public PdfReference Reference { get; } = reference;
            public List<Kid> Kids { get; } = [];

            /// <summary>Index of the page of the first content (<c>/Pg</c>).</summary>
            public int? Page { get; set; }

            public string? Text { get; init; }
            public int Order { get; init; }
            public HeaderScope Scope { get; init; }
            public int RowSpan { get; init; } = 1;
            public int ColumnSpan { get; init; } = 1;
            public Node? ImplicitBody { get; set; }
            public bool Removed { get; set; }
        }

        /// <summary>A child of a structure element: an element, a marked-content reference or an object reference.</summary>
        private readonly struct Kid
        {
            public Kid(Node node)
            {
                Node = node;
                Object = null;
                Page = -1;
                Mcid = -1;
            }

            public Kid(int page, int mcid, PdfReference? stream)
            {
                Node = null;
                Object = null;
                Stream = stream;
                Page = page;
                Mcid = mcid;
            }

            public Kid(PdfReference annotation, int page)
            {
                Node = null;
                Object = annotation;
                Stream = null;
                Page = page;
                Mcid = -1;
            }

            public Node? Node { get; }
            public PdfReference? Object { get; }

            /// <summary>The form XObject whose content stream holds the MCID; null for the page's own stream.</summary>
            public PdfReference? Stream { get; }

            public int Page { get; }
            public int Mcid { get; }
        }

        private readonly record struct StreamContext(List<Node> Mcids, PdfReference? Stream);
    }
}
