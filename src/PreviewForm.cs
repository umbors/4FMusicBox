using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LolVoice;

internal sealed class PreviewForm : Form
{
    private readonly AudioEngine audio;
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 120 };
    private readonly Label microphone = new() { AutoSize = true };
    private readonly Label sound = new() { AutoSize = true };
    private readonly Label balance = new() { AutoSize = true };
    private readonly Label takeSummary = new() { AutoSize = true };
    private readonly Button record = new() { Text = $"录制 {AudioEngine.PreviewSeconds} 秒", AutoSize = true };
    private readonly Button listen = new() { Text = "回放试听", AutoSize = true, Enabled = false };
    private WasapiOut? player;
    private MMDevice? speaker;
    private RawSourceWaveStream? playbackStream;

    internal PreviewForm(AudioEngine audio)
    {
        this.audio = audio;
        Text = "混音预览";
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(540, 273);
        MinimumSize = new Size(530, 300);
        ShowInTaskbar = false;

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(19), ColumnCount = 1, RowCount = 6 };
        for (int row = 0; row < content.RowCount; row++)
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var values = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 3, 0, 4) };
        values.Controls.AddRange([microphone, sound]);
        sound.Margin = new Padding(23, 0, 0, 0);
        microphone.Margin = new Padding(3, 0, 0, 0);

        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        actions.Controls.AddRange([record, listen]);

        content.Controls.Add(new Label { Text = "实时输入电平（RMS）", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        content.Controls.Add(values);
        content.Controls.Add(balance);
        content.Controls.Add(new Label
        {
            Text = "录制时对麦克风说话，同时从音效板点一段音效。回放使用 Windows 当前播放设备，建议戴耳机试听。",
            AutoSize = true, MaximumSize = new Size(485, 0), Margin = new Padding(3, 12, 3, 2)
        });
        content.Controls.Add(actions);
        content.Controls.Add(takeSummary);
        Controls.Add(content);

        record.Click += (_, _) =>
        {
            try
            {
                StopListening();
                audio.StartMixRecording();
                UpdateView();
            }
            catch (Exception e)
            {
                ShowError(e.Message);
            }
        };
        listen.Click += (_, _) => ToggleListening();
        refresh.Tick += (_, _) => UpdateView();
        UpdateView();
        refresh.Start();
    }

    private static string FormatBalance(MixLevels levels)
    {
        if (levels.IsSilent)
            return "暂无输入信号";
        int mic = levels.MicrophonePercent;
        return $"麦克风 {mic}%  /  音效 {100 - mic}%";
    }

    private void UpdateView()
    {
        var state = audio.PreviewState;
        microphone.Text = $"麦克风  {MixLevels.Decibels(state.LiveLevels.MicrophonePower)} dBFS";
        sound.Text = $"音效  {MixLevels.Decibels(state.LiveLevels.SoundPower)} dBFS";
        balance.Text = "能量占比  " + FormatBalance(state.LiveLevels);
        bool recording = state.Progress is < 100;
        record.Enabled = !recording && state.Error is null;
        listen.Enabled = state.Recording is not null;
        if (state.Error is not null)
            takeSummary.Text = state.Error;
        else if (recording)
            takeSummary.Text = $"录制中  {state.Progress}%";
        else if (state.Recording is MixTake take)
            takeSummary.Text = "录音能量占比  " + FormatBalance(take.Levels);
        else
            takeSummary.Text = "尚未录制";
    }

    private void ToggleListening()
    {
        try
        {
            if (player is not null)
            {
                StopListening();
                return;
            }

            if (audio.PreviewState.Recording is not MixTake take)
                return;

            speaker = LocalSoundMonitor.OpenDefaultEndpoint();

            byte[] bytes = MemoryMarshal.AsBytes(take.Samples.AsSpan()).ToArray();
            playbackStream = new RawSourceWaveStream(new MemoryStream(bytes, writable: false), audio.WaveFormat);
            var listening = new WasapiOut(speaker, AudioClientShareMode.Shared, true, 60);
            player = listening;
            listening.Init(playbackStream);
            listening.PlaybackStopped += (_, e) =>
            {
                if (player != listening)
                    return;
                try { StopListening(); }
                catch (Exception failure) { ShowError(failure.Message); }
                if (e.Exception is not null)
                    ShowError(e.Exception.Message);
            };
            listen.Text = "停止试听";
            listening.Play();
        }
        catch (Exception e)
        {
            StopListening();
            ShowError(e.Message);
        }
    }

    private void StopListening()
    {
        var previousPlayer = player;
        using var previousSpeaker = speaker;
        using var previousStream = playbackStream;
        player = null;
        speaker = null;
        playbackStream = null;
        listen.Text = "回放试听";
        previousPlayer?.Dispose();
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing)
            {
                refresh.Dispose();
                audio.CancelMixRecording();
                StopListening();
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }
}
