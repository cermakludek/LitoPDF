using System;
using System.Text;

namespace LitoPDF.Infrastructure
{
    /// <summary>
    /// The OpenType features a text style sets explicitly (OpenType specification, "Feature tags"): an immutable list of
    /// (tag, value) pairs sorted by tag, compared by value, so it can be part of the <see cref="TextStyle"/> record that keys
    /// the font and shaper caches. A value of 0 turns a feature off, 1 turns it on, a higher value picks an alternate
    /// (e.g. <c>salt</c> 2). Features the set does not name keep the shaper's defaults: <c>liga</c> and <c>clig</c> off,
    /// every other feature as HarfBuzz applies it for the script (e.g. <c>kern</c>, <c>calt</c>, <c>mark</c> on).
    /// </summary>
    internal sealed class FontFeatureSet : IEquatable<FontFeatureSet>
    {
        private readonly (string Tag, int Value)[] _entries;
        private readonly int _hashCode;

        private FontFeatureSet((string Tag, int Value)[] entries)
        {
            _entries = entries;

            var hash = new HashCode();
            foreach (var (tag, value) in entries)
            {
                hash.Add(tag, StringComparer.Ordinal);
                hash.Add(value);
            }

            _hashCode = hash.ToHashCode();
        }

        public static FontFeatureSet Empty { get; } = new([]);

        public int Count => _entries.Length;

        public (string Tag, int Value) this[int index] => _entries[index];

        /// <summary>The value of a feature, or null when the set does not name it.</summary>
        public int? ValueOf(string tag)
        {
            foreach (var (entryTag, value) in _entries)
            {
                if (string.Equals(entryTag, tag, StringComparison.Ordinal))
                    return value;
            }

            return null;
        }

        /// <summary>This set with one feature set to a value (replacing the value the set had for it).</summary>
        public FontFeatureSet With(string tag, int value)
        {
            ValidateTag(tag);

            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, "A feature value must be 0 (off), 1 (on) or the number of an alternate.");

            var entries = new (string Tag, int Value)[_entries.Length + 1];
            var count = 0;
            var inserted = false;

            foreach (var entry in _entries)
            {
                var order = string.CompareOrdinal(entry.Tag, tag);

                if (order == 0)
                    continue;

                if (order > 0 && !inserted)
                {
                    entries[count++] = (tag, value);
                    inserted = true;
                }

                entries[count++] = entry;
            }

            if (!inserted)
                entries[count++] = (tag, value);

            Array.Resize(ref entries, count);
            return new FontFeatureSet(entries);
        }

        /// <summary>
        /// The union of two sets; for a feature both name, the value of <paramref name="winner"/> is kept. Either may be null.
        /// </summary>
        public static FontFeatureSet? Merge(FontFeatureSet? winner, FontFeatureSet? other)
        {
            if (other == null || other.Count == 0)
                return winner ?? other;

            if (winner == null || winner.Count == 0)
                return other;

            if (winner.Equals(other))
                return winner;

            var result = other;

            foreach (var (tag, value) in winner._entries)
                result = result.With(tag, value);

            return result;
        }

        /// <summary>An OpenType feature tag is four characters in the range U+0020–U+007E (OpenType, "Data types": Tag).</summary>
        internal static void ValidateTag(string tag)
        {
            ArgumentNullException.ThrowIfNull(tag);

            if (tag.Length != 4)
                throw new ArgumentException($"An OpenType feature tag has exactly four characters (e.g. 'liga', 'tnum'): '{tag}'.", nameof(tag));

            foreach (var c in tag)
            {
                if (c < 0x20 || c > 0x7E)
                    throw new ArgumentException($"An OpenType feature tag consists of printable ASCII characters: '{tag}'.", nameof(tag));
            }
        }

        public bool Equals(FontFeatureSet? other)
        {
            if (ReferenceEquals(this, other))
                return true;

            if (other == null || other._hashCode != _hashCode || other._entries.Length != _entries.Length)
                return false;

            for (var i = 0; i < _entries.Length; i++)
            {
                if (!string.Equals(_entries[i].Tag, other._entries[i].Tag, StringComparison.Ordinal) || _entries[i].Value != other._entries[i].Value)
                    return false;
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is FontFeatureSet other && Equals(other);

        public override int GetHashCode() => _hashCode;

        public override string ToString()
        {
            var text = new StringBuilder();

            foreach (var (tag, value) in _entries)
            {
                if (text.Length > 0)
                    text.Append(' ');

                text.Append(value == 0 ? "-" : "+").Append(tag);

                if (value > 1)
                    text.Append('=').Append(value);
            }

            return text.ToString();
        }
    }
}
