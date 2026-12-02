using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows.Input;
using System.Windows.Media;

namespace HomeWindow.Core;

public sealed class ZoneVM(string id) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; set; } = "";
    public string? ParentId { get; set; }
    public int Depth { get; set; }
    public int Order { get; set; }
}

// Devices of one zone, as shown under a collapsible header
public sealed class ZoneGroup(string key, string title, int depth, bool expanded, Action<ZoneGroup> persist) : ObservableObject
{
    public string Key { get; } = key;
    string title = title;
    public string Title { get => title; set => Set(ref title, value); }
    int depth = depth;
    public int Depth { get => depth; set => Set(ref depth, value); }
    // Kept from one rebuild to the next, so the tiles on screen stay when little changes
    public System.Collections.ObjectModel.ObservableCollection<DeviceVM> Items { get; } = [];
    public int Count => Items.Count;

    public void SetItems(IReadOnlyList<DeviceVM> items)
    {
        if (Collections.SyncInPlace(Items, items)) { OnPropertyChanged(nameof(Count)); OnPropertyChanged(nameof(ActiveCount)); }
    }
    public int ActiveCount => Items.Count(d => d.IsActive);

    bool isExpanded = expanded;
    public bool IsExpanded
    {
        get => isExpanded;
        set { if (Set(ref isExpanded, value)) persist(this); }
    }

    public ICommand ToggleCommand => new RelayCommand(() => IsExpanded = !IsExpanded);

    // Opened or closed by a search, which must not be remembered as the user's choice
    public void SetExpandedQuietly(bool value) => Set(ref isExpanded, value, nameof(IsExpanded));
}

public sealed class FolderVM(string id) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; set; } = "";
    public string? ParentId { get; set; }
    public int Depth { get; set; }
}

public sealed class FlowGroup(string key, string title, IEnumerable<FlowVM> items, bool expanded, Action<FlowGroup>? persist = null) : ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public List<FlowVM> Items { get; } = items.ToList();
    public int Count => Items.Count;

    bool isExpanded = expanded;
    public bool IsExpanded
    {
        get => isExpanded;
        set { if (Set(ref isExpanded, value)) persist?.Invoke(this); }
    }

    public ICommand ToggleCommand => new RelayCommand(() => IsExpanded = !IsExpanded);
}

public sealed class FlowVM : ObservableObject
{
    public FlowVM(string id, bool advanced)
    {
        Id = id;
        IsAdvanced = advanced;
        RunCommand = new RelayCommand(() => _ = HomeyStore.I.RunFlowAsync(this), _ => CanRun);
        FavoriteCommand = new RelayCommand(() => HomeyStore.I.ToggleFavorite(this));
        MoveUpCommand = new RelayCommand(() => HomeyStore.I.MoveFavorite(this, -1), _ => HomeyStore.I.CanMoveFavorite(this, -1));
        MoveDownCommand = new RelayCommand(() => HomeyStore.I.MoveFavorite(this, 1), _ => HomeyStore.I.CanMoveFavorite(this, 1));
    }

    public string Id { get; }
    public bool IsAdvanced { get; }
    public string Name { get; private set; } = "";
    public string? FolderId { get; private set; }
    public bool Enabled { get; private set; } = true;
    public bool Triggerable { get; private set; }
    public bool Broken { get; private set; }

    string folderName = "";
    public string FolderName { get => folderName; set => Set(ref folderName, value); }

    bool isFavorite;
    public bool IsFavorite { get => isFavorite; set => Set(ref isFavorite, value); }

    string state = "";
    // "", "running", "done" or "failed", shown briefly on the tile
    public string State { get => state; set { if (Set(ref state, value)) OnPropertyChanged(nameof(StateGlyph)); } }
    public string StateGlyph => State switch { "done" => Icons.Check, "failed" => Icons.Warning, _ => Icons.Play };

    // Has a start button that works: enabled, with the card 'This flow is started', and not broken
    public bool Startable => Enabled && Triggerable && !Broken;
    public bool CanRun => Startable && State != "running";
    public string Glyph => IsAdvanced ? Icons.Grid : Icons.Flow;
    public string Subtitle => !Enabled ? Loc.T("Uitgeschakeld") : !Triggerable ? Loc.T("Niet handmatig te starten") : Broken ? Loc.T("Kapot") : FolderName;

