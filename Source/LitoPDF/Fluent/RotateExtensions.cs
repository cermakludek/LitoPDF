using System;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    public static class RotateExtensions
    {
        private static IContainer SimpleRotate(this IContainer element, Action<SimpleRotate> handler)
        {
            var scale = element as SimpleRotate ?? new SimpleRotate();
            handler(scale);
            
            return element.Element(scale);
        }
        
        public static IContainer RotateLeft(this IContainer element)
        {
            return element.SimpleRotate(x => x.TurnCount--);
        }
        
        public static IContainer RotateRight(this IContainer element)
        {
            return element.SimpleRotate(x => x.TurnCount++);
        }
        
        /// <summary>
        /// Rotates the content by <paramref name="angle"/> degrees (clockwise) around the top-left corner of the space it
        /// gets; the layout is not affected, so the rotated content may leave that space. See
        /// <see cref="RotateAroundCenter"/> for a rotation that keeps the content's centre in place.
        /// </summary>
        /// <param name="element">The container to rotate.</param>
        /// <param name="angle">In degrees</param>
        public static IContainer Rotate(this IContainer element, float angle)
        {
            return element.Element(new Rotate
            {
                Angle = angle
            });
        }

        /// <summary>
        /// Rotates the content by <paramref name="angle"/> degrees (clockwise) around the centre of the space it gets
        /// (a diagonal watermark centred on the page, a stamp). The layout is not affected, so the corners of the rotated
        /// content may leave that space.
        /// </summary>
        /// <param name="element">The container to rotate.</param>
        /// <param name="angle">In degrees</param>
        public static IContainer RotateAroundCenter(this IContainer element, float angle)
        {
            return element.Element(new Rotate
            {
                Angle = angle,
                AroundCenter = true
            });
        }
    }
}
