using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Elements;
using LitoPDF.Elements.Text;
using LitoPDF.Elements.Text.Items;
using LitoPDF.Infrastructure;
using static System.String;

namespace LitoPDF.Fluent
{
    public class TextSpanDescriptor
    {
        internal TextStyle TextStyle = TextStyle.Default;
        internal Action<TextStyle> AssignTextStyle { get; }

        internal TextSpanDescriptor(Action<TextStyle> assignTextStyle)
        {
            AssignTextStyle = assignTextStyle;
        }

        internal void MutateTextStyle(Func<TextStyle, TextStyle> handler)
        {
            TextStyle = handler(TextStyle);
            AssignTextStyle(TextStyle);
        }
    }

    public delegate string? PageNumberFormatter(int? pageNumber);

    public class TextPageNumberDescriptor : TextSpanDescriptor
    {
        internal Action<PageNumberFormatter> AssignFormatFunction { get; }

        internal TextPageNumberDescriptor(Action<TextStyle> assignTextStyle, Action<PageNumberFormatter> assignFormatFunction) : base(assignTextStyle)
        {
            AssignFormatFunction = assignFormatFunction;
            AssignFormatFunction(x => x?.ToString());
        }

        public TextPageNumberDescriptor Format(PageNumberFormatter formatter)
        {
            AssignFormatFunction(formatter);
            return this;
        }
    }

    public class TextDescriptor
    {
        private List<TextBlock> TextBlocks { get; } = new List<TextBlock>(1);
        private TextStyle? DefaultStyle { get; set; }
        internal HorizontalAlignment? Alignment { get; set; }
        private float Spacing { get; set; } = 0f;

        public void DefaultTextStyle(TextStyle style)
        {
            DefaultStyle = style;
        }

        public void DefaultTextStyle(Func<TextStyle, TextStyle> style)
        {
            DefaultStyle = style(TextStyle.Default);
        }

        private bool Justify { get; set; }
        private bool JustifyWithLetterSpacing { get; set; }
        private float FirstLineIndentValue { get; set; }
        private TextClamp? Clamp { get; set; }

        public void AlignLeft()
        {
            Alignment = HorizontalAlignment.Left;
            Justify = false;
        }

        public void AlignCenter()
        {
            Alignment = HorizontalAlignment.Center;
            Justify = false;
        }

        public void AlignRight()
        {
            Alignment = HorizontalAlignment.Right;
            Justify = false;
        }

        /// <summary>
        /// Justified text: every line of a paragraph but its last spreads its words over the full width; the extra space
        /// goes after the spaces between words (in the order the line is seen, also for right-to-left content). The last line
        /// of a paragraph (also before a line break in the text) starts at the start edge, as does a line without a space
        /// between words unless <paramref name="letterSpacingForSingleWords"/> spreads such a line by letter spacing.
        /// Copied and extracted text keeps one space between words (the space glyph stays, only its position moves).
        /// </summary>
        public void AlignJustify(bool letterSpacingForSingleWords = false)
        {
            Alignment = null;
            Justify = true;
            JustifyWithLetterSpacing = letterSpacingForSingleWords;
        }

        /// <summary>
        /// Space between paragraphs: between the parts of the text separated by a line break (<c>\n</c>), added to the
        /// line height. Default 0.
        /// </summary>
        public void ParagraphSpacing(float value, Unit unit = Unit.Point)
        {
            Spacing = value.ToPoints(unit);
        }

        /// <summary>
        /// Indents the first line of every paragraph (each part of the text after a line break) by
        /// <paramref name="value"/>, at the start edge (the right edge for right-to-left content). The paragraph keeps its
        /// width: the first line has less room. Default 0.
        /// </summary>
        public void FirstLineIndent(float value, Unit unit = Unit.Point)
        {
            var points = value.ToPoints(unit);

            if (points < 0 || float.IsNaN(points) || float.IsInfinity(points))
                throw new ArgumentOutOfRangeException(nameof(value), value, "The first-line indent must be zero or positive.");

            FirstLineIndentValue = points;
        }

        /// <summary>
        /// Shows at most <paramref name="maxLines"/> lines of the text (all paragraphs together). When the text is longer,
        /// the last line shown is broken again so that <paramref name="ellipsis"/> fits after it, in the style of that line's
        /// last span; the rest of the text is not drawn. The default "…" (U+2026) becomes "..." in a font without that glyph.
        /// </summary>
        public void ClampLines(int maxLines, string ellipsis = "…")
        {
            Clamp = new TextClamp(maxLines, ellipsis);
        }