    public ICommand RunCommand { get; }
    public ICommand FavoriteCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }

    public bool Update(JsonObject f)
    {
        var name = J.Str(f, "name") ?? Id;
        var folder = J.Str(f, "folder");
        var enabled = J.Bool(f, "enabled") ?? true;
        var triggerable = J.Bool(f, "triggerable") ?? false;
        var broken = J.Bool(f, "broken") ?? false;
        if (name == Name && folder == FolderId && enabled == Enabled && triggerable == Triggerable && broken == Broken) return false;
        Name = name;
        FolderId = folder;
        Enabled = enabled;
        Triggerable = triggerable;
        Broken = broken;
        OnPropertyChanged(string.Empty);
        return true;
    }
}

// The latest picture of a camera that Homey keeps for a device; refreshed now and then while a window is open
public sealed class CameraVM(string id) : ObservableObject
{
    public string Id { get; } = id;
    // What the hidden list keeps; the picture's own id changes when its app restarts
    public string Key { get; set; } = "";
    public static string KeyOf(string deviceId, string slot) => $"{deviceId}/{slot}";
    // In the hidden list: every picture of an app, e.g. the weather maps of a weather app
    public static string AppKeyOf(string appId) => "app:" + appId;
    public string AppKey { get; set; } = "";
    public RelayCommand HideCommand { get; } = new(o => { if (o is CameraVM c) HomeyStore.I.HideCamera(c); });
    public RelayCommand HideAppCommand { get; } = new(o => { if (o is CameraVM c) HomeyStore.I.HideCamera(c, wholeApp: true); });
    public bool HasApp => AppKey.Length > 0;
    string name = "";
    public string Name { get => name; set => Set(ref name, value); }
    string zoneName = "";
    public string ZoneName { get => zoneName; set => Set(ref zoneName, value); }
    public string DeviceId { get; set; } = "";
    // Homey's address of the picture and when the app stored it, to fetch it again when either changed
    public string Url { get; set; } = "";
    public string Updated { get; set; } = "";
    // When HomeWindow last asked for the picture, and what it got, to see whether a newer one came
    public DateTime FetchedAt { get; set; }
    public byte[] Hash { get; set; } = [];
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);
    public static byte[] HashOf(byte[] data) => System.Security.Cryptography.SHA256.HashData(data);
    System.Windows.Media.ImageSource? image;
    public System.Windows.Media.ImageSource? Image { get => image; set => Set(ref image, value); }
    string time = "";
    public string TimeText { get => time; set => Set(ref time, value); }
}

public sealed class MoodVM : ObservableObject
{
    public MoodVM(string id)
    {
        Id = id;
        SetCommand = new RelayCommand(() => _ = HomeyStore.I.SetMoodAsync(this));
    }

    public string Id { get; }
    string name = "";
    public string Name { get => name; set => Set(ref name, value); }
    public string? ZoneId { get; set; }
    string zoneName = "";
    public string ZoneName { get => zoneName; set => Set(ref zoneName, value); }
    bool busy;
    public bool Busy { get => busy; set => Set(ref busy, value); }
    public ICommand SetCommand { get; }
}

public sealed class VariableVM : ObservableObject
{
    public VariableVM(string id)
    {
        Id = id;
        SaveCommand = new RelayCommand(() => Save());
    }

    public string Id { get; }
    public string Name { get; private set; } = "";
    public string Type { get; private set; } = "string";
    public object? Value { get; private set; }
    bool editing;

    public bool IsBoolean => Type == "boolean";
    public bool IsText => !IsBoolean;
    public string TypeText => Loc.T(Type switch { "boolean" => "Ja/nee", "number" => "Getal", _ => "Tekst" });

    public bool BoolValue
    {
        get => Value is true;
        set { Value = value; OnPropertyChanged(); _ = HomeyStore.I.SetVariableAsync(this, value); }
    }

    string text = "";
    public string Text
    {
        get => text;
        set { if (Set(ref text, value)) { editing = true; OnPropertyChanged(nameof(IsDirty)); } }
    }

