using System;
using LitoPDF.Infrastructure;

namespace LitoPDF.Drawing.Proxy
{
    internal class DebuggingProxy : ElementProxy
    {
        private DebuggingState DebuggingState { get; }

        public DebuggingProxy(DebuggingState debuggingState, Element? child)
        {
            DebuggingState = debuggingState;
            Child = child;
        }
        
        internal override SpacePlan Measure(Size availableSpace)
        {
            if (Child == null)
                throw new InvalidOperationException("The debugging proxy has no child element to measure.");

            DebuggingState.RegisterMeasure(Child, availableSpace);
            var spacePlan = base.Measure(availableSpace);
            DebuggingState.RegisterMeasureResult(Child, spacePlan);

            return spacePlan;
        }
    }
}
