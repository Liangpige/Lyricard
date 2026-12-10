using System;
using System.Security.Cryptography;
using System.Text;

namespace Amc
{
    /// <summary>
    /// Verifies the release signature published next to the zip (S2 in docs/release-signing.md).
    ///
    /// The git release carries <c>sig.txt</c>: an RSA-2048 / SHA-256 signature, in base64, over
    /// <c>version + "\n" + sha256</c>. The digest alone proves "this is the file GitHub serves";
    /// the signature proves "the person holding the offline key published this exact version".
    /// The version is inside the payload so a signature cannot be replayed onto another release.
    ///
    /// The public key lives in the generated <c>UpdateKey.g.cs</c>. When it is empty the build is
    /// a developer build: updates are accepted on the digest alone (and the log says so).
    /// </summary>
    static class UpdateSig
    {
        /// <summary>True when this build carries a pinned publisher key.</summary>
        public static bool HasKey
        {
            get { return !string.IsNullOrEmpty(UpdateKey.PublicModulus); }
        }

        /// <summary>What gets signed. Keep the separator: it makes "1.2.3" + "4..." unambiguous.</summary>
        public static string Payload(string version, string sha256)
        {
            return (version ?? "") + "\n" + (sha256 ?? "").ToLowerInvariant();
        }

        /// <summary>Verifies with the pinned key.</summary>
        public static bool Verify(string version, string sha256, string sigBase64)
        {
            return VerifyWith(version, sha256, sigBase64,
                UpdateKey.PublicModulus, UpdateKey.PublicExponent);
        }

        /// <summary>Verifies with an explicit key; split out so the tests can use a throwaway one.</summary>
        public static bool VerifyWith(string version, string sha256, string sigBase64,
            string modulusBase64, string exponentBase64)
        {
            try
            {
                if (string.IsNullOrEmpty(modulusBase64) || string.IsNullOrEmpty(exponentBase64)) return false;
                if (string.IsNullOrEmpty(sigBase64)) return false;
                byte[] sig = Convert.FromBase64String(sigBase64.Trim());
                if (sig.Length != 256) return false; // RSA-2048 signature, fixed length
                var rsa = new RSACryptoServiceProvider();
                rsa.PersistKeyInCsp = false;
                rsa.ImportParameters(new RSAParameters
                {
                    Modulus = Convert.FromBase64String(modulusBase64),
                    Exponent = Convert.FromBase64String(exponentBase64)
                });
                byte[] data = Encoding.UTF8.GetBytes(Payload(version, sha256));
                byte[] hash;
                using (var sha = SHA256.Create()) hash = sha.ComputeHash(data);
                // VerifyHash(string) picks the provider via CryptoConfig, which every .NET 4.x has;
                // VerifyData(string) would need the same mapping but is easier to get wrong here.
                return rsa.VerifyHash(hash, "SHA256", sig);
            }
            catch
            {
                return false;
            }
        }
    }
}