    public bool IsDirty => editing && text != Show(Value);
    public ICommand SaveCommand { get; }

    static string Show(object? v) => v switch
    {
        double d => d.ToString(CultureInfo.CurrentCulture),
        null => "",
        _ => v.ToString() ?? "",
    };

    void Save()
    {
        object value = text;
        if (Type == "number")
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var d) && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
            {
                HomeyStore.I.ShowError(Loc.T("Dat is geen getal"));
                return;
            }
            value = d;
        }
        Value = value;
        editing = false;
        OnPropertyChanged(string.Empty);
        _ = HomeyStore.I.SetVariableAsync(this, value);
    }

    public void Update(JsonObject v)
    {
        var name = J.Str(v, "name") ?? Id;
        var type = J.Str(v, "type") ?? "string";
        var value = J.Raw(v["value"]);
        if (name == Name && type == Type && Equals(value, Value)) return;
        Name = name;
        Type = type;
        Value = value;
        if (!editing) text = Show(value);
        OnPropertyChanged(string.Empty);
    }
}

public sealed class NotificationVM : ObservableObject
{
    public NotificationVM(string id)
    {
        Id = id;
        DeleteCommand = new RelayCommand(() => _ = HomeyStore.I.DeleteNotificationAsync(this));
    }

    public string Id { get; }
    public string Text { get; set; } = "";
    public string Owner { get; set; } = "";
    public DateTime Date { get; set; }
    public string TimeText => Date.ToString("HH:mm", Loc.Culture);
    public string DayLabel
    {
        get
        {
            var day = Date.Date;
            if (day == DateTime.Today) return Loc.T("Vandaag");
            if (day == DateTime.Today.AddDays(-1)) return Loc.T("Gisteren");
            return day.ToString(day.Year == DateTime.Today.Year ? "dddd d MMMM" : "d MMMM yyyy", Loc.Culture);
        }
    }
    public ICommand DeleteCommand { get; }
    bool selected;
    public bool IsSelected { get => selected; set => Set(ref selected, value); }
}

public sealed class UserVM(string id) : ObservableObject
{
    public string Id { get; } = id;
    string name = "";
    public string Name { get => name; set { if (Set(ref name, value)) OnPropertyChanged(nameof(Initials)); } }
    bool present;
    public bool Present { get => present; set { if (Set(ref present, value)) OnPropertyChanged(nameof(StateText)); } }
    bool asleep;
    public bool Asleep { get => asleep; set { if (Set(ref asleep, value)) OnPropertyChanged(nameof(StateText)); } }
    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpper(p[0])));
    public string StateText => Loc.T(!Present ? "Weg" : Asleep ? "Slaapt" : "Thuis");
}

public sealed class AppVM : ObservableObject
{
    public AppVM(string id)
    {
        Id = id;
        RestartCommand = new RelayCommand(() => _ = HomeyStore.I.RestartAppAsync(this), _ => !Busy);
    }

    public string Id { get; }
    public string Name { get; private set; } = "";
    public string Version { get; private set; } = "";
    public string State { get; private set; } = "";
    public string? UpdateVersion { get; private set; }
    public bool Enabled { get; private set; } = true;
    public string? Origin { get; private set; }
    bool busy;
    public bool Busy { get => busy; set => Set(ref busy, value); }

    public bool IsCrashed => State == "crashed";
    public bool HasUpdate => UpdateVersion != null;
    public string StateText => Loc.T(State switch
    {
        "running" => "Actief",
        "crashed" => "Gecrasht",
        "stopped" => "Gestopt",
        "starting" or "installing" => "Start op",
        _ => Enabled ? (State.Length > 0 ? State : "Onbekend") : "Uitgeschakeld",
    });
    public string Glyph => IsCrashed ? Icons.Warning : Icons.Apps;
    public ICommand RestartCommand { get; }

    // The app's own icon, drawn in white on its brand colour like in the Homey app
    ImageSource? icon;
    public ImageSource? Icon { get => icon; set { if (Set(ref icon, value)) OnPropertyChanged(nameof(HasIcon)); } }
    public bool HasIcon => Icon != null;
    public bool IconRequested { get; set; }
    public Brush BrandBrush { get; private set; } = DefaultBrand;
    static readonly Brush DefaultBrand = Frozen(Color.FromRgb(0x4B, 0x55, 0x63));

