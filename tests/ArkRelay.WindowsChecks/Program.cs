using ArkRelay.Engine;
using ArkRelay.Core;
using System.Text.Json;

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
if (args is ["--install", var zipPath, var output])
{
    var destination = Path.GetFullPath(output);
    if (Directory.Exists(destination)) throw new ArgumentException("Use a new installation path.");
    var progress = new Progress<string>(Console.WriteLine);
    try
    {
        EngineFiles.Install(destination, Environment.ProcessPath!, progress, CancellationToken.None).GetAwaiter().GetResult();
        throw new InvalidOperationException("Corrupted archive was accepted.");
    }
    catch (InvalidDataException ex) when (ex.Message.Contains("校验未通过"))
    {
        if (Directory.Exists(destination)) throw new InvalidDataException("Partial installation was left behind.");
    }
    EngineFiles.Install(destination, Path.GetFullPath(zipPath), progress, CancellationToken.None).GetAwaiter().GetResult();
    _ = new Vision(destination);
    Console.WriteLine("Rejected invalid archive, installed verified engine, loaded recognition templates.");
    return;
}
if (args.Length < 1) throw new ArgumentException("Provide the path to the extracted MAA release.");
string engine = Path.GetFullPath(args[0]);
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
var vision = new Vision(engine);
var logDir = Path.Combine(AppContext.BaseDirectory, "native-log");
using (var blank = new Bitmap(1280, 720))
    if (vision.Detect(blank).Observation.Ready) throw new InvalidDataException("Blank image passed.");
using (var portrait = new Bitmap(720, 1280))
    if (vision.Detect(portrait).Observation.Scene != "画幅不符") throw new InvalidDataException("Portrait image passed.");
using (var cropped = new Bitmap(1279, 720))
    if (vision.Detect(cropped).Observation.Scene != "画幅不符") throw new InvalidDataException("Cropped image passed.");
if (args is [_, "--android-launcher", var adb, var address])
{
    // This read-only test requires a disposable local Android system on its
    // launcher. Never send taps or run tasks against a connected device.
    if (!address.StartsWith("127.0.0.1:", StringComparison.Ordinal))
        throw new ArgumentException("Use a loopback test emulator.");
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var settings = new DeviceSettings { Adb = Path.GetFullPath(adb), Address = address };
    settings.Validate();
    Device.PrepareAdb(settings, timeout.Token);
    Console.WriteLine("Found test emulator.");
    try
    {
        Device.RequireGame(settings, 0, timeout.Token);
        throw new InvalidDataException("Expected an Android launcher outside the game.");
    }
    catch (InvalidOperationException e) when (e.Message.Contains("不在安卓前台"))
    {
        Console.WriteLine("Non-game foreground correctly rejected.");
    }
    using var android = new MaaCore(engine, logDir, false);
    android.ConnectAdb(adb, address);
    var androidFrame = android.Capture(vision, timeout.Token).Observation;
    Console.WriteLine($"Android {androidFrame.Width}x{androidFrame.Height}, {androidFrame.Scene}.");
    if (androidFrame.Ready || androidFrame.Scene == "画幅不符")
        throw new InvalidDataException("A 16:9 non-game screen was expected.");
    return;
}
if (args is [_, "--package", var exe, var homeImage])
{
    using var home = new Bitmap(homeImage);
    WindowReplay.Run(home, engine, logDir, vision, Path.GetFullPath(exe));
    return;
}
if (args is [_, "--entries", var surface])
{
    using var home = new Bitmap(surface);
    WindowReplay.Run(home, engine, logDir, vision, testEntries: true);
    return;
}
foreach (var file in args.Skip(1))
{
    using var bitmap = new Bitmap(file);
    var result = vision.Detect(bitmap);
    Console.WriteLine($"{Path.GetFileName(file)} {result.Observation.Scene} " +
        string.Join(' ', result.Observation.Evidence.Select(m => $"{m.Name}={m.Score}")));
}
var data = new GameData(Path.Combine(AppContext.BaseDirectory, "data"));
var step = new Run.StepResult(Step.Fight("1-7"), data, _ => { });
void Signal(string body) => step.Accept(20003, JsonSerializer.Deserialize<JsonElement>(body));
Signal("""{"what":"SanityBeforeStage","details":{"current_sanity":100,"max_sanity":130}}""");
Signal("""{"what":"FightTimes","details":{"times_finished":0,"series":1,"sanity_cost":6}}""");
Signal("""{"what":"StageDrops","details":{"stage":{"stageCode":"1-7"},"stars":3,"drops":[{"itemId":"30012","quantity":1}]}}""");
Signal("""{"what":"FightTimes","details":{"times_finished":1,"finished":true}}""");
step.Verify();
if (step.Drop?.Items["30012"] != 1) throw new InvalidDataException("Callback settlement lost.");
void RejectSignal<T>(string body) where T : Exception
{
    try { Signal(body); }
    catch (T) { return; }
    throw new InvalidDataException("Unexpectedly accepted signal " + body);
}
const string reward = """{"what":"StageDrops","details":{"stage":{"stageCode":"1-7"},"stars":3,"drops":[]}}""";
RejectSignal<InvalidDataException>(reward);
step = new(Step.Fight("1-7"), data, _ => { });
RejectSignal<InvalidDataException>(reward);
RejectSignal<InvalidDataException>("""{"what":"SanityBeforeStage","details":{}}""");
Signal("""{"what":"SanityBeforeStage","details":{"current_sanity":2,"max_sanity":130}}""");
RejectSignal<InvalidOperationException>("""{"what":"FightTimes","details":{"series":2,"sanity_cost":6}}""");
RejectSignal<InvalidOperationException>("""{"what":"FightTimes","details":{"series":1,"sanity_cost":12}}""");
Signal("""{"what":"FightTimes","details":{"series":1,"sanity_cost":6}}""");
RejectSignal<InvalidDataException>(reward);
step.Verify();
if (!step.TooLittleSanity || step.Drop != null) throw new InvalidDataException("Expected an uncharged stop.");
Console.WriteLine("Verified foreground, channel, sanity, multiplier and settlement checks.");
if (args.Length == 2)
{
    using var background = new Bitmap(args[1]);
    if (!vision.Detect(background).Observation.Ready) throw new InvalidDataException("Supply a CN home screen for window replay.");
    WindowReplay.Run(background, engine, logDir, vision);
    return;
}
using var core = new MaaCore(engine, logDir, false);
Console.WriteLine($"MaaCore {core.Version}");
foreach (var config in new[] { Step.Base, Step.Friends, Step.Award(new()), Step.Award(new() { SignIn = true }), Step.Depot, Step.Roster, Step.Home })
    core.Append(config);
foreach (var code in data.Stages.Keys) core.Append(Step.Fight(code));
core.Stop();
Console.WriteLine($"Native API accepted {data.Stages.Count} stages and 7 non-combat configurations. None started.");
