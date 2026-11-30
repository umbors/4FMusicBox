using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace LolVoice;

internal sealed record Microphone(string? Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed class MissingVirtualCableException() : InvalidOperationException(
    "未找到 VB-CABLE 的 CABLE Input。请先安装驱动，安装后按提示重启 Windows。");

internal sealed class AudioEngine : IDisposable, ISampleProvider
{
    private const int OutputRate = 48000;
    internal const string CableName = "VB-Audio Virtual Cable";
    internal const int PreviewSeconds = 5;
    private readonly object gate = new();
    private readonly MMDeviceEnumerator devices = new();
    private MMDevice? cable;
    private MMDevice? microphone;
    private WasapiOut? output;
    private WasapiCapture? capture;
    private LocalSoundMonitor? monitor;
    private ISampleProvider? voice;
    private AudioFileReader? file;
    private ISampleProvider? clip;
    private Guid? playingId;
    private string? error;
    private float[] voiceSamples = [];
    private bool disposed;
    private MixRecording? mixRecording;
    private MixLevels liveLevels;
    private int meterSamples;
    private double meterMicEnergy, meterSoundEnergy;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(OutputRate, 2);

    internal static bool HasVirtualCable()
    {
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            using (device)
            {
                if (device.DeviceFriendlyName.Equals(CableName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    internal static List<Microphone> AvailableMicrophones()
    {
        using var enumerator = new MMDeviceEnumerator();
        var microphones = new List<Microphone> { new(null, "仅播放音效") };
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            using (device)
            {
                if (!device.DeviceFriendlyName.Equals(CableName, StringComparison.OrdinalIgnoreCase))
                    microphones.Add(new Microphone(device.ID, device.FriendlyName));
            }
        }

        return microphones;
    }

    internal AudioEngine(string? microphoneId)
    {
        try
        {
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                if (cable is null && device.DeviceFriendlyName.Equals(CableName, StringComparison.OrdinalIgnoreCase)
                    && device.AudioClient.MixFormat.Channels == 2)
                    cable = device;
                else
                    device.Dispose();
            }

            if (cable is null)
                throw new MissingVirtualCableException();

            foreach (var role in new[] { Role.Multimedia, Role.Communications })
            {
                using var defaultOutput = devices.GetDefaultAudioEndpoint(DataFlow.Render, role);
                if (defaultOutput.DeviceFriendlyName.Equals(CableName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请在 Windows 声音设置里将默认播放设备设为耳机或扬声器。VB-CABLE 用作默认播放设备时，系统声音也会进入 LOL 麦克风。");
            }

            if (microphoneId is not null)
            {
                microphone = devices.GetDevice(microphoneId);
                if (microphone.State != DeviceState.Active)
                    throw new InvalidOperationException("已配置的麦克风没有连接。请重新连接，或在配置里选择「仅播放音效」。");

                capture = new WasapiCapture(microphone, true, 40);
                var captureBuffer = new BufferedWaveProvider(capture.WaveFormat, TimeSpan.FromMilliseconds(240))
                {
                    DiscardOnBufferOverflow = true,
                    ReadFully = true
                };
                voice = ToStereo48k(captureBuffer.ToSampleProvider());
                capture.DataAvailable += (_, e) => captureBuffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
                capture.RecordingStopped += (_, e) => ReportAudioError(e.Exception, "麦克风");
                capture.StartRecording();
            }

            output = new WasapiOut(cable, AudioClientShareMode.Shared, true, 60);
            output.Init(this.ToWaveProvider());
            output.PlaybackStopped += (_, e) => ReportAudioError(e.Exception, "虚拟麦克风");
            output.Play();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal (Guid? PlayingId, string? Error) Status
    {
        get { lock (gate) return (playingId, error); }
    }

    internal bool IsSoundMonitoring
    {
        get { lock (gate) return monitor?.IsPlaying == true; }
    }

    internal void SetSoundMonitoring(bool enabled)
    {
        LocalSoundMonitor? replacement = enabled ? new LocalSoundMonitor(WaveFormat) : null;
        try
        {
            lock (gate)
            {
                CheckRunning();
                (monitor, replacement) = (replacement, monitor);
            }
        }
        finally
        {
            replacement?.Dispose();
        }
    }

    internal MixPreviewState PreviewState
    {
        get
        {
            lock (gate)
                return new MixPreviewState(liveLevels, mixRecording?.Progress, mixRecording?.Completed, error);
        }
    }

    internal void StartMixRecording()
    {
        lock (gate)
        {
            CheckRunning();
            mixRecording = new MixRecording(PreviewSeconds * OutputRate * WaveFormat.Channels);
        }
    }

    internal void CancelMixRecording()
    {
        lock (gate)
            mixRecording = null;
    }

    internal void Play(SoundButton button)
    {
        lock (gate)
        {
            CheckRunning();
            if (!File.Exists(button.File))
                throw new FileNotFoundException("找不到这段音效的文件，请在电脑端重新选择。");

            var nextFile = new AudioFileReader(button.File);
            try
            {
                var nextClip = ToStereo48k(nextFile);
                nextFile.Volume = Math.Clamp(button.Volume, 0, 100) / 100f;
                ClearClip();
                monitor?.Clear();
                file = nextFile;
                clip = nextClip;
                playingId = button.Id;
            }
            catch
            {
                nextFile.Dispose();
                throw;
            }
        }
    }

    internal void Stop()
    {
        lock (gate)
        {
            ClearClip();
            monitor?.Clear();
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (gate)
        {
            // NAudio can expose its byte buffer as floats, so clear by sample count.
            buffer.AsSpan(offset, count).Clear();
            if (disposed)
                return count;

            if (clip is not null)
            {
                try
                {
                    int soundCount = clip.Read(buffer, offset, count);
                    if (soundCount > 0)
                        monitor?.Append(buffer.AsSpan(offset, soundCount));
                    if (soundCount < count)
                        ClearClip();
                }
                catch (Exception)
                {
                    buffer.AsSpan(offset, count).Clear();
                    ClearClip();
                }
            }

            int voiceCount = 0;
            if (voice is not null)
            {
                if (voiceSamples.Length < count)
                    voiceSamples = new float[count];
                voiceCount = voice.Read(voiceSamples, 0, count);
            }

            Span<float> mixed = buffer.AsSpan(offset, count);
            int recordedLength = Math.Min(count, mixRecording?.Remaining ?? 0);
            int recordedVoiceLength = Math.Min(voiceCount, recordedLength);
            if (recordedLength > 0)
            {
                Span<float> recorded = mixed[..recordedLength];
                var (mic, sound) = MixSamples(recorded, voiceSamples.AsSpan(0, recordedVoiceLength));
                mixRecording!.Append(recorded, mic, sound);
                meterMicEnergy += mic;
                meterSoundEnergy += sound;
            }

            var (remainingMic, remainingSound) = MixSamples(mixed[recordedLength..],
                voiceSamples.AsSpan(recordedVoiceLength, voiceCount - recordedVoiceLength));
            meterMicEnergy += remainingMic;
            meterSoundEnergy += remainingSound;
            meterSamples += count;
            if (meterSamples >= OutputRate * WaveFormat.Channels / 5)
            {
                liveLevels = new MixLevels(meterMicEnergy / meterSamples, meterSoundEnergy / meterSamples);
                meterMicEnergy = meterSoundEnergy = 0;
                meterSamples = 0;
            }

            return count;
        }
    }

    private static (double MicEnergy, double SoundEnergy) MixSamples(Span<float> output, ReadOnlySpan<float> microphone)
    {
        double micEnergy = 0, soundEnergy = 0;
        for (int i = 0; i < output.Length; i++)
        {
            float sound = output[i];
            float speech = i < microphone.Length ? microphone[i] : 0f;
            micEnergy += speech * speech;
            soundEnergy += sound * sound;
            output[i] = Math.Clamp(sound + speech, -1f, 1f);
        }

        return (micEnergy, soundEnergy);
    }

    private void CheckRunning()
    {
        if (disposed)
            throw new InvalidOperationException(Program.ProductName + "已停止。");
        if (error is not null)
            throw new InvalidOperationException(error);
    }

    private static ISampleProvider ToStereo48k(ISampleProvider source)
    {
        if (source.WaveFormat.Channels == 1)
            source = new MonoToStereoSampleProvider(source);
        if (source.WaveFormat.Channels != 2)
            throw new NotSupportedException("音效和麦克风需为单声道或双声道。");
        if (source.WaveFormat.SampleRate != OutputRate)
            source = new WdlResamplingSampleProvider(source, OutputRate);
        return source;
    }

    private void ClearClip()
    {
        clip = null;
        playingId = null;
        file?.Dispose();
        file = null;
    }

    private void ReportAudioError(Exception? exception, string source)
    {
        if (exception is null)
            return;
        lock (gate)
        {
            if (disposed)
                return;
            error = source + "已断开或无法使用，请在电脑端停止后重新启动。";
            mixRecording = null;
            ClearClip();
            monitor?.Clear();
        }
    }

    public void Dispose()
    {
        LocalSoundMonitor? stoppingMonitor;
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            stoppingMonitor = monitor;
            monitor = null;
            voice = null;
            mixRecording = null;
            liveLevels = default;
        }

        using var deviceEnumerator = devices;
        using var renderDevice = cable;
        using var renderStream = output;
        using var monitorStream = stoppingMonitor;
        using var captureDevice = microphone;
        // Dispose joins the capture thread. Do it ahead of the render and HTTP shutdown.
        try
        {
            capture?.Dispose();
        }
        finally
        {
            Stop();
        }
    }
}
