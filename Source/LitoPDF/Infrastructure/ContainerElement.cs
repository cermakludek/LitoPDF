using System;
using System.Collections.Generic;
using LitoPDF.Drawing;
using LitoPDF.Elements;

namespace LitoPDF.Infrastructure
{
    internal abstract class ContainerElement : Element, IContainer
    {
        internal Element? Child { get; set; } = Empty.Instance;

        IElement? IContainer.Child
        {
            get => Child;
            set => Child = value as Element;
        }

        // sealed: tree traversals (Helpers.VisitChildren) read Child directly instead of calling this
        internal sealed override IEnumerable<Element?> GetChildren()
        {
            yield return Child;
        }

        internal override void CreateProxy(Func<Element?, Element> create)
        {
            Child = create(Child);
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            return Child?.Measure(availableSpace) ?? SpacePlan.FullRender(0, 0);
        }
        
        internal override void Draw(Size availableSpace)
        {
            Child?.Draw(availableSpace);
        }
    }
}
