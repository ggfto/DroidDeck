using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using DroidDeck.Lib;
using DroidDeck.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Services
{
    /// <summary>
    /// Botoes de informacao: clima, saida de um comando, valor de uma URL e "tocando agora".
    /// O relogio e calculado no celular; o resto e buscado aqui, so para os botoes que existem
    /// nos perfis, e vai para os clientes quando muda.
    /// </summary>
    public class InfoService : BackgroundService
    {
        public const string Event = "ReceiveInfoState";
        public const string NowPlayingEvent = "ReceiveNowPlaying";

        public const string TypeWeather = "weather";
        public const string TypeCommand = "command";
        public const string TypeUrl = "url";
        public const string TypeNowPlaying = "now_playing";
        public const string TypeNotifications = "notifications";
        public const string TypeAiUsage = "ai_usage";
        public const string TypeAiSessions = "ai_sessions";
        public const string TypeWebsiteStatus = "website_status";
        public const string TypeCalendar = "calendar";
        public const string TypeMonthCalendar = "month_calendar";
        public const string TypeForecast = "forecast";
        public const string TypeWorldClock = "world_clock";
        public const string TypeSunMoon = "sun_moon";
        public const string TypeRssFeed = "rss_feed";
        public const string TypeTopProcesses = "top_processes";
        public const string TypePhotoFrame = "photo_frame";
        public const string TypeWebcam = "webcam";

        private static readonly TimeSpan WeatherEvery = TimeSpan.FromMinutes(15);
        private const int MaxText = 200;

        private readonly ILogger<InfoService> _logger;
        private readonly IHubContext<DeckHub> _hub;
        private readonly StreamDeckConfigService _config;
        private readonly IMediaControl _media;
        private readonly IHttpClientFactory _http;
        private readonly AiUsageService _ai;
        private readonly AiSessionsService _aiSessions;
        private readonly WebsiteStatusService _website;
        private readonly ObsService _obs;

        private readonly ConcurrentDictionary<string, InfoValue> _values = new();
        private readonly ConcurrentDictionary<string, DateTime> _nextRun = new();
        private readonly ConcurrentDictionary<string, bool> _running = new();
        private readonly ConcurrentDictionary<string, (DateTime at, InfoValue value)> _weatherCache = new();
        private readonly ConcurrentDictionary<string, (long ticks, string b64)> _imageCache = new();

        private string? _nowPlayingKey;
        private int _thumbRetries;

        public InfoService(ILogger<InfoService> logger, IHubContext<DeckHub> hub, StreamDeckConfigService config,
            IMediaControl media, IHttpClientFactory http, AiUsageService ai,
            AiSessionsService aiSessions, WebsiteStatusService website, ObsService obs)
        {
            _logger = logger;
            _hub = hub;
            _config = config;
            _media = media;
            _http = http;
            _ai = ai;
            _aiSessions = aiSessions;
            _website = website;
            _obs = obs;
        }

        public class InfoValue
        {
            public string Text { get; set; } = "";
            public string? Sub { get; set; }

            /// <summary>
            /// Sub traduzivel (mensagens de erro): vira texto por idioma em Localized(), na hora de
            /// enviar. Nao vai no JSON.
            /// </summary>
            [System.Text.Json.Serialization.JsonIgnore]
            public L.Text? SubText { get; set; }

            /// <summary>Clima: codigo WMO do tempo (o app escolhe o icone).</summary>
            public int? Code { get; set; }
            public bool? IsDay { get; set; }
            public bool Error { get; set; }

            /// <summary>Uso de IA: uma linha por medida (o app escolhe o nome e formata o número).</summary>
            public List<InfoRow>? Rows { get; set; }

            /// <summary>Uso de IA com vários provedores: uma seção por ferramenta (o app empilha).</summary>
            public List<AiSection>? Sections { get; set; }

            public bool SameAs(InfoValue? o) =>
                o != null && o.Text == Text && o.Sub == Sub && o.SubText?.Plain == SubText?.Plain && o.Code == Code && o.IsDay == IsDay && o.Error == Error
                && RowsKey(o.Rows) == RowsKey(Rows) && SectionsKey(o.Sections) == SectionsKey(Sections);

            /// <summary>Copia com os textos traduzíveis já no idioma atual (L.Language).</summary>
            public InfoValue Localized() => new InfoValue
            {
                Text = Text,
                Sub = SubText == null ? Sub : Short(SubText.ToString(), 60),
                Code = Code, IsDay = IsDay, Error = Error, Rows = Rows,
                Sections = Sections?.Select(s => new AiSection
                {
                    Provider = s.Provider, Mode = s.Mode, Rows = s.Rows,
                    Error = s.ErrorText != null ? Short(s.ErrorText.ToString(), 60) : s.Error,
                }).ToList(),
            };

            private static string RowsKey(List<InfoRow>? rows) =>
                rows == null ? "" : string.Join(";", rows.Select(r => $"{r.Key}:{r.Percent}:{r.Count}:{r.ResetsAt}:{r.Text}:{r.Sub}:{r.Active}:{r.Code}:{r.Min}:{r.Max}"));

            private static string SectionsKey(List<AiSection>? sections) =>
                sections == null ? "" : string.Join(";", sections.Select(s =>
                    $"{s.Provider}:{s.Mode}:{RowsKey(s.Rows)}:{s.ErrorText?.Plain ?? s.Error}"));
        }

        /// <summary>
        /// Key: "session"/"week" (limite do plano), "today"/"week_tokens" (tokens em Count),
        /// "budget" (orçamento do LiteLLM, com Text em USD) e "month_tokens"/"month_requests"
        /// (FreeLLMAPI: Count com o total do mês e Percent quando há teto).
        /// </summary>
        public class InfoRow
        {
            public string Key { get; set; } = "";
            public double? Percent { get; set; }
            public long? Count { get; set; }
            public DateTimeOffset? ResetsAt { get; set; }
            public string? Text { get; set; }
            /// <summary>Segunda linha da medida quando há (modelo da sessão de IA, por exemplo).</summary>
            public string? Sub { get; set; }
            /// <summary>Sessão de IA em andamento (bolinha verde no botão).</summary>
            public bool Active { get; set; }

            /// <summary>Previsão do tempo: código WMO do dia e mínima/máxima.</summary>
            public int? Code { get; set; }
            public double? Min { get; set; }
            public double? Max { get; set; }
        }

        /// <summary>
        /// Uma ferramenta dentro do botão multi-provider. Em erro, [ErrorText] guarda o motivo
        /// (traduzido em Localized()); as outras seções continuam valendo.
        /// </summary>
        public class AiSection
        {
            public string Provider { get; set; } = "";
            /// <summary>"plan" (barras) ou "tokens" (contagens).</summary>
            public string Mode { get; set; } = "plan";
            public List<InfoRow>? Rows { get; set; }
            [System.Text.Json.Serialization.JsonIgnore]
            public L.Text? ErrorText { get; set; }
            public string? Error { get; set; }
        }

        public class NowPlayingInfo
        {
            public string? Title { get; set; }
            public string? Artist { get; set; }
            public bool Playing { get; set; }
            public string? ThumbnailBase64 { get; set; }
        }

        public NowPlayingInfo? NowPlaying { get; private set; }

        /// <summary>Valor de cada botao de informacao, por id do botao.</summary>
        /// <summary>Valores no idioma atual (da requisicao ou do grupo do SignalR).</summary>
        public object GetState() => _values.ToDictionary(kv => kv.Key, kv => kv.Value.Localized());

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var tick = 0;
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var buttons = _config.GetProfiles()
                        .SelectMany(p => p.Buttons ?? new List<DeckButton>())
                        .Where(b => !string.IsNullOrEmpty(b.DynamicType))
                        .ToList();

                    // Botoes apagados ou que mudaram de tipo saem do estado.
                    var ids = buttons.Where(b => b.DynamicType is TypeWeather or TypeForecast or TypeWorldClock or TypeSunMoon or TypeRssFeed or TypeTopProcesses or TypePhotoFrame or TypeWebcam or TypeCommand or TypeUrl or TypeNotifications or TypeAiUsage or TypeAiSessions or TypeWebsiteStatus or TypeCalendar or TypeMonthCalendar)
                        .Select(b => b.Id).ToHashSet();
                    var removed = false;
                    foreach (var id in _values.Keys.Where(k => !ids.Contains(k)).ToList())
                        removed |= _values.TryRemove(id, out _);
                    if (removed) await BroadcastAsync();

                    var now = DateTime.UtcNow;
                    foreach (var b in buttons)
                    {
                        if (b.DynamicType is not (TypeWeather or TypeForecast or TypeWorldClock or TypeSunMoon or TypeRssFeed or TypeTopProcesses or TypePhotoFrame or TypeWebcam or TypeCommand or TypeUrl or TypeNotifications or TypeAiUsage or TypeAiSessions or TypeWebsiteStatus or TypeCalendar or TypeMonthCalendar)) continue;
                        var key = b.Id + "|" + Signature(b);
                        if (_nextRun.TryGetValue(key, out var next) && next > now) continue;
                        if (!_running.TryAdd(b.Id, true)) continue;
                        _nextRun[key] = now + Interval(b);
                        _ = RefreshAsync(b);
                    }

                    if (tick % 3 == 0 && DeckHub.ConnectedCount > 0 && buttons.Any(b => b.DynamicType == TypeNowPlaying))
                        await RefreshNowPlayingAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Info: falha no ciclo");
                }

                tick++;
                try { await Task.Delay(1000, stoppingToken); }
                catch (TaskCanceledException) { }
            }
        }

        private static string Signature(DeckButton b) =>
            b.DynamicType + ":" + string.Join(";", (b.DynamicParameters ?? new()).OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value));

        private static string Param(DeckButton b, string key, string fallback = "") =>
            b.DynamicParameters != null && b.DynamicParameters.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

        public static TimeSpan Interval(DeckButton b)
        {
            if (b.DynamicType == TypeWeather || b.DynamicType == TypeForecast ||
                b.DynamicType == TypeWorldClock || b.DynamicType == TypeSunMoon) return WeatherEvery;
            if (b.DynamicType == TypeNotifications) return TimeSpan.FromSeconds(3);
            if (b.DynamicType == TypeAiUsage || b.DynamicType == TypeAiSessions) return TimeSpan.FromSeconds(60);
            if (b.DynamicType == TypeTopProcesses) return TimeSpan.FromSeconds(15);
            // Porta-retrato e webcam usam "seconds" (troca de foto / quadro novo), não "interval".
            if (b.DynamicType == TypePhotoFrame || b.DynamicType == TypeWebcam)
            {
                var secs = int.TryParse(Param(b, "seconds"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : 30;
                return TimeSpan.FromSeconds(Math.Clamp(secs, b.DynamicType == TypeWebcam ? 2 : 5, 3600));
            }
            var secs2 = int.TryParse(Param(b, "interval"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s2) ? s2 : 60;
            return TimeSpan.FromSeconds(Math.Clamp(secs2, 5, 24 * 3600));
        }

        private async Task RefreshAsync(DeckButton b)
        {
            try
            {
                var value = b.DynamicType switch
                {
                    TypeWeather => await WeatherAsync(Param(b, "city"), Param(b, "units", "c")),
                    TypeForecast => await ForecastAsync(Param(b, "city"), Param(b, "units", "c")),
                    TypeCommand => Format(b, await RunCommandAsync(Param(b, "command"))),
                    TypeUrl => Format(b, await FetchUrlAsync(Param(b, "url"), Param(b, "path"))),
                    TypeNotifications => await NotificationsAsync(Param(b, "app")),
                    TypeAiUsage => await AiUsageAsync(Param(b, "providers", ""), Param(b, "provider", AiUsageService.Claude),
                        Param(b, "show", "plan"), Param(b, "litellm_url", Param(b, "url", "")), Param(b, "freellmapi_url", Param(b, "url", "")),
                        Param(b, "litellm_show", ""), Param(b, "agy_group", "")),
                    TypeAiSessions => await AiSessionsAsync(Param(b, "provider")),
                    TypeWebsiteStatus => await WebsiteStatusAsync(Param(b, "url")),
                    TypeCalendar => await CalendarAsync(Param(b, "url")),
                    TypeMonthCalendar => await MonthCalendarEventsAsync(Param(b, "url")),
                    TypeWorldClock => await Task.FromResult(WorldClock(Param(b, "zones"))),
                    TypeSunMoon => await SunMoonAsync(Param(b, "city")),
                    TypeRssFeed => await RssFeedAsync(Param(b, "url")),
                    TypeTopProcesses => await Task.FromResult(TopProcesses()),
                    TypePhotoFrame => await PhotoFrameAsync(Param(b, "folder"), Param(b, "seconds", "30")),
                    TypeWebcam => await WebcamAsync(Param(b, "url"), Param(b, "obsSource")),
                    _ => null,
                };
                if (value == null) return;
                if (_values.TryGetValue(b.Id, out var old) && old.SameAs(value)) return;
                _values[b.Id] = value;
                await BroadcastAsync();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Info: botao {Id} ({Type}) falhou", b.Id, b.DynamicType);
                var err = new InfoValue
                {
                    Text = "—",
                    SubText = ex is LocalizedException le ? le.Text : new L.Text(ex.Message),
                    Error = true,
                };
                if (!(_values.TryGetValue(b.Id, out var old) && old.SameAs(err)))
                {
                    _values[b.Id] = err;
                    await BroadcastAsync();
                }
            }
            finally
            {
                _running.TryRemove(b.Id, out _);
            }
        }

        /// <summary>Aplica o modelo "format" (ex.: "{value} °C") ao texto obtido.</summary>
        public static InfoValue Format(DeckButton b, string raw)
        {
            var template = Param(b, "format", "{value}");
            var text = template.Contains("{value}") ? template.Replace("{value}", raw) : template + raw;
            return new InfoValue { Text = Short(text, MaxText) };
        }

        private static string Short(string s, int max) => s.Length <= max ? s : s[..max];

        // ---- Uso de IA ----

        private async Task<InfoValue> AiUsageAsync(string providersCsv, string provider, string show,
            string liteLlmUrl = "", string freeLlmApiUrl = "", string liteLlmShow = "", string agyGroup = "")
        {
            var providers = AiUsageService.ProvidersOf(providersCsv, provider);
            var sections = await _ai.SectionsAsync(providers, show, liteLlmUrl, freeLlmApiUrl, liteLlmShow, agyGroup);
            if (providers.Count == 1)
            {
                // Um provedor só: comportamento de sempre (erro vira o aviso do botão inteiro).
                var only = sections[0];
                if (only.Error != null) throw new LocalizedException(only.Error);
                return new InfoValue { Rows = only.Rows.ToList() };
            }
            return new InfoValue
            {
                // Rows com a primeira seção: cliente antigo ao menos mostra uma ferramenta.
                Rows = sections[0].Rows.ToList(),
                Sections = sections.Select(s => new AiSection
                {
                    Provider = s.Provider,
                    Mode = s.Mode,
                    Rows = s.Rows.ToList(),
                    ErrorText = s.Error,
                }).ToList(),
            };
        }

        // ---- Sessoes de IA ----

        private async Task<InfoValue> AiSessionsAsync(string provider = "")
        {
            var sessions = await _aiSessions.SessionsAsync(
                string.IsNullOrWhiteSpace(provider) ? null : provider);
            return new InfoValue
            {
                Rows = sessions.Select(s => new InfoRow
                {
                    Key = s.Provider,
                    Text = s.Title,
                    Sub = s.Model,
                    Count = s.Tokens,
                    ResetsAt = s.Updated,
                    Active = s.Active,
                }).ToList(),
            };
        }

        // ---- Site e calendario ----

        private async Task<InfoValue> WebsiteStatusAsync(string url)
        {
            var st = await _website.CheckAsync(url);
            return new InfoValue
            {
                Rows = new()
                {
                    new InfoRow
                    {
                        Key = "site",
                        Percent = st.Up ? 100 : 0,
                        Count = st.Ms,
                        Text = st.Code?.ToString(),
                        ResetsAt = st.CheckedAt,
                    },
                },
            };
        }

        /// <summary>Endereços do parâmetro "url": um por linha (ou separados por vírgula/ponto-e-vírgula), sem repetição.</summary>
        private static List<string> UrlsOf(string raw) =>
            raw.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
               .Distinct(StringComparer.OrdinalIgnoreCase)
               .ToList();

        /// <summary>
        /// Próximos eventos de todos os endereços, misturados em ordem.
        /// Um endereço que falha não derruba os outros; se todos falharem, o erro aparece.
        /// </summary>
        private async Task<List<WebsiteStatusService.IcsEvent>> UpcomingFromAllAsync(string raw, int perUrl)
        {
            var urls = UrlsOf(raw);
            if (urls.Count == 0) return new();
            var all = new List<WebsiteStatusService.IcsEvent>();
            Exception? firstError = null;
            foreach (var u in urls)
            {
                try { all.AddRange(await _website.UpcomingAsync(u, perUrl)); }
                catch (Exception ex)
                {
                    firstError ??= ex;
                    // Só o host no log: o caminho da URL é segredo (endereço secreto do Google).
                    var host = Uri.TryCreate(u, UriKind.Absolute, out var parsed) ? parsed.Host : "?";
                    _logger.LogWarning("Calendário: falha ao buscar {Host} ({Error})", host, ex.GetType().Name);
                }
            }
            if (all.Count == 0 && firstError != null) throw firstError;
            return all.OrderBy(e => e.Start).ToList();
        }

        private async Task<InfoValue> CalendarAsync(string url)
        {
            // Até 6 por endereço; o app mostra os que couberem no botão (grande mostra mais).
            var events = await UpcomingFromAllAsync(url, 6);
            return CalendarValue(events.Take(6));
        }

        /// <summary>
        /// Dias com eventos para os pontinhos do calendário do mês: os próximos
        /// eventos de cada endereço (o app filtra os 42 dias da grade). Sem endereço,
        /// lista vazia — o mês é desenhado no celular e não precisa do PC.
        /// </summary>
        private async Task<InfoValue> MonthCalendarEventsAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return new InfoValue { Rows = new() };
            var events = await UpcomingFromAllAsync(url, 50);
            return CalendarValue(events);
        }

        private static InfoValue CalendarValue(IEnumerable<WebsiteStatusService.IcsEvent> events) =>
            new InfoValue
            {
                Rows = events.Select(e => new InfoRow
                {
                    Key = "event",
                    Text = e.Summary,
                    ResetsAt = e.Start,
                }).ToList(),
            };

        // ---- Relogio mundial, sol e lua, feed, processos, fotos e webcam ----

        /// <summary>Hora atual em cada fuso pedido: Text "HH:mm" e Sub a data (aaaa-mm-dd) lá.</summary>
        private static InfoValue WorldClock(string zonesCsv)
        {
            var rows = new List<InfoRow>();
            var zones = zonesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (zones.Count == 0) zones = new() { "America/Sao_Paulo", "America/New_York", "Europe/London" };
            foreach (var zoneId in zones)
            {
                TimeZoneInfo zone;
                try { zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId); }
                catch { continue; }
                var wall = TimeZoneInfo.ConvertTime(DateTime.UtcNow, zone);
                rows.Add(new InfoRow
                {
                    Key = zoneId,
                    Text = wall.ToString("HH:mm", CultureInfo.InvariantCulture),
                    Sub = wall.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ResetsAt = wall.ToUniversalTime(),
                });
            }
            return new InfoValue { Rows = rows };
        }

        /// <summary>Nascer e pôr do sol de hoje (Open-Meteo), como instantes para o app formatar.</summary>
        private async Task<InfoValue> SunMoonAsync(string city)
        {
            if (string.IsNullOrWhiteSpace(city)) throw new InvalidOperationException("Sem cidade");
            var cacheKey = "sm|" + city.ToLowerInvariant();
            if (_weatherCache.TryGetValue(cacheKey, out var cached) && DateTime.UtcNow - cached.at < WeatherEvery - TimeSpan.FromSeconds(30))
                return cached.value;

            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DroidDeck");
            var (lat, lon, name) = await GeocodeAsync(client, city);

            using var wx = JsonDocument.Parse(await client.GetStringAsync(
                $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&daily=sunrise,sunset&forecast_days=1&timezone=auto"));
            var daily = wx.RootElement.GetProperty("daily");
            var offset = TimeSpan.FromSeconds(wx.RootElement.TryGetProperty("utc_offset_seconds", out var o) ? o.GetInt32() : 0);
            DateTimeOffset At(int i, string field) =>
                new DateTimeOffset(DateTime.ParseExact(daily.GetProperty(field)[i].GetString()!, "yyyy-MM-ddTHH:mm",
                    CultureInfo.InvariantCulture, DateTimeStyles.None), offset);
            var value = new InfoValue
            {
                Sub = name,
                Rows = new()
                {
                    new InfoRow { Key = "sunrise", ResetsAt = At(0, "sunrise") },
                    new InfoRow { Key = "sunset", ResetsAt = At(0, "sunset") },
                },
            };
            _weatherCache[cacheKey] = (DateTime.UtcNow, value);
            return value;
        }

        /// <summary>Manchetes de um feed RSS/Atom: título e data de publicação.</summary>
        private async Task<InfoValue> RssFeedAsync(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                throw new LocalizedException("O endereço do feed não é válido.");
            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DroidDeck");
            string xml;
            try { xml = await client.GetStringAsync(uri); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new LocalizedException("O feed não respondeu.");
            }
            var doc = System.Xml.Linq.XDocument.Parse(xml);
            var rows = new List<InfoRow>();
            foreach (var item in doc.Descendants().Where(e => e.Name.LocalName == "item" || e.Name.LocalName == "entry"))
            {
                var title = item.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value.Trim() ?? "";
                if (title.Length == 0) continue;
                var dateText = item.Elements().FirstOrDefault(e => e.Name.LocalName is "pubDate" or "updated" or "published")?.Value.Trim();
                var at = dateText != null && DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto)
                    ? dto : DateTimeOffset.Now;
                rows.Add(new InfoRow { Key = "item", Text = Short(title, MaxText), ResetsAt = at });
                if (rows.Count >= 20) break;
            }
            return new InfoValue { Rows = rows };
        }

        /// <summary>Processos que mais usam memória agora (nome e MB do conjunto de trabalho).</summary>
        private static InfoValue TopProcesses()
        {
            var rows = new List<InfoRow>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var mb = (long)Math.Round(p.WorkingSet64 / 1048576.0);
                    if (mb <= 0) continue;
                    rows.Add(new InfoRow { Key = "proc", Text = Short(p.ProcessName, 40), Sub = p.Id.ToString(CultureInfo.InvariantCulture), Count = mb });
                }
                catch { /* processo morreu ou sem permissão */ }
                finally { p.Dispose(); }
            }
            return new InfoValue
            {
                Rows = rows.OrderByDescending(r => r.Count ?? 0).Take(8).ToList(),
            };
        }

        /// <summary>
        /// Porta-retrato: a foto da pasta que corresponde ao intervalo atual
        /// (troca sozinha a cada "seconds"). Imagem reduzida e cacheada pelo arquivo.
        /// </summary>
        private Task<InfoValue> PhotoFrameAsync(string folder, string secondsText)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                throw new LocalizedException("A pasta de fotos não existe.");
            var files = Directory.EnumerateFiles(folder)
                .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (files.Count == 0) throw new LocalizedException("Nenhuma foto nessa pasta.");
            var every = int.TryParse(secondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? Math.Clamp(s, 5, 3600) : 30;
            var index = (int)((DateTimeOffset.UtcNow.ToUnixTimeSeconds() / every) % files.Count);
            var file = files[index];
            return Task.FromResult(new InfoValue { Text = ShrinkFile(file), Sub = Path.GetFileName(file) });
        }

        /// <summary>Quadro atual de uma câmera: fonte do OBS, foto HTTP ou RTSP via ffmpeg, reduzido.</summary>
        private async Task<InfoValue> WebcamAsync(string url, string obsSource = "")
        {
            if (!string.IsNullOrWhiteSpace(obsSource))
            {
                var shot = await _obs.SourceScreenshotBase64Async(obsSource.Trim());
                return new InfoValue { Text = Shrink(shot, 480) ?? "" };
            }
            byte[] bytes;
            if (url.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase))
            {
                bytes = await FfmpegFrameAsync(url);
            }
            else if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
            {
                var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("DroidDeck");
                try { bytes = await client.GetByteArrayAsync(uri); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    throw new LocalizedException("A câmera não respondeu.");
                }
            }
            else
            {
                throw new LocalizedException("O endereço da câmera não é válido.");
            }
            var b64 = Shrink(Convert.ToBase64String(bytes), 480);
            return new InfoValue { Text = b64 ?? "" };
        }

        /// <summary>Um quadro do RTSP via ffmpeg (se o PC não tiver, o aviso diz).</summary>
        private static async Task<byte[]> FfmpegFrameAsync(string url)
        {
            var ffmpeg = FindOnPath("ffmpeg");
            if (ffmpeg == null) throw new LocalizedException("ffmpeg não encontrado no PC.");
            using var proc = Process.Start(new ProcessStartInfo(ffmpeg,
                $"-rtsp_transport tcp -i \"{url}\" -frames:v 1 -q:v 6 -f mjpeg pipe:1")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }) ?? throw new LocalizedException("ffmpeg não encontrado no PC.");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                var ms = new MemoryStream();
                await proc.StandardOutput.BaseStream.CopyToAsync(ms, cts.Token);
                await proc.WaitForExitAsync(cts.Token);
                if (ms.Length == 0) throw new LocalizedException("A câmera não respondeu.");
                return ms.ToArray();
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                throw new LocalizedException("A câmera não respondeu.");
            }
        }

        private static string? FindOnPath(string name)
        {
            var ext = OperatingSystem.IsWindows() ? ".exe" : "";
            var path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in path.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var full = Path.Combine(dir.Trim(), name + ext);
                if (File.Exists(full)) return full;
            }
            return null;
        }

        /// <summary>Arquivo de imagem reduzido a ~480px, cacheado pela data do arquivo.</summary>
        private string ShrinkFile(string file)
        {
            var ticks = File.GetLastWriteTimeUtc(file).Ticks;
            if (_imageCache.TryGetValue(file, out var cached) && cached.ticks == ticks) return cached.b64;
            var b64 = Shrink(Convert.ToBase64String(File.ReadAllBytes(file)), 480) ?? "";
            _imageCache[file] = (ticks, b64);
            return b64;
        }

        // ---- Notificacoes do Windows ----

        /// <summary>
        /// Quantas notificacoes estao na central do Windows (de um app, se "app" vier: parte do
        /// nome como aparece no Windows, ex.: "Discord", "WhatsApp"). O Windows pede permissao
        /// uma vez (Configuracoes > Privacidade > Notificacoes).
        /// </summary>
        private static async Task<InfoValue> NotificationsAsync(string app)
        {
#if WINDOWS
            if (!OperatingSystem.IsWindows())
                return new InfoValue { Text = "—", SubText = new L.Text("Não suportado neste sistema"), Error = true };
            var listener = Windows.UI.Notifications.Management.UserNotificationListener.Current;
            var access = await listener.RequestAccessAsync();
            if (access != Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed)
                return new InfoValue { Text = "—", SubText = new L.Text("Sem permissão"), Error = true };
            var list = await listener.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast);
            var count = 0;
            foreach (var n in list)
            {
                string name;
                try { name = n.AppInfo?.DisplayInfo?.DisplayName ?? ""; }
                catch { name = ""; }
                if (app.Length == 0 || name.Contains(app, StringComparison.OrdinalIgnoreCase)) count++;
            }
            return new InfoValue { Text = count.ToString(CultureInfo.InvariantCulture), Sub = app.Length > 0 ? app : null };
