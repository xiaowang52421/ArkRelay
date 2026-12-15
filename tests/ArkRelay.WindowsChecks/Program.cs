using ArkRelay.Engine;
using ArkRelay.Core;

Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
if (args is ["--battle", .. var combatFiles])
{
    var game = new GameData("data");
    var icons = new ItemIndex("data", game.Catalog);
    using var reader = new ScreenText();
    var battle = new BattleReader(game, reader, icons, CancellationToken.None);
    foreach (string path in combatFiles)
    {
        using var source = new Bitmap(path);
        var screen = GameScreen.Read(source, reader, CancellationToken.None);
        string combatResult = screen.Page switch
        {
            Page.Stage => Json.Write(battle.Check(screen, screen.Code!)),
            Page.Team => BattleReader.ConfirmTeam(screen).ToString(),
            Page.Result => Json.Write(battle.ReadResult(screen, screen.Code!)),
            _ => throw new InvalidDataException(screen.Title)
        };
        Console.WriteLine($"{Path.GetFileName(path)} {combatResult}");
    }
    return;
}
if (args is ["--drops", .. var settlements])
{
    var catalog = new GameData("data").Catalog;
    var icons = new ItemIndex("data", catalog);
    foreach (string path in settlements)
    {
        using var source = new Bitmap(path);
        var screen = new Raster(source);
        Console.WriteLine($"{Path.GetFileName(path)}: " + string.Join(' ', icons.Rewards(screen).Select(t =>
            $"{t.X}/{t.Y} {t.Id} {t.Error:F1}:{t.Margin:F1}")));
    }
    return;
}
if (args is ["--scan", .. var images])
{
    var catalog = new GameData("data").Catalog;
    var icons = new ItemIndex("data", catalog);
    using var reader = new ScreenText();
    var batch = new ScanBook(catalog, reader, new(reader, icons, CancellationToken.None), CancellationToken.None);
    foreach (string path in images)
    {
        using var source = new Bitmap(path);
        batch.Add(GameScreen.Read(source, reader, CancellationToken.None));
        Console.WriteLine($"{Path.GetFileName(path)}: {batch.RosterCount} operators, {batch.StockCount} items.");
    }
    var scan = batch.Finish();
    foreach (var op in scan.Roster ?? [])
        Console.WriteLine($"{catalog.Operators[op.Key].Name} E{op.Value.Elite} Lv.{op.Value.Level}");
    foreach (var warning in scan.Warnings) Console.WriteLine(warning);
    return;
}
if (args is ["--crop", var detailPath, .. var rectangles])
{
    using var source = new Bitmap(detailPath);
    using var reader = new ScreenText();
    var image = new Raster(source);
    Rectangle Region(string spec)
    {
        var a = spec.Split(',').Select(int.Parse).ToArray();
        return new Rectangle(a[0], a[1], a[2], a[3]);
    }
    var text = reader.Read(image, rectangles.Select(Region).ToArray(), CancellationToken.None);
    foreach (var line in text)
        Console.WriteLine($"{line.Box.X},{line.Box.Y},{line.Box.Width},{line.Box.Height}\t{line.Score:F2}\t{line.Value}");
    return;
}
if (args is ["--index", var cache])
{
    IndexBuilder.Generate(cache).GetAwaiter().GetResult();
    return;
}
if (args is ["--items", .. var pictures])
{
    var catalog = new GameData("data").Catalog;
    var icons = new ItemIndex("data", catalog);
    using var reader = new ScreenText();
    var counters = new Counters(reader, icons, CancellationToken.None);
    foreach (var path in pictures)
    {
        using var source = new Bitmap(path);
        var raster = new Raster(source);
        Console.WriteLine($"{Path.GetFileName(path)}: {string.Join(',', ItemIndex.Columns(raster))}");
        var screen = GameScreen.Read(source, reader, CancellationToken.None);
        foreach (var number in counters.Inventory(screen))
        {
            var item = number.Icon;
            Console.WriteLine($"{item.X},{item.Y}\t{item.Error:F1}/{item.Margin:F1}\t{catalog.Items.GetValueOrDefault(item.Id, "合成玉")}={number.Amount}");
        }
    }
    return;
}
if (args is ["--corpus", .. var cases])
{
    using var reader = new ScreenText();
    int errors = 0;
    foreach (string sample in cases)
    {
        var pair = sample.Split('=', 2);
        var expected = Enum.Parse<Page>(pair[0]);
        using var original = new Bitmap(pair[1]);
        var screen = GameScreen.Read(original, reader, CancellationToken.None);
        string label = Path.GetFileName(pair[1]);
        Console.WriteLine($"{label}: {screen.Page} {screen.Code}");
        if (screen.Page != expected)
        {
            Console.WriteLine($"Mismatch for {label}, expected {expected}.");
            errors++;
        }
    }
    if (errors != 0) throw new InvalidDataException($"{errors} screen mismatches.");
    return;
}
if (args is ["--transport"])
{
    WindowReplay.Transport();
    return;
}
if (args is ["--read", .. var sources])
{
    using var reader = new ScreenText();
    foreach (string path in sources)
    {
        using var original = new Bitmap(path);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var lines = reader.Find(new Raster(original), CancellationToken.None);
        Console.WriteLine($"{Path.GetFileName(path)}: {lines.Length} labels ({watch.ElapsedMilliseconds} ms)");
        foreach (var line in lines)
            Console.WriteLine($"{line.Box.X},{line.Box.Y},{line.Box.Width},{line.Box.Height}\t{line.Score:F2}\t{line.Value}");
    }
    return;
}
string official = new DeviceSettings().Package;
string bilibili = new DeviceSettings { Client = "Bilibili" }.Package;
string app = $"  mCurrentFocus=Window{{a1 u0 {official}/.MainActivity}}";
string channel = $"  mCurrentFocus=Window{{b2 u0 {bilibili}/.MainActivity}}";
if (!Device.GameFocused(app, official) || !Device.GameFocused(channel, bilibili)
    || Device.GameFocused(channel, official) || Device.GameFocused(app, bilibili)
    || Device.GameFocused("  mCurrentFocus=null", official)
    || Device.GameFocused(app + "\r\n" + channel, official)
    || Device.GameFocused("mCurrentFocus=Window{123 u0 com.android.settings/com.android.settings.FallbackHome}", official))
    throw new InvalidDataException("Unexpected Android foreground decision.");
