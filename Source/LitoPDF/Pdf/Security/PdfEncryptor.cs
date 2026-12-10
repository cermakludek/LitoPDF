using System;
using System.Security.Cryptography;
using LitoPDF.Drawing;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Security
{
    /// <summary>
    /// Encrypts the strings and streams the <see cref="PdfFileWriter"/> writes with AES-256 (standard security handler
    /// revision 6, crypt filter method AESV3; ISO 32000-2 section 7.6): every string and every stream is AES-256-CBC with a
    /// random 16-byte IV in front and PKCS#7 padding, all under the one file key (revision 6 has no per-object keys).
    /// Not encrypted (section 7.6.1): the encryption dictionary itself, the strings of the trailer (<c>/ID</c>), and the
    /// metadata stream when <see cref="PdfEncryption.EncryptMetadata"/> is false.
    /// </summary>
    internal sealed class PdfEncryptor : IDisposable
    {
        private readonly byte[] _fileKey;
        private readonly RandomNumberGenerator _random;
        private readonly bool _ownsRandom;
        private readonly Aes _aes;

        public PdfEncryptor(PdfEncryption encryption)
        {
            _ownsRandom = encryption.RandomNumberGenerator == null;
            _random = encryption.RandomNumberGenerator ?? RandomNumberGenerator.Create();

            var ownerPassword = string.IsNullOrEmpty(encryption.OwnerPassword)
                ? Convert.ToHexString(StandardSecurityHandler.Random(_random, 16))
                : encryption.OwnerPassword;

            EncryptMetadata = encryption.EncryptMetadata;
            var values = StandardSecurityHandler.CreateR6(encryption.UserPassword ?? string.Empty, ownerPassword,
                encryption.PermissionValue, EncryptMetadata, _random);
            _fileKey = values.FileKey;

            _aes = Aes.Create();
            _aes.Key = _fileKey;

            var cryptFilter = new PdfDictionary()
                .SetName("Type", "CryptFilter")
                .SetName("CFM", "AESV3")
                .SetName("AuthEvent", "DocOpen");

            Dictionary = new PdfDictionary()
                .SetName("Filter", "Standard")
                .Set("V", new PdfInteger(5))
                .Set("R", new PdfInteger(6))
                .Set("Length", new PdfInteger(256))
                .Set("CF", new PdfDictionary().Set("StdCF", cryptFilter))
                .SetName("StmF", "StdCF")
                .SetName("StrF", "StdCF")
                .Set("O", new PdfString(values.Owner, hex: true))
                .Set("U", new PdfString(values.User, hex: true))
                .Set("OE", new PdfString(values.OwnerEncrypted, hex: true))
                .Set("UE", new PdfString(values.UserEncrypted, hex: true))
                .Set("Perms", new PdfString(values.Perms, hex: true))
                .Set("P", new PdfInteger(encryption.PermissionValue))
                .Set("EncryptMetadata", EncryptMetadata ? null : PdfBoolean.False);
        }

        /// <summary>The encryption dictionary (table 20 and 21) for the trailer's <c>/Encrypt</c>; written unencrypted.</summary>
        public PdfDictionary Dictionary { get; }

        public bool EncryptMetadata { get; }

        /// <summary>
        /// The developer extension of the catalog (ISO 32000-1 section 7.12) that AES-256 needs in a PDF 1.7 file: the Adobe
        /// extension level 3 of base version 1.7.
        /// </summary>
        public static PdfDictionary Extensions() => new PdfDictionary()
            .Set("ADBE", new PdfDictionary()
                .SetName("BaseVersion", "1.7")
                .Set("ExtensionLevel", new PdfInteger(3)));

        /// <summary>Whether the stream with this dictionary is encrypted (all but the metadata stream when metadata stays readable).</summary>
        public bool EncryptsStream(PdfDictionary dictionary) =>
            EncryptMetadata || dictionary["Type"] is not PdfName { Value: "Metadata" };

        public byte[] Encrypt(ReadOnlySpan<byte> data)
        {
            Span<byte> iv = stackalloc byte[16];
            _random.GetBytes(iv);

            var length = _aes.GetCiphertextLengthCbc(data.Length, PaddingMode.PKCS7);
            var result = new byte[16 + length];
            iv.CopyTo(result);
            _aes.EncryptCbc(data, iv, result.AsSpan(16), PaddingMode.PKCS7);
            return result;
        }

        /// <summary>The object with every string in it encrypted (a copy of the dictionaries and arrays; the input stays as it is).</summary>
        public PdfObject EncryptStrings(PdfObject value)
        {
            switch (value)
            {
                case PdfString text:
                    return new PdfString(Encrypt(text.Bytes), hex: true);
                case PdfArray array:
                    var items = new PdfArray();
                    foreach (var item in array.Items)
                        items.Add(EncryptStrings(item));
                    return items;
                case PdfDictionary dictionary:
                    var copy = new PdfDictionary();
                    foreach (var (key, item) in dictionary.Entries)
                        copy.Set(key, EncryptStrings(item));
                    return copy;
                default:
                    return value;
            }
        }

        public void Dispose()
        {
            _aes.Dispose();
            if (_ownsRandom)
                _random.Dispose();
        }
    }
}
