using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace HomeWindow.Core;

public sealed class HomeyConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Homey";
    public string LocalAddress { get; set; } = "";
    public string CloudId { get; set; } = "";
    // "auto": local when reachable, otherwise the cloud; "local" or "cloud" force one
    public string Mode { get; set; } = "auto";
    public string ProtectedToken { get; set; } = "";
    // "key": an API key; "account": signed in with a Homey account (AthomLogin), for Homeys without API keys.
    // Then ProtectedToken holds the session on the Homey and ProtectedRefreshToken the way to a new one.
    public string Auth { get; set; } = "key";
    public string ProtectedRefreshToken { get; set; } = "";
    public List<string> FavoriteDevices { get; set; } = [];
    public List<string> FavoriteFlows { get; set; } = [];
    // The favourites of the Homey app are taken over once, the first time this Homey connects with none of its own
    public bool FavoritesChecked { get; set; }
    public Dictionary<string, string> CustomIcons { get; set; } = [];
    // Per device the measurements its tile shows; a device without an entry gets one automatic
    public Dictionary<string, List<string>> TileDetails { get; set; } = [];
    public List<string> CollapsedZones { get; set; } = [];
    public List<string> CollapsedFolders { get; set; } = [];
    // The device whose reading is the grid; empty: HomeWindow picks one; "none": no grid meter, the devices are
    // added up. Meters that measure the same supply (a P1 reader and a smart meter) must not be added together.
    public string GridMeterId { get; set; } = "";
    public const string NoGridMeter = "none";
    // Solar devices left out of the totals: an inverter and a kWh meter on the same panels would otherwise count the sun twice
    public List<string> ExcludedSolar { get; set; } = [];
    // Home batteries left out of the totals, so the same battery is not counted twice
    public List<string> ExcludedBatteries { get; set; } = [];
    // Camera pictures left off the Overview, as "<device id>/<picture name on the device>"
    public List<string> HiddenCameras { get; set; } = [];
    // Devices left off the biggest consumers (Energy page and taskbar widget), by device id
    public List<string> HiddenConsumers { get; set; } = [];

    [JsonIgnore]
    public bool UsesAccount => Auth == "account";

    // The API key (or the session), encrypted for the current Windows user
    [JsonIgnore]
    public string Token
    {
        get => Unprotect(ProtectedToken);
        set => ProtectedToken = Protect(value);
    }

    [JsonIgnore]
    public string RefreshToken
    {
        get => Unprotect(ProtectedRefreshToken);
        set => ProtectedRefreshToken = Protect(value);
    }

    static string Unprotect(string data)
    {
        if (string.IsNullOrEmpty(data)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(data), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }

    static string Protect(string? value) => string.IsNullOrEmpty(value) ? "" :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), null, DataProtectionScope.CurrentUser));
}

public sealed class AppSettings
{
    public List<HomeyConfig> Homeys { get; set; } = [];
    public string? ActiveHomeyId { get; set; }

    public string Theme { get; set; } = "system";          // system, light, dark
    public string Backdrop { get; set; } = "dashboard";    // dashboard, paper, aurora, dusk, ocean, glass
    public double Intensity { get; set; } = 0.6;
    public bool Shadows { get; set; } = true;
    // Devices show the icon they have in Homey; off: HomeWindow's own icon per kind of device
    public bool HomeyIcons { get; set; } = true;
    public double TextScale { get; set; } = 1.0;
    public string FlyoutView { get; set; } = "list";       // list, grid
    public string MainView { get; set; } = "grid";
    // The Lights page in the main window: a list for a new install, as MainView was for one that had it already
    public string LightsView { get; set; } = "";
    public string TileSize { get; set; } = "normal";       // xsmall, small, normal, large
    public string FlyoutTab { get; set; } = "favorites";
    // The panel's last tab: moods, or lights (every light per room)
    public string FlyoutLastTab { get; set; } = "moods";
    public bool FlyoutEnergy { get; set; } = true;
    public bool FlyoutWeather { get; set; } = true;
    // Humidity and air pressure on the weather card; off leaves only the temperature, condition, rain and wind
    public bool WeatherHumidity { get; set; } = true;
    // The camera pictures on the Overview folded away
    public bool CamerasCollapsed { get; set; }
    // Only flows that can be started by hand in the flow lists (panel and Flows page); favourites always show
    public bool OnlyStartableFlows { get; set; }
    public bool TaskbarEnergy { get; set; } = true;
    // left (default): at the start of the taskbar, clear of centred icons; right: next to the notification area
    public string TaskbarPosition { get; set; } = "left";
    // What the taskbar strip shows: weather, home, solar, grid, battery, charger
    public List<string> TaskbarItems { get; set; } = ["home", "solar", "grid", "battery", "charger"];
    // The text of the taskbar strip: normal, large
    public string TaskbarTextSize { get; set; } = "normal";
    // Minutes of house use in the graph when pointing at the taskbar strip: 15, 60, 180, or off
    public string TaskbarGraph { get; set; } = "60";
    // Power from 1000 W on in kW (kw), or always in watts (w)
    public string PowerUnit { get; set; } = "w";
    public string? Language { get; set; }
    public bool Hotkey { get; set; } = true;
    // MIDI keyboards and pads press the first nine favourites (middle C upwards)
    public bool Midi { get; set; }
    public bool Toasts { get; set; } = true;
    // A Windows notification when a smoke, water or other safety alarm goes off, and when motion or a door does
    public bool AlarmToasts { get; set; } = true;
    public bool ActivityToasts { get; set; }
    public bool AutoUpdate { get; set; } = true;
    // The PIN lock: a salted hash (see PinGate), empty when there is no PIN; and the minutes of not using
    // HomeWindow after which it locks itself again (0: only at start-up, with the Windows lock or by hand)
    public string PinHash { get; set; } = "";
    public int PinAutoLockMinutes { get; set; } = 15;
    // The switch in the top bar: with a PIN set, false pauses the lock without removing the PIN
    public bool PinActive { get; set; } = true;
    // The version that ran last, to say so once after an update
    public string? LastVersion { get; set; }
    // When HomeWindow first ran on this PC (UTC)
    public DateTime? FirstRun { get; set; }
    // 1: switched once to the look of the energy dashboard
    public int StyleVersion { get; set; }

