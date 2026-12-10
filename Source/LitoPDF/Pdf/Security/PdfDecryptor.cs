using System;
using System.Security.Cryptography;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Reading;

namespace LitoPDF.Pdf.Security
{
    /// <summary>
    /// Decrypts the strings and streams of an encrypted source PDF (ISO 32000-1 section 7.6, standard security handler
    /// revisions 2–6). Opens with the given password as user or owner password, or with the empty user password.
    /// </summary>
    internal sealed class PdfDecryptor
    {
        private enum Method { None, Rc4, Aes128, Aes256 }

        private readonly byte[] _fileKey;
        private readonly Method _streams;
        private readonly Method _strings;

        public bool EncryptMetadata { get; }

        private PdfDecryptor(byte[] fileKey, Method streams, Method strings, bool encryptMetadata)
        {
            _fileKey = fileKey;
            _streams = streams;
            _strings = strings;
            EncryptMetadata = encryptMetadata;
        }

        public static PdfDecryptor Create(PdfDictionary encrypt, byte[] firstId, string? password, Func<PdfObject?, PdfObject?> resolve)
        {
            var filter = (resolve(encrypt["Filter"]) as PdfName)?.Value;
            if (filter != "Standard")
                throw new PdfReadException($"The PDF is encrypted with the security handler '{filter ?? "(none)"}'; only the standard (password) security handler is supported.");

            var v = PdfFilters.Integer(resolve(encrypt["V"]), 0);
            var revision = PdfFilters.Integer(resolve(encrypt["R"]), 0);
            var permissions = PdfFilters.Integer(resolve(encrypt["P"]), 0);
            var encryptMetadata = resolve(encrypt["EncryptMetadata"]) is not PdfBoolean { Value: false };
            var owner = Bytes(resolve(encrypt["O"]));
            var user = Bytes(resolve(encrypt["U"]));

            Method streams, strings;
            int keyLength;

            switch (v)
            {
                case 1:
                case 2:
                    streams = strings = Method.Rc4;
                    keyLength = v == 1 ? 5 : PdfFilters.Integer(resolve(encrypt["Length"]), 40) / 8;
                    break;
                case 4:
                case 5:
                    var filters = resolve(encrypt["CF"]) as PdfDictionary;
                    streams = CryptFilterMethod(filters, (resolve(encrypt["StmF"]) as PdfName)?.Value, resolve);
                    strings = CryptFilterMethod(filters, (resolve(encrypt["StrF"]) as PdfName)?.Value, resolve);
                    keyLength = v == 5 ? 32 : 16;
                    break;
                default:
                    throw new PdfReadException($"The PDF uses the encryption algorithm /V {v}, which is not supported.");
            }

            keyLength = Math.Clamp(keyLength, 5, 32);

            if (revision >= 5)
            {
                var key = StandardSecurityHandler.ComputeKeyR6(password ?? string.Empty, owner, user,
                    Bytes(resolve(encrypt["OE"])), Bytes(resolve(encrypt["UE"])), revision);

                // a wrong given password: the empty user password may still open the file
                if (key == null && !string.IsNullOrEmpty(password))
                    key = StandardSecurityHandler.ComputeKeyR6(string.Empty, owner, user, Bytes(resolve(encrypt["OE"])), Bytes(resolve(encrypt["UE"])), revision);

                return new PdfDecryptor(key ?? throw WrongPassword(password), streams, strings, encryptMetadata);
            }

            if (revision is < 2 or > 4)
                throw new PdfReadException($"The PDF uses the standard security handler revision {revision}, which is not supported.");

            // the given password as user password, as owner password, then the empty user password
            foreach (var candidate in password == null ? new[] { string.Empty } : new[] { password, string.Empty })
            {
                var asUser = StandardSecurityHandler.ComputeKeyR4(StandardSecurityHandler.PadPassword(candidate), owner, permissions, firstId, revision, keyLength, encryptMetadata);
                if (StandardSecurityHandler.CheckUserKeyR4(asUser, user, firstId, revision))
                    return new PdfDecryptor(asUser, streams, strings, encryptMetadata);

                if (candidate.Length == 0)
                    continue;

                var userPassword = StandardSecurityHandler.UserPasswordFromOwnerR4(candidate, owner, revision, keyLength);
                var asOwner = StandardSecurityHandler.ComputeKeyR4(userPassword, owner, permissions, firstId, revision, keyLength, encryptMetadata);
                if (StandardSecurityHandler.CheckUserKeyR4(asOwner, user, firstId, revision))
                    return new PdfDecryptor(asOwner, streams, strings, encryptMetadata);
            }

            throw WrongPassword(password);
        }

        private static PdfReadException WrongPassword(string? password) => new(string.IsNullOrEmpty(password)
            ? "The PDF is encrypted and needs a password to open; give it with PdfSource (password)."
            : "The PDF is encrypted and the given password is neither its user nor its owner password.");

        private static Method CryptFilterMethod(PdfDictionary? filters, string? name, Func<PdfObject?, PdfObject?> resolve)
        {
            // section 7.6.5: a missing StmF/StrF and the name Identity mean no encryption
            if (name == null || name == "Identity")
                return Method.None;

            if (resolve(filters?[name]) is not PdfDictionary filter)
                throw new PdfReadException($"The crypt filter /{name} of the PDF is not defined.");

            return (resolve(filter["CFM"]) as PdfName)?.Value switch
            {
                "V2" => Method.Rc4,
                "AESV2" => Method.Aes128,
                "AESV3" => Method.Aes256,
                null or "None" => Method.None,
                var other => throw new PdfReadException($"The crypt filter method /{other} is not supported.")
            };
        }

        private static byte[] Bytes(PdfObject? value) => (value as PdfString)?.Bytes ?? [];

        public byte[] DecryptString(byte[] data, int number, int generation) => Decrypt(_strings, data, number, generation);

        public byte[] DecryptStream(byte[] data, int number, int generation) => Decrypt(_streams, data, number, generation);

        private byte[] Decrypt(Method method, byte[] data, int number, int generation)
        {
            switch (method)
            {
                case Method.None:
                    return data;
                case Method.Rc4:
                    return Rc4.Apply(StandardSecurityHandler.ObjectKey(_fileKey, number, generation, aes: false), data);
                case Method.Aes128:
                    return AesDecrypt(StandardSecurityHandler.ObjectKey(_fileKey, number, generation, aes: true), data);
                default:
                    return AesDecrypt(_fileKey, data);
            }
        }

        /// <summary>AES-CBC with the IV in the first 16 bytes and PKCS#7 padding (section 7.6.2), lenient with a damaged tail.</summary>
        private static byte[] AesDecrypt(byte[] key, byte[] data)
        {
            // the IV and at least one block (an empty text is the IV and a block of padding)
            return data.Length < 32 ? [] : DecryptBlocks(key, data);

            static byte[] DecryptBlocks(byte[] key, byte[] data)
            {
                var length = (data.Length - 16) / 16 * 16;
                using var aes = Aes.Create();
                aes.Key = key;
                var plain = aes.DecryptCbc(data.AsSpan(16, length), data.AsSpan(0, 16), PaddingMode.None);

                if (plain.Length == 0)
                    return plain;

                var pad = plain[^1];
                if (pad is >= 1 and <= 16 && pad <= plain.Length)
                {
                    var valid = true;
                    for (var i = plain.Length - pad; i < plain.Length; i++)
                        valid &= plain[i] == pad;

                    if (valid)
                        return plain.AsSpan(0, plain.Length - pad).ToArray();
                }

                return plain;
            }
        }
    }
}