    // Where Homey may serve the icon, best guess first
    public List<string> IconUrls { get; } = [];

    public void Update(JsonObject a)
    {
        Name = J.Text(a, "name") ?? Id;
        Version = J.Str(a, "version") ?? "";
        Enabled = J.Bool(a, "enabled") ?? true;
        Origin = J.Str(a, "origin");
        BrandBrush = ParseColor(J.Str(a, "brandColor") ?? J.Str(a, "color")) is { } brand ? Frozen(brand) : DefaultBrand;
        IconUrls.Clear();
        if (J.Str(J.Obj(a, "iconObj"), "url") is { Length: > 0 } iconUrl) IconUrls.Add(iconUrl);
        var iconPath = J.Str(a, "icon") is { Length: > 0 } i ? i : "/assets/icon.svg";
        IconUrls.Add(iconPath.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? iconPath : $"/app/{Id}/{iconPath.TrimStart('/')}");
        var crashed = J.Bool(a, "crashed") == true;
        State = crashed ? "crashed" : J.Str(a, "state") ?? (J.Bool(a, "ready") == true ? "running" : "");
        UpdateVersion = a["updateAvailable"] switch
        {
            JsonObject u => J.Str(u, "version") ?? "?",
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            JsonValue v when v.TryGetValue<bool>(out var b) && b => "?",
            _ => null,
        };
        OnPropertyChanged(string.Empty);
    }

    static Color? ParseColor(string? text)
    {
        try { return text is { Length: > 0 } ? (Color)ColorConverter.ConvertFromString(text) : null; }
        catch (FormatException) { return null; }
    }

    static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

public sealed class HourVM
{
    public string Time { get; init; } = "";
    public string Temperature { get; init; } = "";
    public string Glyph { get; init; } = Icons.Sun;
}

// The weather a device on Homey measures; Rain (now, and later) and Wind are ready to show
public sealed record DeviceWeather(double? Temperature, string? State, double? Humidity, IReadOnlyList<string> Rain, string? Wind = null)
{
    public double? FeelsLike { get; init; }

    // A record compares a list by reference; the rain by its text
    public bool Equals(DeviceWeather? other) => other is not null && Temperature == other.Temperature && State == other.State
        && Humidity == other.Humidity && Rain.SequenceEqual(other.Rain) && Wind == other.Wind && FeelsLike == other.FeelsLike;
    public override int GetHashCode() => HashCode.Combine(Temperature, State, Humidity, Rain.Count, Wind, FeelsLike);
}

public sealed class WeatherVM : ObservableObject
{
    public bool HasData { get; private set; }
    public string Temperature { get; private set; } = "";
    public string Description { get; private set; } = "";
    // "Feels like 7°" when a weather app gives it, next to the temperature
    public string FeelsLike { get; private set; } = "";
    public string DescriptionLine => string.Join(" · ", new[] { Description, FeelsLike }.Where(s => s != ""));
    // One line for the tooltip: "Cloudy 11° · Feels like 7°"
    public string Summary => string.Join(" · ", new[] { $"{Description} {Temperature}".Trim(), FeelsLike }.Where(s => s != ""));
    public string Glyph { get; private set; } = Icons.Sun;
    public string Details { get; private set; } = "";
    public ObservableCollection<HourVM> Hours { get; } = [];

    // Homey's own weather; null when Homey gives none (signed in with a Homey account, or no location)
    double? homeyTemp;
    string? homeyState;
    List<string> homeyParts = [];
    DeviceWeather? device;
    bool loaded, wanted;

    // Weather is switched on (panel or taskbar widget), Homey's weather was asked for, and there is none at all:
    // the Overview then says where to get it
    public bool Missing => loaded && wanted && !HasData;

    // From the notice: no weather in the panel nor in the taskbar widget
    public ICommand SwitchOffCommand => new RelayCommand(() =>
    {
        App.Settings.FlyoutWeather = false;
        App.Settings.TaskbarItems.Remove("weather");
        App.Settings.Save();
        wanted = false;
        Compose();
    });

