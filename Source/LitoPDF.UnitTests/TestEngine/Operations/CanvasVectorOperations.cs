namespace LitoPDF.UnitTests.TestEngine.Operations
{
    /// <summary>
    /// A call of the vector drawing contract of <see cref="LitoPDF.Infrastructure.ICanvas"/> (docs/adr/0004-vector-drawing.md):
    /// the method name and its arguments.
    /// </summary>
    public class CanvasVectorOperation : OperationBase
    {
        public string Method { get; }
        public object[] Arguments { get; }

        public CanvasVectorOperation(string method, params object[] arguments)
        {
            Method = method;
            Arguments = arguments;
        }
    }
}
