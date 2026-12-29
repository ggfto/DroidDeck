using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Services
{
    /// <summary>
    /// Receptor OSC UDP opcional (habilitado definindo DROIDDECK_OSC_PORT, ex.: 9000; 0 = desligado).
    /// Escuta em loopback (ou LAN com DROIDDECK_OSC_ALLOW_LAN=true) e aceita:
    ///   /droiddeck/press/&lt;perfil&gt;/&lt;linha&gt;/&lt;coluna&gt;
    ///   /droiddeck/button/&lt;perfil&gt;/&lt;rotuloOuId&gt;
    ///   /droiddeck/var/&lt;nome&gt;  [valor string|int|float]
    /// </summary>
    public class OscReceiverService : BackgroundService
    {
        private readonly ILogger<OscReceiverService> _logger;
        private readonly StreamDeckConfigService _config;
        private readonly ActionExecutorService _executor;
        private readonly ButtonToggleService _toggles;
        private readonly ButtonStepService _steps;
        private readonly VariableService _variables;

        public OscReceiverService(
            ILogger<OscReceiverService> logger,
            StreamDeckConfigService config,
            ActionExecutorService executor,
            ButtonToggleService toggles,
            ButtonStepService steps,
            VariableService variables)
        {
            _logger = logger;
            _config = config;
            _executor = executor;
            _toggles = toggles;
            _steps = steps;
            _variables = variables;
        }

        public static int ConfiguredPort
        {
            get
            {
                var raw = Environment.GetEnvironmentVariable("DROIDDECK_OSC_PORT");
                return int.TryParse(raw, out var p) && p > 0 && p <= 65535 ? p : 0;
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var port = ConfiguredPort;
            if (port <= 0) return;

            var allowLan = string.Equals(Environment.GetEnvironmentVariable("DROIDDECK_OSC_ALLOW_LAN"), "true", StringComparison.OrdinalIgnoreCase);
            var bindIp = allowLan ? IPAddress.Any : IPAddress.Loopback;

            using var udp = new UdpClient(new IPEndPoint(bindIp, port));
            _logger.LogInformation("OSC receiver ativo em {Ip}:{Port}", bindIp, port);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var packet = await udp.ReceiveAsync(stoppingToken);
                    if (TryParseOsc(packet.Buffer, out var address, out var args))
                        await DispatchAsync(address, args);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { _logger.LogDebug(ex, "OSC: erro ao processar pacote"); }
            }
        }

        /// <summary>Decodifica uma mensagem OSC 1.0 basica (endereco + tags s/i/f).</summary>
        public static bool TryParseOsc(ReadOnlySpan<byte> data, out string address, out List<object> args)
        {
            address = "";
            args = new List<object>();
            if (data.Length < 4 || data[0] != (byte)'/') return false;

            if (!ReadPaddedString(data, 0, out address, out var offset)) return false;
            if (offset >= data.Length) return true;

            if (!ReadPaddedString(data, offset, out var typeTag, out offset)) return false;
            if (!typeTag.StartsWith(',')) return true;

            for (var i = 1; i < typeTag.Length && offset < data.Length; i++)
            {
                switch (typeTag[i])
                {
                    case 's':
                        if (!ReadPaddedString(data, offset, out var s, out offset)) return true;
                        args.Add(s);
                        break;
                    case 'i':
                        if (offset + 4 > data.Length) return true;
                        args.Add(BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4)));
                        offset += 4;
                        break;
                    case 'f':
                        if (offset + 4 > data.Length) return true;
                        args.Add(BinaryPrimitives.ReadSingleBigEndian(data.Slice(offset, 4)));
                        offset += 4;
                        break;
                    case 'T':
                        args.Add(true);
                        break;
                    case 'F':
                        args.Add(false);
                        break;
                }
            }
            return true;
        }

        private static bool ReadPaddedString(ReadOnlySpan<byte> data, int start, out string value, out int next)
        {
            value = "";
            next = data.Length;
            var end = data.Slice(start).IndexOf((byte)0);
            if (end < 0) return false;
            value = Encoding.UTF8.GetString(data.Slice(start, end));
            var lenWithNull = end + 1;
            var padded = (lenWithNull + 3) & ~3;
            next = start + padded;
            return true;
        }

        public async Task DispatchAsync(string address, IReadOnlyList<object> args)
        {
            var parts = address.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !string.Equals(parts[0], "droiddeck", StringComparison.OrdinalIgnoreCase))
                return;

            var cmd = parts[1].ToLowerInvariant();
            if (cmd == "var" && parts.Length >= 3)
            {
                var name = parts[2];
                if (args.Count == 0) _variables.Toggle(name);
                else _variables.Set(name, Convert.ToString(args[0], CultureInfo.InvariantCulture) ?? "");
                return;
            }

            if (cmd == "press" && parts.Length >= 5 &&
                int.TryParse(parts[3], out var row) && int.TryParse(parts[4], out var col))
            {
                var profile = FindProfile(parts[2]);
                var btn = profile?.Buttons?.FirstOrDefault(b => b.Row == row && b.Column == col);
                if (btn != null) await RunButtonAsync(btn);
                return;
            }

            if (cmd == "button" && parts.Length >= 4)
            {
                var profile = FindProfile(parts[2]);
                var target = Uri.UnescapeDataString(parts[3]);
                var btn = profile?.Buttons?.FirstOrDefault(b =>
                    string.Equals(b.Id, target, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(b.Label?.Trim(), target.Trim(), StringComparison.OrdinalIgnoreCase));
                if (btn != null) await RunButtonAsync(btn);
            }
        }

        private DeckProfile? FindProfile(string idOrName)
        {
            var target = Uri.UnescapeDataString(idOrName);
            return _config.GetProfile(target) ??
                   _config.GetProfiles().FirstOrDefault(p =>
                       string.Equals(p.Name?.Trim(), target.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private async Task RunButtonAsync(DeckButton button)
        {
            DeckAction? action;
            if (button.Steps != null && button.Steps.Count > 0) action = _steps.Press(button);
            else if (button.Toggle) action = _toggles.Press(button);
            else action = button.Action;
            if (action != null) await _executor.ExecuteActionAsync(action, button.Id);
        }
    }
}
