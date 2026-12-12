using System;
using System.Collections.Generic;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Sets the paint order of its content among the siblings of the nearest element with several children: a column
    /// item, a row item, a layer or a table cell. Siblings are painted by increasing z-index, those with the same z-index
    /// in their logical order (the default z-index is 0). The layout does not change, and a tagged PDF keeps the logical
    /// reading order.
    /// </summary>
    /// <remarks>
    /// Elements with one child between that container and this element (padding, background, border …) are painted
    /// together with the content: the z-index belongs to the whole sibling.
    /// </remarks>
    internal sealed class ZIndexElement : ContainerElement
    {
        // Set by the fluent API when the element is created.
        public int Value { get; set; }
    }

    /// <summary>The paint order of the children of a container with several children (<see cref="ZIndexElement"/>).</summary>
    internal static class ZIndexOrder
    {
        /// <summary>
        /// The z-index of a sibling: the value of the first <see cref="ZIndexElement"/> on its chain of single-child elements,
        /// 0 when there is none.
        /// </summary>
        public static int Of(Element? element)
        {
            while (element is ContainerElement container)
            {
                if (container is ZIndexElement zIndex)
                    return zIndex.Value;

                element = container.Child;
            }

            return 0;
        }

        /// <summary>
        /// The order in which the siblings (<paramref name="items"/>) are painted, or null when it is their logical order (no
        /// z-index in the document, or all of them equal), which is by far the most common case and allocates nothing.
        /// </summary>
        public static int[]? Plan<T>(Element container, IReadOnlyList<T> items, Func<T, Element?> sibling)
        {
            if (container.PageContext is not { UsesZIndex: true } || items.Count < 2)
                return null;

            int[]? values = null;

            for (var i = 0; i < items.Count; i++)
            {
                var value = Of(sibling(items[i]));

                if (value == 0 && values == null)
                    continue;

                values ??= new int[items.Count];
                values[i] = value;
            }

            if (values == null)
                return null;

            var order = new int[items.Count];
            for (var i = 0; i < order.Length; i++)
                order[i] = i;

            // stable: equal z-indexes keep their logical order
            var sorted = false;
            for (var i = 1; i < order.Length; i++)
            {
                var current = order[i];
                var j = i - 1;

                while (j >= 0 && values[order[j]] > values[current])
                {
                    order[j + 1] = order[j];
                    j--;
                    sorted = true;
                }

                order[j + 1] = current;
            }

            return sorted ? order : null;
        }

        /// <summary>
        /// When siblings are painted out of their logical order (<paramref name="order"/> is not null) in a tagged PDF, opens a
        /// reorder scope of the structure tree that keeps the reading order logical; null otherwise.
        /// </summary>
        public static Pdf.Tagging.StructureTree? BeginReorder(Element container, int[]? order)
        {
            if (order == null)
                return null;

            var structure = Pdf.PdfDocumentCanvas.StructureOf(container.Canvas);
            structure?.BeginReorder();
            return structure;
        }
    }
}
