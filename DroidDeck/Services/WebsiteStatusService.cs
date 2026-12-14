using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using DroidDeck.Lib;

namespace DroidDeck.Services
{
    /// <summary>
    /// Status de sites e próximos eventos de calendário (ICS) para os botões de informação:
    /// um GET leve para saber se o endereço está no ar e a leitura de um calendário publicado
    /// (Google Agenda, Outlook etc.) para mostrar o que vem a seguir. Nada aqui executa nada no
    /// PC: são só consultas de leitura aos endereços configurados no botão.
    /// </summary>
    public class WebsiteStatusService
    {
        private static readonly TimeSpan StatusCache = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan CalendarCache = TimeSpan.FromMinutes(5);

        private readonly IHttpClientFactory _http;
        private readonly object _statusGate = new();
        private readonly Dictionary<string, (DateTimeOffset at, WebsiteStatus status)> _statuses = new();
        private readonly object _calendarGate = new();
        private readonly Dictionary<string, (DateTimeOffset at, string text)> _calendars = new();

        public WebsiteStatusService(IHttpClientFactory http) => _http = http;

        /// <summary>Resultado de uma sondagem: no ar, código HTTP (se houve resposta) e quanto demorou.</summary>
        public record WebsiteStatus(bool Up, int? Code, long Ms, DateTimeOffset CheckedAt);

        /// <summary>Um evento do calendário: o resumo e quando começa.</summary>
        public record IcsEvent(string Summary, DateTimeOffset Start);

        /// <summary>
        /// Sonda o endereço com um GET: qualquer status abaixo de 400 conta como "no ar".
        /// Endereço inválido, erro de rede ou tempo esgotado viram "fora do ar" — nunca lança.
        /// O resultado fica 30 s em memória para a mesma URL não ser sondada a cada ciclo.
        /// </summary>
        public async Task<WebsiteStatus> CheckAsync(string url)
        {
            if (!IsValidHttpUrl(url, out var uri))
                return new WebsiteStatus(false, null, 0, DateTimeOffset.Now);

            lock (_statusGate)
            {
                if (_statuses.TryGetValue(url, out var cached) && DateTimeOffset.Now - cached.at < StatusCache)
                    return cached.status;
            }

            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(5);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("DroidDeck");

            var sw = Stopwatch.StartNew();
            WebsiteStatus result;
            try
            {
                using var response = await client.SendAsync(request);
                sw.Stop();
                var code = (int)response.StatusCode;
                result = new WebsiteStatus(code < 400, code, sw.ElapsedMilliseconds, DateTimeOffset.Now);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                sw.Stop();
                result = new WebsiteStatus(false, null, sw.ElapsedMilliseconds, DateTimeOffset.Now);
            }

            lock (_statusGate) _statuses[url] = (result.CheckedAt, result);
            return result;
        }

        /// <summary>
        /// Próximos eventos do calendário ICS publicado no endereço (no máximo <paramref name="count"/>).
        /// O texto é baixado no máximo a cada 5 min por endereço; a leitura roda em cada chamada,
        /// porque a janela de "a partir de hoje" anda com o relógio.
        /// </summary>
        public async Task<List<IcsEvent>> UpcomingAsync(string url, int count = 3)
        {
            if (!IsValidHttpUrl(url, out var uri))
                throw new LocalizedException("O endereço do calendário não é válido.");

            string? text;
            lock (_calendarGate)
            {
                text = _calendars.TryGetValue(url, out var cached) && DateTimeOffset.Now - cached.at < CalendarCache
                    ? cached.text
                    : null;
            }

            if (text == null)
            {
                var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(10);
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.UserAgent.ParseAdd("DroidDeck");
                try
                {
                    using var response = await client.SendAsync(request);
                    if (!response.IsSuccessStatusCode)
                        throw new LocalizedException("O calendário não respondeu ({code}).", ("code", (int)response.StatusCode));
                    text = await response.Content.ReadAsStringAsync();
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
                {
                    throw new LocalizedException("O calendário não respondeu.");
                }
                lock (_calendarGate) _calendars[url] = (DateTimeOffset.Now, text);
            }

            return ParseIcs(text, DateTimeOffset.Now).Take(count).ToList();
        }

        /// <summary>
        /// Lê os VEVENT de um texto ICS e devolve os que começam de hoje em diante, em ordem.
        /// Só a primeira ocorrência de cada evento entra: RRULE (recorrência) e TZID (fuso do
        /// evento) ficam para depois — com TZID, o horário é tratado como flutuante no fuso de
        /// quem lê. Linha malformada ou evento sem resumo/início é ignorado, sem lançar.
        /// </summary>
        public static List<IcsEvent> ParseIcs(string text, DateTimeOffset now)
        {
            var events = new List<IcsEvent>();
            if (string.IsNullOrEmpty(text)) return events;

            var from = new DateTimeOffset(now.Date, now.Offset);
            string? summary = null;
            DateTimeOffset? start = null;
            var inEvent = false;

            foreach (var raw in Unfold(text))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    inEvent = true;
                    summary = null;
                    start = null;
                    continue;
                }
                if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (inEvent && !string.IsNullOrEmpty(summary) && start is { } at && at >= from)
                        events.Add(new IcsEvent(summary, at));
                    inEvent = false;
                    summary = null;
                    start = null;
                    continue;
                }
                if (!inEvent) continue;

                var colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var name = line[..colon];
                var semi = name.IndexOf(';');
                if (semi >= 0) name = name[..semi];
                var value = line[(colon + 1)..];
                if (name.Equals("SUMMARY", StringComparison.OrdinalIgnoreCase))
                {
                    summary ??= Unescape(value.Trim());
                }
                else if (name.Equals("DTSTART", StringComparison.OrdinalIgnoreCase))
                {
                    start ??= ParseStart(value.Trim(), now);
                }
            }

            return events.OrderBy(e => e.Start).ToList();
        }

        private static bool IsValidHttpUrl(string? url, out Uri uri)
        {
            uri = null!;
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed)) return false;
            if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) return false;
            uri = parsed;
            return true;
        }

        /// <summary>Desdobra as linhas longas do ICS: continuação começa com espaço ou tab e junta sem o primeiro caractere.</summary>
        private static List<string> Unfold(string text)
        {
            var lines = new List<string>();
            foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t') && lines.Count > 0)
                    lines[^1] += line[1..];
                else
                    lines.Add(line);
            }
            return lines;
        }

        /// <summary>Desfaz os escapes de texto do ICS: \n, \,, \; e \\ (o resto fica como veio).</summary>
        private static string Unescape(string value)
        {
            if (!value.Contains('\\')) return value;
            var sb = new StringBuilder();
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] == '\\' && i + 1 < value.Length)
                {
                    var next = value[++i];
                    sb.Append(next switch
                    {
                        'n' or 'N' => '\n',
                        ',' => ',',
                        ';' => ';',
                        '\\' => '\\',
                        _ => next,
                    });
                }
                else sb.Append(value[i]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// DTSTART nos três jeitos usuais: com Z (vale em UTC), flutuante (no fuso de <paramref name="now"/>)
        /// e só data (meia-noite no fuso de <paramref name="now"/>). Nulo quando não dá para ler.
        /// </summary>
        private static DateTimeOffset? ParseStart(string value, DateTimeOffset now)
        {
            if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Unspecified), now.Offset);
            if (value.EndsWith("Z", StringComparison.OrdinalIgnoreCase)
                && DateTime.TryParseExact(value, "yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
                return new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified), TimeSpan.Zero);
            if (DateTime.TryParseExact(value, "yyyyMMddTHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
                return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), now.Offset);
            return null;
        }
    }
}