    // The weather from a weather device (an app such as OpenWeatherMap, Open-Meteo or a weather station): the
    // temperature and condition when Homey gives none, and rain and wind, which Homey's own weather does not have
    public void SetDevice(DeviceWeather? weather, bool weatherWanted)
    {
        if (weather == device && weatherWanted == wanted) return;
        device = weather;
        wanted = weatherWanted;
        Compose();
    }

    // After the first try to read Homey's weather, whether that worked or not
    public void MarkLoaded()
    {
        if (loaded) return;
        loaded = true;
        Compose();
    }

    // After the choice for humidity and pressure changed in the settings
    public void Refresh() => Compose();

    void Compose()
    {
        var ci = Loc.Culture;
        var fromDevice = homeyTemp == null && device?.Temperature != null;
        var temp = fromDevice ? device!.Temperature : homeyTemp;
        var state = fromDevice ? device!.State : homeyState;
        var first = homeyParts;
        if (fromDevice && device!.Humidity is { } h) first = [Loc.F("Vochtigheid {0} %", h.ToString("0", ci))];
        else if (fromDevice) first = [];
        if (!App.Settings.WeatherHumidity) first = [];
        IReadOnlyList<string> rain = device?.Rain ?? [];
        IReadOnlyList<string> wind = device?.Wind is { } w ? [w] : [];
        Temperature = temp is { } t ? t.ToString("0", ci) + "°" : "";
        Description = Translate(state);
        FeelsLike = temp != null && device?.FeelsLike is { } f ? Loc.F("Voelt als {0}", f.ToString("0", ci) + "°") : "";
        Glyph = Icons.ForWeather(state, DateTime.Now.Hour is < 7 or >= 21);
        // Rain on one line, wind on the next, then Homey's own details (or the device's humidity). A long line wraps
        // between two values, never inside one (non-breaking spaces).
        Details = string.Join("\n", new[] { rain, wind, first }.Where(p => p.Count > 0)
            .Select(p => string.Join(" · ", p.Select(x => x.Replace(' ', ' ')))));
        HasData = temp != null || rain.Count > 0 || wind.Count > 0;
        OnPropertyChanged(string.Empty);
    }

    public void Update(JsonNode? now, JsonNode? hourly)
    {
        var ci = Loc.Culture;
        homeyTemp = J.Num(now, "temperature") ?? J.Num(now, "temp");
        homeyState = J.Str(now, "state") ?? J.Str(now, "condition") ?? J.Str(now, "description");
        var parts = new List<string>();
        if (J.Num(now, "humidity") is { } h) parts.Add(Loc.F("Vochtigheid {0} %", (h <= 1 ? h * 100 : h).ToString("0", ci)));
        if (J.Num(now, "pressure") is { } p) parts.Add((p < 10 ? p * 1000 : p).ToString("0", ci) + " hPa");
        homeyParts = parts;
        loaded = true;

        Hours.Clear();
        var list = hourly as JsonArray ?? J.Arr(hourly, "hourly") ?? J.Arr(hourly, "list") ?? J.Arr(hourly, "forecast");
        foreach (var item in list?.OfType<JsonObject>() ?? [])
        {
            var when = J.Date(item, "date") ?? J.Date(item, "time") ?? J.Date(item, "datetime") ?? J.Date(item, "timestamp");
            var tt = J.Num(item, "temperature") ?? J.Num(item, "temp");
            if (when == null || tt == null || when < DateTime.Now.AddMinutes(-30)) continue;
            Hours.Add(new HourVM
            {
                Time = when.Value.ToString("HH:mm", ci),
                Temperature = tt.Value.ToString("0", ci) + "°",
                Glyph = Icons.ForWeather(J.Str(item, "state") ?? J.Str(item, "condition"), when.Value.Hour is < 7 or >= 21),
            });
            if (Hours.Count >= 8) break;
        }
        Compose();
    }

