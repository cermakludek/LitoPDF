using System;
using System.Security.Cryptography;
using System.Text;

namespace LitoPDF.Pdf.Security
{
    /// <summary>
    /// The password algorithms of the standard security handler: ISO 32000-1 section 7.6.3 (revisions 2–4: MD5 and RC4,
    /// algorithms 1–7) and ISO 32000-2 section 7.6.4.3 (revision 6: SHA-2 and AES-256, algorithms 2.A, 2.B, 8–10), plus
    /// revision 5 of the Adobe Supplement to ISO 32000 (BaseVersion 1.7, ExtensionLevel 3), which uses plain SHA-256.
    /// </summary>
    internal static class StandardSecurityHandler
    {
        /// <summary>The 32-byte padding string of algorithm 2, step a.</summary>
        private static ReadOnlySpan<byte> Padding =>
        [
            0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
            0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A
        ];

        #region Revision 2–4

        /// <summary>A password of revision 2–4 padded or truncated to 32 bytes (algorithm 2, step a; PDFDocEncoding taken as Latin-1).</summary>
        internal static byte[] PadPassword(string password)
        {
            var result = new byte[32];
            var bytes = Encoding.Latin1.GetBytes(password);
            var length = Math.Min(bytes.Length, 32);
            bytes.AsSpan(0, length).CopyTo(result);
            Padding[..(32 - length)].CopyTo(result.AsSpan(length));
            return result;
        }

        /// <summary>Algorithm 2: the file key of revision 2–4 from a padded user password.</summary>
        internal static byte[] ComputeKeyR4(byte[] paddedPassword, byte[] owner, int permissions, byte[] firstId, int revision, int keyLength, bool encryptMetadata)
        {
            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            md5.AppendData(paddedPassword);
            md5.AppendData(owner.AsSpan(0, Math.Min(owner.Length, 32)));
            Span<byte> p = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(p, permissions);
            md5.AppendData(p);
            md5.AppendData(firstId);

            if (revision >= 4 && !encryptMetadata)
                md5.AppendData([0xFF, 0xFF, 0xFF, 0xFF]);

            var hash = md5.GetHashAndReset();
            var length = revision == 2 ? 5 : keyLength;

            if (revision >= 3)
            {
                for (var i = 0; i < 50; i++)
                    hash = MD5.HashData(hash.AsSpan(0, length));
            }

            return hash.AsSpan(0, length).ToArray();
        }

        /// <summary>Algorithms 4 and 5: whether the file key belongs to the user password that produced the <c>/U</c> entry.</summary>
        internal static bool CheckUserKeyR4(byte[] key, byte[] user, byte[] firstId, int revision)
        {
            if (revision == 2)
            {
                var expected = Rc4.Apply(key, Padding);
                return user.Length >= 32 && expected.AsSpan().SequenceEqual(user.AsSpan(0, 32));
            }

            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            md5.AppendData(Padding);
            md5.AppendData(firstId);
            var value = Rc4.Apply(key, md5.GetHashAndReset());

            var roundKey = new byte[key.Length];
            for (var i = 1; i <= 19; i++)
            {
                for (var j = 0; j < key.Length; j++)
                    roundKey[j] = (byte)(key[j] ^ i);
                value = Rc4.Apply(roundKey, value);
            }

            return user.Length >= 16 && value.AsSpan(0, 16).SequenceEqual(user.AsSpan(0, 16));
        }

        /// <summary>Algorithm 7, steps a–f: the padded user password recovered from the owner password and <c>/O</c>.</summary>
        internal static byte[] UserPasswordFromOwnerR4(string ownerPassword, byte[] owner, int revision, int keyLength)
        {
            var hash = MD5.HashData(PadPassword(ownerPassword));
            var length = revision == 2 ? 5 : keyLength;

            if (revision >= 3)
            {
                for (var i = 0; i < 50; i++)
                    hash = MD5.HashData(hash);
            }

            var key = hash.AsSpan(0, length).ToArray();
            var value = owner.AsSpan(0, Math.Min(owner.Length, 32)).ToArray();

            if (revision == 2)
                return Rc4.Apply(key, value);

            var roundKey = new byte[key.Length];
            for (var i = 19; i >= 0; i--)
            {
                for (var j = 0; j < key.Length; j++)
                    roundKey[j] = (byte)(key[j] ^ i);
                value = Rc4.Apply(roundKey, value);
            }

            return value;
        }

