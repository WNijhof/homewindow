using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace HomeWindow.Core;

// A measurement that can be shown on a tile; Slot is the picker it belongs to
public sealed record DetailOption(int Slot, string Id, string Title, string Value, bool IsSelected);

// A window that can show the full controls of a device next to its grid or list
public interface IDetailsHost
{
    void ShowDetails(DeviceVM device);
}

public sealed class DeviceVM : ObservableObject
{
    readonly Dictionary<string, CapabilityVM> caps = [];
    bool updating, dirty;

    public DeviceVM(string id)
    {
        Id = id;
        QuickCommand = new RelayCommand(p => Quick(p));
        DetailsCommand = new RelayCommand(p =>
        {
            if (p is DependencyObject d && Window.GetWindow(d) is IDetailsHost host) host.ShowDetails(this);
        });
        FavoriteCommand = new RelayCommand(() => HomeyStore.I.ToggleFavorite(this));
        MoveUpCommand = new RelayCommand(() => HomeyStore.I.MoveFavorite(this, -1), _ => HomeyStore.I.CanMoveFavorite(this, -1));
        MoveDownCommand = new RelayCommand(() => HomeyStore.I.MoveFavorite(this, 1), _ => HomeyStore.I.CanMoveFavorite(this, 1));
        StepCommand = new RelayCommand(p => StepTarget(p));
        CoverCommand = new RelayCommand(p => Cover(p as string));
        MediaCommand = new RelayCommand(p => Media(p as string));
        IconCommand = new RelayCommand(p => HomeyStore.I.SetCustomIcon(this, p as string));
        ExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        ChooseDetailCommand = new RelayCommand(p => ChooseDetail(p as DetailOption));
    }

    public string Id { get; }
    public string Name { get; private set; } = "";
    public string? Class { get; private set; }
    public string? ZoneId { get; private set; }
    public bool Available { get; private set; } = true;
    public string? UnavailableMessage { get; private set; }
    public string? QuickAction { get; private set; }
    public string? DriverName { get; private set; }
    // The app the device belongs to (homey:app:<app>:<driver>), null for Homey's own devices
    public string? AppId => DriverName?.Split(':') is ["homey", "app", var app, ..] ? app : null;
    public string? BatteryTypes { get; private set; }

    public bool IsGridMeter { get; private set; }
    public bool IsSolar { get; private set; }
    public bool IsHomeBattery { get; private set; }
    // A charger for an electric car: Homey's evcharger class, or a device that says so in its energy settings
    public bool IsEvCharger { get; private set; }
    // The charger's kWh counter for what went into the car
    public string? ChargerMeterCapability { get; private set; }
    public string? ImportCapability { get; private set; }
    public string? ExportCapability { get; private set; }
    // A home battery's kWh counters for charging and discharging
    public string? ChargedCapability { get; private set; }
    public string? DischargedCapability { get; private set; }

    string zoneName = "";
    public string ZoneName { get => zoneName; set => Set(ref zoneName, value); }

    bool isFavorite;
    public bool IsFavorite { get => isFavorite; set => Set(ref isFavorite, value); }

    string? customGlyph;
    public string? CustomGlyph { get => customGlyph; set { if (Set(ref customGlyph, value)) { OnPropertyChanged(nameof(Glyph)); OnPropertyChanged(nameof(IconImage)); } } }

    // Where Homey serves the device's own icon, best first: the one picked in the Homey app, the device's, its driver's
    public IReadOnlyList<string> IconUrls { get; private set; } = [];
    public bool IconRequested { get; set; }
    // The camera pictures an app keeps for this device, as the Homey app shows them
    public IReadOnlyList<CameraImage> CameraImages { get; private set; } = [];
    ImageSource? homeyIcon;
    public ImageSource? HomeyIcon { get => homeyIcon; set { if (Set(ref homeyIcon, value)) OnPropertyChanged(nameof(IconImage)); } }
    // The icon from Homey when it is shown: switched on, and no icon of the user's own choice
    public ImageSource? IconImage => CustomGlyph == null && App.Settings.HomeyIcons ? HomeyIcon : null;
    public void IconSettingChanged() => OnPropertyChanged(nameof(IconImage));

