using System.Collections.Generic;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf
{
    /// <summary>
    /// The document outline (bookmarks, ISO 32000-1 section 12.3.3) of the own PDF writer. Items are added in drawing order
    /// with a level; the hierarchy follows from the levels: an item becomes a child of the nearest preceding item with a
    /// lower level, otherwise a top-level item (so a level-3 item right after a level-1 item is its child).
    /// </summary>
    /// <remarks>
    /// Open state: the top-level items are open (their children are shown), deeper items are closed, so a long document
    /// opens with its chapters and their sections visible. <c>/Count</c> follows table 153: an open item counts its visible
    /// descendants, a closed item with children has the negative number of descendants it would show when opened, an item
    /// without children has none; the outline dictionary counts all visible items (table 152). Each item's destination is an
    /// explicit <c>[page /XYZ left top null]</c> (section 12.3.2.2): the top-left corner of its element, the zoom unchanged.
    /// Objects are written in pre-order after the pages, so the output is deterministic.
    /// </remarks>
    internal sealed class PdfOutline
    {
        private readonly Node _root = new(string.Empty, 0, null!, 0, 0);
        private readonly List<Node> _path = [];

        public bool IsEmpty => _root.Children.Count == 0;

        public void Add(string title, int level, PdfReference page, double x, double y)
        {
            // the path holds the last item of every depth; the new item's parent is the deepest one with a lower level
            while (_path.Count > 0 && _path[^1].Level >= level)
                _path.RemoveAt(_path.Count - 1);

            var parent = _path.Count > 0 ? _path[^1] : _root;
            var node = new Node(title, level, page, x, y) { Parent = parent };
            parent.Children.Add(node);
            _path.Add(node);
        }

        /// <summary>Writes the outline dictionary and all items; returns the reference for the catalog's <c>/Outlines</c>.</summary>
        public PdfReference Write(PdfFileWriter writer)
        {
            Reserve(_root, writer);

            var outlines = new PdfDictionary()
                .SetName("Type", "Outlines")
                .Set("First", _root.Children[0].Reference)
                .Set("Last", _root.Children[^1].Reference)
                .Set("Count", new PdfInteger(VisibleDescendants(_root)));
            writer.WriteObject(_root.Reference!, outlines);

            WriteChildren(_root, writer);
            return _root.Reference!;
        }

        private static void Reserve(Node node, PdfFileWriter writer)
        {
            node.Reference = writer.Reserve();

            foreach (var child in node.Children)
                Reserve(child, writer);
        }

        private void WriteChildren(Node parent, PdfFileWriter writer)
        {
            var children = parent.Children;

            for (var i = 0; i < children.Count; i++)
            {
                var node = children[i];

                var item = new PdfDictionary()
                    .Set("Title", PdfString.FromText(node.Title))
                    .Set("Parent", parent.Reference)
                    .Set("Prev", i > 0 ? children[i - 1].Reference : null)
                    .Set("Next", i < children.Count - 1 ? children[i + 1].Reference : null);

                if (node.Children.Count > 0)
                {
                    var count = VisibleDescendants(node, forceOpen: true);

                    item.Set("First", node.Children[0].Reference)
                        .Set("Last", node.Children[^1].Reference)
                        .Set("Count", new PdfInteger(IsOpen(node) ? count : -count));
                }

                item.Set("Dest", new PdfArray(node.Page, new PdfName("XYZ"), new PdfReal(node.X), new PdfReal(node.Y), PdfNull.Instance));

                writer.WriteObject(node.Reference!, item);
                WriteChildren(node, writer);
            }
        }

        /// <summary>Top-level items are open, deeper ones closed.</summary>
        private bool IsOpen(Node node) => node == _root || node.Parent == _root;

        /// <summary>The descendants shown when <paramref name="node"/> is open: its children and those of its open children.</summary>
        private int VisibleDescendants(Node node, bool forceOpen = false)
        {
            if (!forceOpen && !IsOpen(node))
                return 0;

            var count = 0;

            foreach (var child in node.Children)
                count += 1 + VisibleDescendants(child);

            return count;
        }

        private sealed class Node(string title, int level, PdfReference page, double x, double y)
        {
            public string Title { get; } = title;
            public int Level { get; } = level;
            public PdfReference Page { get; } = page;
            public double X { get; } = x;
            public double Y { get; } = y;
            public Node? Parent { get; init; }
            public List<Node> Children { get; } = [];
            public PdfReference? Reference { get; set; }
        }
    }
}