        /// <summary>Algorithm 1: the key of one object for RC4 or AES-128 (revision 2–4).</summary>
        internal static byte[] ObjectKey(byte[] fileKey, int number, int generation, bool aes)
        {
            var input = new byte[fileKey.Length + 5 + (aes ? 4 : 0)];
            fileKey.CopyTo(input, 0);
            input[fileKey.Length] = (byte)number;
            input[fileKey.Length + 1] = (byte)(number >> 8);
            input[fileKey.Length + 2] = (byte)(number >> 16);
            input[fileKey.Length + 3] = (byte)generation;
            input[fileKey.Length + 4] = (byte)(generation >> 8);

            if (aes)
                "sAlT"u8.CopyTo(input.AsSpan(fileKey.Length + 5));

            return MD5.HashData(input).AsSpan(0, Math.Min(fileKey.Length + 5, 16)).ToArray();
        }

        #endregion

        #region Revision 5 and 6

        /// <summary>
        /// A password of revision 5/6 as bytes: UTF-8 of the text after normalisation form KC (the mapping step of SASLprep,
        /// RFC 4013, which covers every password typed on a keyboard), at most 127 bytes.
        /// </summary>
        internal static byte[] PreparePassword(string password)
        {
            var bytes = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC));
            return bytes.Length <= 127 ? bytes : bytes.AsSpan(0, 127).ToArray();
        }

        /// <summary>
        /// Algorithm 2.B (revision 6): the hash of a password with an 8-byte salt and, for the owner, the 48-byte <c>/U</c>.
        /// Revision 5 is the first SHA-256 alone.
        /// </summary>
        internal static byte[] Hash(byte[] password, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> userKey, int revision)
        {
            var input = new byte[password.Length + salt.Length + userKey.Length];
            password.CopyTo(input, 0);
            salt.CopyTo(input.AsSpan(password.Length));
            userKey.CopyTo(input.AsSpan(password.Length + salt.Length));
            var k = SHA256.HashData(input);

            if (revision == 5)
                return k;

            using var aes = Aes.Create();
            var round = 0;

            while (true)
            {
                // K1: 64 repetitions of password, K and the user key
                var sequenceLength = password.Length + k.Length + userKey.Length;
                var k1 = new byte[sequenceLength * 64];
                for (var i = 0; i < 64; i++)
                {
                    var offset = i * sequenceLength;
                    password.CopyTo(k1, offset);
                    k.CopyTo(k1, offset + password.Length);
                    userKey.CopyTo(k1.AsSpan(offset + password.Length + k.Length));
                }

                // E: AES-128-CBC of K1 with the first 16 bytes of K as the key and the next 16 as the IV, no padding
                aes.Key = k.AsSpan(0, 16).ToArray();
                var e = aes.EncryptCbc(k1, k.AsSpan(16, 16), PaddingMode.None);

                // the first 16 bytes of E as a big-endian number modulo 3 = the sum of those bytes modulo 3 (256 ≡ 1 mod 3)
                var sum = 0;
                for (var i = 0; i < 16; i++)
                    sum += e[i];

                k = (sum % 3) switch
                {
                    0 => SHA256.HashData(e),
                    1 => SHA384.HashData(e),
                    _ => SHA512.HashData(e)
                };

                round++;

                if (round >= 64 && e[^1] <= round - 32)
                    break;
            }

            return k.AsSpan(0, 32).ToArray();
        }

        /// <summary>Algorithm 2.A: the file key of revision 5/6 for a user or owner password; null when it is neither.</summary>
        internal static byte[]? ComputeKeyR6(string password, byte[] owner, byte[] user, byte[] ownerEncrypted, byte[] userEncrypted, int revision)
        {
            if (owner.Length < 48 || user.Length < 48 || ownerEncrypted.Length < 32 || userEncrypted.Length < 32)
                throw new FormatException("The encryption dictionary has /O, /U, /OE or /UE of a wrong length.");

            var bytes = PreparePassword(password);
            var userKey = user.AsSpan(0, 48);

            // owner password: hash with the owner validation salt and /U
            if (Hash(bytes, owner.AsSpan(32, 8), userKey, revision).AsSpan().SequenceEqual(owner.AsSpan(0, 32)))
                return DecryptKey(Hash(bytes, owner.AsSpan(40, 8), userKey, revision), ownerEncrypted);

            if (Hash(bytes, user.AsSpan(32, 8), [], revision).AsSpan().SequenceEqual(user.AsSpan(0, 32)))
                return DecryptKey(Hash(bytes, user.AsSpan(40, 8), [], revision), userEncrypted);

            return null;

            static byte[] DecryptKey(byte[] intermediate, byte[] encrypted)
            {
                using var aes = Aes.Create();
                aes.Key = intermediate;
                return aes.DecryptCbc(encrypted.AsSpan(0, 32), new byte[16], PaddingMode.None);
            }
        }

        /// <summary>The values of a new revision 6 encryption dictionary (algorithms 8, 9 and 10).</summary>
        internal sealed record R6Values(byte[] FileKey, byte[] Owner, byte[] User, byte[] OwnerEncrypted, byte[] UserEncrypted, byte[] Perms);

        /// <summary>Creates a random file key and the <c>/U</c>, <c>/UE</c>, <c>/O</c>, <c>/OE</c> and <c>/Perms</c> entries for it.</summary>
        internal static R6Values CreateR6(string userPassword, string ownerPassword, int permissions, bool encryptMetadata, RandomNumberGenerator random)
        {
            var fileKey = Random(random, 32);
            var user = PreparePassword(userPassword);
            var owner = PreparePassword(ownerPassword);

            using var aes = Aes.Create();

            // algorithm 8: /U = hash(password, validation salt) + validation salt + key salt; /UE = the file key under hash(password, key salt)
            var userValidationSalt = Random(random, 8);
            var userKeySalt = Random(random, 8);
            var u = Concat(Hash(user, userValidationSalt, [], 6), userValidationSalt, userKeySalt);
            aes.Key = Hash(user, userKeySalt, [], 6);
            var ue = aes.EncryptCbc(fileKey, new byte[16], PaddingMode.None);

            // algorithm 9: the same for the owner, with /U appended to every hash input
            var ownerValidationSalt = Random(random, 8);
            var ownerKeySalt = Random(random, 8);
            var o = Concat(Hash(owner, ownerValidationSalt, u, 6), ownerValidationSalt, ownerKeySalt);
            aes.Key = Hash(owner, ownerKeySalt, u, 6);
            var oe = aes.EncryptCbc(fileKey, new byte[16], PaddingMode.None);

            // algorithm 10: /Perms = AES-256-ECB of P (little-endian, extended to 64 bits with ones), T/F, "adb" and 4 random bytes
            var perms = new byte[16];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(perms, permissions);
            perms[4] = perms[5] = perms[6] = perms[7] = 0xFF;
            perms[8] = encryptMetadata ? (byte)'T' : (byte)'F';
            perms[9] = (byte)'a';
            perms[10] = (byte)'d';
            perms[11] = (byte)'b';
            Random(random, 4).CopyTo(perms, 12);
            aes.Key = fileKey;
            var encryptedPerms = aes.EncryptEcb(perms, PaddingMode.None);

            return new R6Values(fileKey, o, u, oe, ue, encryptedPerms);
        }

        #endregion

        internal static byte[] Random(RandomNumberGenerator random, int length)
        {
            var bytes = new byte[length];
            random.GetBytes(bytes);
            return bytes;
        }

        private static byte[] Concat(params byte[][] parts)
        {
            var length = 0;
            foreach (var part in parts)
                length += part.Length;

            var result = new byte[length];
            var offset = 0;
            foreach (var part in parts)
            {
                part.CopyTo(result, offset);
                offset += part.Length;
            }

            return result;
        }
    }

    /// <summary>RC4 (ARC4), the stream cipher of the security handler revisions 2–4 (ISO 32000-1 section 7.6.2); only read.</summary>
    internal static class Rc4
    {
        public static byte[] Apply(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
        {
            Span<byte> s = stackalloc byte[256];
            for (var i = 0; i < 256; i++)
                s[i] = (byte)i;

            for (int i = 0, j = 0; i < 256; i++)
            {
                j = (j + s[i] + key[i % key.Length]) & 0xFF;
                (s[i], s[j]) = (s[j], s[i]);
            }

            var result = new byte[data.Length];
            for (int n = 0, i = 0, j = 0; n < data.Length; n++)
            {
                i = (i + 1) & 0xFF;
                j = (j + s[i]) & 0xFF;
                (s[i], s[j]) = (s[j], s[i]);
                result[n] = (byte)(data[n] ^ s[(s[i] + s[j]) & 0xFF]);
            }

            return result;
        }
    }
}
