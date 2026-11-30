using System.Net;

namespace LolVoice;

internal sealed class ConfigForm : Form
{
    private readonly BoardSettings original;
    private readonly List<SoundButton> overrides;
    private string? soundFolder;
    private readonly TextBox folder = new() { ReadOnly = true, Dock = DockStyle.Fill };
    private readonly ComboBox microphone = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly CheckBox limitSubnet = new() { Text = "限制访问网段", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly TextBox subnet = new() { PlaceholderText = "例如 192.168.1.0/24", Dock = DockStyle.Fill };
    private readonly ListView list = new()
    {
        View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill
    };
    private readonly Button edit = new() { Text = "调整音量", AutoSize = true };
    private readonly Label libraryStatus = new() { AutoSize = true };

    internal BoardSettings Settings { get; private set; }

    internal ConfigForm(BoardSettings settings, List<Microphone> microphones)
    {
        original = Settings = settings;
        overrides = settings.Buttons.ToList();
        soundFolder = settings.SoundFolder;
        Text = "音效板配置";
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(750, 490);
        MinimumSize = new Size(610, 400);
        ShowInTaskbar = false;

        microphone.Items.AddRange(microphones.ToArray());
        int currentMic = microphones.FindIndex(device => device.Id == settings.MicrophoneId);
        if (currentMic == -1)
            currentMic = microphone.Items.Add(new Microphone(settings.MicrophoneId, "之前选择的麦克风（未连接）"));
        microphone.SelectedIndex = currentMic;

        var browse = new Button { Text = "选择文件夹", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog
            {
                Description = "选择主音效文件夹",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = false,
                SelectedPath = soundFolder ?? ""
            };
            if (picker.ShowDialog(this) != DialogResult.OK)
                return;
            soundFolder = picker.SelectedPath;
            RefreshList();
        };
        var folderRow = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderRow.Controls.Add(folder);
        folderRow.Controls.Add(browse);

        limitSubnet.Checked = settings.AllowedSubnet is not null;
        subnet.Text = settings.AllowedSubnet ?? "";
        subnet.Enabled = limitSubnet.Checked;
        limitSubnet.CheckedChanged += (_, _) => subnet.Enabled = limitSubnet.Checked;
        var networkRow = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 7, 0, 0) };
        networkRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        networkRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        networkRow.Controls.Add(limitSubnet);
        networkRow.Controls.Add(subnet);

        list.Columns.Add("文件名", 260);
        list.Columns.Add("分类", 200);
        list.Columns.Add("音量", 80);
        list.SelectedIndexChanged += (_, _) => edit.Enabled = list.SelectedItems.Count != 0;
        list.DoubleClick += (_, _) => EditVolume();
        edit.Click += (_, _) => EditVolume();

        var save = new Button { Text = "保存", AutoSize = true };
        save.Click += (_, _) =>
        {
            var pending = PendingSettings();
            if (limitSubnet.Checked)
            {
                if (!IPNetwork.TryParse(subnet.Text.Trim(), out var network))
                {
                    MessageBox.Show(this, "请输入有效的 CIDR 网段，例如 192.168.1.0/24。",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    subnet.Focus();
                    return;
                }
                pending = pending with { AllowedSubnet = network.ToString() };
            }
            Settings = pending;
            DialogResult = DialogResult.OK;
        };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        AcceptButton = save;
        CancelButton = cancel;

        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 7, 0, 4) };
        actions.Controls.AddRange([edit, libraryStatus]);
        var footer = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill
        };
        footer.Controls.AddRange([save, cancel]);

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(15), RowCount = 8, ColumnCount = 1 };
        for (int row = 0; row < content.RowCount; row++)
            content.RowStyles.Add(row == 6 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        content.Controls.Add(new Label { Text = "主音效文件夹", AutoSize = true });
        content.Controls.Add(folderRow);
        content.Controls.Add(new Label { Text = "混入开黑语音的真人麦克风", AutoSize = true, Margin = new Padding(3, 10, 3, 3) });
        content.Controls.Add(microphone);
        content.Controls.Add(networkRow);
        content.Controls.Add(actions);
        content.Controls.Add(list);
        content.Controls.Add(footer);
        Controls.Add(content);
        RefreshList();
    }

    private BoardSettings PendingSettings() => original with
    {
        MicrophoneId = ((Microphone)microphone.SelectedItem!).Id,
        AllowedSubnet = null,
        SoundFolder = soundFolder,
        Buttons = overrides.ToArray()
    };

    private void EditVolume()
    {
        if (list.SelectedItems.Count == 0)
            return;
        var entry = (SoundButton)list.SelectedItems[0].Tag!;
        using var dialog = new SoundVolumeForm(entry);
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        overrides.RemoveAll(button => string.Equals(button.File, entry.File, StringComparison.OrdinalIgnoreCase));
        overrides.Add(entry with { Volume = dialog.Volume });
        RefreshList(entry.Id);
    }

    private void RefreshList(Guid? selected = null)
    {
        folder.Text = soundFolder ?? "";
        var snapshot = SoundLibrary.Scan(PendingSettings());
        libraryStatus.Text = snapshot.Error ?? (soundFolder is null
            ? "选择文件夹，自动扫描 MP3 和 WAV"
            : snapshot.Buttons.Count() + " 个 MP3 / WAV 音效");
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var category in snapshot.Categories)
        {
            foreach (var entry in category.Buttons)
            {
                var item = new ListViewItem(entry.Name) { Tag = entry };
                item.SubItems.Add(category.Name);
                item.SubItems.Add(entry.Volume + "%");
                list.Items.Add(item);
                if (entry.Id == selected)
                {
                    item.Selected = true;
                    item.EnsureVisible();
                }
            }
        }
        list.EndUpdate();
        edit.Enabled = list.SelectedItems.Count != 0;
    }
}

internal sealed class SoundVolumeForm : Form
{
    private readonly NumericUpDown volume = new() { Minimum = 1, Maximum = 100, Width = 84 };

    internal int Volume => (int)volume.Value;

    internal SoundVolumeForm(SoundButton entry)
    {
        Text = "调整音量";
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowOnly;
        ClientSize = new Size(420, 165);
        volume.Value = entry.Volume;

        var save = new Button { Text = "确定", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        AcceptButton = save;
        CancelButton = cancel;

        var footer = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill,
            WrapContents = false, Margin = new Padding(0, 9, 0, 0)
        };
        footer.Controls.AddRange([save, cancel]);
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(18), ColumnCount = 1, RowCount = 4 };
        for (int row = 0; row < content.RowCount; row++)
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.Controls.Add(new Label { Text = entry.Name, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(375, 0) });
        content.Controls.Add(new Label { Text = "播放音量（%）", AutoSize = true });
        content.Controls.Add(volume);
        content.Controls.Add(footer);
        Controls.Add(content);
    }
}
