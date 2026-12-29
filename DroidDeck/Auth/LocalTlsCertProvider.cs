using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DroidDeck.Lib;

namespace DroidDeck.Auth
{
    /// <summary>
    /// Gera e persiste um certificado TLS autoassinado ECDSA P-256 para a porta HTTPS local
    /// (padrao 4788), com fingerprint SHA-256 embutido no QR de pareamento para pinning no app.
    /// Cifrado com DPAPI via <see cref="SecretFile"/> em %LocalAppData%\DroidDeck\tls.pfx.
    /// </summary>
    public static class LocalTlsCertProvider
    {
        private static readonly object _lock = new();
        private static string? _loadedDir;
        private static X509Certificate2? _cached;
        private static string? _cachedFingerprint;

        private static string CertFilePath => Path.Combine(AppPaths.LocalDir, "tls.pfx");

        /// <summary>Certificado autoassinado local (gera e salva no primeiro uso).</summary>
        public static X509Certificate2? GetCertificate()
        {
            var dir = AppPaths.LocalDir;
            lock (_lock)
            {
                if (_cached != null && string.Equals(_loadedDir, dir, StringComparison.OrdinalIgnoreCase))
                    return _cached;

                _loadedDir = dir;
                _cached = TryLoadExisting() ?? CreateAndPersist();
                _cachedFingerprint = _cached != null ? ComputeFingerprint(_cached) : null;
                return _cached;
            }
        }

        /// <summary>SHA-256 do certificado DER em hex maiusculo (64 caracteres, sem ":").</summary>
        public static string? GetFingerprintSha256()
        {
            GetCertificate();
            lock (_lock) return _cachedFingerprint;
        }

        /// <summary>Versao legivel do fingerprint (AA:BB:CC:...) para mostrar na tela do PC.</summary>
        public static string? GetFormattedFingerprint()
        {
            var hex = GetFingerprintSha256();
            if (string.IsNullOrEmpty(hex)) return null;
            var sb = new StringBuilder(hex.Length + hex.Length / 2);
            for (var i = 0; i < hex.Length; i += 2)
            {
                if (i > 0) sb.Append(':');
                sb.Append(hex, i, Math.Min(2, hex.Length - i));
            }
            return sb.ToString();
        }

        private static X509Certificate2? TryLoadExisting()
        {
            try
            {
                var path = CertFilePath;
                if (!File.Exists(path)) return null;
                var b64 = SecretFile.ReadAllText(path).Trim();
                if (string.IsNullOrWhiteSpace(b64)) return null;
                var pfxBytes = Convert.FromBase64String(b64);
                var cert = X509CertificateLoader.LoadPkcs12(pfxBytes, password: null,
                    X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet);
                // Renova se faltarem menos de 30 dias para expirar.
                if (cert.NotAfter.ToUniversalTime() <= DateTime.UtcNow.AddDays(30))
                {
                    cert.Dispose();
                    return null;
                }
                return cert;
            }
            catch
            {
                return null;
            }
        }

        private static X509Certificate2? CreateAndPersist()
        {
            try
            {
                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var req = new CertificateRequest("CN=DroidDeck Local", ecdsa, HashAlgorithmName.SHA256);

                req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                req.CertificateExtensions.Add(new X509KeyUsageExtension(
                    X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
                req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                    new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false)); // Server Authentication

                var san = new SubjectAlternativeNameBuilder();
                san.AddDnsName("localhost");
                if (!string.IsNullOrWhiteSpace(Environment.MachineName))
                    san.AddDnsName(Environment.MachineName);
                san.AddIpAddress(IPAddress.Loopback);
                san.AddIpAddress(IPAddress.IPv6Loopback);
                if (IPAddress.TryParse(NetworkInfo.GetLanIp(), out var lanIp))
                    san.AddIpAddress(lanIp);
                req.CertificateExtensions.Add(san.Build());

                var now = DateTimeOffset.UtcNow;
                using var transient = req.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(10));
                var pfxBytes = transient.Export(X509ContentType.Pfx);

                try
                {
                    Directory.CreateDirectory(AppPaths.LocalDir);
                    SecretFile.WriteAllText(CertFilePath, Convert.ToBase64String(pfxBytes));
                }
                catch { /* segue com o certificado em memoria */ }

                return X509CertificateLoader.LoadPkcs12(pfxBytes, password: null,
                    X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet);
            }
            catch
            {
                return null;
            }
        }

        private static string ComputeFingerprint(X509Certificate2 cert)
        {
            var hash = SHA256.HashData(cert.RawData);
            return Convert.ToHexString(hash);
        }

        internal static void ResetCacheForTests()
        {
            lock (_lock)
            {
                _cached?.Dispose();
                _cached = null;
                _cachedFingerprint = null;
                _loadedDir = null;
            }
        }
    }
}