    static string Translate(string? state)
    {
        if (string.IsNullOrEmpty(state)) return "";
        var s = state.ToLowerInvariant();
        string key = s switch
        {
            _ when s.Contains("thunder") => "Onweer",
            _ when s.Contains("snow") => "Sneeuw",
            _ when s.Contains("drizzle") => "Motregen",
            _ when s.Contains("rain") => "Regen",
            _ when s.Contains("fog") || s.Contains("mist") => "Mist",
            _ when s.Contains("cloud") || s.Contains("overcast") => "Bewolkt",
            _ when s.Contains("clear") || s.Contains("sun") => "Helder",
            _ => state,
        };
        return Loc.T(key);
    }
}

public sealed class ConsumerVM
{
    public string DeviceId { get; init; } = "";
    public RelayCommand HideCommand { get; } = new(o => { if (o is ConsumerVM c) HomeyStore.I.HideConsumer(c.DeviceId); });
    public string Name { get; init; } = "";
    public double Value { get; init; }
    public double Fraction { get; init; }
    public bool Estimated { get; init; }
    public string Glyph { get; init; } = Icons.Power;
    public string ValueText { get; init; } = "";
}

public sealed class BarVM
{
    public string Label { get; init; } = "";
    public string Tooltip { get; init; } = "";
    public double Import { get; init; }
    public double Solar { get; init; }
    public double ImportHeight { get; init; }
    public double SolarHeight { get; init; }
}

public sealed class EnergyVM : ObservableObject
{
    public double? GridW { get; set; }
    public double SolarW { get; set; }
    public double BatteryW { get; set; }
    public double? HomeW { get; set; }
    // The house use since HomeWindow started (up to 3 hours), for the graph when pointing at the taskbar widget
    public List<(DateTime at, double watts)> HomeHistory { get; } = [];
    public bool HasGrid => GridW != null;
    // A grid meter found: the Energy page says which one is the grid and lets the user pick another, or none
    // (a plug that Homey or its name calls a meter)
    public int GridMeterCount { get; set; }
    public bool HasMeterChoice => GridMeterCount > 0;
    // More than one solar device: the Energy page then lets the user pick which ones count
    public int SolarPanelCount { get; set; }
    public bool HasSolarChoice => SolarPanelCount > 1;
    // More than one home battery: the Energy page then lets the user pick which ones count
    public int BatteryCount { get; set; }
    public bool HasBatteryChoice => BatteryCount > 1;
    public bool HasSolar { get; set; }
    public bool HasBattery { get; set; }
    // EV chargers: what goes into the car now, and the car's charge when the charger reports it
    public bool HasCharger { get; set; }
    public double ChargerW { get; set; }
    public double? CarPercent { get; set; }
    public bool IsCharging => ChargerW > 50;
    public string ChargerText => Watts(ChargerW);
    public string ChargerLabel => Loc.T(IsCharging ? "Auto laadt" : "Laadpaal");
    public string CarPercentText => CarPercent is { } p ? p.ToString("0", Loc.Culture) + " %" : "";
    public string CarChargeText => CarPercent != null ? Loc.F("Auto {0}", CarPercentText) : "";
    public bool IsExporting => GridW is < 0;
    public bool HasData => HasGrid || HasSolar || Consumers.Count > 0;

    public string HomeText => Watts(HomeW);
    public string SolarText => Watts(SolarW);
    // Negative while returning power, shown in green
    public string GridText => Watts(GridW);
    public string GridLabel => Loc.T(IsExporting ? "Teruglevering" : "Van het net");
    public string BatteryText => Watts(Math.Abs(BatteryW));
    public string BatteryLabel => Loc.T(BatteryW >= 0 ? "Batterij laadt" : "Batterij ontlaadt");
    // The charge of the home batteries, in percent
    public double? BatteryPercent { get; set; }
    public string BatteryPercentText => BatteryPercent is { } p ? p.ToString("0", Loc.Culture) + " %" : "";
    public double BatteryFraction => (BatteryPercent ?? 0) / 100;
    // Charging, discharging or idle, with the power; a few watts of noise count as idle
    public string BatteryStateText => Math.Abs(BatteryW) < 20 ? Loc.T("Batterij rust") : $"{BatteryLabel} · {BatteryText}";
    public string BatteryChargeText => BatteryPercent != null ? Loc.F("Laadstand {0}", BatteryPercentText) : "";

