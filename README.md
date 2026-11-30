# 司凤音乐盒（4FMusicBox）

在 iPad 上点按钮，Windows 电脑就把音效送进 LOL 语音。也可以把你自己的麦克风一起混进去。

## 第一次使用

### 1. 安装

双击 **司凤音乐盒-安装包.exe**。如果你从这个项目里拿安装包，运行 `dist/LOL-Voice-Setup.exe`。缺少 .NET 运行时的话，安装程序会自动下载安装。出现 Windows 管理员确认时点「是」。

如果提示缺少 **VB-CABLE**，同意下载安装，等原版窗口打开后点 **Install Driver**，装好后重启 Windows。

### 2. 选音效和麦克风

1. 从开始菜单打开「司凤音乐盒」，点「配置 → 选择文件夹」，选放音效的主文件夹。程序会扫描其中的 MP3、WAV 和子文件夹。**全新安装时，每个扫到的音效默认都是 10% 音量。** 需要单独调整时，在列表里选中音效，再点「调整音量」。
2. 在「混入开黑语音的真人麦克风」里，选你平时说话用的麦克风。只想给队友放音效时，选「仅播放音效」。点「保存」。
3. 在 **LOL 的语音设置**里，把麦克风或输入设备选成 **CABLE Output (VB-Audio Virtual Cable)**。游戏声音的输出设备继续用平时的耳机或扬声器。如果 LOL 开了按键说话，点播时也要按住游戏里的说话键。

### 3. 启动并连接 iPad

1. 在电脑端点「启动」，等状态显示「运行中」。
2. 让 iPad 和电脑连到同一个局域网，例如同一台路由器。看电脑窗口的「iPad Safari 地址」。如果下拉框有多个地址，选电脑连接这台路由器所用的 Wi-Fi 或网线地址。
3. 在 iPad 的 Safari 地址栏输入电脑上显示的完整地址，带上 `http://` 和 `:8765`，例如 `http://192.168.1.23:8765/`。再输入窗口里的 **6 位访问码**。也可以点电脑端的「复制连接」，把自带访问码的链接发到自己的 iPad 上打开。
4. 展开分类，点音效按钮试听。勾选电脑端的「本机也播放音效」，你自己也能从耳机听到点播的音效。

## 日常使用

- **加音效**　把文件放进主文件夹或子文件夹，点「刷新音效」。网页会更新，服务和当前播放会继续。
- **停止**　网页的「停止播放」只停当前音效。电脑端点「停止」或关闭窗口会关掉网页服务，并释放麦克风。运行中换了真人麦克风，点「停止」再点「启动」即可切换。
- **试听混音**　启动后打开「混音预览」，可分别看麦克风和音效的音量。点「录制 5 秒」试着边说话边点播，再点「回放试听」。

## iPad 打不开时

先在电脑端点「本机打开」。如果电脑能打开而 iPad 打不开，确认两台设备连到同一个局域网，核对网址和端口，再检查 Windows 是否把你信任的这条网络设为了「专用网络」。安装程序会为专用网络放行 8765 端口。

「限制访问网段」默认关闭，网页播放控制只校验访问码。首次使用可以保持关闭。如果开启了这个选项，确认 iPad 的地址在填写的网段内，例如 `192.168.1.0/24`。

<details>
<summary>进阶配置与源码构建</summary>

### 批量修改配置

配置保存在程序同目录的 `config/settings.json`。安装版默认位于 `%LOCALAPPDATA%\Programs\LOL Voice`，首次读取时也会尝试从 `%LOCALAPPDATA%\LOL-Voice\settings.json` 迁移旧配置。

- `soundFolder` 指定主音效文件夹。`buttons` 可按路径覆盖个别文件的音量，例如 `{"file":"../audio/曼波.mp3","volume":20}`。新条目可以省略 `id`，已有条目可沿用原来的 `id`。
- 路径支持绝对路径和以 `config` 文件夹为基准的相对路径。编辑时保留 `accessCode`、`microphoneId` 和 `monitorSound`。`allowedSubnet` 为 `null` 时关闭网段限制。

### 便携版与源码

`dist/LOL-Voice.exe` 可以直接运行。电脑需要已安装 .NET 10 x64 的 Windows 桌面运行时、ASP.NET Core 运行时和 VB-CABLE。以管理员身份运行一次 `Installer/Enable-Lan.ps1` 可放行便携版的局域网访问。

构建需 Windows x64 和 .NET 10 SDK。源码在 `src/`，安装脚本在 `Installer/`。在项目根目录运行以下命令生成便携版和安装包。打包安装程序还需要 NSIS 3。

~~~powershell
dotnet publish ./src/4FMusicBox.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o dist
.\Installer\Build-Setup.ps1 -Compiler 'C:\path\to\makensis.exe'
~~~

</details>
