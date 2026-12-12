using System;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    public static class DynamicComponentExtensions
    {
        public static void Dynamic<TState>(this IContainer element, IDynamicComponent<TState> dynamicElement) where TState : struct
        {
            var componentProxy = DynamicComponentProxy.CreateFrom(dynamicElement);
            element.Element(new DynamicHost(componentProxy));
        }
        
        /// <summary>
        /// A stateless dynamic component (<see cref="IDynamicComponent"/>): its content on each page is composed from the
        /// <see cref="DynamicContext"/> alone.
        /// </summary>
        public static void Dynamic(this IContainer element, IDynamicComponent component)
        {
            ArgumentNullException.ThrowIfNull(component);
            element.Element(new DynamicHost(DynamicComponentProxy.CreateFrom(component)));
        }

        /// <summary>
        /// A stateless dynamic component given as a function of the <see cref="DynamicContext"/>; it may continue on the next
        /// page (<see cref="DynamicComponentComposeResult.HasMoreContent"/>, see <see cref="DynamicContext.ComponentPageIndex"/>).
        /// </summary>
        public static void Dynamic(this IContainer element, Func<DynamicContext, DynamicComponentComposeResult> compose)
        {
            ArgumentNullException.ThrowIfNull(compose);
            element.Dynamic(new DelegateDynamicComponent(compose));
        }

        /// <summary>
        /// The simplest dynamic content: composed for every page it is drawn on from the <see cref="DynamicContext"/> (page
        /// number, total pages, available size), e.g. a footer that differs on the last page. The content must fit into the
        /// space the element gets on one page.
        /// </summary>
        public static void Dynamic(this IContainer element, Action<DynamicContext, IContainer> content)
        {
            ArgumentNullException.ThrowIfNull(content);
            element.Dynamic(context => new DynamicComponentComposeResult
            {
                Content = context.CreateElement(container => content(context, container)),
                HasMoreContent = false
            });
        }

        private sealed class DelegateDynamicComponent(Func<DynamicContext, DynamicComponentComposeResult> compose) : IDynamicComponent
        {
            public DynamicComponentComposeResult Compose(DynamicContext context) => compose(context);
        }

        public static void Element(this IContainer element, IDynamicElement child)
        {
            ElementExtensions.Element(element, child);
        }
    }
}
