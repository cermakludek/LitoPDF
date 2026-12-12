using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    /// <summary>
    /// Sample-only helper: lays items out left to right in rows of a fixed number of relative-width slots,
    /// built from the public Column and Row elements. Not part of the library.
    /// </summary>
    internal class FlowGridBuilder
    {
        readonly List<(int Slots, Container Child)> _items = new List<(int, Container)>();
        int _slotsPerRow = 12;
        float _verticalSpacing;
        float _horizontalSpacing;
        HorizontalAlignment _alignment = HorizontalAlignment.Left;

        public void Columns(int value) => _slotsPerRow = value;
        public void Spacing(float value) => _verticalSpacing = _horizontalSpacing = value;
        public void VerticalSpacing(float value) => _verticalSpacing = value;
        public void HorizontalSpacing(float value) => _horizontalSpacing = value;
        public void AlignCenter() => _alignment = HorizontalAlignment.Center;

        public IContainer Item(int slots = 1)
        {
            var child = new Container();
            _items.Add((slots, child));
            return child;
        }

        internal void Compose(IContainer container)
        {
            var queue = new Queue<(int Slots, Container Child)>(_items);

            container.Column(column =>
            {
                column.Spacing(_verticalSpacing);

                while (queue.Any())
                    column.Item().Row(row => BuildRow(row, queue));
            });
        }

        void BuildRow(RowDescriptor row, Queue<(int Slots, Container Child)> queue)
        {
            row.Spacing(_horizontalSpacing);

            var used = 0;
            var rowItems = new List<(int Slots, Container Child)>();

            while (queue.Any() && used + queue.Peek().Slots <= _slotsPerRow)
            {
                used += queue.Peek().Slots;
                rowItems.Add(queue.Dequeue());
            }

            var emptySpace = _slotsPerRow - used;
            var hasEmptySpace = emptySpace >= Size.Epsilon;

            if (_alignment == HorizontalAlignment.Center)
                emptySpace /= 2;

            if (hasEmptySpace && _alignment != HorizontalAlignment.Left)
                row.RelativeItem(emptySpace);

            rowItems.ForEach(x => row.RelativeItem(x.Slots).Element(x.Child));

            if (hasEmptySpace && _alignment != HorizontalAlignment.Right)
                row.RelativeItem(emptySpace);
        }
    }

    internal static class FlowGridExtensions
    {
        public static void FlowGrid(this IContainer element, Action<FlowGridBuilder> handler)
        {
            var builder = new FlowGridBuilder();
            handler(builder);
            builder.Compose(element);
        }
    }
}
