using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using ArkRelay.Core;

namespace ArkRelay.Engine;

// One MaaCore instance per worker process. C callbacks only copy immutable
// payloads into the queue; no calls back into the native engine on its thread.
internal sealed class MaaCore : IDisposable
{
    private const string Dll = "MaaCore.dll";
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void Callback(int code, nint text, nint state);

    private readonly Callback _callback;
    private readonly BlockingCollection<(int Id, string Payload)> _queue = new();
    private readonly nint _handle;
    public string Version { get; }

    public MaaCore(string root, string logDirectory, bool pc)
    {
        Directory.CreateDirectory(logDirectory);
        // The Win32 control unit is delay-loaded by name from native code.
        // Restrict the worker to the verified installation and system paths.
        if (!SetDefaultDllDirectories(0x1000) || AddDllDirectory(root) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var library = LoadLibraryExW(Path.Combine(root, Dll), 0, 0x1100);
        if (library == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "无法加载 MaaCore。请检查引擎文件是否完整，并安装 Microsoft VC++ x64 运行库。");
        NativeLibrary.SetDllImportResolver(typeof(MaaCore).Assembly, (name, _, _) => name == Dll ? library : 0);
        Version = Marshal.PtrToStringUTF8(AsstGetVersion())!;
        if (Version != EngineFiles.Version) throw new InvalidDataException($"此版本需要 {EngineFiles.Version}，当前为 {Version}。");
        if (AsstSetUserDir(logDirectory) == 0 || AsstLoadResource(root) == 0)
            throw new InvalidDataException("MaaCore 资源加载失败。请检查安装包与目录权限。");
        if (pc && AsstLoadResource(Path.Combine(root, "resource", "platform_diff", "PC")) == 0)
            throw new InvalidDataException("未能加载 PC 客户端专用资源。");
        _callback = (id, details, _) => _queue.Add((id, Marshal.PtrToStringUTF8(details) ?? ""));
        _handle = AsstCreateEx(_callback, 0);
        if (_handle == 0) throw new InvalidOperationException("MaaCore 实例创建失败。");
    }

    public void ConnectAdb(string path, string address)
    {
        if (AsstSetInstanceOption(_handle, 2, "adb") == 0 || AsstSetInstanceOption(_handle, 5, "0") == 0)
            throw new InvalidOperationException("引擎不接受 ADB 输入模式。");
        if (AsstConnect(_handle, path, address, "General") == 0)
            throw new IOException("MaaCore 未连上安卓设备，请检查地址、横屏分辨率与调试授权。");
    }

    public void AttachWindow(nint hwnd)
    {
        // PrintWindow, PostMessageWithWindowPos, SendMessage (MAA PC defaults).
        if (AsstAttachWindow(_handle, hwnd, 16, 256, 2) == 0)
            throw new IOException("PC 窗口绑定失败，请检查游戏是否为 16:9 窗口、权限等级是否相同。");
    }

    public Frame Capture(Vision vision, CancellationToken token)
    {
        int request = AsstAsyncScreencap(_handle, 1);
        if (request <= 0) throw new IOException("引擎未接受截图请求。");
        var wait = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (wait.Elapsed > TimeSpan.FromSeconds(12)) throw new TimeoutException("等待截图超时。");
            if (!_queue.TryTake(out var message, 150, token)) continue;
            var payload = Decode(message);
            if (message.Id != 4 || payload.GetProperty("async_call_id").GetInt32() != request) continue;
            if (!payload.GetProperty("details").GetProperty("ret").GetBoolean())
                throw new IOException("截图失败，请检查是否被遮挡或设备已断开。");
            break;
        }
        return LastFrame(vision);
    }

    public Frame LastFrame(Vision vision)
    {
        var bytes = new byte[16 * 1024 * 1024];
        ulong count = AsstGetImage(_handle, bytes, (ulong)bytes.Length);
        if (count == 0 || count > (ulong)bytes.Length) throw new IOException("引擎没有有效截图。");
        using var stream = new MemoryStream(bytes, 0, (int)count, false);
        using var bitmap = new Bitmap(stream);
        return vision.Detect(bitmap);
    }

    internal int Append(Step step)
    {
        int id = AsstAppendTask(_handle, step.Kind, step.Parameters);
        if (id <= 0) throw new InvalidDataException($"识别引擎拒绝任务「{step.Title}」，请检查关卡支持情况。");
        return id;
    }

