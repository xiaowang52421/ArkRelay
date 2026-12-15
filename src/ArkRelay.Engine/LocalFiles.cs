using ArkRelay.Core;

namespace ArkRelay.Engine;

internal sealed class LocalFiles(string home)
{
    public string Home { get; } = Path.GetFullPath(home);
    public string Engine => Path.Combine(Home, "MAA-" + EngineFiles.Version);
    public string Logs => Path.Combine(Home, "MaaLogs");
    public string Browser => Path.Combine(Home, "WebView2");
    public string Journal => Path.Combine(Home, "history.json");
    public string Settings => Path.Combine(Home, "device.json");
    public string Account => Path.Combine(Home, "profile.json");

    public DeviceSettings ReadDevice()
    {
        var settings = File.Exists(Settings) ? Json.Read<DeviceSettings>(File.ReadAllText(Settings))
            : new DeviceSettings { Adb = Device.DiscoverAdb() };
        settings.Validate();
        return settings;
    }

    public Profile ReadProfile(GameData data)
    {
        var profile = File.Exists(Account) ? Json.Read<Profile>(File.ReadAllText(Account)) : new Profile();
        profile.Validate(data);
        return profile;
    }

    public void SaveProfile(Profile profile, GameData data)
    {
        profile.Validate(data);
        Write(Account, Json.Write(profile));
    }

    public static void Write(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
        else File.Move(temp, path);
    }
}
