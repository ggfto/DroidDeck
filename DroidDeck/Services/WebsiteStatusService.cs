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
        /// RRULE simples é expandido (DAILY/WEEKLY/MONTHLY/YEARLY com INTERVAL, COUNT, UNTIL,
        /// BYDAY e BYMONTHDAY; EXDATE tira ocorrências) — sem isso, um evento semanal do Google
        /// que começou no passado sumia inteiro, porque só a primeira data era lida.
        /// TZID do evento continua tratado como flutuante no fuso de quem lê.
        /// Linha malformada ou evento sem resumo/início é ignorado, sem lançar.
        /// </summary>
        public static List<IcsEvent> ParseIcs(string text, DateTimeOffset now)
        {
            var events = new List<IcsEvent>();
            if (string.IsNullOrEmpty(text)) return events;

            var from = new DateTimeOffset(now.Date, now.Offset);
            string? summary = null;
            DateTimeOffset? start = null;
            string? rrule = null;
            var exdates = new HashSet<DateTimeOffset>();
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
                    rrule = null;
                    exdates.Clear();
                    continue;
                }
                if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (inEvent && !string.IsNullOrEmpty(summary) && start is { } at)
                    {
                        foreach (var occurrence in ExpandRecurrence(at, rrule, from, exdates))
                            events.Add(new IcsEvent(summary, occurrence));
                    }
                    inEvent = false;
                    summary = null;
                    start = null;
                    rrule = null;
                    exdates.Clear();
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
                else if (name.Equals("RRULE", StringComparison.OrdinalIgnoreCase))
                {
                    rrule ??= value.Trim();
                }
                else if (name.Equals("EXDATE", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        // EXDATE pode vir como data (yyyyMMdd) ou data-hora; ParseStart cobre os dois.
                        if (ParseStart(part, now) is { } ex) exdates.Add(ex);
                    }
                }
            }

            return events.OrderBy(e => e.Start).ToList();
        }

        private static readonly Dictionary<string, DayOfWeek> Weekdays = new()
        {
            ["MO"] = DayOfWeek.Monday, ["TU"] = DayOfWeek.Tuesday, ["WE"] = DayOfWeek.Wednesday,
            ["TH"] = DayOfWeek.Thursday, ["FR"] = DayOfWeek.Friday, ["SA"] = DayOfWeek.Saturday,
            ["SU"] = DayOfWeek.Sunday,
        };

        /// <summary>
        /// Ocorrências de um evento a partir de hoje (sem as do EXDATE). Sem RRULE é a data só.
        /// A expansão para no horizonte de 366 dias a partir de hoje — o suficiente para a agenda
        /// e os pontinhos do mês, sem gerar uma série infinita.
        /// </summary>
        private static IEnumerable<DateTimeOffset> ExpandRecurrence(DateTimeOffset start, string? rrule,
            DateTimeOffset from, HashSet<DateTimeOffset> exdates)
        {
            var horizon = from.AddDays(366);
            var result = new List<DateTimeOffset>();
            void Add(DateTimeOffset at)
            {
                if (at >= from && at <= horizon && !exdates.Contains(at)) result.Add(at);
            }

            if (string.IsNullOrWhiteSpace(rrule))
            {
                if (start >= from && !exdates.Contains(start)) result.Add(start);
                return result;
            }

            var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var piece in rrule.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = piece.IndexOf('=');
                if (eq > 0) parts[piece[..eq].Trim()] = piece[(eq + 1)..].Trim();
            }
            if (!parts.TryGetValue("FREQ", out var freq)) { Add(start); return result; }
            var interval = parts.TryGetValue("INTERVAL", out var iv) && int.TryParse(iv, out var parsedIv) && parsedIv > 0 ? parsedIv : 1;
            var countLimit = parts.TryGetValue("COUNT", out var cs) && int.TryParse(cs, out var parsedCount) && parsedCount > 0
                ? parsedCount : int.MaxValue;
            DateTimeOffset? until = null;
            if (parts.TryGetValue("UNTIL", out var untilText))
            {
                // UNTIL como data vale o dia inteiro; como data-hora, o instante.
                until = untilText.Length == 8
                    ? ParseStart(untilText, from)?.AddDays(1).AddTicks(-1)
                    : ParseStart(untilText, from);
            }

            var generated = 0;
            var stop = false;
            bool Accept(DateTimeOffset at)
            {
                if (stop) return false;
                if (at > horizon || (until is { } u && at > u)) { stop = true; return false; }
                if (at < start) return false;
                if (++generated > countLimit) { stop = true; return false; }
                Add(at);
                return true;
            }

            var timeOfDay = start.TimeOfDay;
            DateTimeOffset At(DateTime date) => new DateTimeOffset(date.Date.Add(timeOfDay), start.Offset);

            switch (freq.ToUpperInvariant())
            {
                case "DAILY":
                    for (var cur = start; !stop; cur = cur.AddDays(interval)) Accept(cur);
                    break;
                case "WEEKLY":
                {
                    var days = ByDayList(parts, new[] { start.DayOfWeek });
                    var monday = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7));
                    for (var week = monday; !stop; week = week.AddDays(7 * interval))
                    {
                        foreach (var offset in days.Select(d => ((int)d + 6) % 7).OrderBy(o => o).ToList())
                            Accept(At(week.AddDays(offset)));
                    }
                    break;
                }
                case "MONTHLY":
                    for (var month = new DateTimeOffset(start.Year, start.Month, 1, 0, 0, 0, start.Offset); !stop;
                         month = month.AddMonths(interval))
                    {
                        foreach (var date in MonthlyDates(month, parts, start.Day)) Accept(At(date));
                    }
                    break;
                case "YEARLY":
                {
                    var months = parts.TryGetValue("BYMONTH", out var bm)
                        ? bm.Split(',', StringSplitOptions.RemoveEmptyEntries)
                            .Select(s => int.TryParse(s, out var m) && m is >= 1 and <= 12 ? m : (int?)null)
                            .Where(m => m != null).Select(m => m!.Value).ToList()
                        : new List<int> { start.Month };
                    if (months.Count == 0) months = new() { start.Month };
                    for (var year = start.Year; !stop; year += interval)
                    {
                        foreach (var monthNum in months.OrderBy(m => m))
                        {
                            var monthStart = new DateTimeOffset(year, monthNum, 1, 0, 0, 0, start.Offset);
                            foreach (var date in MonthlyDates(monthStart, parts, start.Day)) Accept(At(date));
                        }
                    }
                    break;
                }
                default:
                    Add(start);
                    break;
            }
            return result;
        }

        private static List<DayOfWeek> ByDayList(Dictionary<string, string> parts, DayOfWeek[] fallback)
        {
            if (!parts.TryGetValue("BYDAY", out var text)) return fallback.ToList();
            var days = new List<DayOfWeek>();
            foreach (var token in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var letters = token.Trim().TrimStart('+', '-').TrimStart('0', '1', '2', '3', '4', '5');
                var code = token.Length >= 2 ? token[^2..] : letters;
                if (Weekdays.TryGetValue(code.ToUpperInvariant(), out var dow) && !days.Contains(dow)) days.Add(dow);
            }
            return days.Count > 0 ? days : fallback.ToList();
        }

        /// <summary>Dias do mês em que o evento mensal/anual acontece (BYMONTHDAY, BYDAY ordinal ou o dia do DTSTART).</summary>
        private static IEnumerable<DateTime> MonthlyDates(DateTimeOffset month, Dictionary<string, string> parts, int defaultDay)
        {
            var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
            DateTime Day(int day) => new DateTime(month.Year, month.Month, day);

            if (parts.TryGetValue("BYDAY", out var byDayText))
            {
                // Ordinal ("2MO", "-1FR") ou dia da semana puro (todos os MO do mês).
                foreach (var tokenRaw in byDayText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var token = tokenRaw.Trim().ToUpperInvariant();
                    if (token.Length < 2 || !Weekdays.TryGetValue(token[^2..], out var dow)) continue;
                    var prefix = token[..^2];
                    if (prefix.Length == 0)
                    {
                        for (var d = 1; d <= daysInMonth; d++)
                            if (Day(d).DayOfWeek == dow) yield return Day(d);
                    }
                    else if (int.TryParse(prefix, out var ordinal))
                    {
                        var matches = Enumerable.Range(1, daysInMonth).Where(d => Day(d).DayOfWeek == dow).ToList();
                        var picked = ordinal > 0 && ordinal <= matches.Count ? matches[ordinal - 1]
                            : ordinal < 0 && -ordinal <= matches.Count ? matches[^(-ordinal)]
                            : (int?)null;
                        if (picked != null) yield return Day(picked.Value);
                    }
                }
                yield break;
            }

            if (parts.TryGetValue("BYMONTHDAY", out var byMonthDay))
            {
                foreach (var token in byMonthDay.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!int.TryParse(token, out var md)) continue;
                    var day = md > 0 ? md : daysInMonth + md + 1;
                    if (day is >= 1 and <= 31 && day <= daysInMonth) yield return Day(day);
                }
                yield break;
            }

            if (defaultDay <= daysInMonth) yield return Day(defaultDay);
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