    // Where the power comes from, as the energy dashboard decides it: "solar", "battery", "grid" or null
    public string? Mood
    {
        get
        {
            var gridHome = Math.Max(0, GridW ?? 0);
            var batteryHome = Math.Max(0, -BatteryW);
            var solarHome = Math.Max(0, Math.Min(SolarW, HomeW ?? SolarW));
            if (GridW is < -100 && SolarW > 100) return "solar";
            if (BatteryW > 100) return "battery";
            if (solarHome > 100 && solarHome >= gridHome + batteryHome) return "solar";
            if (batteryHome > 100 && batteryHome >= gridHome) return "battery";
            return gridHome > 100 ? "grid" : null;
        }
    }

    public ObservableCollection<ConsumerVM> Consumers { get; } = [];
    public int HiddenConsumerCount { get; set; }
    public RelayCommand ShowHiddenConsumersCommand { get; } = new(() => HomeyStore.I.ShowHiddenConsumers());

    // Today and this month, from Insights
    public string TodayImport { get; set; } = "–";
    public string TodayExport { get; set; } = "–";
    public string TodaySolar { get; set; } = "–";
    public string TodayUse { get; set; } = "–";
    public string TodayGas { get; set; } = "";
    public string MonthImport { get; set; } = "–";
    public string MonthExport { get; set; } = "–";
    public string MonthSolar { get; set; } = "–";
    public string MonthUse { get; set; } = "–";
    public string MonthGas { get; set; } = "";
    public bool HasGas => TodayGas.Length > 0;
    public bool HasBatteryTotals { get; set; }
    public string TodayCharged { get; set; } = "–";
    public string TodayDischarged { get; set; } = "–";
    public string MonthCharged { get; set; } = "–";
    public string MonthDischarged { get; set; } = "–";
    public bool HasChargerTotals { get; set; }
    public string TodayCharger { get; set; } = "–";
    public string MonthCharger { get; set; } = "–";
    public string ReportStatus { get; set; } = "";
    public bool ReportLoaded { get; set; }
    public ObservableCollection<BarVM> Days { get; } = [];
    public ObservableCollection<ConsumerVM> TodayDevices { get; } = [];

    public void Changed() => OnPropertyChanged(string.Empty);

    public static string Watts(double? w)
    {
        if (w is not { } v) return "–";
        return InKilowatts(v) ? (v / 1000).ToString("0.0", Loc.Culture) + " kW" : v.ToString("0", Loc.Culture) + " W";
    }

    // From 1000 W on in kW, when the user chose that in the settings
    public static bool InKilowatts(double watts) => App.Settings.PowerUnit == "kw" && Math.Abs(watts) >= 1000;

    public static string Kwh(double? kwh) => kwh is { } v ? v.ToString(v >= 100 ? "0" : "0.0", Loc.Culture) + " kWh" : "–";
}

public sealed class SystemVM : ObservableObject
{
    public string Model { get; set; } = "";
    public string Version { get; set; } = "";
    public string Uptime { get; set; } = "";
    public string Address { get; set; } = "";
    public string Wifi { get; set; } = "";
    public double? MemoryUsed { get; set; }
    public double? MemoryTotal { get; set; }
    public double? StorageUsed { get; set; }
    public double? StorageTotal { get; set; }
    public string? UpdateVersion { get; set; }
    public bool HasUpdate => UpdateVersion != null;
    public bool Loaded { get; set; }

    public string MemoryText => Bytes(MemoryUsed, MemoryTotal);
    public double MemoryFraction => MemoryTotal is > 0 && MemoryUsed is { } u ? u / MemoryTotal.Value : 0;
    public string StorageText => Bytes(StorageUsed, StorageTotal);
    public double StorageFraction => StorageTotal is > 0 && StorageUsed is { } u ? u / StorageTotal.Value : 0;

    public void Changed() => OnPropertyChanged(string.Empty);

    static string Bytes(double? used, double? total)
    {
        static string Gb(double b) => b >= 1e9 ? (b / 1e9).ToString("0.0", Loc.Culture) + " GB" : (b / 1e6).ToString("0", Loc.Culture) + " MB";
        if (used is not { } u) return "–";
        return total is { } t ? $"{Gb(u)} / {Gb(t)}" : Gb(u);
    }
}
