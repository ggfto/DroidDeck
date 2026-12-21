using System.Collections.Generic;
using System.Linq;

namespace DroidDeck.Audio
{
    /// <summary>
    /// Enumerador vazio para plataformas sem backend de mixer nativo ainda (Linux/macOS):
    /// devolve lista vazia em vez de falhar no startup.
    /// </summary>
    public sealed class NullAudioDeviceEnumerator : IAudioDeviceEnumerator
    {
        public IEnumerable<IAudioDevice> EnumerateAudioEndPoints(AudioDataFlow dataFlow, AudioDeviceState deviceState)
            => Enumerable.Empty<IAudioDevice>();

        public IAudioDevice? GetDevice(string id) => null;
    }
}
