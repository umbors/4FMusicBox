using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LolVoice;

internal sealed class LocalSoundMonitor : IDisposable
{
    private readonly MMDevice speaker;
    private readonly WasapiOut? output;
    private readonly BufferedWaveProvider buffer;
    private byte[] copy = [];

    internal LocalSoundMonitor(WaveFormat format)
    {
        buffer = new BufferedWaveProvider(format, TimeSpan.FromMilliseconds(200))
        {
            DiscardOnBufferOverflow = true,
            ReadFully = true
        };
        speaker = OpenDefaultEndpoint();
        try
        {
            output = new WasapiOut(speaker, AudioClientShareMode.Shared, true, 40);
            output.Init(buffer);
            output.Play();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool IsPlaying => output?.PlaybackState == PlaybackState.Playing;

    internal void Append(ReadOnlySpan<float> samples)
    {
        if (!IsPlaying)
            return;
        var bytes = MemoryMarshal.AsBytes(samples);
        if (copy.Length < bytes.Length)
            copy = new byte[bytes.Length];
        bytes.CopyTo(copy);
        buffer.AddSamples(copy, 0, bytes.Length);
    }

    internal void Clear() => buffer.ClearBuffer();

    internal static MMDevice OpenDefaultEndpoint()
    {
        using var devices = new MMDeviceEnumerator();
        var endpoint = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        if (!endpoint.DeviceFriendlyName.Equals(AudioEngine.CableName, StringComparison.OrdinalIgnoreCase))
            return endpoint;

        endpoint.Dispose();
        throw new InvalidOperationException("请先把 Windows 播放设备切换到耳机或扬声器，再启用本机播放。");
    }

    public void Dispose()
    {
        using var endpoint = speaker;
        output?.Dispose();
    }
}
