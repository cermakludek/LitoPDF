using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    internal class ColumnItem : Container
    {
        public bool IsRendered { get; set; }

        /// <summary>Partly drawn on an earlier page: the item continues where the next page begins.</summary>
        public bool IsStarted { get; set; }
    }
    
    internal class ColumnItemRenderingCommand
    {
        public required ColumnItem ColumnItem { get; set; }
        public SpacePlan Measurement { get; set; }
        public Size Size { get; set; }
        public Position Offset { get; set; }
    }
    
    internal class Column : Element, ICacheable, IStateResettable
    {
        internal List<ColumnItem> Items { get; } = new();
        internal float Spacing { get; set; }

        public void ResetState()
        {
            foreach (var item in Items)
            {
                item.IsRendered = false;
                item.IsStarted = false;
            }
        }
        
        internal override IEnumerable<Element?> GetChildren()
        {
            return Items;
        }
        
        internal override void CreateProxy(Func<Element?, Element> create)
        {
            Items.ForEach(x => x.Child = create(x.Child));
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            if (!Items.Any())
                return SpacePlan.FullRender(Size.Zero);
            
            var renderingCommands = PlanLayout(availableSpace);

            if (!renderingCommands.Any())
                return SpacePlan.Wrap();

            var width = renderingCommands.Max(x => x.Size.Width);
            var height = renderingCommands.Last().Offset.Y + renderingCommands.Last().Size.Height;
            var size = new Size(width, height);
            
            if (width > availableSpace.Width + Size.Epsilon || height > availableSpace.Height + Size.Epsilon)
                return SpacePlan.Wrap();
            
            var totalRenderedItems = Items.Count(x => x.IsRendered) + renderingCommands.Count(x => x.Measurement.Type == SpacePlanType.FullRender);
            var willBeFullyRendered = totalRenderedItems == Items.Count;

            return willBeFullyRendered
                ? SpacePlan.FullRender(size)
                : SpacePlan.PartialRender(size);
        }

        internal override void Draw(Size availableSpace)
        {
            var renderingCommands = PlanLayout(availableSpace);

            // paint order: the logical order unless items have a z-index
            var order = ZIndexOrder.Plan(this, renderingCommands, static x => x.ColumnItem);
            var structure = ZIndexOrder.BeginReorder(this, order);

            for (var i = 0; i < renderingCommands.Count; i++)
            {
                var index = order?[i] ?? i;
                var command = renderingCommands[index];

                if (command.Measurement.Type == SpacePlanType.FullRender)
                    command.ColumnItem.IsRendered = true;
                else
                    command.ColumnItem.IsStarted = true;

                var targetSize = new Size(availableSpace.Width, command.Size.Height);

                structure?.BeginSlot(index);
                Canvas.Translate(command.Offset);
                command.ColumnItem.Draw(targetSize);
                Canvas.Translate(command.Offset.Reverse());
                structure?.EndSlot();
            }

            structure?.EndReorder();

            if (Items.All(x => x.IsRendered))
                ResetState();
        }

        private List<ColumnItemRenderingCommand> PlanLayout(Size availableSpace)
        {
            var topOffset = 0f;
            var targetWidth = 0f;
            var commands = new List<ColumnItemRenderingCommand>();

            foreach (var item in Items)
            {
                if (item.IsRendered)
                    continue;

                var availableHeight = availableSpace.Height - topOffset;
                
                if (availableHeight < -Size.Epsilon)
                    break;

                var itemSpace = new Size(availableSpace.Width, availableHeight);
                var measurement = item.Measure(itemSpace);
                
                if (measurement.Type == SpacePlanType.Wrap)
                    break;

                commands.Add(new ColumnItemRenderingCommand
                {
                    ColumnItem = item,
                    Size = measurement,
                    Measurement = measurement,
                    Offset = new Position(0, topOffset)
                });
                
                if (measurement.Width > targetWidth)
                    targetWidth = measurement.Width;
                
                if (measurement.Type == SpacePlanType.PartialRender)
                    break;

                // an item that ended on the previous page and has nothing left to draw here (a page break, content that
                // filled the previous page exactly) takes no place on this page: no spacing after it at the top of the page
                if (item.IsStarted && topOffset == 0 && measurement.Height < Size.Epsilon)
                    continue;

                topOffset += measurement.Height + Spacing;
            }

            foreach (var command in commands)
                command.Size = new Size(targetWidth, command.Size.Height);

            return commands;
        }
    }
}
