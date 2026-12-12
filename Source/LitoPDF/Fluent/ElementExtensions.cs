using System;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Elements;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    public static class ElementExtensions
    {
        static ElementExtensions()
        {
            NativeDependencyCompatibilityChecker.Test();
        }
        
        internal static Container Create(Action<IContainer> factory)
        {
            var container = new Container();
            factory(container);
            return container;
        }

        internal static T Element<T>(this IContainer element, T child) where T : IElement?
        {
            if (element.Child != null && element.Child is Empty == false)
            {
                var message = "You should not assign multiple child elements to a single-child container. " +
                              "This may happen when a container variable is used outside of its scope/closure OR the container is used in multiple fluent API chains OR the container is used incorrectly in a loop. " +
                              "This exception is thrown to help you detect that some part of the code is overriding fragments of the document layout with a new content - essentially destroying existing content.";

                throw new DocumentComposeException(message);
            }

            if (element != child as Element)
                element.Child = child as Element;
            
            return child;
        }
        
        public static void Element<TParent>(this TParent parent, Action<IContainer> handler) where TParent : IContainer
        {
            handler(parent.Container());
        }
        
        public static IContainer Element<TParent>(this TParent parent, Func<IContainer, IContainer> handler) where TParent : IContainer
        {
            return handler(parent.Container()).Container();
        }
        
        public static IContainer AspectRatio(this IContainer element, float ratio, AspectRatioOption option = AspectRatioOption.FitWidth)
        {
            return element.Element(new AspectRatio
            {
                Ratio = ratio,
                Option = option
            });
        }

        /// <summary>
        /// Fills the space with <paramref name="color"/> under the content. Directly after another box call (<c>Border</c>,
        /// <c>CornerRadius</c>, <c>Shadow</c> …) it fills that box, with its rounded corners; on a box that has a background
        /// already it draws a second background inside it.
        /// </summary>
        public static IContainer Background(this IContainer element, string color)
        {
            ColorValidator.Validate(color);

            if (element is StyledBox { BackgroundColor: null, BackgroundGradient: null } box)
            {
                box.BackgroundColor = color;
                return box;
            }

            return element.Element(new Background
            {
                Color = color
            });
        }

        public static void Placeholder(this IContainer element, string? text = null)
        {
            element.Component(new Placeholder
            {
                Text = text ?? string.Empty
            });
        }

        public static IContainer ShowOnce(this IContainer element)
        {
            return element.Element(new ShowOnce());
        }

        public static IContainer SkipOnce(this IContainer element)
        {
            return element.Element(new SkipOnce());
        }

        /// <summary>
        /// Keeps the content together: when it does not fit into the space left on the page, it moves to the next page.
        /// Content taller than a whole page is split after all, where moving would not help: on the page after the one
        /// where it first did not fit, or at once when it is at the top of an otherwise empty page (it never moves on
        /// until the page limit).
        /// </summary>
        public static IContainer ShowEntire(this IContainer element)
        {
            return element.Element(new ShowEntire());
        }

        /// <summary>
        /// Keeps the content on one page when it fits on an empty page: when it does not fit into the space left on the
        /// current page, it moves to the next page whole. Content that would not fit even on an empty page is laid out
        /// like any other content (it starts where it is and is split across pages), so no page is left half empty for
        /// nothing.
        /// </summary>
        /// <remarks>
        /// An empty page means the content area of the current page (the page without its margins, header and footer).
        /// Content that fits into that area but not into the space it gets on the next page (a parent's padding, a
        /// repeated table header take some of it) moves once and is split there, as <see cref="ShowEntire"/> does.
        /// Unlike <see cref="ShowEntire"/>, which always tries the next page first, content taller than a page is split
        /// at once.
        /// </remarks>
        public static IContainer PreventPageBreak(this IContainer element)
        {
            return element.Element(new PreventPageBreak());
        }

        /// <summary>
        /// The content takes only the size it needs, in both directions, instead of all the space the parent gives it
        /// (a background or border then wraps the content tightly). The same as <see cref="MinimalBox"/>.
        /// </summary>
        public static IContainer Shrink(this IContainer element)
        {
            return element.Element(new Shrink());
        }

        /// <summary>
        /// The content takes only the width it needs and the whole height the parent gives it. It sits at the start
        /// edge: left, or right in right-to-left content.
        /// </summary>
        public static IContainer ShrinkHorizontal(this IContainer element)
        {
            return element.Element(new Shrink { Vertical = false });
        }

        /// <summary>The content takes only the height it needs and the whole width the parent gives it.</summary>
        public static IContainer ShrinkVertical(this IContainer element)
        {
            return element.Element(new Shrink { Horizontal = false });
        }

        /// <summary>
        /// Shows the content only on pages with an even number (2, 4, …), e.g. the header of left-hand pages; on the
        /// other pages it takes no space. Meant for content laid out on every page: the page header, footer, background
        /// or foreground. Pair it with <see cref="ShowOnOddPages"/> for different headers of even and odd pages.
        /// </summary>
        public static IContainer ShowOnEvenPages(this IContainer element)
        {
            return element.Element(new ShowIfPage { Condition = static page => page.IsEven });
        }

        /// <summary>
        /// Shows the content only on pages with an odd number (1, 3, …), e.g. the header of right-hand pages; on the
        /// other pages it takes no space. See <see cref="ShowOnEvenPages"/>.
        /// </summary>
        public static IContainer ShowOnOddPages(this IContainer element)
        {
            return element.Element(new ShowIfPage { Condition = static page => page.IsOdd });
        }

        /// <summary>
        /// Shows the content only on the pages the condition accepts; it gets the page number and the total number of
        /// pages (<see cref="PageInfo"/>). On the other pages the content takes no space and draws nothing. Examples:
        /// <c>ShowIf(page =&gt; page.IsLast)</c>, <c>ShowIf(page =&gt; page.Number &gt; 1)</c>.
        /// </summary>
        /// <remarks>
        /// <para>Meant for content laid out on every page (page header, footer, background, foreground, a repeated
        /// table header). Content in the flow is asked on the page where it is placed; when it is hidden there it counts
        /// as done and is not continued on the next page. A hidden item of a column with spacing keeps the spacing after
        /// it.</para>
        /// <para>The condition may use the total number of pages, so the document is laid out twice, as with
        /// <c>TotalPages()</c> in text: a first pass counts the pages. When the condition changes the number of pages
        /// (content shown only on the last page pushes the end to a further page), the second pass still uses the count
        /// of the first. The condition must be deterministic. For even and odd pages use <see cref="ShowOnEvenPages"/> and
        /// <see cref="ShowOnOddPages"/>, which need no counting pass.</para>
        /// </remarks>
        public static IContainer ShowIf(this IContainer element, Func<PageInfo, bool> condition)
        {
            ArgumentNullException.ThrowIfNull(condition);

            return element.Element(new ShowIfPage { Condition = condition, UsesTotalPages = true });
        }

        public static IContainer EnsureSpace(this IContainer element, float minHeight = Elements.EnsureSpace.DefaultMinHeight)
        {
            return element.Element(new EnsureSpace
            {
                MinHeight = minHeight
            });
        }

        public static void PageBreak(this IContainer element)
        {
            element.Element(new PageBreak());
        }
        
        public static IContainer Container(this IContainer element)
        {
            return element.Element(new Container());
        }
        
        [Obsolete("This element has been renamed since version 2022.3. Please use the Hyperlink method.")]
        public static IContainer ExternalLink(this IContainer element, string url)
        {
            return element.Hyperlink(url);
        }
        
        public static IContainer Hyperlink(this IContainer element, string url)
        {
            return element.Element(new Hyperlink
            {
                Url = url
            });
        }
        
        [Obsolete("This element has been renamed since version 2022.3. Please use the Section method.")]
        public static IContainer Location(this IContainer element, string locationName)
        {
            return element.Section(locationName);
        }
        
        public static IContainer Section(this IContainer element, string sectionName)
        {
            return element.Element(new Section
            {
                LocationName = sectionName
            });
        }
        
        [Obsolete("This element has been renamed since version 2022.3. Please use the SectionLink method.")]
        public static IContainer InternalLink(this IContainer element, string locationName)
        {
            return element.SectionLink(locationName);
        }
        
        public static IContainer SectionLink(this IContainer element, string sectionName)
        {
            return element.Element(new SectionLink
            {
                SectionName = sectionName
            });
        }
        
        public static IContainer ShowIf(this IContainer element, bool condition)
        {
            return condition ? element : new Container();
        }
        
        public static void Canvas(this IContainer element, DrawOnCanvas handler)
        {
            element.Element(new Canvas
            {
                Handler = handler
            });
        }
        
        [Obsolete("This element has been renamed since version 2022.1. Please use the MinimalBox method.")]
        public static IContainer Box(this IContainer element)
        {
            return element.Element(new MinimalBox());
        }
        
        public static IContainer MinimalBox(this IContainer element)
        {
            return element.Element(new MinimalBox());
        }
        
        public static IContainer Unconstrained(this IContainer element)
        {
            return element.Element(new Unconstrained());
        }
        
        public static IContainer DefaultTextStyle(this IContainer element, TextStyle textStyle)
        {
            return element.Element(new DefaultTextStyle
            {
                TextStyle = textStyle
            });
        }
        
        public static IContainer DefaultTextStyle(this IContainer element, Func<TextStyle, TextStyle> handler)
        {
            return element.Element(new DefaultTextStyle
            {
                TextStyle = handler(TextStyle.Default)
            });
        }
        
        public static IContainer StopPaging(this IContainer element)
        {
            return element.Element(new StopPaging());
        }
        
        public static IContainer ScaleToFit(this IContainer element)
        {
            return element.Element(new ScaleToFit());
        }
    }
}