        private bool AutoParagraphDirection { get; set; }

        /// <summary>
        /// Each paragraph of this text takes its direction from its first strong character (Unicode UAX #9, rules P2 and
        /// P3; characters inside isolates are skipped): a paragraph that starts with Hebrew or Arabic is right to left,
        /// one that starts with a Latin letter left to right, whatever the content direction is. A paragraph without a
        /// strong character (digits, punctuation) keeps the content direction (<c>ContentFromRightToLeft</c>). The
        /// direction also sets the default alignment (right for a right-to-left paragraph).
        /// </summary>
        public void ParagraphDirectionFromText()
        {
            AutoParagraphDirection = true;
        }

        private void AddItemToLastTextBlock(ITextBlockItem item)
        {
            if (TextBlocks.Count == 0)
                TextBlocks.Add(new TextBlock());

            var lastTextBlock = TextBlocks[TextBlocks.Count - 1];

            // TextBlock with only one Span with empty text is a special case.
            // It represents an empty line with a given text style (e.g. text height).
            // When more content is put to text block, the first items should be ignored (removed in this case).
            // This change fixes inconsistent line height problem.
            if (lastTextBlock.Items.Count == 1 && lastTextBlock.Items[0] is TextBlockSpan { Text: "" })
            {
                lastTextBlock.Items[0] = item;
                return;
            }

            lastTextBlock.Items.Add(item);
        }

        [Obsolete("This element has been renamed since version 2022.3. Please use the overload that returns a TextSpanDescriptor object which allows to specify text style.")]
        public void Span(string? text, TextStyle style)
        {
            Span(text).Style(style);
        }

