using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LolVoice;

internal sealed class MainForm : Form
{
    private readonly SettingsStore settings = new(
        Path.Combine(AppContext.BaseDirectory, "config"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LOL-Voice", "settings.json"));
    private readonly System.Windows.Forms.Timer configurationRefresh = new() { Interval = 1200 };
    private readonly SoundLibrary library = new();
    private readonly Button start = new() { Text = "启动", AutoSize = true };
    private readonly Button configure = new() { Text = "配置", AutoSize = true };
    private readonly Button refresh = new() { Text = "刷新音效", AutoSize = true };
    private readonly Button preview = new() { Text = "混音预览", AutoSize = true };
    private readonly Button copy = new() { Text = "复制连接", AutoSize = true };
    private readonly Button open = new() { Text = "本机打开", AutoSize = true };
    private readonly CheckBox localPlayback = new() { Text = "本机也播放音效", AutoSize = true };
    private readonly Label localPlaybackStatus = new() { AutoSize = true, Visible = false };
    private readonly ComboBox hosts = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Label status = new() { AutoSize = true, Text = "待启动" };
    private readonly Label summary = new() { AutoSize = true };
    private readonly Label accessCode = new() { AutoSize = true };
    private BoardServer? server;
    private AudioEngine? audio;
    private PreviewForm? previewWindow;
    private bool changing;
    private bool syncingPlaybackPreference;

    internal MainForm(bool checkDependencies = false)
    {
        Text = Program.ProductName;
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowOnly;
        ClientSize = new Size(620, 392);
        MinimumSize = new Size(510, 405);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(23, 17, 23, 17), RowCount = 10, ColumnCount = 1
        };
        for (int row = 0; row < content.RowCount; row++)
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heading = new Label { Text = Program.ProductName, AutoSize = true, Font = new Font(Font.FontFamily, 22, FontStyle.Bold) };
        var actions = Row(start, configure, refresh, preview);
        var networkActions = Row(copy, open);
        content.Controls.Add(heading);
        content.Controls.Add(summary);
        content.Controls.Add(actions);
        content.Controls.Add(status);
        content.Controls.Add(Row(localPlayback, localPlaybackStatus));
        content.Controls.Add(new Label { Text = "iPad Safari 地址", AutoSize = true, Margin = new Padding(3, 12, 3, 3) });
        content.Controls.Add(hosts);
        content.Controls.Add(accessCode);
        content.Controls.Add(networkActions);
        content.Controls.Add(new Label
        {
            Text = "iPad 和电脑连同一局域网。\r\nLOL 的麦克风请选择 CABLE Output。",
            AutoSize = true, Margin = new Padding(3, 8, 3, 3)
        });
        Controls.Add(content);

        AcceptButton = start;
        copy.Click += (_, _) => Clipboard.SetText(SelectedUrl());
        open.Click += (_, _) => OpenUrl("http://127.0.0.1:" + BoardServer.Port + "/#" + settings.Current.AccessCode);
        configure.Click += (_, _) => EditConfiguration();
        refresh.Click += (_, _) => RefreshLibrary();
        preview.Click += (_, _) => ShowPreview();
        localPlayback.CheckedChanged += (_, _) => ChangeLocalPlayback();
        start.Click += async (_, _) => await ToggleAsync();
        hosts.SelectedIndexChanged += (_, _) => RefreshControls();
        RefreshAddresses();
        RefreshControls();
        configurationRefresh.Tick += (_, _) => RefreshConfigurationLabels();
        configurationRefresh.Start();
        FormClosed += (_, _) => configurationRefresh.Dispose();
        if (checkDependencies)
            Shown += (_, _) =>
            {
                if (!AudioEngine.HasVirtualCable())
                    PromptForVirtualCable(new MissingVirtualCableException().Message);
            };
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 7, 0, 0), Padding = new Padding(0) };
        row.Controls.AddRange(controls);
        return row;
    }

    private void EditConfiguration()
    {
        try
        {
            var original = settings.Current;
            using var dialog = new ConfigForm(original, AudioEngine.AvailableMicrophones());
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            settings.Save(dialog.Settings, original);
            library.Get(settings.Current, force: true);
            RefreshControls();
            if (server is not null && original.MicrophoneId != dialog.Settings.MicrophoneId)
                status.Text = "麦克风选择将在重新启动后生效";
        }
        catch (Exception e)
        {
            ShowError(e.Message);
        }
    }

    private async Task ToggleAsync()
    {
        changing = true;
        bool stopping = server is not null;
        RefreshControls();
        status.Text = stopping ? "正在停止" : "正在启动";

        try
        {
            if (stopping)
            {
                await StopAsync();
                status.Text = "已停止";
            }
            else
            {
                var current = settings.Current;
                audio = new AudioEngine(current.MicrophoneId);
                ApplyLocalPlayback(current.MonitorSound);
                server = new BoardServer(settings, audio, library);
                await server.StartAsync();
                RefreshAddresses();
                status.Text = "运行中";
            }
        }
        catch (Exception e)
        {
            try { await StopAsync(); }
            catch { /* The original startup or shutdown error is shown below. */ }
            status.Text = "启动或停止失败";
            if (e is MissingVirtualCableException)
                PromptForVirtualCable(e.Message);
            else
                ShowError(e.GetBaseException().Message);
        }
        finally
        {
            changing = false;
            RefreshControls();
        }
    }

    private async Task StopAsync()
    {
        var runningAudio = audio;
        var runningServer = server;
        audio = null;
        server = null;
        try
        {
            try { runningAudio?.Dispose(); }
            finally { previewWindow?.Close(); }
        }
        finally
        {
            if (runningServer is not null)
                await runningServer.DisposeAsync();
        }
    }

    private void ShowPreview()
    {
        if (previewWindow is not null)
        {
            previewWindow.Activate();
            return;
        }
        if (audio is null)
            return;

        var window = new PreviewForm(audio);
        previewWindow = window;
        window.FormClosed += (_, _) => previewWindow = null;
        window.Show(this);
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (changing)
        {
            e.Cancel = true;
            return;
        }
        if (server is null)
            return;

        e.Cancel = true;
        await ToggleAsync();
        Close();
    }

    private void RefreshControls()
    {
        start.Text = server is null ? "启动" : "停止";
        start.Enabled = configure.Enabled = !changing;
        refresh.Enabled = !changing;
        preview.Enabled = !changing && audio is not null;
        localPlayback.Enabled = !changing;
        copy.Enabled = !changing && server is not null && hosts.SelectedItem is string;
        open.Enabled = !changing && server is not null;
        RefreshConfigurationLabels();
    }

    private void RefreshConfigurationLabels()
    {
        var current = settings.Current;
        summary.Text = library.Get(current).Buttons.Count() + " 个音效按钮";
        accessCode.Text = "访问码  " + current.AccessCode;
        if (localPlayback.Checked != current.MonitorSound)
        {
            syncingPlaybackPreference = true;
            localPlayback.Checked = current.MonitorSound;
            syncingPlaybackPreference = false;
            ApplyLocalPlayback(current.MonitorSound);
        }
        UpdateLocalPlaybackStatus();
    }

    private void RefreshLibrary()
    {
        var board = library.Get(settings.Current, force: true);
        RefreshConfigurationLabels();
        status.Text = board.Error ?? (server is not null ? "运行中 · 音效库已刷新" : "音效库已刷新");
    }

    private void ChangeLocalPlayback()
    {
        if (syncingPlaybackPreference)
            return;
        try
        {
            var original = settings.Current;
            settings.Save(original with { MonitorSound = localPlayback.Checked }, original);
            ApplyLocalPlayback(localPlayback.Checked);
        }
        catch (Exception e)
        {
            RefreshConfigurationLabels();
            ShowError(e.Message);
        }
    }

    private void ApplyLocalPlayback(bool enabled)
    {
        try { audio?.SetSoundMonitoring(enabled); }
        catch { /* Local output failure leaves the game audio stream running. */ }
        UpdateLocalPlaybackStatus();
    }

    private void UpdateLocalPlaybackStatus()
    {
        localPlaybackStatus.Visible = audio is not null && localPlayback.Checked && !audio.IsSoundMonitoring;
        localPlaybackStatus.Text = "输出不可用，重新勾选重试";
    }

    private void RefreshAddresses()
    {
        var candidates = from adapter in NetworkInterface.GetAllNetworkInterfaces()
                         where adapter.OperationalStatus == OperationalStatus.Up
                             && adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                         let properties = adapter.GetIPProperties()
                         let gateway = properties.GatewayAddresses.Any(entry => entry.Address.AddressFamily == AddressFamily.InterNetwork)
                         from address in properties.UnicastAddresses
                         where address.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address.Address)
                             && !address.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)
                         orderby gateway descending, adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 descending
                         select "http://" + address.Address + ":" + BoardServer.Port + "/";
        hosts.Items.Clear();
        hosts.Items.AddRange(candidates.Distinct().ToArray());
        if (hosts.Items.Count != 0)
            hosts.SelectedIndex = 0;
    }

    private string SelectedUrl() => hosts.SelectedItem + "#" + settings.Current.AccessCode;

    private void PromptForVirtualCable(string message)
    {
        if (MessageBox.Show(this, message + "\r\n\r\n打开官方下载页面？", Program.ProductName,
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            OpenUrl("https://vb-audio.com/Cable/");
    }

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            ShowError(e.Message);
        }
    }

    private void ShowError(string message) => MessageBox.Show(this, message, Program.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
