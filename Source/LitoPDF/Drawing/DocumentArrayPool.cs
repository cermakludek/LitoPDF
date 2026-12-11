using System;
using System.Collections.Generic;
using System.Numerics;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// Arrays reused within one document (WI-07358): the shaping results of the text still to be drawn. A document is
    /// generated on one thread, and at any moment only the text of a few pages is shaped and not yet drawn, so a plain
    /// stack per power-of-two size keeps exactly as many arrays as that peak needs. <c>ArrayPool.Shared</c> is no good here:
    /// it keeps only a few arrays per size and core (on the one core of production most returns would be dropped, and
    /// most rents would allocate).
    /// </summary>
    internal sealed class DocumentArrayPool<T>
    {
        private const int MinimumLength = 16;
        private readonly Stack<T[]>?[] _buckets = new Stack<T[]>?[32];

        /// <summary>An array of at least <paramref name="length"/> elements (a power of two, at least 16), not cleared.</summary>
        public T[] Rent(int length)
        {
            var bucket = Bucket(length);
            return _buckets[bucket] is { Count: > 0 } stack ? stack.Pop() : new T[1 << bucket];
        }

        public void Return(T[] array)
        {
            var bucket = Bucket(array.Length);

            // only arrays this pool made (their length is exactly the bucket's)
            if (array.Length != 1 << bucket)
                return;

            (_buckets[bucket] ??= new Stack<T[]>()).Push(array);
        }

        private static int Bucket(int length) => BitOperations.Log2(BitOperations.RoundUpToPowerOf2((uint)Math.Max(length, MinimumLength)));
    }
}
