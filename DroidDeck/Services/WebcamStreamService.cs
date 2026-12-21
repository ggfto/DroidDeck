using System;

namespace DroidDeck.Services
{
    /// <summary>
    /// Guarda só o quadro mais recente da câmera do celular (JPEG) e a sua versão,
    /// para os endpoints de webcam servirem o instantâneo e o stream MJPEG.
    /// O celular publica com POST /api/webcam/frame; ninguém mais guarda histórico.
    /// </summary>
    public class WebcamStreamService
    {
        private readonly object _gate = new();
        private byte[]? _frame;
        private long _version;
        private DateTimeOffset _at;

        /// <summary>Publica um quadro novo (sobe a versão, que o stream usa para saber que mudou).</summary>
        public void Publish(byte[] jpeg)
        {
            lock (_gate)
            {
                _frame = jpeg;
                _version++;
                _at = DateTimeOffset.UtcNow;
            }
        }

        /// <summary>Último quadro, sua versão e quando chegou; frame nulo se ninguém transmitiu ainda.</summary>
        public (byte[]? Frame, long Version, DateTimeOffset At) Latest
        {
            get { lock (_gate) return (_frame, _version, _at); }
        }

        /// <summary>Só devolve o quadro se a versão atual for maior que a pedida.</summary>
        public bool TryGetSince(long version, out byte[] frame, out long current)
        {
            lock (_gate)
            {
                current = _version;
                if (_frame == null || _version <= version)
                {
                    frame = Array.Empty<byte>();
                    return false;
                }
                frame = _frame;
                return true;
            }
        }
    }
}
