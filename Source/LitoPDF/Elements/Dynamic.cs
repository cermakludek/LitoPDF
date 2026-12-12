using System;
using System.Collections.Generic;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Elements.Text;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    internal class DynamicHost : Element, IStateResettable, IContentDirectionAware
    {
        private DynamicComponentProxy Child { get; }
        private object InitialComponentState { get; set; }

        internal TextStyle TextStyle { get; set; } = TextStyle.Default;
        public ContentDirection ContentDirection { get; set; }

        private List<TextBlock> TextBlocks { get; } = new();
        
        public DynamicHost(DynamicComponentProxy child)
        {
            Child = child;
            
            InitialComponentState = Child.GetState();
        }

        // pages drawn so far by the content the component is composing now (DynamicContext.ComponentPageIndex)
        private int ComponentPageIndex { get; set; }

        public void ResetState()
        {
            Child.SetState(InitialComponentState);
            TextBlocks.Clear();
            ComponentPageIndex = 0;
        }
        
        internal override SpacePlan Measure(Size availableSpace)
        {
            var result = GetContent(availableSpace, acceptNewState: false);
            var content = result.Content as Element ?? Empty.Instance;
            var measurement = content.Measure(availableSpace);
            content.VisitChildren(child =>
            {
                if (child is TextBlock textBlock)
                    TextBlocks.Add(textBlock);
            });

            if (measurement.Type != SpacePlanType.FullRender)
                throw new DocumentLayoutException("Dynamic component generated content that does not fit on a single page.");
            
            return result.HasMoreContent 
                ? SpacePlan.PartialRender(measurement) 
                : SpacePlan.FullRender(measurement);
        }
        
        internal IEnumerable<TextBlock> GetTextBlocks()
        {
            return TextBlocks;
        }

        internal override void Draw(Size availableSpace)
        {
            var result = GetContent(availableSpace, acceptNewState: true);
            (result.Content as Element)?.Draw(availableSpace);

            // the next page continues this content, or (when it is finished) a later drawing starts anew
            ComponentPageIndex = result.HasMoreContent ? ComponentPageIndex + 1 : 0;
        }

        private DynamicComponentComposeResult GetContent(Size availableSize, bool acceptNewState)
        {
            var componentState = Child.GetState();
            
            var context = new DynamicContext
            {
                PageContext = PageContext,
                Canvas = Canvas,
                
                TextStyle = TextStyle,
                ContentDirection = ContentDirection,
                
                PageNumber = PageContext.CurrentPage,
                // the document location is registered when the page number is set, before any measure
                TotalPages = (PageContext.GetLocation(Infrastructure.PageContext.DocumentLocation)
                    ?? throw new InvalidOperationException("The document location is not registered.")).PageEnd,
                AvailableSize = availableSize,
                ComponentPageIndex = ComponentPageIndex
            };
            
            var result = Child.Compose(context);

            if (!acceptNewState)
                Child.SetState(componentState);

            return result;
        }
    }

    public class DynamicContext
    {
        // Always set by DynamicHost, the only place that creates the context.
        internal IPageContext PageContext { get; set; } = null!;
        internal ICanvas Canvas { get; set; } = null!;
        
        internal TextStyle TextStyle { get; set; } = null!;
        internal ContentDirection ContentDirection { get; set; }
    
        public int PageNumber { get; internal set; }
        public int TotalPages { get; internal set; }
        public Size AvailableSize { get; internal set; }

        /// <summary>
        /// Which page of the component's content is composed: 0 on the first page the component is drawn on, 1 on the next
        /// page after it reported <see cref="DynamicComponentComposeResult.HasMoreContent"/>, and so on; back to 0 when its
        /// content is finished. A stateless component (<see cref="IDynamicComponent"/>) decides what to show from this and the
        /// other values of the context instead of from a state of its own.
        /// </summary>
        public int ComponentPageIndex { get; internal set; }

        public IDynamicElement CreateElement(Action<IContainer> content)
        {
            var container = new DynamicElement();
            content(container);
            
            container.ApplyInheritedAndGlobalTexStyle(TextStyle);
            container.ApplyContentDirection(ContentDirection);
            
            container.InjectDependencies(PageContext, Canvas);
            container.VisitChildren(x => (x as IStateResettable)?.ResetState());

            container.Size = container.Measure(Size.Max);
            
            return container;
        }
    }

    public interface IDynamicElement : IElement
    {
        Size Size { get; }
    }

    internal class DynamicElement : ContainerElement, IDynamicElement
    {
        public Size Size { get; internal set; }
    }
}
