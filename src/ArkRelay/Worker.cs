using System.Diagnostics;
using System.Text;
using ArkRelay.Engine;
using ArkRelay.Core;

namespace ArkRelay;

// MaaCore owns process-wide DLL state. A fresh child isolates crashes and
// resource layers, and lets the main window stop a hung native connection.
internal static class Worker
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private const string Prefix = "@arkrelay ";

    public static int Child(LocalFiles files)
    {
        using var reader = new StreamReader(Console.OpenStandardInput(), Utf8);
        using var writer = new StreamWriter(Console.OpenStandardOutput(), Utf8) { AutoFlush = true };
        using var cancel = new CancellationTokenSource();
        void Send(Notice n) => writer.WriteLine(Prefix + Json.Write(n));
        try
        {
            var command = Json.Read<RunRequest>(reader.ReadLine() ?? throw new IOException("缺少任务参数。"));
            _ = Task.Run(async () =>
            {
                // A stop command and a closed parent pipe both mean stop.
                await reader.ReadLineAsync();
                cancel.Cancel();
                await Task.Delay(6000);
                Process.GetCurrentProcess().Kill();
            });
            var data = new GameData(Path.Combine(AppContext.BaseDirectory, "data"));
            new Run(data, files, Send, cancel.Token).Execute(command);
            return 0;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Send(new("stopped", "已停止发送操作，请在游戏内确认当前进度。"));
            return 2;
        }
        catch (Exception error)
        {
            Send(new("error", error.Message));
            return 1;
        }
    }

    public static async Task Execute(RunRequest command, Action<Notice> report, CancellationToken token)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            ArgumentList = { "--worker" }
        };
        using var process = Process.Start(start) ?? throw new IOException("无法启动任务进程。");
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.StandardInput.WriteLineAsync(Json.Write(command));
            await process.StandardInput.FlushAsync();
            using var hardStop = new CancellationTokenSource();
            using var cancel = token.Register(() => hardStop.CancelAfter(4500));
            using var stop = hardStop.Token.Register(() =>
            {
                if (!process.HasExited) process.Kill();
            });
            using var input = token.Register(() => process.StandardInput.Close());
            Notice? terminal = null;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(100));
            while (await process.StandardOutput.ReadLineAsync(deadline.Token) is { } line)
            {
                if (!line.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                var message = Json.Read<Notice>(line[Prefix.Length..]);
                if (message.Kind is "error" or "done" or "stopped") terminal = message;
                else report(message);
                deadline.CancelAfter(TimeSpan.FromSeconds(100));
            }
            await process.WaitForExitAsync(deadline.Token);
            if (token.IsCancellationRequested)
                throw new OperationCanceledException("已请求停止，请核对游戏进度。", token);
            if (terminal?.Kind == "error") throw new InvalidOperationException(terminal.Text);
            if (process.ExitCode != 0 || terminal?.Kind != "done")
            {
                string detail = (await errors).Trim();
                throw new IOException($"任务进程意外结束（{process.ExitCode}），请检查引擎日志。{detail[..Math.Min(240, detail.Length)]}");
            }
            report(terminal);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("超过 100 秒没有收到引擎消息，已结束任务进程。");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync();
            }
        }
    }
}