        public TextSpanDescriptor Span(string? text)
        {
            if (text == null)
                return new TextSpanDescriptor(_ => { });

            // the common case, one line: no lists (a grid export has tens of thousands of such texts)
            if (text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
            {
                var span = new TextBlockSpan { Text = text };
                AddItemToLastTextBlock(span);
                return new TextSpanDescriptor(x => span.Style = x);
            }

            var items = text
                .Replace("\r", string.Empty)
                .Split(new[] { '\n' }, StringSplitOptions.None)
                .Select(x => new TextBlockSpan
                {
                    Text = x
                })
                .ToList();

            AddItemToLastTextBlock(items.First());

            items
                .Skip(1)
                .Select(x => new TextBlock
                {
                    Items = new List<ITextBlockItem> { x }
                })
                .ToList()
                .ForEach(TextBlocks.Add);

            return new TextSpanDescriptor(x => items.ForEach(y => y.Style = x));
        }

        public TextSpanDescriptor Line(string? text)
        {
            text ??= string.Empty;
            return Span(text + Environment.NewLine);
        }

        public TextSpanDescriptor EmptyLine()
        {
            return Span(Environment.NewLine);
        }

        private TextPageNumberDescriptor PageNumber(Func<IPageContext, int?> pageNumber, bool dependsOnLaterPages = true)
        {
            var textBlockItem = new TextBlockPageNumber { DependsOnLaterPages = dependsOnLaterPages };
            AddItemToLastTextBlock(textBlockItem);

            return new TextPageNumberDescriptor(x => textBlockItem.Style = x, x => textBlockItem.Source = context => x(pageNumber(context)));
        }

        public TextPageNumberDescriptor CurrentPageNumber()
        {
            return PageNumber(x => x.CurrentPage, dependsOnLaterPages: false);
        }

        public TextPageNumberDescriptor TotalPages()
        {
            return PageNumber(x => x.GetLocation(PageContext.DocumentLocation)?.Length);
        }

        [Obsolete("This element has been renamed since version 2022.3. Please use the BeginPageNumberOfSection method.")]
        public void PageNumberOfLocation(string locationName, TextStyle? style = null)
        {
            BeginPageNumberOfSection(locationName).Style(style);
        }

        public TextPageNumberDescriptor BeginPageNumberOfSection(string locationName)
        {
            return PageNumber(x => x.GetLocation(locationName)?.PageStart);
        }

        public TextPageNumberDescriptor EndPageNumberOfSection(string locationName)
        {
            return PageNumber(x => x.GetLocation(locationName)?.PageEnd);
        }

        public TextPageNumberDescriptor PageNumberWithinSection(string locationName)
        {
            return PageNumber(x => x.CurrentPage + 1 - x.GetLocation(locationName)?.PageStart);
        }

        public TextPageNumberDescriptor TotalPagesWithinSection(string locationName)
        {
            return PageNumber(x => x.GetLocation(locationName)?.Length);
        }

        public TextSpanDescriptor SectionLink(string? text, string sectionName)
        {
            if (IsNullOrEmpty(sectionName))
                throw new ArgumentException("Section name cannot be null or empty", nameof(sectionName));

            if (IsNullOrEmpty(text))
                return new TextSpanDescriptor(_ => { });

            var textBlockItem = new TextBlockSectionLink
            {
                Text = text,
                SectionName = sectionName
            };

            AddItemToLastTextBlock(textBlockItem);
            return new TextSpanDescriptor(x => textBlockItem.Style = x);
        }

        [Obsolete("This element has been renamed since version 2022.3. Please use the SectionLink method.")]
        public void InternalLocation(string? text, string locationName, TextStyle? style = null)
        {
            SectionLink(text, locationName).Style(style);
        }

        public TextSpanDescriptor Hyperlink(string? text, string url)
        {
            if (IsNullOrEmpty(url))
                throw new ArgumentException("Url cannot be null or empty", nameof(url));

            if (IsNullOrEmpty(text))
                return new TextSpanDescriptor(_ => { });

            var textBlockItem = new TextBlockHyperlink
            {
                Text = text,
                Url = url
            };

            AddItemToLastTextBlock(textBlockItem);
            return new TextSpanDescriptor(x => textBlockItem.Style = x);
        }

        [Obsolete("This element has been renamed since version 2022.3. Please use the Hyperlink method.")]
        public void ExternalLocation(string? text, string url, TextStyle? style = null)
        {
            Hyperlink(text, url).Style(style);
        }

        public IContainer Element()
        {
            var container = new Container();

            AddItemToLastTextBlock(new TextBlockElement
            {
                Element = container
            });

            return container.AlignBottom().MinimalBox();
        }

        internal void Compose(IContainer container)
        {
            // one settings object for all blocks of the text, none for a text without paragraph settings
            var paragraph = Justify || FirstLineIndentValue != 0 || Clamp != null
                ? new TextParagraphSettings
                {
                    Justify = Justify,
                    JustifyWithLetterSpacing = JustifyWithLetterSpacing,
                    FirstLineIndent = FirstLineIndentValue,
                    Clamp = Clamp
                }
                : null;

            foreach (var textBlock in TextBlocks)
            {
                textBlock.Alignment ??= Alignment;
                textBlock.Paragraph = paragraph;
                Clamp?.Blocks.Add(textBlock);
                textBlock.AutoParagraphDirection |= AutoParagraphDirection;
            }

            if (DefaultStyle != null)
                container = container.DefaultTextStyle(DefaultStyle);

            if (TextBlocks.Count == 1)
            {
                container.Element(TextBlocks[0]);
                return;
            }

            container.Column(column =>
            {
                column.Spacing(Spacing);

                foreach (var textBlock in TextBlocks)
                    column.Item().Element(textBlock);
            });
        }
    }

    public static class TextExtensions
    {
        public static void Text(this IContainer element, Action<TextDescriptor> content)
        {
            var descriptor = new TextDescriptor();

            if (element is Alignment alignment)
                descriptor.Alignment = alignment.Horizontal;

            content?.Invoke(descriptor);
            descriptor.Compose(element);
        }

        [Obsolete("This method has been deprecated since version 2022.3. Please use the overload that returns a TextSpanDescriptor object which allows to specify text style.")]
        public static void Text(this IContainer element, object? text, TextStyle style)
        {
            element.Text(text).Style(style);
        }

        [Obsolete("This method has been deprecated since version 2022.12. Please use an overload where the text parameter is passed explicitly as a string.")]
        public static TextSpanDescriptor Text(this IContainer element, object? text)
        {
            return element.Text(text?.ToString());
        }

        public static TextSpanDescriptor Text(this IContainer element, string? text)
        {
            var descriptor = (TextSpanDescriptor) null!;
            element.Text(x => descriptor = x.Span(text));
            return descriptor;
        }
    }
}
