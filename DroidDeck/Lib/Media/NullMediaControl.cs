namespace DroidDeck.Lib.Media
{
    /// <summary>
    /// Mídia fora do Windows: ainda não há MPRIS (Linux) nem MediaRemote (macOS),
    /// então "nada tocando" é a resposta honesta — botões de play/pause e o
    /// now playing mostram vazio em vez de quebrar.
    /// </summary>
    public sealed class NullMediaControl : DroidDeck.Services.IMediaControl
    {
        public Task<List<DroidDeck.Services.MediaSessionInfo>> GetAllSessionsAsync(bool includeThumbnails = true)
            => Task.FromResult(new List<DroidDeck.Services.MediaSessionInfo>());
        public Task<DroidDeck.Services.MediaSessionInfo?> GetSessionByIdAsync(string sessionId)
            => Task.FromResult<DroidDeck.Services.MediaSessionInfo?>(null);
        public Task<DroidDeck.Services.MediaSessionInfo?> GetNowPlayingAsync(bool includeThumbnail)
            => Task.FromResult<DroidDeck.Services.MediaSessionInfo?>(null);
        public Task<bool> SeekAsync(double seconds) => Task.FromResult(false);
        public Task<bool> IsAnythingPlayingAsync() => Task.FromResult(false);
        public Task<DroidDeck.Services.MediaCommandResult> SendCommandAsync(string? sessionId, string command)
            => Task.FromResult(new DroidDeck.Services.MediaCommandResult { Success = false });
    }
}