var data = new GameData(Path.Combine(AppContext.BaseDirectory, "data"));
foreach (var code in data.Stages.Keys)
{
    var route = Route.CatalogEntry(code);
    if (route.Title.Length == 0) throw new InvalidDataException($"Missing catalog entry for {code}");
}
Console.WriteLine($"Verified foreground, server and routing groups for {data.Stages.Count} stages.");

if (args is ["--android-launcher", var adb, var address])
{
    if (!address.StartsWith("127.0.0.1:", StringComparison.Ordinal))
        throw new ArgumentException("Use a loopback test emulator.");
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var settings = new DeviceSettings { Platform = "adb", Adb = Path.GetFullPath(adb), Address = address };
    settings.Validate();
    Device.PrepareAdb(settings, timeout.Token);
    try
    {
        Device.RequireGame(settings, 0, timeout.Token);
        throw new InvalidDataException("Expected Android launcher, not game.");
    }
    catch (InvalidOperationException e) when (e.Message.Contains("不在安卓前台"))
    {
        Console.WriteLine("Non-game Android foreground correctly rejected.");
    }
    using var launch = Device.Snapshot(settings, timeout.Token);
    using var reader = new ScreenText();
    var screen = GameScreen.Read(launch, reader, timeout.Token);
    Console.WriteLine($"Android {launch.Width}x{launch.Height}: {screen.Title}");
    if (screen.Entry || screen.Page == Page.WrongSize)
        throw new InvalidDataException("Expected a 16:9 non-game screen.");
    return;
}
if (args is ["--replay", var binary, var directory, var kind])
{
    WindowReplay.Replay(data, Path.GetFullPath(binary), Path.GetFullPath(directory), kind);
    return;
}
if (args is ["--package", var executable])
{
    WindowReplay.Preview(Path.GetFullPath(executable));
    return;
}
if (args.Length != 0) throw new ArgumentException("Unrecognized Windows check.");
using (var reader = new ScreenText())
{
    foreach (var size in new[] { new Size(1280, 720), new Size(720, 1280), new Size(1279, 720), new Size(2560, 1080) })
    {
        using var blank = new Bitmap(size.Width, size.Height);
        var screen = GameScreen.Read(blank, reader, CancellationToken.None);
        if (screen.Entry || screen.Page != (size.Width == 1280 ? Page.Unknown : Page.WrongSize))
            throw new InvalidDataException($"Invalid frame passed {size}.");
    }
    using var low = Boards.Stage(false, 2, 1);
    using var multi = Boards.Stage(true, 122, 3);
    using var wrong = Boards.Stage(true, 122, 1);
    using var disabled = Boards.Stage(false, 122, 1);
    using var other = Boards.Dialog("是否花费1至纯源石恢复理智");
    using var net = Boards.Dialog("网络连接失败，请重新登录");
    using var failed = Boards.Dialog("代理指挥失误，是否放弃本次作战");
    using var result = Boards.Result();
    var battle = new BattleReader(data, reader, new ItemIndex(Path.Combine(AppContext.BaseDirectory, "data"), data.Catalog), CancellationToken.None);
    GameScreen Read(Bitmap b) => GameScreen.Read(b, reader, CancellationToken.None);
    var off = battle.Check(Read(disabled), "1-7");
    var detail = Read(wrong);
    var on = battle.Check(detail, "1-7");
    var shortRun = battle.Check(Read(low), "1-7");
    if (off.Enabled || !on.Enabled || on.Sanity != 122 || on.Cost != 6 || shortRun.Sanity >= shortRun.Cost)
        throw new InvalidDataException("Unexpected stage check.");
    foreach (var (image, next, ready, expected) in new (Bitmap, string?, bool, string)[]
        {
            (wrong, "1-7", true, "当前理智 122，单局消耗 6"),
            (disabled, "1-7", true, "未开启"),
            (low, "1-7", false, "理智不足"),
            (multi, "1-7", false, "单局 ×1"),
            (wrong, "1-6", false, "切换到该关"),
            (wrong, null, false, "没有可执行的作战")
        })
    {
        var inspected = Frame.Inspect(image, image == wrong ? detail : Read(image), battle, next).Observation;
        if (inspected.Ready != ready || !inspected.Hint.Contains(expected))
            throw new InvalidDataException("Unexpected read-only preflight: " + inspected.Hint);
    }
    static void Reject(Action run)
    {
        try { run(); }
        catch (InvalidOperationException) { return; }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("Unsafe action passed a visual check.");
    }
    Reject(() => battle.Check(Read(multi), "1-7"));
    Reject(() => battle.Check(Read(wrong), "1-6"));
    Reject(() => battle.ReadResult(Read(result), "1-7"));
    foreach (var invalid in new[] { other, net, failed })
        if (Read(invalid).Page != Page.Blocked) throw new InvalidDataException("Unexpected dialog decision.");
    Console.WriteLine("Verified aspect ratio, sanity, multiplier, wrong map, auto state, incomplete result and stop dialogs.");
}
WindowReplay.Transport();
