using DroidDeck.Lib;
using System;
using System.IO;
using System.Security.Cryptography;

namespace DroidDeck.Auth
{
    /// <summary>
    /// Carrega (ou gera na primeira vez) a chave de API forte usada para autenticar o app.
    /// Persistida em %LocalAppData%\DroidDeck\apikey — fora do código e do repositório.
    /// Substitui a antiga chave fixa "changeme". Cifrada com DPAPI (ver <see cref="SecretFile"/>).
    /// </summary>
    public static class ApiKeyProvider
    {
        private static readonly object _lock = new();
        private static string? _cached;
        private static string? _loadedDir;

        private static string KeyFilePath
        {
            get
            {
                return Path.Combine(AppPaths.LocalDir, "apikey");
            }
        }

        /// <summary>Chave atual (gera e persiste na primeira chamada).</summary>
        public static string GetKey()
        {
            var dir = AppPaths.LocalDir;
            if (_cached != null && string.Equals(_loadedDir, dir, StringComparison.OrdinalIgnoreCase))
                return _cached;
            lock (_lock)
            {
                if (_cached != null && string.Equals(_loadedDir, dir, StringComparison.OrdinalIgnoreCase))
                    return _cached;
                _loadedDir = dir;
                try
                {
                    var path = KeyFilePath;
                    if (File.Exists(path))
                    {
                        var existing = SecretFile.ReadAllText(path).Trim();
                        if (!string.IsNullOrWhiteSpace(existing))
                            return _cached = existing;
                    }
                    var generated = Generate();
                    SecretFile.WriteAllText(path, generated);
                    return _cached = generated;
                }
                catch
                {
                    // Se não der pra persistir, mantém uma chave só em memória (sessão atual).
                    return _cached ??= Generate();
                }
            }
        }

        /// <summary>Gera e persiste uma nova chave mestra (invalida QRs antigos e clientes legados).</summary>
        public static string RotateMasterKey()
        {
            lock (_lock)
            {
                var generated = Generate();
                _loadedDir = AppPaths.LocalDir;
                try { SecretFile.WriteAllText(KeyFilePath, generated); } catch { }
                return _cached = generated;
            }
        }

        /// <summary>
        /// Valida uma chave em tempo constante contra a chave mestra e contra todas as chaves
        /// individuais de dispositivos pareados.
        /// </summary>
        public static bool Validate(string? provided, string? remoteIp, out PairedDevice? device)
        {
            device = null;
            if (string.IsNullOrEmpty(provided)) return false;

            var master = GetKey();
            var providedBytes = System.Text.Encoding.UTF8.GetBytes(provided);
            var masterBytes = System.Text.Encoding.UTF8.GetBytes(master);
            if (providedBytes.Length == masterBytes.Length &&
                CryptographicOperations.FixedTimeEquals(providedBytes, masterBytes))
            {
                return true;
            }

            return PairedDeviceStore.TryMatch(provided, remoteIp, out device);
        }

        private static string Generate()
        {
            // 192 bits, base64url (sem +/=) para caber tranquilo em URL/QR.
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
                .Replace("+", "-").Replace("/", "_").Replace("=", "");
        }
    }
}