    private static JsonElement Decode((int Id, string Payload) message)
    {
        if (message.Id is 0 or 1) throw new InvalidOperationException("MaaCore 发生内部错误。");
        var detail = JsonSerializer.Deserialize<JsonElement>(message.Payload);
        if (message.Id == 2 && detail.GetProperty("what").GetString() is
            "ConnectFailed" or "Disconnect" or "Reconnecting" or "UnsupportedResolution" or "ResolutionError"
            or "ResolutionChanged" or "ScreencapFailed" or "TouchModeNotAvailable")
            throw new IOException("连接、分辨率或截图异常，已终止本次任务。");
        if (message.Id == 2 && detail.GetProperty("what").GetString() == "ResolutionInfo")
        {
            var resolution = detail.GetProperty("details");
            int width = resolution.GetProperty("width").GetInt32();
            int height = resolution.GetProperty("height").GetInt32();
            if (height < 720 || width * 9L != height * 16L)
                throw new InvalidOperationException($"当前分辨率 {width} × {height}。首版需要至少 1280 × 720 的 16:9 横屏。");
        }
        return detail;
    }

    public void Run(Step step, Action<int, JsonElement> signal, Action guard, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int taskId = Append(step);
        if (AsstStart(_handle) == 0) throw new InvalidOperationException($"无法启动「{step.Title}」。");
        var elapsed = Stopwatch.StartNew();
        var interval = Stopwatch.StartNew();
        var limit = TimeSpan.FromMinutes(step.Kind switch { "Fight" => 25, "OperBox" or "Depot" => 15, _ => 6 });
        bool completed = false, ended = false;
        try
        {
            // AllTasksCompleted also follows TaskChainError. Both the explicit
            // success and the correct task ID must agree before continuing.
            while (!ended || AsstRunning(_handle) != 0)
            {
                token.ThrowIfCancellationRequested();
                if (elapsed.Elapsed > limit) throw new TimeoutException($"「{step.Title}」超时，请核对当前画面。");
                if (interval.Elapsed >= TimeSpan.FromSeconds(2))
                {
                    guard();
                    interval.Restart();
                }
                if (!_queue.TryTake(out var message, 100, token)) continue;
                var payload = Decode(message);
                if (message.Id is 2 or 4) continue;
                if (payload.TryGetProperty("taskid", out var id) && id.GetInt32() != taskId) continue;
                if (message.Id is 10000 or 10004)
                    throw new InvalidOperationException($"「{step.Title}」未完成，请检查游戏状态和代理记录。");
                if (message.Id == 10002) completed = true;
                if (message.Id == 3)
                {
                    if (!completed || !payload.GetProperty("finished_tasks").EnumerateArray().Any(x => x.GetInt32() == taskId))
                        throw new InvalidDataException($"「{step.Title}」缺少完成确认。");
                    ended = true;
                }
                signal(message.Id, payload);
            }
        }
        finally
        {
            if (!ended || AsstRunning(_handle) != 0) Stop();
        }
    }

    public void Stop()
    {
        if (AsstStop(_handle) == 0) throw new InvalidOperationException("引擎未确认停止请求。");
        // AsstStop clears the queue before an in-flight click has finished.
        // Starting again during that interval resumes the cancelled task.
        var elapsed = Stopwatch.StartNew();
        while (AsstRunning(_handle) != 0)
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(3))
                throw new TimeoutException("引擎仍在结束上一项操作，请核对游戏画面。");
            Thread.Sleep(20);
        }
    }

    public void Dispose()
    {
        AsstDestroy(_handle);
        GC.KeepAlive(_callback);
        _queue.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint AddDllDirectory(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string path, nint reserved, uint flags);
    [DllImport(Dll)] private static extern nint AsstGetVersion();
    [DllImport(Dll)] private static extern byte AsstSetUserDir([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Dll)] private static extern byte AsstLoadResource([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Dll)] private static extern nint AsstCreateEx(Callback callback, nint arg);
    [DllImport(Dll)] private static extern void AsstDestroy(nint handle);
    [DllImport(Dll)] private static extern byte AsstSetInstanceOption(nint handle, int key, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Dll)] private static extern byte AsstConnect(nint handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string adb,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string address, [MarshalAs(UnmanagedType.LPUTF8Str)] string config);
    [DllImport(Dll)] private static extern byte AsstAttachWindow(nint handle, nint hwnd, ulong screenshot, ulong mouse, ulong keyboard);
    [DllImport(Dll)] private static extern int AsstAsyncScreencap(nint handle, byte block);
    [DllImport(Dll)] private static extern ulong AsstGetImage(nint handle, [Out] byte[] data, ulong max);
    [DllImport(Dll)] private static extern int AsstAppendTask(nint handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string type,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string task);
    [DllImport(Dll)] private static extern byte AsstStart(nint handle);
    [DllImport(Dll)] private static extern byte AsstStop(nint handle);
    [DllImport(Dll)] private static extern byte AsstRunning(nint handle);
}
