namespace DroidDeck.Services
{
    /// <summary>Resultado de um comando de transporte: qual sessão recebeu e como ela ficou.</summary>
    public class MediaCommandResult
    {
        public bool Success { get; set; }

        /// <summary>Sessão que de fato recebeu o comando — pode não ser a pedida, quando o id
        /// configurado no botão já não existe.</summary>
        public string? SessionId { get; set; }

        /// <summary>Estado de reprodução logo após o comando; null quando não deu pra ler.</summary>
        public bool? Playing { get; set; }
    }

    public class MediaSessionInfo
    {
        public string? Id { get; set; }
        public string? Title { get; set; }
        public string? Artist { get; set; }
        public string? AlbumTitle { get; set; }
        public string? ThumbnailBase64 { get; set; }
        public string? PlaybackStatus { get; set; }
        public bool CanPlayPause { get; set; }
        public bool CanGoNext { get; set; }
        public bool CanGoPrevious { get; set; }
        public double Position { get; set; }
        public double Duration { get; set; }
    }
}
