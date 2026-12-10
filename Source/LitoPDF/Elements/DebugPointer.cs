using System.ComponentModel;

namespace LitoPDF.Elements
{
    internal class DebugPointer : Container
    {
        // Set by the fluent API when the element is created.
        public string Target { get; set; } = null!;
        public bool Highlight { get; set; }
    }
}
