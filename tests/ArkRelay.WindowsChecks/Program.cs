using ArkRelay.Engine;
using ArkRelay.Core;
using System.Text.Json;

Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
if (args.Length < 1) throw new ArgumentException("Provide the path to the extracted MAA release.");
string engine = Path.GetFullPath(args[0]);
var vision = new Vision(engine);
using (var blank = new Bitmap(1280, 720))
    if (vision.Detect(blank).Observation.Ready) throw new InvalidDataException("Blank image passed.");
using (var portrait = new Bitmap(720, 1280))
    if (vision.Detect(portrait).Observation.Scene != "画幅不符") throw new InvalidDataException("Portrait image passed.");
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
var logDir = Path.Combine(AppContext.BaseDirectory, "native-log");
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
