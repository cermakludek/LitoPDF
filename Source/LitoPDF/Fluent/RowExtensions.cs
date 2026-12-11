using System;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    public class RowDescriptor
    {
        internal Row Row { get; } = new();

        public void Spacing(float value)
        {
            Row.Spacing = value;
        }

        private IContainer Item(RowItemType type, float size = 0)
        {
            var element = new RowItem
            {
                Type = type,
                Size = size
            };
            
            Row.Items.Add(element);
            return element;
        }
        
        [Obsolete("This element has been renamed since version 2022.2. Please use the RelativeItem method.")]
        public IContainer RelativeColumn(float size = 1)
        {
            return Item(RowItemType.Relative, size);
        }
        
        [Obsolete("This element has been renamed since version 2022.2. Please use the ConstantItem method.")]
        public IContainer ConstantColumn(float size)
        {
            return Item(RowItemType.Constant, size);
        }

        public IContainer RelativeItem(float size = 1)
        {
            return Item(RowItemType.Relative, size);
        }
        
        public IContainer ConstantItem(float size, Unit unit = Unit.Point)
        {
            return Item(RowItemType.Constant, size.ToPoints(unit));
        }

        public IContainer AutoItem()
        {
            return Item(RowItemType.Auto);
        }
    }
    
    public static class RowExtensions
    {
        /// <summary>
        /// Places items side by side. The row is as tall as its tallest item and every item is drawn with that height (a
        /// background or border of a short item reaches the bottom of the row). A fixed height of the container around the
        /// row (<c>Height</c>, <c>MinHeight</c>) limits the row but does not stretch its items; to fill that height, let
        /// an item take it with <c>ExtendVertical()</c>, which makes the whole row as tall as the container.
        /// </summary>
        public static void Row(this IContainer element, Action<RowDescriptor> handler)
        {
            var descriptor = new RowDescriptor();
            handler(descriptor);
            element.Element(descriptor.Row);
        }
    }
}
