using System;
using System.Collections.Generic;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Drawing.Proxy;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Content composed only when the layout reaches it and released as soon as it is drawn completely, so a very large
    /// document does not hold the elements of all its pages at once (a long table split into chunks, each chunk lazy).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The content is composed at its first measurement in a pass and released after the drawing in which it ends;
    /// content drawn again (a repeated page header, the next layout pass) is composed again. The handler must therefore
    /// build the same content every time it is called; LitoPDF calls it at least once per layout pass. The output is the
    /// same as with the content composed up front.
    /// </para>
    /// <para>
    /// The content's text style and content direction are inherited as for any content. A page number of a later page
    /// (the total, the pages of a section) inside lazy content works only when something outside lazy content makes the
    /// document count its pages first (e.g. "page X of Y" in the footer); otherwise composing it fails with a
    /// <see cref="DocumentLayoutException"/>. The element trace of the debugging mode does not cover lazy content.
    /// </para>
    /// </remarks>
    internal sealed class LazyElement : Element, IStateResettable, IContentDirectionAware
    {
        // Set by the fluent API when the element is created.
        public Action<IContainer> Handler { get; set; } = null!;

        /// <summary>The inherited text style, set when the document's text styles are applied.</summary>
        internal TextStyle TextStyle { get; set; } = TextStyle.Default;

        public ContentDirection ContentDirection { get; set; }

        private Element? Content { get; set; }
        private readonly Element?[] _children = new Element?[1];

        /// <summary>How many times the content was composed (tests).</summary>
        internal int Compositions { get; private set; }

        /// <summary>Whether the content is composed now (tests).</summary>
        internal bool IsComposed => Content != null;

        internal override IEnumerable<Element?> GetChildren()
        {
            // nothing before the content is composed, so the walks over the document at its start do not see it
            return Content == null ? Array.Empty<Element?>() : _children;
        }

        public void ResetState() => Release();

        internal override SpacePlan Measure(Size availableSpace)
        {
            return Compose().Measure(availableSpace);
        }

        internal override void Draw(Size availableSpace)
        {
            var content = Compose();
            var plan = content.Measure(availableSpace);

            content.Draw(availableSpace);

            if (plan.Type == SpacePlanType.FullRender)
                Release();
        }

        private void Release()
        {
            Content = null;
            _children[0] = null;
        }

        private Element Compose()
        {
            if (Content != null)
                return Content;

            var content = ComposeDetached();
            var context = PageContext as PageContext;

            if (context is { CountsPagesFirst: false } && DocumentGenerator.DependsOnLaterPages(content))
            {
                throw new DocumentLayoutException(
                    "Lazy content shows a page number of a later page (the total number of pages, the pages of a section) or " +
                    "contains a dynamic component, but the document did not count its pages before the layout. Show such a " +
                    "number outside lazy content as well (e.g. \"page X of Y\" in the page footer), or do not make this content lazy.");
            }

            if (PageContext?.Settings.EnableCaching == true)
            {
                content.VisitChildren(x =>
                {
                    if (x is ICacheable)
                        x.CreateProxy(y => new CacheProxy(y));
                });
            }

            // as before a layout pass: context, canvas and a fresh state, children before their parents
            content.VisitChildren(x =>
            {
                x.PageContext = PageContext!;
                x.Canvas = Canvas;
                (x as IStateResettable)?.ResetState();

                if (x is ZIndexElement && context != null)
                    context.UsesZIndex = true;
            });

            Compositions++;
            Content = content;
            _children[0] = content;
            return content;
        }

        /// <summary>
        /// For a font subset callback, which needs the glyphs of all text after the first pass, when lazy content is already
        /// released: the content composed once more and laid out on a canvas that draws nothing, page by page, so its text
        /// is shaped. Not kept by this element.
        /// </summary>
        internal Element ComposeForGlyphs()
        {
            var content = ComposeDetached();
            content.VisitChildren(x =>
            {
                x.Canvas = GlyphCanvas;
                (x as IStateResettable)?.ResetState();
            });

            // as many "pages" as the content takes (bounded, in case some content never ends)
            for (var page = 0; page < 10_000; page++)
            {
                var plan = content.Measure(Size.Max);

                if (plan.Type == SpacePlanType.Wrap)
                    break;

                content.Draw(plan);

                if (plan.Type == SpacePlanType.FullRender)
                    break;
            }

            return content;
        }

        private static readonly FreeCanvas GlyphCanvas = new();

        /// <summary>The content composed with its inherited text style and direction, not kept by this element.</summary>
        internal Element ComposeDetached()
        {
            var container = new Container();
            Handler(container);

            container.ApplyInheritedAndGlobalTexStyle(TextStyle);
            container.ApplyContentDirection(ContentDirection);
            container.InjectDependencies(PageContext, Canvas);
            return container;
        }
    }
}
