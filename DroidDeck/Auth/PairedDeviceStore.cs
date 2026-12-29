using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DroidDeck.Lib;

namespace DroidDeck.Auth
{
    /// <summary>
    /// Um dispositivo pareado (celular, tablet ou navegador) com sua propria chave de API,
    /// permitindo identificar e revogar um aparelho individualmente sem afetar os outros.
    /// </summary>
    public sealed class PairedDevice
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Platform { get; set; } = "unknown";
        public string Key { get; set; } = string.Empty;
        public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
        public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;
        public string? LastIp { get; set; }
    }

    /// <summary>Visao segura de um dispositivo pareado para API/UI (nunca expoe a chave).</summary>
    public sealed record PairedDeviceSummary(
        string Id,
        string Name,
        string Platform,
        DateTimeOffset CreatedAt,
        DateTimeOffset LastSeenAt,
        string? LastIp);

    /// <summary>
    /// Guarda chaves individuais por dispositivo pareado cifradas com DPAPI (<see cref="SecretFile"/>)
    /// em %LocalAppData%\DroidDeck\devices.json.
    /// </summary>
    public static class PairedDeviceStore
    {
        private static readonly object _lock = new();
        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
        private static string? _loadedDir;
        private static List<PairedDevice>? _devices;
        private static DateTimeOffset _lastTouchSave = DateTimeOffset.MinValue;

        /// <summary>Disparado quando um dispositivo e revogado (derruba sessoes SignalR ativas dele).</summary>
        public static event Action<string>? DeviceRevoked;

        private static string FilePath => Path.Combine(AppPaths.LocalDir, "devices.json");

        private static List<PairedDevice> LoadLocked()
        {
            var dir = AppPaths.LocalDir;
            if (_devices != null && string.Equals(_loadedDir, dir, StringComparison.OrdinalIgnoreCase))
                return _devices;

            _loadedDir = dir;
            try
            {
                var path = FilePath;
                if (File.Exists(path))
                {
                    var raw = SecretFile.ReadAllText(path);
                    var parsed = JsonSerializer.Deserialize<List<PairedDevice>>(raw);
                    if (parsed != null)
                    {
                        _devices = parsed.Where(d => !string.IsNullOrWhiteSpace(d.Id) && !string.IsNullOrWhiteSpace(d.Key)).ToList();
                        return _devices;
                    }
                }
            }
            catch { }

            _devices = new List<PairedDevice>();
            return _devices;
        }

        private static void SaveLocked(List<PairedDevice> list)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LocalDir);
                SecretFile.WriteAllText(FilePath, JsonSerializer.Serialize(list, JsonOpts));
            }
            catch { }
        }

        /// <summary>Cria um novo dispositivo pareado com chave exclusiva de 192 bits.</summary>
        public static PairedDevice Create(string? name, string? platform, string? ip)
        {
            var cleanName = string.IsNullOrWhiteSpace(name) ? L.T("Dispositivo") : name.Trim();
            if (cleanName.Length > 64) cleanName = cleanName[..64];
            var cleanPlatform = string.IsNullOrWhiteSpace(platform) ? "unknown" : platform.Trim().ToLowerInvariant();
            if (cleanPlatform.Length > 32) cleanPlatform = cleanPlatform[..32];

            var now = DateTimeOffset.UtcNow;
            var device = new PairedDevice
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                Name = cleanName,
                Platform = cleanPlatform,
                Key = GenerateKey(),
                CreatedAt = now,
                LastSeenAt = now,
                LastIp = string.IsNullOrWhiteSpace(ip) ? null : ip.Trim(),
            };

            lock (_lock)
            {
                var list = LoadLocked();
                list.Add(device);
                SaveLocked(list);
            }
            return device;
        }

        /// <summary>
        /// Verifica em tempo constante se a chave pertence a algum dispositivo pareado.
        /// Atualiza LastSeenAt/LastIp com throttle de 60s para evitar I/O a cada requisicao.
        /// </summary>
        public static bool TryMatch(string providedKey, string? ip, out PairedDevice? matched)
        {
            matched = null;
            if (string.IsNullOrEmpty(providedKey)) return false;

            var providedBytes = Encoding.UTF8.GetBytes(providedKey);
            PairedDevice? found = null;
            var shouldSave = false;

            lock (_lock)
            {
                var list = LoadLocked();
                foreach (var device in list)
                {
                    var keyBytes = Encoding.UTF8.GetBytes(device.Key);
                    if (keyBytes.Length == providedBytes.Length &&
                        CryptographicOperations.FixedTimeEquals(providedBytes, keyBytes))
                    {
                        found = device;
                    }
                }

                if (found != null)
                {
                    var now = DateTimeOffset.UtcNow;
                    var ipChanged = !string.IsNullOrWhiteSpace(ip) && !string.Equals(found.LastIp, ip, StringComparison.Ordinal);
                    if (ipChanged) found.LastIp = ip;
                    if (ipChanged || (now - found.LastSeenAt) > TimeSpan.FromSeconds(60))
                    {
                        found.LastSeenAt = now;
                        if (ipChanged || (now - _lastTouchSave) > TimeSpan.FromSeconds(60))
                        {
                            _lastTouchSave = now;
                            shouldSave = true;
                        }
                    }
                    if (shouldSave) SaveLocked(list);
                }
            }

            matched = found;
            return found != null;
        }

        /// <summary>Lista todos os dispositivos pareados sem expor nenhuma chave.</summary>
        public static List<PairedDeviceSummary> List()
        {
            lock (_lock)
            {
                return LoadLocked()
                    .OrderByDescending(d => d.LastSeenAt)
                    .Select(d => new PairedDeviceSummary(d.Id, d.Name, d.Platform, d.CreatedAt, d.LastSeenAt, d.LastIp))
                    .ToList();
            }
        }

        public static bool Rename(string id, string newName)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newName)) return false;
            var clean = newName.Trim();
            if (clean.Length > 64) clean = clean[..64];

            lock (_lock)
            {
                var list = LoadLocked();
                var d = list.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
                if (d == null) return false;
                d.Name = clean;
                SaveLocked(list);
                return true;
            }
        }

        public static bool Revoke(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            bool removed;
            lock (_lock)
            {
                var list = LoadLocked();
                removed = list.RemoveAll(x => string.Equals(x.Id, id, StringComparison.Ordinal)) > 0;
                if (removed) SaveLocked(list);
            }
            if (removed)
            {
                try { DeviceRevoked?.Invoke(id); } catch { }
            }
            return removed;
        }

        public static int Count
        {
            get { lock (_lock) return LoadLocked().Count; }
        }

        internal static void ResetCacheForTests()
        {
            lock (_lock)
            {
                _devices = null;
                _loadedDir = null;
                _lastTouchSave = DateTimeOffset.MinValue;
            }
        }

        private static string GenerateKey() =>
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
                .Replace("+", "-").Replace("/", "_").Replace("=", "");
    }
}
