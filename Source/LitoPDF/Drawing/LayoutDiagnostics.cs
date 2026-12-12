using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using LitoPDF.Drawing.Proxy;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// Explains a page on which nothing more fits: which element it is (the chain of elements from the page slot to it),
    /// the space it needs and the space it has. Runs only when the generation fails anyway, so it may change the element
    /// tree (it adds the debugging proxies when the document was not generated with debugging).
    /// </summary>
    internal static class LayoutDiagnostics
    {
        internal sealed record Finding(string Path, Size Available, Size? Needed, IReadOnlyList<string> Settings, string Trace);

        /// <summary>Lays the failed page out again with the debugging proxies and finds the element that does not fit.</summary>
        internal static Finding? Diagnose(Container content, PageContext pageContext, DebuggingState? debuggingState)
        {
            try
            {
                debuggingState ??= DocumentGenerator.ApplyDebugging(content);
                DocumentGenerator.ClearCaches(content);
                debuggingState.Reset();

                // measuring again gives the same answer: the state of the elements is that of the failed measurement;
                // without cached answers, so every measurement is recorded with its children
                pageContext.BypassCaches = true;
                content.Measure(Size.Max);

                if (debuggingState.Root is not { } root)
                    return null;

                var chain = new List<DebugStackItem>();
                var culprit = FindCulprit(root, chain);

                return new Finding(
                    DescribePath(chain),
                    culprit.AvailableSpace,
                    MeasureNeeded(culprit, pageContext),
                    DebuggingState.GetElementConfiguration(culprit.Element)
                        .Where(x => !x.StartsWith("Content Direction:", StringComparison.Ordinal))
                        .ToList(),
                    debuggingState.BuildTrace());
            }
            catch (Exception)
            {
                // the diagnosis is a courtesy: the layout exception is thrown with the general message
                return null;
            }
        }

        /// <summary>From the root down the measurements that did not fit: the deepest one whose children all fit is the culprit.</summary>
        private static DebugStackItem FindCulprit(DebugStackItem item, List<DebugStackItem> chain)
        {
            while (true)
            {
                chain.Add(item);

                DebugStackItem? wrapped = null;

                foreach (var child in item.Stack)
                {
                    if (child.SpacePlan.Type == SpacePlanType.Wrap)
                        wrapped = child;
                }

                if (wrapped == null)
                    return item;

                item = wrapped;
            }
        }

        /// <summary>
        /// The elements of the chain from the page slot on ("Page content", "Page header" …): named debug pointers in
        /// quotes, other elements by their type; plain containers and proxies are left out.
        /// </summary>
        private static string DescribePath(List<DebugStackItem> chain)
        {
            var names = new List<string>();

            foreach (var item in chain)
            {
                switch (item.Element)
                {
                    case DebugPointer pointer:
                        // the page's own layout above its slots is the same in every document: start at the slot
                        if (pointer.Target.StartsWith("Page ", StringComparison.Ordinal))
                            names.Clear();

                        names.Add($"\"{pointer.Target}\"");
                        break;

                    case ElementProxy:
                    case PageContentArea:
                        break;

                    case var element when element.GetType() == typeof(Container):
                        break;

                    case var element:
                        names.Add(element.GetType().Name);
                        break;
                }
            }

            return string.Join(" > ", names);
        }

        /// <summary>The size the element takes in the available width with unlimited height, else in unlimited space.</summary>
        private static Size? MeasureNeeded(DebugStackItem culprit, PageContext pageContext)
        {
            if (culprit.Element is not Element element)
                return null;

            pageContext.BeginProbe();

            try
            {
                var inWidth = element.Measure(new Size(culprit.AvailableSpace.Width, Size.Infinity));

                if (inWidth.Type == SpacePlanType.FullRender)
                    return new Size(inWidth.Width, inWidth.Height);

                var unlimited = element.Measure(Size.Max);

                return unlimited.Type == SpacePlanType.FullRender
                    ? new Size(unlimited.Width, unlimited.Height)
                    : null;
            }
            finally
            {
                pageContext.EndProbe();
            }
        }

        /// <summary>The message of the layout exception for a page on which nothing more fits.</summary>
        internal static string Message(int page, Finding? finding, Size? contentArea)
        {
            var builder = new StringBuilder();
            builder.Append(Invariant($"The content does not fit on page {page}: nothing more can be placed on it, and another page would not help. "));

            if (finding == null)
            {
                builder.Append("Some element requires more space than a page provides. ");
                builder.Append("Enable DocumentSettings.EnableDebugging to get the element trace.");
                return builder.ToString();
            }

            builder.Append("The element that does not fit: ");
            builder.Append(finding.Path.Length > 0 ? finding.Path : "(the page)");
            builder.Append(". ");

            if (finding.Needed is { } needed)
                builder.Append(Invariant($"It needs {Format(needed)}, "));
            else
                builder.Append(Invariant($"It needs more than {Format(Size.Max)}, "));

            builder.Append(Invariant($"the space available to it is {Format(finding.Available)}"));

            if (contentArea is { } area)
                builder.Append(Invariant($" (the content area of the page is {Format(area)})"));

            builder.Append(". ");

            if (finding.Settings.Count > 0)
                builder.Append("Its settings: ").Append(string.Join(", ", finding.Settings)).Append(". ");

            builder.Append("Make the element smaller or let its content be split across pages (a fixed or minimal size, " +
                           "ShowEntire, EnsureSpace or a row of a table can keep content together); ScaleToFit shrinks content to the space. " +
                           "The exception's ElementTrace shows the whole layout of the page.");

            return builder.ToString();
        }

        private static string Format(Size size) => Invariant($"{size.Width:0.##} x {size.Height:0.##} pt");

        private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
