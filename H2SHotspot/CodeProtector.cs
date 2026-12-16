using System;
using System.Security.Cryptography;
using System.Text;

namespace H2SHotspot
{
    /// <summary>PBKDF2-SHA256 hashing of the unlock code. Format: pbkdf2-sha256$iterations$salt$hash (Base64).</summary>
    internal static class CodeProtector
    {
        // Built-in unlock code "4826". Override it with "unlockCodeHash" in H2SHotspot.defaults.json (generate via --hash).
        internal const string BuiltInCodeHash = "pbkdf2-sha256$100000$9TjfDOHkjstKpg23+NzPDQ==$sHSJG+xQFueFqi9GEmSGpwsaQkB1oEDjUK3btCUjw80=";

        private const string Prefix = "pbkdf2-sha256";
        private const int Iterations = 100000;

        public static string CreateHash(string code)
        {
            var salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(salt);
            byte[] hash = Derive(code.Trim(), salt, Iterations, 32);
            return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        }

        public static bool IsValidHash(string stored) => TryParse(stored, out _, out _, out _);

        public static bool Verify(string code, string stored)
        {
            if (code == null || !TryParse(stored, out int iterations, out byte[] salt, out byte[] expected))
                return false;

            byte[] actual = Derive(code.Trim(), salt, iterations, expected.Length);
            int diff = actual.Length ^ expected.Length;
            for (int i = 0; i < expected.Length && i < actual.Length; i++)
                diff |= actual[i] ^ expected[i];
            return diff == 0;
        }

        private static byte[] Derive(string code, byte[] salt, int iterations, int length)
        {
            using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(code), salt, iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(length);
        }

        private static bool TryParse(string stored, out int iterations, out byte[] salt, out byte[] hash)
        {
            iterations = 0;
            salt = hash = null;
            if (string.IsNullOrWhiteSpace(stored))
                return false;

            string[] parts = stored.Trim().Split('$');
            if (parts.Length != 4 || parts[0] != Prefix || !int.TryParse(parts[1], out iterations) || iterations < 1000)
                return false;
            try
            {
                salt = Convert.FromBase64String(parts[2]);
                hash = Convert.FromBase64String(parts[3]);
            }
            catch (FormatException)
            {
                return false;
            }
            return salt.Length >= 8 && hash.Length >= 16;
        }
    }
}
