using System;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    public class ColumnDescriptor
    {
        internal Column Column { get; } = new();

        /// <summary>
        /// The space between two items. It separates items on the same page only: an item that ended on the previous
        /// page with nothing left to draw (a page break) gives no space at the top of the next page.
        /// </summary>
        public void Spacing(float value, Unit unit = Unit.Point)
        {
            Column.Spacing = value.ToPoints(unit);
        }
        
        public IContainer Item()
        {
            var container = new Container();
            
            Column.Items.Add(new ColumnItem
            {
                Child = container
            });
            
            return container;
        }
    }
    
    public static class ColumnExtensions
    {
        [Obsolete("This element has been renamed since version 2022.2. Please use the 'Column' method.")]
        public static void Stack(this IContainer element, Action<ColumnDescriptor> handler)
        {
            element.Column(handler);
        }
        
        public static void Column(this IContainer element, Action<ColumnDescriptor> handler)
        {
            var descriptor = new ColumnDescriptor();
            handler(descriptor);
            element.Element(descriptor.Column);
        }
    }
}
