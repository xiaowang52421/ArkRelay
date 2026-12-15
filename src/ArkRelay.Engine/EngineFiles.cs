using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace ArkRelay.Engine;

internal static class EngineFiles
{
    public const string Version = "v6.23.4";
    public const string Package = "MAA-" + Version + "-win-x64.zip";
    private const string Url = "https://github.com/MaaAssistantArknights/MaaAssistantArknights/releases/download/" + Version + "/" + Package;
    private const string Digest = "00089f458e63ec3da139e4d651bef0b8492c5315e0d2f6f742fa49a6cef5007f";
    private const long Size = 295663568;

    public static bool Ready(string root) =>
        File.Exists(Path.Combine(root, "MaaCore.dll")) && File.Exists(Path.Combine(root, "resource", "tasks", "tasks.json"));

    public static async Task Install(string destination, string? archive, IProgress<string> update, CancellationToken token)
    {
        if (Directory.Exists(destination)) throw new IOException("已存在同名引擎目录，请先核对安装位置。");
        string scratch = destination + ".install-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(scratch);
        try
        {
            if (archive == null)
            {
                archive = Path.Combine(scratch, Package);
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("ArkRelay/0.1");
                using var result = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, token);
                result.EnsureSuccessStatusCode();
                await using var input = await result.Content.ReadAsStreamAsync(token);
                await using var output = File.Create(archive);
                var buffer = new byte[128 * 1024];
                int read, percent = -1;
                while ((read = await input.ReadAsync(buffer, token)) != 0)
                {
                    if (output.Position + read > Size) throw new InvalidDataException("压缩包大小超过固定版本，已中止下载。");
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    int done = (int)(100 * output.Position / Size);
                    if (done != percent) update.Report($"正在下载 MAA  ·  {done}%");
                    percent = done;
                }
            }
            update.Report("正在核对 SHA-256");
            string extracted = Path.Combine(scratch, "verified");
            await using (var stream = File.OpenRead(archive))
            {
                byte[] hash = await SHA256.HashDataAsync(stream, token);
                if (stream.Length != Size || !Convert.ToHexStringLower(hash).Equals(Digest, StringComparison.Ordinal))
                    throw new InvalidDataException($"校验未通过，请使用原版 {Package}。");
                stream.Position = 0;
                update.Report("正在解压识别引擎");
                await Task.Run(() => ZipFile.ExtractToDirectory(stream, extracted), token);
            }
            token.ThrowIfCancellationRequested();
            if (!Ready(extracted)) throw new InvalidDataException("识别引擎的资源不完整。");
            Directory.Move(extracted, destination);
        }
        finally
        {
            Directory.Delete(scratch, true);
        }
    }
}
