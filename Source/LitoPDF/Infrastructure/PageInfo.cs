namespace LitoPDF.Infrastructure
{
    /// <summary>
    /// The page an element is laid out on, given to a page condition (<c>ShowIf(Func&lt;PageInfo, bool&gt;)</c>).
    /// </summary>
    public readonly struct PageInfo
    {
        /// <summary>The number of the page in the whole document, from 1.</summary>
        public int Number { get; }

        /// <summary>
        /// The number of pages of the document. A document that asks for it is laid out twice: a first pass counts the
        /// pages (see the remarks of <c>ShowIf(Func&lt;PageInfo, bool&gt;)</c>).
        /// </summary>
        public int TotalPages { get; }

        internal PageInfo(int number, int totalPages)
        {
            Number = number;
            TotalPages = totalPages;
        }

        /// <summary>Whether this is the first page of the document.</summary>
        public bool IsFirst => Number == 1;

        /// <summary>Whether this is the last page of the document.</summary>
        public bool IsLast => Number == TotalPages;

        /// <summary>Whether the page number is even (2, 4, …): in a book, a left-hand page.</summary>
        public bool IsEven => Number % 2 == 0;

        /// <summary>Whether the page number is odd (1, 3, …): in a book, a right-hand page.</summary>
        public bool IsOdd => Number % 2 == 1;

        public override string ToString() => $"page {Number} of {TotalPages}";
    }
}
