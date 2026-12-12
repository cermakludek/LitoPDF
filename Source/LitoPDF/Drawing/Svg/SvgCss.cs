using System;
using System.Collections.Generic;
using System.Text;

namespace LitoPDF.Drawing.Svg
{
    /// <summary>
    /// The subset of CSS that SVG files use for styling (CSS 2.1 sections 4.1 and 6, Selectors level 3): declarations of the
    /// <c>style</c> attribute and rules of <c>&lt;style&gt;</c> elements with simple selectors — the universal selector,
    /// a type, <c>.class</c> and <c>#id</c>, compounds of them (<c>rect.bar</c>) and selector lists. A selector with a
    /// combinator, an attribute selector or a pseudo-class is not supported and its rule does not apply; at-rules
    /// (<c>@media</c>, <c>@import</c>, <c>@font-face</c> …) are skipped whole, so nothing is ever fetched.
    /// </summary>
    internal sealed class SvgStyleSheet
    {
        private readonly List<Rule> _rules = [];

        private sealed record Rule(SimpleSelector Selector, int Specificity, int Order, List<KeyValuePair<string, string>> Declarations);

        private sealed record SimpleSelector(string? Type, string? Id, string[] Classes)
        {
            public bool Matches(SvgNode node)
            {
                if (Type != null && Type != node.Name)
                    return false;

                if (Id != null && Id != node.Id)
                    return false;

                foreach (var name in Classes)
                {
                    if (Array.IndexOf(node.Classes, name) < 0)
                        return false;
                }

                return true;
            }
        }

        public bool IsEmpty => _rules.Count == 0;

        public void Add(string css)
        {
            css = StripComments(css);
            var position = 0;

            while (position < css.Length)
            {
                var open = css.IndexOf('{', position);
                if (open < 0)
                    break;

                var prelude = css[position..open].Trim();
                var close = MatchingBrace(css, open);
                var body = close < 0 ? css[(open + 1)..] : css[(open + 1)..close];
                position = close < 0 ? css.Length : close + 1;

                // an at-rule with a block (@media, @font-face, @supports …): skipped with its block
                if (prelude.StartsWith('@'))
                {
                    // an at-rule without a block ends at its semicolon (e.g. @import url(...);) and the rule after it
                    // starts behind that semicolon
                    var semicolon = prelude.LastIndexOf(';');
                    if (semicolon < 0)
                        continue;

                    prelude = prelude[(semicolon + 1)..].Trim();
                    if (prelude.Length == 0 || prelude.StartsWith('@'))
                        continue;
                }

                var declarations = ParseDeclarations(body);
                if (declarations.Count == 0)
                    continue;

                foreach (var selectorText in prelude.Split(','))
                {
                    if (TryParseSelector(selectorText.Trim(), out var selector, out var specificity))
                        _rules.Add(new Rule(selector, specificity, _rules.Count, declarations));
                }
            }
        }

        /// <summary>Applies the matching rules to <paramref name="target"/> in cascade order: specificity, then order.</summary>
        public void Apply(SvgNode node, Dictionary<string, string> target)
        {
            List<Rule>? matching = null;

            foreach (var rule in _rules)
            {
                if (rule.Selector.Matches(node))
                    (matching ??= []).Add(rule);
            }

            if (matching == null)
                return;

            matching.Sort((a, b) => a.Specificity != b.Specificity ? a.Specificity.CompareTo(b.Specificity) : a.Order.CompareTo(b.Order));

            foreach (var rule in matching)
            {
                foreach (var (name, value) in rule.Declarations)
                    target[name] = value;
            }
        }

        private static bool TryParseSelector(string text, out SimpleSelector selector, out int specificity)
        {
            selector = null!;
            specificity = 0;

            if (text.Length == 0)
                return false;

            string? type = null;
            string? id = null;
            var classes = new List<string>();
            var position = 0;

            if (text[0] == '*')
            {
                position = 1;
            }
            else if (IsNameCharacter(text[0]))
            {
                type = ReadName(text, ref position);
                specificity += 1;
            }

            while (position < text.Length)
            {
                var marker = text[position++];
                var name = ReadName(text, ref position);
                if (name.Length == 0)
                    return false;

                switch (marker)
                {
                    case '.':
                        classes.Add(name);
                        specificity += 100;
                        break;
                    case '#':
                        id = name;
                        specificity += 10_000;
                        break;
                    default:
                        // a combinator, attribute selector or pseudo-class
                        return false;
                }
            }

            selector = new SimpleSelector(type, id, [.. classes]);
            return true;

            static string ReadName(string text, ref int position)
            {
                var start = position;
                while (position < text.Length && IsNameCharacter(text[position]))
                    position++;

                return text[start..position];
            }

            static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c is '-' or '_';
        }

        /// <summary>
        /// The declarations of a block or a <c>style</c> attribute: <c>name: value</c> separated by semicolons (not inside
        /// quotes or parentheses); names in lower case, <c>!important</c> removed (it is not supported and the declaration
        /// counts as a normal one).
        /// </summary>
        public static List<KeyValuePair<string, string>> ParseDeclarations(string text)
        {
            var result = new List<KeyValuePair<string, string>>();
            text = StripComments(text);

            foreach (var declaration in SplitTopLevel(text, ';'))
            {
                var colon = declaration.IndexOf(':');
                if (colon <= 0)
                    continue;

                var name = declaration[..colon].Trim().ToLowerInvariant();
                var value = declaration[(colon + 1)..].Trim();

                var important = value.LastIndexOf("!important", StringComparison.OrdinalIgnoreCase);
                if (important >= 0)
                    value = value[..important].Trim();

                if (name.Length > 0 && value.Length > 0)
                    result.Add(new KeyValuePair<string, string>(name, value));
            }

            return result;
        }

        private static List<string> SplitTopLevel(string text, char separator)
        {
            var result = new List<string>();
            var depth = 0;
            char quote = '\0';
            var start = 0;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];

                if (quote != '\0')
                {
                    if (c == quote)
                        quote = '\0';
                    continue;
                }

                switch (c)
                {
                    case '"' or '\'':
                        quote = c;
                        break;
                    case '(':
                        depth++;
                        break;
                    case ')':
                        depth = Math.Max(0, depth - 1);
                        break;
                    default:
                        if (c == separator && depth == 0)
                        {
                            result.Add(text[start..i]);
                            start = i + 1;
                        }

                        break;
                }
            }

            result.Add(text[start..]);
            return result;
        }

        private static int MatchingBrace(string css, int open)
        {
            var depth = 0;
            for (var i = open; i < css.Length; i++)
            {
                if (css[i] == '{')
                    depth++;
                else if (css[i] == '}' && --depth == 0)
                    return i;
            }

            return -1;
        }

        private static string StripComments(string css)
        {
            if (!css.Contains("/*", StringComparison.Ordinal))
                return css;

            var builder = new StringBuilder(css.Length);
            var position = 0;

            while (position < css.Length)
            {
                var start = css.IndexOf("/*", position, StringComparison.Ordinal);
                if (start < 0)
                {
                    builder.Append(css, position, css.Length - position);
                    break;
                }

                builder.Append(css, position, start - position);
                var end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
                position = end < 0 ? css.Length : end + 2;
            }

            return builder.ToString();
        }
    }
}
