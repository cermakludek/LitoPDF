using System;
using LitoPDF.Elements;
using LitoPDF.Helpers;

namespace LitoPDF.Infrastructure
{
    internal class DynamicComponentProxy
    {
        // Always set by CreateFrom, the only way to create the proxy.
        internal Action<object> SetState { get; private set; } = null!;
        internal Func<object> GetState { get; private set; } = null!;
        internal Func<DynamicContext, DynamicComponentComposeResult> Compose { get; private set; } = null!;
        
        internal static DynamicComponentProxy CreateFrom<TState>(IDynamicComponent<TState> component) where TState : struct
        {
            return new DynamicComponentProxy
            {
                GetState = () => component.State,
                SetState = x => component.State = (TState)x,
                Compose = component.Compose
            };
        }

        private static readonly object NoState = new();

        /// <summary>A stateless component: nothing to keep or restore, only the compose function.</summary>
        internal static DynamicComponentProxy CreateFrom(IDynamicComponent component)
        {
            return new DynamicComponentProxy
            {
                GetState = static () => NoState,
                SetState = static _ => { },
                Compose = component.Compose
            };
        }
    }

    /// <summary>
    /// A dynamic component without state: its content on a page depends only on the <see cref="DynamicContext"/> (page
    /// number, total pages, available size and <see cref="DynamicContext.ComponentPageIndex"/>), so LitoPDF does not store,
    /// copy or restore anything between the measurement and the drawing of a page or between pages, and one instance can be
    /// used in several places and documents. The stateful <see cref="IDynamicComponent{TState}"/> remains for components
    /// that carry their own progress.
    /// </summary>
    public interface IDynamicComponent
    {
        /// <summary>
        /// The content for the page being laid out. Called for the measurement and again for the drawing of every page (and
        /// in every layout pass), so it must give the same content for the same context.
        /// </summary>
        DynamicComponentComposeResult Compose(DynamicContext context);
    }

    public class DynamicComponentComposeResult
    {
        public IElement? Content { get; set; }
        public bool HasMoreContent { get; set; }
    }
    
    public interface IDynamicComponent<TState> where TState : struct
    {
        TState State { get; set; }
        DynamicComponentComposeResult Compose(DynamicContext context);
    }
}
