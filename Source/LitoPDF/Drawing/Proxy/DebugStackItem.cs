using System.Collections.Generic;
using LitoPDF.Infrastructure;

namespace LitoPDF.Drawing.Proxy
{
    public class DebugStackItem
    {
        // Always set by DebuggingState, the only place that creates the item.
        public IElement Element { get; internal set; } = null!;
        public Size AvailableSpace { get; internal set; }
        public SpacePlan SpacePlan { get; internal set; }

        public ICollection<DebugStackItem> Stack { get; internal set; } = new List<DebugStackItem>();
    }
}
