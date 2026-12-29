using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Actions;
using DroidDeck.Hubs;
using DroidDeck.Lib;
using DroidDeck.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Integrations
{
    /// <summary>Acao "spotify": controles do player, curtir, aleatorio, repetir, volume e tocar uma playlist.</summary>
    public class SpotifyProvider : IStatefulActionProvider
    {
        public const string TypeName = "spotify";

        private readonly SpotifyIntegration _spotify;
        private readonly ILogger<SpotifyProvider> _logger;

        public SpotifyProvider(SpotifyIntegration spotify, ILogger<SpotifyProvider> logger)
        {
            _spotify = spotify;
            _logger = logger;
        }

        public string Type => TypeName;
        public string StateEvent => SpotifyIntegration.Event;
        public object GetState() => _spotify.GetState();

        public ActionSchema Describe() => new()
        {
            Type = TypeName,
            Title = "Spotify",
            Icon = "music_note",
            Category = "Mídia",
            Description = "Controla o Spotify da sua conta (Premium), com capa, curtida e aleatório no botão.",
            Stateful = true,
            Settings = "spotify",
            StateEvent = StateEvent,
            Fields =
            {
                ActionField.Select("operation", "O que fazer",
                    ("playPause", "Tocar/pausar"),
                    ("next", "Próxima"),
                    ("previous", "Anterior"),
                    ("like", "Curtir/descurtir a faixa"),
                    ("shuffle", "Aleatório liga/desliga"),
                    ("repeat", "Repetir (desligado → playlist → faixa)"),
                    ("volume", "Volume (+/-)"),
                    ("playlist", "Tocar uma playlist"),
                    ("addToPlaylist", "Adicionar faixa atual à playlist"),
                    ("removeFromPlaylist", "Remover faixa atual da playlist"),
                    ("followArtist", "Seguir artista da faixa atual"),
                    ("nowPlaying", "Mostrar o que está tocando")),
                ActionField.Number("step", "Passo do volume", 10, -100, 100, "%").When("operation", "volume"),
                ActionField.Dynamic("uri", "Playlist", "/api/integrations/spotify/options/playlists", allowCustom: true).When("operation", "playlist", "addToPlaylist", "removeFromPlaylist"),
                ActionField.Toggle("shuffleOn", "Começar no aleatório").When("operation", "playlist"),
            },
        };

        public async Task ExecuteAsync(ActionContext ctx)
        {
            var p = _spotify.Current;
            switch (ctx.Operation("playpause"))
            {
                case "playpause":
                case "nowplaying":
                    await TogglePlayPauseAsync();
                    break;
                case "next":
                    await _spotify.CallAsync(HttpMethod.Post, "/me/player/next");
                    break;
                case "previous":
                    await _spotify.CallAsync(HttpMethod.Post, "/me/player/previous");
                    break;
                case "like":
                    await _spotify.SetLikedAsync(!(p?.Liked ?? false));
                    return;
                case "shuffle":
                    await _spotify.CallAsync(HttpMethod.Put, "/me/player/shuffle?state=" + (!(p?.Shuffle ?? false)).ToString().ToLowerInvariant());
                    break;
                case "repeat":
                    var next = (p?.Repeat ?? "off") switch { "off" => "context", "context" => "track", _ => "off" };
                    await _spotify.CallAsync(HttpMethod.Put, "/me/player/repeat?state=" + next);
                    break;
                case "volume":
                    var volume = Math.Clamp((p?.Volume ?? 50) + ctx.Int("step", 10), 0, 100);
                    await _spotify.CallAsync(HttpMethod.Put, "/me/player/volume?volume_percent=" + volume);
                    break;
                case "playlist":
                    var uri = ctx.Get("uri").Trim();
                    if (uri.Length == 0) throw new InvalidOperationException("Escolha a playlist.");
                    if (ctx.Get("shuffleOn") == "true")
                        await _spotify.CallAsync(HttpMethod.Put, "/me/player/shuffle?state=true");
                    await _spotify.CallAsync(HttpMethod.Put, "/me/player/play", new { context_uri = uri });
                    break;
                case "addtoplaylist":
                case "removetoplaylist":
                case "removefromplaylist":
                    await ModifyPlaylistTrackAsync(ctx.Get("uri").Trim(), add: ctx.Operation("") == "addtoplaylist");
                    return;
                case "followartist":
                    await FollowCurrentArtistAsync();
                    return;
            }
            // Mostra o efeito sem esperar o proximo ciclo de 3 s.
            await Task.Delay(300);
            try { await _spotify.RefreshAsync(); } catch { }
        }

        private async Task ModifyPlaylistTrackAsync(string playlistUriOrId, bool add)
        {
            if (string.IsNullOrWhiteSpace(playlistUriOrId))
                throw new LocalizedException("Escolha a playlist.");
            try { await _spotify.RefreshAsync(); } catch { }
            var trackUri = _spotify.Current?.TrackUri;
            if (string.IsNullOrWhiteSpace(trackUri))
                throw new LocalizedException("Nenhuma faixa tocando no Spotify agora.");

            // Aceita "spotify:playlist:<id>" ou o ID direto.
            var playlistId = playlistUriOrId.Contains(':')
                ? playlistUriOrId.Split(':').Last()
                : playlistUriOrId;
            if (add)
            {
                await _spotify.CallAsync(HttpMethod.Post, $"/playlists/{Uri.EscapeDataString(playlistId)}/tracks",
                    new { uris = new[] { trackUri } });
            }
            else
            {
                await _spotify.CallAsync(HttpMethod.Delete, $"/playlists/{Uri.EscapeDataString(playlistId)}/tracks",
                    new { tracks = new[] { new { uri = trackUri } } });
            }
        }

        private async Task FollowCurrentArtistAsync()
        {
            try { await _spotify.RefreshAsync(); } catch { }
            var artistId = _spotify.Current?.ArtistId;
            if (string.IsNullOrWhiteSpace(artistId))
                throw new LocalizedException("Nenhum artista tocando no Spotify agora.");
            await _spotify.CallAsync(HttpMethod.Put, $"/me/following?type=artist&ids={Uri.EscapeDataString(artistId)}");
        }

        /// <summary>
        /// Alterna tocar/pausar pelo estado fresco do player (o do poll pode estar atrasado logo
        /// depois de um toque). Se o play simples falha sem dispositivo ativo, transfere o
        /// playback para um dispositivo conhecido e toca.
        /// </summary>
        private async Task TogglePlayPauseAsync()
        {
            try { await _spotify.RefreshAsync(); } catch { }
            if (_spotify.Current?.Playing == true)
            {
                try { await _spotify.CallAsync(HttpMethod.Put, "/me/player/pause"); }
                catch (Exception ex) { _logger.LogWarning(ex, "Spotify: nao consegui pausar pelo botao."); }
                return;
            }
            try
            {
                await _spotify.CallAsync(HttpMethod.Put, "/me/player/play");
            }
            catch (Exception)
            {
                try
                {
                    using var devices = await _spotify.CallAsync(HttpMethod.Get, "/me/player/devices");
                    var deviceId = devices?.RootElement.TryGetProperty("devices", out var list) == true
                        && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0
                        && list[0].TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                        ? id.GetString() : null;
                    if (deviceId == null) throw new InvalidOperationException("Nenhum dispositivo Spotify ativo.");
                    await _spotify.CallAsync(HttpMethod.Put, "/me/player", new { device_ids = new[] { deviceId }, play = true });
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Spotify: nao consegui tocar pelo botao.");
                }
            }
        }
    }
}
