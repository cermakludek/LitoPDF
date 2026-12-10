using System;
using System.Security.Cryptography;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// Password protection of a PDF written by LitoPDF's own writer (<see cref="DocumentMetadata.Encryption"/>,
    /// <see cref="Fluent.PdfMerge.Encrypt(PdfEncryption)"/>): AES-256, the standard security handler revision 6
    /// (ISO 32000-2; PDF 1.7 with the Adobe extension level 3, which current viewers read).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The <see cref="UserPassword"/> opens the document; with no user password anyone can open it, and the
    /// <see cref="Permissions"/> tell the viewer what to allow. The <see cref="OwnerPassword"/> grants every right. Viewers
    /// honour the permissions voluntarily: they protect against casual changes, not against a determined user.
    /// </para>
    /// <para>PDF/A forbids encryption: a document with a PDF/A conformance and an encryption is refused.</para>
    /// </remarks>
    public sealed class PdfEncryption
    {
        /// <summary>The password needed to open the document; null or empty: the document opens without a password.</summary>
        public string? UserPassword { get; init; }

        /// <summary>
        /// The password that grants all permissions (to change the protection). Null or empty: a random password nobody knows,
        /// so the permissions cannot be lifted with a password.
        /// </summary>
        public string? OwnerPassword { get; init; }

        /// <summary>What a user who opened the document with the user password (or without one) may do. Default: everything.</summary>
        public PdfPermissions Permissions { get; init; } = PdfPermissions.All;

        /// <summary>
        /// Whether the XMP metadata stream is encrypted too (default true). False keeps it readable for search engines and
        /// document management systems without the password.
        /// </summary>
        public bool EncryptMetadata { get; init; } = true;

        /// <summary>
        /// The source of the file key, the salts and the initialisation vectors. Default (null): a cryptographically secure
        /// generator. Set a deterministic generator only in tests, to get byte-identical output; never in production.
        /// </summary>
        public RandomNumberGenerator? RandomNumberGenerator { get; init; }

        /// <summary>The value of <c>/P</c> (ISO 32000-1 table 22): the permission bits, bits 7–8 and 13–32 set, bits 1–2 clear.</summary>
        internal int PermissionValue => unchecked((int)(0xFFFFF0C0u | ((uint)Permissions & (uint)PdfPermissions.All)));
    }

    /// <summary>
    /// The user access permissions of an encrypted PDF (ISO 32000-1 section 7.6.3.2, table 22); the values are the bits of
    /// <c>/P</c>.
    /// </summary>
    [Flags]
    public enum PdfPermissions
    {
        /// <summary>Nothing beyond viewing.</summary>
        None = 0,

        /// <summary>Print (bit 3); without <see cref="PrintHighQuality"/> only a low-resolution print.</summary>
        Print = 1 << 2,

        /// <summary>Change the document other than by the operations of <see cref="Annotate"/>, <see cref="FillForms"/> and <see cref="Assemble"/> (bit 4).</summary>
        Modify = 1 << 3,

        /// <summary>Copy or extract text and graphics (bit 5).</summary>
        CopyContent = 1 << 4,

        /// <summary>Add or change annotations and fill in form fields (bit 6).</summary>
        Annotate = 1 << 5,

        /// <summary>Fill in existing form fields, signature fields included, even without <see cref="Annotate"/> (bit 9).</summary>
        FillForms = 1 << 8,

        /// <summary>Extract text and graphics for accessibility (screen readers; bit 10).</summary>
        ExtractForAccessibility = 1 << 9,

        /// <summary>Assemble the document: insert, rotate or delete pages, create bookmarks and thumbnails (bit 11).</summary>
        Assemble = 1 << 10,

        /// <summary>Print in full quality (bit 12), together with <see cref="Print"/>.</summary>
        PrintHighQuality = 1 << 11,

        /// <summary>Every permission.</summary>
        All = Print | Modify | CopyContent | Annotate | FillForms | ExtractForAccessibility | Assemble | PrintHighQuality
    }
}