    public event Action? Saved;

    [JsonIgnore]
    public HomeyConfig? ActiveHomey => Homeys.FirstOrDefault(h => h.Id == ActiveHomeyId) ?? Homeys.FirstOrDefault();

    // HOMEWINDOW_DATA points the settings somewhere else, for testing without touching the real ones
    // (Windows hands out the AppData folder itself; the APPDATA variable does not move it)
    public static string DataRoot { get; } = Environment.GetEnvironmentVariable("HOMEWINDOW_DATA") is { Length: > 0 } dir
        ? dir : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static readonly string Folder = Path.Combine(DataRoot, "HomeWindow");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return Upgrade(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new());
        }
        catch
        {
            // A damaged file is kept aside so the user can recover it
            try { File.Copy(FilePath, FilePath + ".bak", true); } catch { }
        }
        return new() { StyleVersion = 1, LightsView = "list" };
    }

    // The dashboard look became the default; existing settings move to it once
    internal static AppSettings Upgrade(AppSettings s)
    {
        if (s.StyleVersion < 1) s.Backdrop = "dashboard";
        s.StyleVersion = 1;

        // A "null" in a hand-edited file would otherwise crash the app later on
        s.Homeys ??= [];
        s.Homeys.RemoveAll(h => h == null);
        s.Theme ??= "system";
        s.Backdrop ??= "dashboard";
        s.FlyoutView ??= "list";
        s.MainView ??= "grid";
        if (string.IsNullOrEmpty(s.LightsView)) s.LightsView = s.MainView;
        s.TileSize ??= "normal";
        s.FlyoutTab ??= "favorites";
        s.FlyoutLastTab ??= "moods";
        s.TaskbarPosition ??= "left";
        s.TaskbarTextSize ??= "normal";
        s.TaskbarGraph ??= "60";
        s.PowerUnit ??= "w";
        s.PinHash ??= "";
        s.TaskbarItems ??= ["home", "solar", "grid", "battery", "charger"];
        foreach (var h in s.Homeys)
        {
            h.Id ??= Guid.NewGuid().ToString("N");
            h.Name ??= "Homey";
            h.LocalAddress ??= "";
            h.CloudId ??= "";
            h.Mode ??= "auto";
            h.ProtectedToken ??= "";
            h.Auth ??= "key";
            h.ProtectedRefreshToken ??= "";
            h.FavoriteDevices ??= [];
            h.FavoriteFlows ??= [];
            h.CustomIcons ??= [];
            h.TileDetails ??= [];
            h.CollapsedZones ??= [];
            h.CollapsedFolders ??= [];
            h.GridMeterId ??= "";
            h.ExcludedSolar ??= [];
            h.ExcludedBatteries ??= [];
            h.HiddenCameras ??= [];
            h.HiddenConsumers ??= [];
        }
        return s;
    }

    // For the snapshot renderer, which must not touch the user's settings
    [JsonIgnore]
    public bool ReadOnly { get; set; }

    public void Save()
    {
        if (ReadOnly)
        {
            Saved?.Invoke();
            return;
        }
        Directory.CreateDirectory(Folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, FilePath, true);
        Saved?.Invoke();
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [JsonIgnore]
    public static bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("HomeWindow") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("HomeWindow", $"\"{Environment.ProcessPath}\" --tray");
            else key.DeleteValue("HomeWindow", false);
        }
    }
}
