using ArkRelay.Engine;
using ArkRelay.Core;

namespace ArkRelay;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        string home = Environment.GetEnvironmentVariable("ARKRELAY_HOME") ??
            Path.Combine(AppContext.BaseDirectory, "UserData");
        var files = new LocalFiles(home);
        if (args is ["--worker"]) return Worker.Child(files);
        using var instance = new Mutex(true, @"Local\ArkRelay-Standalone", out bool acquired);
        if (!acquired)
        {
            MessageBox.Show("舟策已打开，请切换到已有窗口。", "舟策", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }
        try
        {
            Directory.CreateDirectory(files.Home);
            var data = new GameData(Path.Combine(AppContext.BaseDirectory, "data"));
            using var form = new MainForm(files, data);
            Application.Run(form);
            return 0;
        }
        catch (Exception error)
        {
            MessageBox.Show($"启动失败。\n{error.Message}\n\n数据目录\n{files.Home}", "舟策", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
