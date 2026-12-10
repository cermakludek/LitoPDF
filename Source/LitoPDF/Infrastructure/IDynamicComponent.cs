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
