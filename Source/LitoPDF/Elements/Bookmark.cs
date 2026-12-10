using System.Text;
using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Base of the elements that add an item to the document outline (bookmarks, ISO 32000-1 section 12.3.3). The item
    /// points to the top-left corner of the element on the first page where it is drawn: an element drawn again (a page
    /// header repeated on every page, the rest of the element continuing on the next page) adds no further item.
    /// </summary>
    internal abstract class OutlineElement : ContainerElement, IStateResettable
    {
        // Set by the fluent API when the element is created.
        public int Level { get; set; } = 1;

        private bool IsRendered { get; set; }

        protected abstract bool IsHeading { get; }

        protected abstract string GetTitle();

        public void ResetState()
        {
            IsRendered = false;
        }

        internal override void Draw(Size availableSpace)
        {
            // a parent may draw a child that does not fit (nothing of it appears on this page): the item belongs to the page
            // where the content actually starts
            if (!IsRendered && base.Measure(availableSpace).Type != SpacePlanType.Wrap)
            {
                Canvas.DrawBookmark(GetTitle(), Level, IsHeading);
                IsRendered = true;
            }

            base.Draw(availableSpace);
        }

        /// <summary>Whitespace runs (spaces, tabs, line breaks) become one space; leading and trailing whitespace is removed.</summary>
        internal static string NormalizeTitle(string text)
        {
            var builder = new StringBuilder(text.Length);
            var pendingSpace = false;

            foreach (var c in text)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }

                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }

                builder.Append(c);
            }

            return builder.ToString();
        }
    }

    /// <summary>An explicit outline item with a given title and level (<c>container.Bookmark(title, level)</c>).</summary>
    internal sealed class Bookmark : OutlineElement
    {
        // Set by the fluent API when the element is created.
        public string Title { get; set; } = null!;

        protected override bool IsHeading => false;

        protected override string GetTitle() => Title;
    }
}