#else
            await Task.CompletedTask;
            return new InfoValue { Text = "—", SubText = new L.Text("Não suportado neste sistema"), Error = true };
#endif
        }

        // ---- Comando ----

        private static async Task<string> RunCommandAsync(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) throw new InvalidOperationException("Sem comando");
            var psi = OperatingSystem.IsWindows()
                ? new ProcessStartInfo("cmd.exe", "/d /c chcp 65001>nul & " + command)
                : new ProcessStartInfo("/bin/sh", "-c " + "'" + command.Replace("'", "'\\''") + "'");
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Não abriu o cmd");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var stdout = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderr = proc.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException("O comando passou de 10 s");
            }
            var output = (await stdout).Trim();
            if (output.Length == 0) output = (await stderr).Trim();
            return output;
        }

        // ---- URL ----

        private async Task<string> FetchUrlAsync(string url, string path)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                throw new InvalidOperationException("URL inválida");
            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            // Varias APIs (GitHub, p.ex.) recusam pedidos sem User-Agent.
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("DroidDeck");
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"HTTP {(int)response.StatusCode}");
            var body = await response.Content.ReadAsStringAsync();
            return string.IsNullOrWhiteSpace(path) ? body.Trim() : JsonPath(body, path);
        }

        /// <summary>Le um valor de um JSON por um caminho simples: "current.temp", "items[0].name".</summary>
        public static string JsonPath(string json, string path)
        {
            using var doc = JsonDocument.Parse(json);
            var el = doc.RootElement;
            foreach (Match m in Regex.Matches(path, @"([^.\[\]]+)|\[(\d+)\]"))
            {
                if (m.Groups[2].Success)
                {
                    var i = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (el.ValueKind != JsonValueKind.Array || i >= el.GetArrayLength())
                        throw new InvalidOperationException($"Sem o item [{i}]");
                    el = el[i];
                }
                else
                {
                    var name = m.Groups[1].Value;
                    if (el.ValueKind == JsonValueKind.Array && int.TryParse(name, out var idx) && idx < el.GetArrayLength())
                        el = el[idx];
                    else if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out el))
                        throw new InvalidOperationException($"Sem o campo \"{name}\"");
                }
            }
            return el.ValueKind switch
            {
                JsonValueKind.String => el.GetString() ?? "",
                JsonValueKind.Number => el.GetDouble().ToString("0.##", CultureInfo.InvariantCulture),
                JsonValueKind.True => "sim",
                JsonValueKind.False => "não",
                JsonValueKind.Null => "",
                _ => el.GetRawText(),
            };
        }

        // ---- Clima (Open-Meteo, sem chave) ----

        private async Task<InfoValue> WeatherAsync(string city, string units)
        {
            if (string.IsNullOrWhiteSpace(city)) throw new InvalidOperationException("Sem cidade");
            var fahrenheit = units.Equals("f", StringComparison.OrdinalIgnoreCase);
            var cacheKey = city.ToLowerInvariant() + "|" + (fahrenheit ? "f" : "c");
            if (_weatherCache.TryGetValue(cacheKey, out var cached) && DateTime.UtcNow - cached.at < WeatherEvery - TimeSpan.FromSeconds(30))
                return cached.value;

            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DroidDeck");
            var (lat, lon, name) = await GeocodeAsync(client, city);

            using var wx = JsonDocument.Parse(await client.GetStringAsync(
                $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,weather_code,is_day"
                + (fahrenheit ? "&temperature_unit=fahrenheit" : "")));
            var current = wx.RootElement.GetProperty("current");
            var value = new InfoValue
            {
                Text = Math.Round(current.GetProperty("temperature_2m").GetDouble()).ToString(CultureInfo.InvariantCulture) + "°",
                Sub = name,
                Code = current.GetProperty("weather_code").GetInt32(),
                IsDay = current.GetProperty("is_day").GetInt32() == 1,
            };
            _weatherCache[cacheKey] = (DateTime.UtcNow, value);
            return value;
        }

        /// <summary>Previsão de 7 dias (Open-Meteo): uma linha por dia, começando hoje.</summary>
        private async Task<InfoValue> ForecastAsync(string city, string units)
        {
            if (string.IsNullOrWhiteSpace(city)) throw new InvalidOperationException("Sem cidade");
            var fahrenheit = units.Equals("f", StringComparison.OrdinalIgnoreCase);
            var cacheKey = "fc|" + city.ToLowerInvariant() + "|" + (fahrenheit ? "f" : "c");
            if (_weatherCache.TryGetValue(cacheKey, out var cached) && DateTime.UtcNow - cached.at < WeatherEvery - TimeSpan.FromSeconds(30))
                return cached.value;

            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DroidDeck");
            var (lat, lon, name) = await GeocodeAsync(client, city);

            using var wx = JsonDocument.Parse(await client.GetStringAsync(
                $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=7&timezone=auto"
                + (fahrenheit ? "&temperature_unit=fahrenheit" : "")));
            var daily = wx.RootElement.GetProperty("daily");
            var days = daily.GetProperty("time").GetArrayLength();
            var rows = new List<InfoRow>();
            for (var i = 0; i < days; i++)
            {
                // Meio-dia UTC: o app converte para o fuso dele sem trocar o dia.
                var date = DateTime.ParseExact(daily.GetProperty("time")[i].GetString()!, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None);
                rows.Add(new InfoRow
                {
                    Key = "day",
                    Code = daily.GetProperty("weather_code")[i].GetInt32(),
                    Max = Math.Round(daily.GetProperty("temperature_2m_max")[i].GetDouble()),
                    Min = Math.Round(daily.GetProperty("temperature_2m_min")[i].GetDouble()),
                    ResetsAt = new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Unspecified), TimeSpan.Zero).AddHours(12),
                });
            }
            var value = new InfoValue { Sub = name, Rows = rows };
            _weatherCache[cacheKey] = (DateTime.UtcNow, value);
            return value;
        }

        /// <summary>Latitude/longitude/nome de uma cidade pelo Open-Meteo (sem chave).</summary>
        private static async Task<(string lat, string lon, string name)> GeocodeAsync(HttpClient client, string city)
        {
            // O valor vai para todos os celulares de uma vez, então não há idioma do pedido:
            // o nome da cidade sai no idioma do Windows (antes era sempre português).
            var lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            using var geo = JsonDocument.Parse(await client.GetStringAsync(
                $"https://geocoding-api.open-meteo.com/v1/search?count=1&language={lang}&name=" + Uri.EscapeDataString(city)));
            if (!geo.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
                throw new InvalidOperationException("Cidade não encontrada");
            var place = results[0];
            var lat = place.GetProperty("latitude").GetDouble().ToString(CultureInfo.InvariantCulture);
            var lon = place.GetProperty("longitude").GetDouble().ToString(CultureInfo.InvariantCulture);
            var name = place.TryGetProperty("name", out var n) ? n.GetString() ?? city : city;
            return (lat, lon, name);
        }

        // ---- Tocando agora ----

        private async Task RefreshNowPlayingAsync()
        {
            var info = await _media.GetNowPlayingAsync(includeThumbnail: false);
            var key = info == null ? "" : info.Title + "|" + info.Artist;
            var playing = info?.PlaybackStatus == "Playing";

            // A leitura da capa as vezes falha (broker de midia ocupado): tenta de novo
            // algumas vezes antes de desistir dela para esta faixa.
            var retryThumb = key == _nowPlayingKey && info != null && NowPlaying?.ThumbnailBase64 == null && _thumbRetries < 3;
            if (key == _nowPlayingKey && NowPlaying != null && NowPlaying.Playing == playing && !retryThumb) return;

            string? thumbnail = NowPlaying?.ThumbnailBase64;
            if (key != _nowPlayingKey || retryThumb)
            {
                _thumbRetries = key != _nowPlayingKey ? 0 : _thumbRetries + 1;
                thumbnail = info == null ? null : Shrink((await _media.GetNowPlayingAsync(includeThumbnail: true))?.ThumbnailBase64);
                if (retryThumb && thumbnail == null && NowPlaying?.Playing == playing) return;
            }
            _nowPlayingKey = key;
            NowPlaying = new NowPlayingInfo
            {
                Title = info?.Title,
                Artist = info?.Artist,
                Playing = playing,
                ThumbnailBase64 = thumbnail,
            };
            try { await _hub.Clients.All.SendAsync(NowPlayingEvent, NowPlaying); }
            catch { }
        }

        /// <summary>Reduz a capa para ~200 px em JPEG: a original passa de 250 KB e vai para todos os celulares.</summary>
        public static string? Shrink(string? base64, int size = 200)
        {
            if (string.IsNullOrEmpty(base64)) return base64;
            // A midia do Windows entrega "data:image/...;base64,<dados>".
            var comma = base64.StartsWith("data:", StringComparison.Ordinal) ? base64.IndexOf(',') : -1;
            if (comma >= 0) base64 = base64[(comma + 1)..];
            try
            {
                using var src = SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(base64));
                if (src == null) return base64;
                if (src.Width <= size && src.Height <= size) return base64;
                var scale = (double)size / Math.Max(src.Width, src.Height);
                var info = new SkiaSharp.SKImageInfo(Math.Max(1, (int)(src.Width * scale)), Math.Max(1, (int)(src.Height * scale)));
                using var dst = src.Resize(info, SkiaSharp.SKSamplingOptions.Default);
                if (dst == null) return base64;
                using var img = SkiaSharp.SKImage.FromBitmap(dst);
                using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85);
                return Convert.ToBase64String(data.ToArray());
            }
            catch
            {
                return base64;
            }
        }

        private async Task BroadcastAsync()
        {
            try { await _hub.SendLocalizedAsync(Event, GetState); }
            catch { }
        }
    }
}
