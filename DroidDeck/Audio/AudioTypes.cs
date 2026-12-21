namespace DroidDeck.Audio
{
    /// <summary>Direção do fluxo de áudio (equivalente portável a NAudio.CoreAudioApi.DataFlow).</summary>
    public enum AudioDataFlow
    {
        Render = 0,
        Capture = 1,
        All = 2,
    }

    /// <summary>Estado de um endpoint de áudio (equivalente portável a NAudio.CoreAudioApi.DeviceState).</summary>
    [System.Flags]
    public enum AudioDeviceState
    {
        Active = 0x00000001,
        Disabled = 0x00000002,
        NotPresent = 0x00000004,
        Unplugged = 0x00000008,
        All = 0x0000000F,
    }
}
