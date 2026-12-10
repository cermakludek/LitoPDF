using System;

namespace LitoPDF.Drawing.Exceptions
{
    /// <summary>
    /// An existing PDF given to <see cref="Fluent.PdfMerge"/> cannot be read: it is not a PDF, it is damaged beyond repair,
    /// it needs a password that was not given or is wrong, or it uses a security handler LitoPDF does not support.
    /// </summary>
    public class PdfReadException : Exception
    {
        internal PdfReadException(string message) : base(message)
        {
        }

        internal PdfReadException(string message, Exception inner) : base(message, inner)
        {
        }
    }
}
