namespace LitoPDF.Infrastructure
{
    public interface IContainer
    {
        IElement? Child { get; set; }
    }
}
