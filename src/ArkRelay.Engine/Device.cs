using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ArkRelay.Engine;

internal sealed record DeviceSettings
{
    public string Platform { get; init; } = "adb";
    public string Address { get; init; } = "127.0.0.1:16384";
    public string Adb { get; init; } = "";
    public string Client { get; init; } = "Official";
    public bool FollowPointer { get; init; } = true;

    public void Validate()
    {
        if (Platform is not ("adb" or "pc") || Client is not ("Official" or "Bilibili"))
            throw new InvalidDataException("请选择国服渠道与连接方式。");
        if (Platform == "adb" && !Regex.IsMatch(Address, @"\A[A-Za-z0-9][A-Za-z0-9_:.~-]{0,127}\z"))
            throw new InvalidDataException("请输入已连接的设备序列号或本机模拟器地址。");
        if (Adb.Length != 0 && (!Path.IsPathFullyQualified(Adb) ||
            !Path.GetFileName(Adb).Equals("adb.exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("请选择完整的 adb.exe 路径。");
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Package => Client == "Official" ? "com.hypergryph.arknights" : "com.hypergryph.arknights.bilibili";
}

internal sealed record DeviceEntry(string Serial, string State, string Model);
internal static class Device
{
    public static string DiscoverAdb()
    {
        IEnumerable<string> Folders()
        {
            yield return Path.Combine(AppContext.BaseDirectory, "platform-tools");
            foreach (var key in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
                if (Environment.GetEnvironmentVariable(key) is { Length: > 0 } dir) yield return Path.Combine(dir, "platform-tools");
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Path.Combine(local, "Android", "Sdk", "platform-tools");
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                if (Path.IsPathFullyQualified(dir)) yield return dir;
        }
        return Folders().Select(dir => Path.Combine(dir, "adb.exe")).FirstOrDefault(File.Exists) ?? "";
    }

    private static string Invoke(string adb, CancellationToken token, params string[] args) =>
        Encoding.UTF8.GetString(Execute(adb, token, args));

    private static byte[] Execute(string adb, CancellationToken token, params string[] args)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(adb)) throw new FileNotFoundException("未找到 ADB。请在连接设置中选择平台工具内的 adb.exe。");
        var info = new ProcessStartInfo(adb)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("ADB 进程启动失败。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var stdout = new MemoryStream();
        var error = process.StandardError.ReadToEndAsync();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(stdout, timeout.Token);
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            copy.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("ADB 12 秒无响应，请检查连接和设备授权。");
        }
        if (process.ExitCode != 0) throw new IOException($"ADB 操作失败。{error.Result.Trim()}");
        return stdout.ToArray();
    }

    public static Bitmap Snapshot(DeviceSettings s, CancellationToken token)
    {
        byte[] image = Execute(s.Adb, token, "-s", s.Address, "exec-out", "screencap", "-p");
        using var binary = new MemoryStream(image, false);
        return Screens.Decode(binary);
    }

    public static void Gesture(DeviceSettings s, Point start, Point end, CancellationToken token)
    {
        var args = start == end
            ? new[] { "tap", $"{start.X}", $"{start.Y}" }
            : ["swipe", $"{start.X}", $"{start.Y}", $"{end.X}", $"{end.Y}", "430"];
        string response = Invoke(s.Adb, token, ["-s", s.Address, "shell", "input", .. args]);
        if (!string.IsNullOrWhiteSpace(response)) throw new IOException("设备未正常处理触控操作。" + response.Trim());
    }

    public static DeviceEntry[] List(string adb, CancellationToken token)
    {
        var result = new List<DeviceEntry>();
        foreach (var line in Invoke(adb, token, "devices", "-l").Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("List of devices", StringComparison.Ordinal)) continue;
            string[] fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) throw new InvalidDataException("ADB 返回了无法读取的设备清单。");
            var model = fields.FirstOrDefault(x => x.StartsWith("model:", StringComparison.Ordinal));
            result.Add(new(fields[0], fields[1], model?[6..].Replace('_', ' ') ?? ""));
        }
        return result.ToArray();
    }

    public static void PrepareAdb(DeviceSettings s, CancellationToken token)
    {
        var device = List(s.Adb, token).FirstOrDefault(x => x.Serial == s.Address);
        if (device == null && Regex.IsMatch(s.Address, @"\A127\.0\.0\.1:\d{1,5}\z"))
        {
            if (!ushort.TryParse(s.Address.Split(':')[1], out var port) || port == 0)
                throw new InvalidDataException("模拟器端口应为 1 到 65535。");
            string response = Invoke(s.Adb, token, "connect", s.Address);
            device = List(s.Adb, token).FirstOrDefault(x => x.Serial == s.Address);
            if (device == null) throw new IOException("未连上本机模拟器，请检查 ADB 开关和端口。" + response.Trim());
        }
        if (device == null) throw new IOException("找不到这台设备，请刷新列表并选择已授权的设备。");
        if (device.State != "device")
            throw new IOException(device.State == "unauthorized" ? "请在手机上允许这台电脑进行 USB 调试。" : "设备未就绪，请检查连接。");
    }

    public static void RequireGame(DeviceSettings s, nint hwnd, CancellationToken token)
    {
        if (s.Platform == "pc")
        {
            if (hwnd == 0 || IsIconic(hwnd) || !IsWindowVisible(hwnd) || WindowTitle(hwnd) != "明日方舟")
                throw new InvalidOperationException("游戏窗口已关闭或最小化，请还原《明日方舟》后重新识别。");
        }
        else
        {
            var windows = Invoke(s.Adb, token, "-s", s.Address, "shell", "dumpsys", "window");
            if (!GameFocused(windows, s.Package))
                throw new InvalidOperationException("所选渠道的《明日方舟》不在安卓前台。请打开游戏、关闭遮挡窗口并检查官服或 B 服选择。");
        }
    }

    internal static bool GameFocused(string windows, string package)
    {
        var focus = Regex.Matches(windows, @"(?m)^[ \t]*mCurrentFocus=([^\r\n]*)");
        if (focus.Count != 1) return false;
        var window = Regex.Match(focus[0].Groups[1].Value, @"^Window\{[^}]*\s(?<pkg>[A-Za-z0-9_.]+)/");
        return window.Success && window.Groups["pkg"].Value == package;
    }

    public static nint GameWindow()
    {
        var windows = new List<nint>();
        if (!EnumWindows((hwnd, _) =>
            {
                if (IsWindowVisible(hwnd) && WindowTitle(hwnd) == "明日方舟") windows.Add(hwnd);
                return true;
            }, 0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return windows.Count switch
        {
            1 => windows[0],
            0 => throw new InvalidOperationException("未发现标题为“明日方舟”的 PC 窗口。请启动游戏并切换到窗口模式。"),
            _ => throw new InvalidOperationException("发现多个同名窗口，请只保留一个游戏窗口。")
        };
    }

    private static string WindowTitle(nint hwnd)
    {
        var title = new System.Text.StringBuilder(64);
        GetWindowTextW(hwnd, title, title.Capacity);
        return title.ToString();
    }

    private delegate bool Enumerate(nint hwnd, nint state);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumWindows(Enumerate callback, nint state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, System.Text.StringBuilder title, int max);
}