    // Some apps keep more than one per camera (Eufy: the last event and the last person seen), each with a title
    public static IReadOnlyList<CameraImage> CameraImagesOf(JsonObject d) =>
        J.Arr(d, "images")?.OfType<JsonObject>()
            .Where(i => J.Str(i, "type") == "camera" && J.Str(J.Obj(i, "imageObj"), "id") is { Length: > 0 })
            .Select(i => new CameraImage(J.Str(J.Obj(i, "imageObj"), "id")!, J.Str(i, "id") ?? "", J.Text(i, "title") ?? ""))
            .ToList() ?? [];

    public static IReadOnlyList<string> IconUrlsOf(JsonObject d)
    {
        var urls = new List<string>();
        // An icon picked in the Homey app is only a name; the Homey web app shows it from its own image folder
        if (J.Str(d, "iconOverride") is { Length: > 0 } picked) urls.Add($"https://my.homey.app/img/devices/{Uri.EscapeDataString(picked)}.svg");
        if (J.Str(J.Obj(d, "iconObj"), "url") is { Length: > 0 } own) urls.Add(own);
        // homey:app:<app id>:<driver id>
        if (J.Str(d, "driverId")?.Split(':') is ["homey", "app", var app, var driver, ..])
            urls.Add($"/app/{Uri.EscapeDataString(app)}/drivers/{Uri.EscapeDataString(driver)}/assets/icon.svg");
        return urls;
    }

    bool isExpanded;
    public bool IsExpanded { get => isExpanded; set => Set(ref isExpanded, value); }

    public ObservableCollection<CapabilityVM> Capabilities { get; } = [];
    // The same list while nothing in it changes: a new one rebuilds every control, and breaks off a slider being dragged
    List<CapabilityVM> controls = [], sensors = [];
    public List<CapabilityVM> Controls => Keep(ref controls, Capabilities.Where(c => c.Setable));
    public List<CapabilityVM> Sensors => Keep(ref sensors, Capabilities.Where(c => !c.Setable && c.Getable));

    static List<CapabilityVM> Keep(ref List<CapabilityVM> kept, IEnumerable<CapabilityVM> now)
    {
        var list = now.ToList();
        return list.SequenceEqual(kept) ? kept : kept = list;
    }

    public ICommand QuickCommand { get; }
    public ICommand DetailsCommand { get; }
    public ICommand FavoriteCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public ICommand StepCommand { get; }
    public ICommand CoverCommand { get; }
    public ICommand MediaCommand { get; }
    public ICommand IconCommand { get; }
    public ICommand ExpandCommand { get; }
    public ICommand ChooseDetailCommand { get; }

    public CapabilityVM? Cap(string id) => caps.GetValueOrDefault(id);
    public bool Has(string id) => caps.ContainsKey(id);
    double? Number(string id) => Cap(id)?.Value as double?;
    bool? Flag(string id) => Cap(id)?.Value as bool?;

    // Controls shown on a tile or row
    public CapabilityVM? OnOff => Cap("onoff");
    public CapabilityVM? DimCap => Cap("dim");
    public CapabilityVM? TargetCap => Cap("target_temperature");
    public CapabilityVM? CoverCap => Cap("windowcoverings_set");
    public CapabilityVM? CoverStateCap => Cap("windowcoverings_state");
    public CapabilityVM? VolumeCap => Cap("volume_set");
    public CapabilityVM? LightTempCap => Cap("light_temperature") is { Setable: true } c ? c : null;
    public CapabilityVM? HueCap => Cap("light_hue") is { Setable: true } c ? c : null;

    public bool HasOnOff => OnOff is { Setable: true };
    public bool HasDim => DimCap is { Setable: true };
    public bool HasThermostat => TargetCap is { Setable: true };
    public bool HasCovering => CoverCap is { Setable: true } || CoverStateCap is { Setable: true };
    public bool HasMedia => Has("speaker_playing");
    public bool HasLock => Cap("locked") is { Setable: true };
    public bool HasQuickControls => Available && (HasDim || HasThermostat || HasCovering || HasMedia || HasLock || LightTempCap != null);

