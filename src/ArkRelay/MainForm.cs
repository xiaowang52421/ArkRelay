using System.Diagnostics;
using System.Text.Json;
using ArkRelay.Core;
using ArkRelay.Engine;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ArkRelay;

internal sealed record Record(DateTimeOffset At, string Kind, string Text, int Runs, int Spent);
internal sealed record Command(int Id, string Op, JsonElement Data);

internal sealed class MainForm : Form
{
    private const string Host = "app.arkrelay.local";
    private const string Page = "https://" + Host + "/index.html";
    private readonly LocalFiles _files;
    private readonly GameData _data;
    private readonly Planner _planner;
    private readonly List<Record> _history;
    private Profile _profile;
    private DeviceSettings _device;
    private CancellationTokenSource? _active;
    private bool _closing;
    internal WebView2 View { get; } = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(242, 245, 248) };
    internal TaskCompletionSource<bool> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MainForm(LocalFiles files, GameData data)
    {
        _files = files;
        _data = data;
        _planner = new(data);
        _profile = files.ReadProfile(data);
        _device = files.ReadDevice();
        _history = File.Exists(files.Journal) ? Json.Read<List<Record>>(File.ReadAllText(files.Journal)) : [];
        Text = "舟策  ·  ArkRelay";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.PrimaryScreen!.WorkingArea;
        var scale = DeviceDpi / 96d;
        Size = new(Math.Min(area.Width, (int)(1350 * scale)), Math.Min(area.Height, (int)(850 * scale)));
        MinimumSize = new(Math.Min(area.Width, (int)(860 * scale)), Math.Min(area.Height, (int)(560 * scale)));
        Controls.Add(View);
        FormClosing += (_, e) =>
        {
            if (_active == null) return;
            _closing = e.Cancel = true;
            _active.Cancel();
        };
        Shown += async (_, _) =>
        {
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: files.Browser);
                await View.EnsureCoreWebView2Async(environment);
                var web = View.CoreWebView2;
                web.Settings.AreDefaultContextMenusEnabled = false;
                web.Settings.AreDevToolsEnabled = false;
                web.Settings.AreBrowserAcceleratorKeysEnabled = false;
                web.Settings.AreHostObjectsAllowed = false;
                web.Settings.IsStatusBarEnabled = false;
                web.Settings.IsZoomControlEnabled = false;
                web.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "ui"),
                    CoreWebView2HostResourceAccessKind.Deny);
                web.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
                web.NewWindowRequested += (_, e) => e.Handled = true;
                web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                web.WebMessageReceived += Receive;
                web.NavigationCompleted += (_, e) =>
                {
                    if (!e.IsSuccess) Ready.TrySetException(new IOException("加载本地界面失败。" + e.WebErrorStatus));
                };
                web.Navigate(Page);
            }
            catch (Exception error)
            {
                Ready.TrySetException(error);
                MessageBox.Show("无法启动本地界面。请检查 Microsoft Edge WebView2 运行时。\n" + error.Message, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        };
    }

    private object Snapshot() => new
    {
        profile = _profile, plan = _planner.Build(_profile, DateTimeOffset.Now),
        advice = Advisor.Evaluate(_profile, _data.Catalog), device = _device,
        history = _history, installed = EngineFiles.Ready(_files.Engine),
        gameDate = GameData.GameDate(DateTimeOffset.Now), home = _files.Home
    };

    private void Post(object value) => View.CoreWebView2.PostWebMessageAsJson(Json.Write(value));

    private void Report(Notice notice)
    {
        if (notice.Kind is "step" or "done" or "error" or "stopped" or "settled" or "finished")
        {
            _history.Insert(0, new(DateTimeOffset.Now, notice.Kind, notice.Text, notice.Runs, notice.Spent));
            if (_history.Count > 200) _history.RemoveRange(200, _history.Count - 200);
            LocalFiles.Write(_files.Journal, Json.Write(_history));
        }
        Post(new { notice });
    }

    private async void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (args.Source != Page) return;
        int id = 0;
        try
        {
            var request = Json.Read<Command>(args.WebMessageAsJson);
            id = request.Id;
            var result = await Dispatch(request);
            Post(new { id, result });
            if (request.Op == "init") Ready.TrySetResult(true);
        }
        catch (OperationCanceledException)
        {
            Post(new { id, error = "操作已停止，请检查当前游戏进度。" });
        }
        catch (Exception error)
        {
            // UI boundary: report every failed command to the initiating view.
            Post(new { id, error = error.Message });
        }
        finally
        {
            if (_closing && _active == null) BeginInvoke(Close);
        }
    }

    private async Task<object?> Dispatch(Command request)
    {
        string Value() => request.Data.GetString() ?? throw new InvalidDataException("缺少选项。");
        if (request.Op == "stop")
        {
            _active?.Cancel();
            return true;
        }
        if (_active != null) throw new InvalidOperationException("有任务正在执行，请先停止。");
        switch (request.Op)
        {
            case "init":
                return new
                {
                    catalog = _data.Catalog, stages = _data.Stages, snapshot = _data.Snapshot,
                    version = EngineFiles.Version, view = Snapshot()
                };
            case "refresh": return Snapshot();
            case "project":
                return await Task.Run(() => _planner.Project(_profile, DateTimeOffset.Now));
            case "week":
                return await Task.Run(() => _planner.ProjectWeek(_profile, DateTimeOffset.Now));
            case "save":
                var profile = Json.Read<Profile>(request.Data.GetRawText());
                _files.SaveProfile(profile, _data);
                _profile = profile;
                return Snapshot();
            case "estimate":
                var draft = Json.Read<Profile>(request.Data.GetRawText());
                draft.Validate(_data);
                return new { plan = _planner.Build(draft, DateTimeOffset.Now), advice = Advisor.Evaluate(draft, _data.Catalog) };
            case "device":
                var device = Json.Read<DeviceSettings>(request.Data.GetRawText());
                if (device.Adb != _device.Adb) throw new InvalidDataException("请通过文件选择器更改 ADB 工具。");
                device.Validate();
                LocalFiles.Write(_files.Settings, Json.Write(device));
                _device = device;
                return Snapshot();
            case "chooseAdb":
                if (Pick("选择 Android 平台工具", "Android Debug Bridge|adb.exe") is { } adb)
                {
                    var selected = _device with { Adb = adb };
                    selected.Validate();
                    LocalFiles.Write(_files.Settings, Json.Write(selected));
                    _device = selected;
                }
                return _device.Adb;
            case "devices":
                return await Task.Run(() => Device.List(_device.Adb, CancellationToken.None));
            case "image":
                RequireEngine();
                if (Pick("选择游戏原始截图", "游戏截图|*.png;*.jpg;*.jpeg;*.bmp") is not { } image) return null;
                return await Task.Run(() =>
                {
                    if (new FileInfo(image).Length > 32 * 1024 * 1024)
                        throw new InvalidDataException("请使用小于 32 MB 的图片。");
                    using var bitmap = new Bitmap(image);
                    if ((long)bitmap.Width * bitmap.Height > 40_000_000)
                        throw new InvalidDataException("截图像素超过限制。");
                    return new Vision(_files.Engine).Detect(bitmap);
                });
            case "install":
                string? archive = null;
                if (Value() == "file")
                {
                    archive = Pick("选择 MAA 官方压缩包", "MAA Windows x64|*.zip");
                    if (archive == null) return Snapshot();
                }
                else if (Value() != "download") throw new InvalidDataException("未知安装来源。");
                using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(20)))
                {
                    _active = cts;
                    var progress = new Progress<string>(text => Post(new { notice = new Notice("status", text) }));
                    try { await EngineFiles.Install(_files.Engine, archive, progress, cts.Token); }
                    finally { _active = null; }
                }
                return Snapshot();
            case "run":
                RequireEngine();
                using (var cts = new CancellationTokenSource())
                {
                    _active = cts;
                    try
                    {
                        await Worker.Execute(new(Value(), _device), Report, cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        Report(new("stopped", "已停止任务。已核对的结算已保存。"));
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Report(new("error", ex.Message));
                        throw;
                    }
                    finally
                    {
                        _active = null;
                        _profile = _files.ReadProfile(_data);
                    }
                }
                return Snapshot();
            case "merge":
                var scan = Json.Read<ScanResult>(request.Data.GetRawText());
                var merged = scan.Merge(_profile);
                merged.Validate(_data);
                return merged;
            case "import":
                if (Pick("导入舟策档案或 MAA 仓库 JSON", "JSON 文件|*.json") is not { } file) return null;
                if (new FileInfo(file).Length > 2_000_000) throw new InvalidDataException("档案文件过大。");
                string text = File.ReadAllText(file);
                if (Value() == "stock")
                    return ScanResult.Parse(JsonSerializer.SerializeToElement(new { done = true, data = text }), Step.Depot, _data.Catalog);
                var imported = Json.Read<Profile>(text);
                imported.Validate(_data);
                return imported with { StockConfirmed = false };
            case "export":
                using (var save = new SaveFileDialog
                {
                    Filter = "舟策档案|*.json", FileName = $"ArkRelay-{DateTime.Today:yyyyMMdd}.json",
                    InitialDirectory = _files.Home, RestoreDirectory = true
                })
                {
                    if (save.ShowDialog(this) != DialogResult.OK) return false;
                    File.WriteAllText(save.FileName, Json.Write(_profile));
                    return true;
                }
            case "open":
                var location = Value() switch
                {
                    "data" => _files.Home,
                    "repo" => "https://github.com/xiaowang52421/ArkRelay",
                    "maa" => "https://github.com/MaaAssistantArknights/MaaAssistantArknights/releases/tag/" + EngineFiles.Version,
                    "terms" => "https://github.com/MaaAssistantArknights/MaaAssistantArknights/blob/" + EngineFiles.Version + "/terms-of-service.md",
                    "adb" => "https://developer.android.com/tools/releases/platform-tools?hl=zh-cn",
                    "stats" => "https://penguin-stats.io/",
                    _ => throw new InvalidDataException("未知链接。")
                };
                Process.Start(new ProcessStartInfo(location) { UseShellExecute = true });
                return true;
            default: throw new InvalidDataException("不支持的操作。");
        }
    }

    private void RequireEngine()
    {
        if (!EngineFiles.Ready(_files.Engine)) throw new InvalidOperationException("请先在连接设置中安装识别引擎。");
    }

    private string? Pick(string title, string filter)
    {
        using var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true,
            RestoreDirectory = true, InitialDirectory = _files.Home };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }
}
