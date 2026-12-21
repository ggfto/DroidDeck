using System.Collections.Generic;

namespace DroidDeck.Audio
{
    public interface IAudioDeviceEnumerator
    {
        IEnumerable<IAudioDevice> EnumerateAudioEndPoints(AudioDataFlow dataFlow, AudioDeviceState deviceState);
        IAudioDevice? GetDevice(string id);
    }
}