    public bool IsOn
    {
        get => Flag("onoff") == true;
        set => OnOff?.Send(value);
    }

    // Homey's "Always on" energy setting: Homey refuses to turn the device off. Read from the device,
    // or learned when Homey refused, so the switch is no longer offered.
    bool alwaysOnSetting, alwaysOnLearned;
    public bool AlwaysOn => alwaysOnSetting || alwaysOnLearned;
    public bool CanSwitch => Available && !(AlwaysOn && IsOn);

    public void LearnAlwaysOn()
    {
        if (alwaysOnLearned) return;
        alwaysOnLearned = true;
        foreach (var c in Capabilities) c.OnPropertyChanged(nameof(CapabilityVM.CanSet));
        OnPropertyChanged(string.Empty);
    }

    public bool IsPlaying => Flag("speaker_playing") == true;
    public bool IsLocked => Flag("locked") == true;
    public double? Temperature => Number("measure_temperature");
    public double? TargetTemperature => Number("target_temperature");
    public double? PowerW => Number("measure_power");
    public double? BatteryLevel => Number("measure_battery");
    public bool BatteryAlarm => Flag("alarm_battery") == true;
    public bool HasBattery => Has("measure_battery") || Has("alarm_battery");
    public bool BatteryLow => BatteryAlarm || BatteryLevel is < 20;
    public string BatteryText => BatteryLevel is { } b ? $"{b:0} %" : Loc.T(BatteryAlarm ? "Bijna leeg" : "OK");
    public double BatteryFraction => BatteryLevel is { } b ? Math.Clamp(b / 100, 0, 1) : BatteryAlarm ? 0.1 : 1;
    public string TemperatureText => Temperature is { } t ? t.ToString("0.0", Loc.Culture) + "°" : "–";
    public string TargetText => TargetTemperature is { } t ? t.ToString("0.0", Loc.Culture) + "°" : "–";
    public string? MediaText => string.Join(" – ", new[] { Cap("speaker_track")?.Value as string, Cap("speaker_artist")?.Value as string }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public bool IsAlarm => Capabilities.Any(c => c.IsAlarm && c.Id != "alarm_battery" && c.Value is true);
    public IReadOnlySet<string> ActiveAlarms => Capabilities.Where(c => c.IsAlarm && c.Value is true).Select(c => c.Id).ToHashSet();

    public bool IsActive => Available && (IsOn || IsPlaying || IsAlarm || (Number("windowcoverings_set") is > 0.01 && !Has("onoff")));

    public string Glyph => CustomGlyph ?? Icons.ForClass(Class, Has);

    // The capability the round button switches: the quick action Homey names, else an EV charger's start/stop
    CapabilityVM? QuickCap =>
        (QuickAction != null && Cap(QuickAction) is { Setable: true, Type: "boolean" } q ? q : null)
        ?? (Cap("evcharger_charging") is { Setable: true, Type: "boolean" } c ? c : null);

    // The small toggle button on a tile, like in the Homey web app; null when there is nothing to toggle
    public string? QuickGlyph
    {
        get
        {
            if (!Available) return null;
            // Always on and on: there is nothing to switch
            if (AlwaysOn && IsOn && QuickAction is null or "onoff") return null;
            if (QuickCap != null || HasOnOff) return Icons.Power;
            if (HasLock) return IsLocked ? Icons.Lock : Icons.Unlock;
            if (Cap("speaker_playing") is { Setable: true }) return IsPlaying ? Icons.Pause : Icons.Play;
            if (HasCovering) return Icons.Blinds;
            // A button device (a doorbell chime, a scene, a gate): the round button presses it
            if (Capabilities.Any(c => c.Kind == CapKind.Button && !c.Id.StartsWith("speaker_", StringComparison.Ordinal))) return Icons.Play;
            return null;
        }
    }

    // ---- Colours like the Homey app: yellow for lights, purple for media, blue for the rest ----

    static readonly Dictionary<string, (Color light, Color dark)> Palette = new()
    {
        ["yellow"] = (Color.FromRgb(0xF5, 0xB4, 0x00), Color.FromRgb(0xFF, 0xC8, 0x3D)),
        ["blue"] = (Color.FromRgb(0x1F, 0x7A, 0xF0), Color.FromRgb(0x4C, 0x9B, 0xFF)),
        ["purple"] = (Color.FromRgb(0x8E, 0x3C, 0xF7), Color.FromRgb(0xB3, 0x82, 0xFF)),
        ["orange"] = (Color.FromRgb(0xF2, 0x7A, 0x00), Color.FromRgb(0xFF, 0x9F, 0x0A)),
        ["red"] = (Color.FromRgb(0xE5, 0x39, 0x35), Color.FromRgb(0xFF, 0x6B, 0x6B)),
        ["green"] = (Color.FromRgb(0x2E, 0xB8, 0x4B), Color.FromRgb(0x5E, 0xD3, 0x8A)),
    };

    static Brush Paint(string name, byte alpha = 0xFF)
    {
        var (light, dark) = Palette[name];
        var c = Theme.IsDark ? dark : light;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    string Category => Class switch
    {
        "light" => "yellow",
        "speaker" or "amplifier" or "tv" or "settopbox" or "mediaplayer" => "purple",
        "lock" => "yellow",
        _ => "blue",
    };

    // The quick-action button: a soft circle in the device's colour while it is on
    public Brush? QuickBackground => IsActive ? Paint(Category, (byte)(Theme.IsDark ? 0x40 : 0x2E)) : null;
    public Brush? QuickForeground => IsActive ? Paint(Category) : null;

    // The little sign before the state on a tile, and whether the state takes its colour
    public string? StatusGlyph => StatusStyle().glyph;
    public Brush? StatusBrush => StatusStyle().colour is { } c ? Paint(c) : null;
    public Brush? StatusTextBrush => StatusStyle() is { tint: true, colour: { } c } ? Paint(c) : null;

    (string? glyph, string? colour, bool tint) StatusStyle()
    {
        const string Dot = "";
        if (!Available) return (null, null, false);
        if (IsAlarm) return (Dot, "red", true);
        if (Has("speaker_playing") && IsPlaying) return ("", "purple", true);
        if (Has("onoff") && IsOn) return (Dot, Category, false);
        if (HasThermostat && Temperature is { } t && TargetTemperature is { } target)
        {
            if (target > t + 0.2) return ("", "orange", true);
            if (target < t - 0.2) return ("", "blue", true);
            return (null, null, false);
        }
        if (Has("locked")) return IsLocked ? ("", "yellow", false) : ("", "orange", false);
        if (Cap("alarm_motion") is { Value: true } || Cap("alarm_contact") is { Value: true }) return (Dot, "blue", true);
        if (!Has("onoff") && !Has("target_temperature") && Cap("measure_power") is { Value: double } && StateText == Cap("measure_power")!.Display)
            return ("", Cap("measure_power")!.Value is < 0.0 ? "green" : "blue", true);
        return (null, null, false);
    }

    // A list row shows a switch for on/off and this button for the other quick actions
    public bool HasQuickButton => QuickGlyph != null && !HasOnOff;

    public string StateText
    {
        get
        {
            if (!Available) return UnavailableMessage is { Length: > 0 } m ? m : Loc.T("Niet beschikbaar");
            var ci = Loc.Culture;
            if (Has("onoff"))
            {
                if (!IsOn) return Loc.T("Uit");
                if (AlwaysOn) return Loc.T("Altijd aan");
                return Number("dim") is { } dim ? $"{Loc.T("Aan")} · {dim * 100:0} %" : Loc.T("Aan");
            }
            if (Has("target_temperature"))
                return Temperature is { } t ? $"{t.ToString("0.0", ci)}° → {TargetText}" : TargetText;
            if (Number("windowcoverings_set") is { } pos) return Loc.F("{0} % open", (pos * 100).ToString("0", ci));
            if (Cap("windowcoverings_state") is { Value: string } st) return st.Display;
            if (Has("locked")) return Cap("locked")!.Display;
            if (Has("speaker_playing")) return IsPlaying && MediaText is { Length: > 0 } media ? media : Cap("speaker_playing")!.Display;
            if (Cap("alarm_contact") is { } contact) return contact.Display;
            if (Cap("alarm_motion") is { } motion) return motion.Display;
            if (Capabilities.FirstOrDefault(c => c.IsAlarm && c.Id != "alarm_battery" && c.Value is true) is { } alarm) return alarm.Title;
            // Without a real state the tile shows a measurement; the details the user picked take its place
            if (DetailsReplaceState) return ChosenDetailText;
            if (Cap("measure_temperature") is { } temp)
                return Cap("measure_humidity") is { Value: double } hum ? $"{temp.Display} · {hum.Display}" : temp.Display;
            if (Cap("measure_power") is { } power) return power.Display;
            return Capabilities.FirstOrDefault(c => c.Getable && c.Value != null && c.Id != "measure_battery")?.Display ?? "";
        }
    }

    // What a tile shows under the state, like the Homey web app: one automatic measurement,
    // or up to two the user picked in the details (stored per device in the settings)
    List<string>? tileDetails;
    public List<string>? TileDetails { get => tileDetails; set { tileDetails = value; OnPropertyChanged(string.Empty); } }

    // The measurement shown when the user has not chosen: power, then climate, then light
    string? AutoDetail
    {
        get
        {
            var state = StateText;
            return Capabilities
                .Where(c => c.Getable && !c.Setable && c.Value is double && c.Id.StartsWith("measure_", StringComparison.Ordinal) && c.Id != "measure_battery")
                .Where(c => !(c.Id == "measure_temperature" && Has("target_temperature")))
                .OrderBy(c => DetailOrder(c.Id))
                .FirstOrDefault(c => c.Display.Length > 0 && !state.Contains(c.Display, StringComparison.Ordinal))?.Id;
        }
    }

    IEnumerable<string> ChosenDetails => TileDetails ?? (AutoDetail is { } auto ? [auto] : []);

    string ChosenDetailText => string.Join(" · ", ChosenDetails
        .Select(Cap).Where(c => c is { Value: not null }).Select(c => c!.Display).Where(t => t.Length > 0));

    // A device without on/off, thermostat, curtain, lock, media, contact or motion shows a measurement as
    // its state; once the user picks details, only those are shown, not the temperature and humidity as well
    bool DetailsReplaceState => TileDetails is { Count: > 0 }
        && !Has("onoff") && !Has("target_temperature") && !Has("windowcoverings_set") && !Has("windowcoverings_state")
        && !Has("locked") && !Has("speaker_playing") && !Has("alarm_contact") && !Has("alarm_motion")
        && ChosenDetailText.Length > 0;

    public string DetailText => !Available || DetailsReplaceState ? "" : ChosenDetailText;

    // The two pickers in the details: everything Homey reports a value for, apart from plain buttons
    public string Detail1Title => DetailTitle(0);
    public string Detail2Title => DetailTitle(1);
    List<DetailOption>? options1, options2;
    public List<DetailOption> Detail1Options => Detail1Open && options1 != null ? options1 : options1 = DetailOptions(0);
    public List<DetailOption> Detail2Options => Detail2Open && options2 != null ? options2 : options2 = DetailOptions(1);
    public bool HasDetailOptions => Capabilities.Any(c => c.Getable && c.Kind != CapKind.Button && c.Value != null);

    bool detail1Open, detail2Open;
    public bool Detail1Open { get => detail1Open; set => Set(ref detail1Open, value); }
    public bool Detail2Open { get => detail2Open; set => Set(ref detail2Open, value); }

    string? ChosenAt(int slot) => ChosenDetails.ElementAtOrDefault(slot) is { Length: > 0 } id ? id : null;

    string DetailTitle(int slot) => ChosenAt(slot) is { } id && Cap(id) is { } c ? c.Title : Loc.T("Geen");

    List<DetailOption> DetailOptions(int slot)
    {
        var chosen = ChosenAt(slot);
        var list = new List<DetailOption> { new(slot, "", Loc.T("Geen"), "", chosen == null) };
        list.AddRange(Capabilities
            .Where(c => c.Getable && c.Kind != CapKind.Button && c.Value != null)
            .Select(c => new DetailOption(slot, c.Id, c.Title, c.Display, c.Id == chosen)));
        return list;
    }

    void ChooseDetail(DetailOption? option)
    {
        if (option == null) return;
        var ids = new[] { ChosenAt(0) ?? "", ChosenAt(1) ?? "" };
        ids[option.Slot] = option.Id;
        Detail1Open = Detail2Open = false;
        HomeyStore.I.SetTileDetails(this, ids.Where(id => id.Length > 0).Distinct().ToList());
    }

    static int DetailOrder(string id) => id.Split('.')[0] switch
    {
        "measure_power" => 0,
        "measure_temperature" => 1,
        "measure_humidity" => 2,
        "measure_luminance" => 3,
        "measure_co2" => 4,
        _ => 5,
    };

    // The state and the extra measurements on one line, for list rows
    public string SummaryText => DetailText is { Length: > 0 } detail && StateText.Length > 0 ? $"{StateText} · {detail}" : StateText + DetailText;

    public void Update(JsonObject d)
    {
        updating = true;
        dirty = false;
        try
        {
            var name = J.Str(d, "name") ?? Id;
            var cls = J.Str(d, "virtualClass") ?? J.Str(d, "class");
            var zone = J.Str(d, "zone");
            var available = J.Bool(d, "available") ?? true;
            var message = J.Str(d, "unavailableMessage");
            dirty |= name != Name || cls != Class || zone != ZoneId || available != Available || message != UnavailableMessage;
            Name = name;
            Class = cls;
            ZoneId = zone;
            Available = available;
            UnavailableMessage = message;
            // An EV charger without a quick action of its own gets start/stop charging, as in the Homey app
            QuickAction = J.Str(J.Obj(d, "ui"), "quickAction")
                ?? (J.Arr(d, "capabilities")?.Any(c => c?.GetValueKind() == System.Text.Json.JsonValueKind.String && c.GetValue<string>() == "evcharger_charging") == true ? "evcharger_charging" : null);
            DriverName = J.Str(d, "driverId");
            CameraImages = CameraImagesOf(d);
            var iconUrls = IconUrlsOf(d);
            if (!iconUrls.SequenceEqual(IconUrls))
            {
                // Another icon in Homey: fetched again
                IconUrls = iconUrls;
                IconRequested = false;
                HomeyIcon = null;
            }

            var energy = J.Obj(d, "energyObj") ?? J.Obj(d, "energy");
            // Homey's word for it, otherwise a guess from the name; a plug or a light called "P1" is no grid meter
            IsGridMeter = J.Bool(energy, "cumulative") == true || cls is not ("socket" or "light") && Regex(name);
            IsSolar = cls == "solarpanel";
            IsHomeBattery = J.Bool(energy, "homeBattery") == true;
            IsEvCharger = cls == "evcharger" || J.Bool(energy, "evCharger") == true;
            var alwaysOn = Core.AlwaysOn.In(d);
            if (alwaysOn != alwaysOnSetting)
            {
                alwaysOnSetting = alwaysOn;
                dirty = true;
                foreach (var c in Capabilities) c.OnPropertyChanged(nameof(CapabilityVM.CanSet));
            }
            ImportCapability = J.Str(energy, "cumulativeImportedCapability");
            ExportCapability = J.Str(energy, "cumulativeExportedCapability");
            BatteryTypes = J.Arr(energy, "batteries") is { Count: > 0 } batteries
                ? string.Join(", ", batteries.Select(b => b?.ToString()).Where(s => !string.IsNullOrEmpty(s)).GroupBy(s => s).Select(g => g.Count() > 1 ? $"{g.Count()}× {g.Key}" : g.Key))
                : null;

            var order = J.Arr(d, "capabilities")?.Select(c => c?.ToString()).OfType<string>().ToList() ?? [];
            ChargedCapability = IsHomeBattery ? J.Str(energy, "meterPowerImportedCapability") ?? (order.Contains("meter_power.charged") ? "meter_power.charged" : null) : null;
            DischargedCapability = IsHomeBattery ? J.Str(energy, "meterPowerExportedCapability") ?? (order.Contains("meter_power.discharged") ? "meter_power.discharged" : null) : null;
            ChargerMeterCapability = IsEvCharger ? J.Str(energy, "meterPowerImportedCapability") ?? (order.Contains("meter_power") ? "meter_power" : null) : null;
            var objs = J.Obj(d, "capabilitiesObj");
            if (objs != null)
            {
                foreach (var p in objs) if (!order.Contains(p.Key)) order.Add(p.Key);
                var seen = new HashSet<string>();
                var index = 0;
                foreach (var id in order)
                {
                    if (objs[id] is not JsonObject c) continue;
                    seen.Add(id);
                    if (!caps.TryGetValue(id, out var cap))
                    {
                        cap = new CapabilityVM(this, id);
                        caps[id] = cap;
                        Capabilities.Insert(Math.Min(index, Capabilities.Count), cap);
                        dirty = true;
                    }
                    dirty |= cap.Apply(c);
                    index++;
                }
                foreach (var gone in caps.Keys.Where(k => !seen.Contains(k)).ToList())
                {
                    Capabilities.Remove(caps[gone]);
                    caps.Remove(gone);
                    dirty = true;
                }
            }
        }
        finally { updating = false; }
        if (dirty) OnPropertyChanged(string.Empty);
    }

    static bool Regex(string name) => System.Text.RegularExpressions.Regex.IsMatch(name, @"\bp1\b|slimme meter|smart meter", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // Called by a capability after the user changed it
    public void Refresh()
    {
        if (!updating) OnPropertyChanged(string.Empty);
    }

    // What the toggle button on a tile does: the quick action chosen in Homey, otherwise the obvious one
    void Quick(object? source)
    {
        if (!Available) { DetailsCommand.Execute(source); return; }
        if (QuickCap is { } quick)
        {
            if (quick.Kind == CapKind.Button) quick.PressCommand.Execute(null);
            else quick.Send(quick.Value is not true);
            return;
        }
        if (HasOnOff) { IsOn = !IsOn; return; }
        if (HasLock) { Cap("locked")!.Send(!IsLocked); return; }
        if (Has("speaker_playing") && Cap("speaker_playing")!.Setable) { Cap("speaker_playing")!.Send(!IsPlaying); return; }
        if (HasCovering) { Cover(Number("windowcoverings_set") is > 0.5 ? "down" : "up"); return; }
        if (Capabilities.FirstOrDefault(c => c.Kind == CapKind.Button && !c.Id.StartsWith("speaker_", StringComparison.Ordinal)) is { } button) { button.PressCommand.Execute(null); return; }
        DetailsCommand.Execute(source);
    }

    void StepTarget(object? p)
    {
        if (TargetCap is not { } cap || !double.TryParse(p as string, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var delta)) return;
        var step = cap.Step is > 0 ? cap.Step.Value : 0.5;
        var next = Math.Round((cap.NumberValue + Math.Sign(delta) * step) / step) * step;
        cap.NumberValue = Math.Clamp(next, cap.Min ?? 4, cap.Max ?? 35);
    }

    void Cover(string? direction)
    {
        if (direction == null) return;
        if (CoverStateCap is { Setable: true } state && state.Options.Any(o => o.Id == direction)) { state.Send(direction); return; }
        if (CoverCap is { Setable: true } set && direction != "idle") set.Send(direction == "up" ? 1.0 : 0.0);
    }

    void Media(string? action)
    {
        switch (action)
        {
            case "play": if (Cap("speaker_playing") is { Setable: true } playing) playing.Send(!IsPlaying); break;
            case "next": Cap("speaker_next")?.PressCommand.Execute(null); break;
            case "prev": Cap("speaker_prev")?.PressCommand.Execute(null); break;
            case "mute": if (Cap("volume_mute") is { Setable: true } mute) mute.Send(mute.Value is not true); break;
        }
    }
}

// One camera picture of a device: Homey's id of the picture, the app's own name for it on the device
// (the same after the app restarts, unlike the picture's id) and its title, e.g. "Person detected"
public sealed record CameraImage(string ImageId, string Slot, string Title);
