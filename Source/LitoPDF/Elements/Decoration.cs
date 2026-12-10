using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    internal class DecorationItemRenderingCommand
    {
        public required Element Element { get; set; }
        public SpacePlan Measurement { get; set; }
        public Position Offset { get; set; }
    }
    
    internal class Decoration : Element, ICacheable, IContentDirectionAware, IStateResettable
    {
        public ContentDirection ContentDirection { get; set; }
        
        internal Element Before { get; set; } = new Empty();
        internal Element Content { get; set; } = new Empty();
        internal Element After { get; set; } = new Empty();

        internal override IEnumerable<Element?> GetChildren()
        {
            yield return Before;
            yield return Content;
            yield return After;
        }
        
        internal override void CreateProxy(Func<Element?, Element> create)
        {
            Before = create(Before);
            Content = create(Content);
            After = create(After);
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            var renderingCommands = PlanLayout(availableSpace).ToList();

            if (renderingCommands.Any(x => x.Measurement.Type == SpacePlanType.Wrap))
                return SpacePlan.Wrap();

            var width = renderingCommands.Max(x => x.Measurement.Width);
            var height = renderingCommands.Sum(x => x.Measurement.Height);
            var size = new Size(width, height);
            
            if (width > availableSpace.Width + Size.Epsilon || height > availableSpace.Height + Size.Epsilon)
                return SpacePlan.Wrap();
            
            var willBeFullyRendered = renderingCommands.All(x => x.Measurement.Type == SpacePlanType.FullRender);

            return willBeFullyRendered
                ? SpacePlan.FullRender(size)
                : SpacePlan.PartialRender(size);
        }

        internal override void Draw(Size availableSpace)
        {
            var renderingCommands = PlanLayout(availableSpace).ToList();
            var width = renderingCommands.Max(x => x.Measurement.Width);

            // tagged PDF: the decoration before the content is content where it is drawn first, the decoration after it
            // where the content ends (a table header on the first page, its footer on the last); every other drawing of
            // them only repeats them because of pagination and is an artifact
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var contentEnds = renderingCommands[1].Measurement.Type == SpacePlanType.FullRender;

            foreach (var command in renderingCommands)
            {
                var elementSize = new Size(width, command.Measurement.Height);

                var offset = ContentDirection == ContentDirection.LeftToRight
                    ? command.Offset
                    : new Position(availableSpace.Width - width, command.Offset.Y);

                var repeated = structure != null && IsRepeated(command.Element, contentEnds);

                if (repeated)
                    structure!.BeginArtifact(Pdf.Tagging.ArtifactKind.Pagination);

                Canvas.Translate(offset);
                command.Element.Draw(elementSize);
                Canvas.Translate(offset.Reverse());

                if (repeated)
                    structure!.EndArtifact();
            }

            if (structure != null)
                BeforeIsDrawn = !contentEnds;
        }

        // Whether the decoration before the content has been drawn as content since the content began (tagged PDF only).
        private bool BeforeIsDrawn { get; set; }

        private bool IsRepeated(Element element, bool contentEnds)
        {
            if (element == Before)
                return BeforeIsDrawn;

            return element == After && !contentEnds;
        }

        public void ResetState()
        {
            BeforeIsDrawn = false;
        }

        private IEnumerable<DecorationItemRenderingCommand> PlanLayout(Size availableSpace)
        {
            SpacePlan GetDecorationMeasurement(Element element)
            {
                var measurement = element.Measure(availableSpace);
                
                return measurement.Type == SpacePlanType.FullRender 
                    ? measurement 
                    : SpacePlan.Wrap();
            }
            
            var beforeMeasurement = GetDecorationMeasurement(Before);
            var afterMeasurement = GetDecorationMeasurement(After);
            
            var contentSpace = new Size(availableSpace.Width, availableSpace.Height - beforeMeasurement.Height - afterMeasurement.Height);
            var contentMeasurement = Content.Measure(contentSpace);

            yield return new DecorationItemRenderingCommand
            {
                Element = Before,
                Measurement = beforeMeasurement,
                Offset = Position.Zero
            };
            
            yield return new DecorationItemRenderingCommand
            {
                Element = Content,
                Measurement = contentMeasurement,
                Offset = new Position(0, beforeMeasurement.Height)
            };

            yield return new DecorationItemRenderingCommand
            {
                Element = After,
                Measurement = afterMeasurement,
                Offset = new Position(0, beforeMeasurement.Height + contentMeasurement.Height)
            };
        }
    }
}
