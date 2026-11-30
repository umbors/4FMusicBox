namespace LolVoice;

internal static class Program
{
    internal const string ProductName = "司凤音乐盒";

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var instance = new Mutex(true, @"Local\LOL-Voice.Soundboard", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show(ProductName + "已在运行。", ProductName);
            return;
        }

        try
        {
            Application.Run(new MainForm(args.Contains("--check-dependencies", StringComparer.OrdinalIgnoreCase)));
        }
        catch (Exception e)
        {
            MessageBox.Show(e.GetBaseException().Message, ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
