namespace DroidDeck.Services
{
    /// <summary>
    /// Contrato de mídia do sistema: o que está tocando e os comandos de transporte.
    /// No Windows quem implementa é o WinRT (GSMTC, ver Lib/Media/WindowsMediaControl.cs);
    /// no Linux entra o MPRIS e no macOS o MediaRemote — até lá, o stub desta pasta
    /// devolve "nada tocando", que é a resposta certa para fora do sistema do dono.
    /// </summary>
    public interface IMediaControl
    {
        Task<List<MediaSessionInfo>> GetAllSessionsAsync(bool includeThumbnails = true);
        Task<MediaSessionInfo?> GetSessionByIdAsync(string sessionId);
        Task<MediaSessionInfo?> GetNowPlayingAsync(bool includeThumbnail);
        Task<bool> SeekAsync(double seconds);
        Task<bool> IsAnythingPlayingAsync();
        Task<MediaCommandResult> SendCommandAsync(string? sessionId, string command);
    }
}
