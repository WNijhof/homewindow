using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Threading;

namespace HomeWindow.Core;

// Everything known about the active Homey. Polls the Web API (fast while a window is open) and
// keeps the view models in place, so bindings and scroll positions survive each update.
public sealed class HomeyStore : ObservableObject
{
    public static HomeyStore I { get; } = new();

    HomeyClient? client;
    CancellationTokenSource? loop;
    TaskCompletionSource kick = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly DispatcherTimer errorTimer;

    readonly Dictionary<string, DeviceVM> devices = [];
    readonly Dictionary<string, ZoneVM> zones = [];
    readonly Dictionary<string, FlowVM> flows = [];
    readonly Dictionary<string, FolderVM> folders = [];
    readonly Dictionary<string, MoodVM> moods = [];
    readonly Dictionary<string, VariableVM> variables = [];
    readonly Dictionary<string, UserVM> users = [];
    readonly Dictionary<string, AppVM> apps = [];
    readonly Dictionary<string, NotificationVM> notifications = [];
    DateTime? lastNotification;
    JsonNode? insightLogs;
    DateTime insightLogsAt;

    HomeyStore()
    {
        errorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        errorTimer.Tick += (_, _) => { errorTimer.Stop(); Error = null; };
        Theme.Changed += () => { foreach (var d in Devices) d.Refresh(); };
        ShowHiddenCamerasCommand = new RelayCommand(ShowHiddenCameras);
    }

    public ObservableCollection<DeviceVM> Devices { get; } = [];
    public ObservableCollection<ZoneVM> Zones { get; } = [];
    public ObservableCollection<FlowVM> Flows { get; } = [];
    public ObservableCollection<FolderVM> Folders { get; } = [];
    public ObservableCollection<MoodVM> Moods { get; } = [];
    // Camera pictures, only looked up while a window is open
    public ObservableCollection<CameraVM> Cameras { get; } = [];
    readonly Dictionary<string, CameraVM> cameras = [];
    // The camera pictures the user hid on the Overview, so the Overview can offer to show them again
    int hiddenCameraCount;
    public int HiddenCameraCount { get => hiddenCameraCount; private set { if (Set(ref hiddenCameraCount, value)) OnPropertyChanged(nameof(HasCameraSection)); } }
    public bool HasCameraSection => Cameras.Count > 0 || HiddenCameraCount > 0;
    public bool CamerasExpanded
    {
        get => !App.Settings.CamerasCollapsed;
        set
        {
            if (App.Settings.CamerasCollapsed != !value) { App.Settings.CamerasCollapsed = !value; App.Settings.Save(); }
            OnPropertyChanged();
        }
    }
    public bool OnlyStartableFlows
    {
        get => App.Settings.OnlyStartableFlows;
        set
        {
            if (App.Settings.OnlyStartableFlows == value) return;
            App.Settings.OnlyStartableFlows = value;
            App.Settings.Save();
            OnPropertyChanged();
            RebuildFlowGroups();
        }
    }
    public RelayCommand ShowHiddenCamerasCommand { get; }
    bool camerasRequested;
    public ObservableCollection<VariableVM> Variables { get; } = [];
    public ObservableCollection<UserVM> Users { get; } = [];
    public ObservableCollection<AppVM> Apps { get; } = [];
    public ObservableCollection<NotificationVM> Notifications { get; } = [];
    public ObservableCollection<DeviceVM> FavoriteDevices { get; } = [];
    public ObservableCollection<FlowVM> FavoriteFlows { get; } = [];
    public ObservableCollection<FlowGroup> FlowGroups { get; } = [];
    public ObservableCollection<DeviceVM> BatteryDevices { get; } = [];
    public WeatherVM Weather { get; } = new();
    public EnergyVM Energy { get; } = new();
    public SystemVM System { get; } = new();

    // Fired when devices are added, removed, renamed or moved, so lists regroup
    public event Action? DevicesChanged;
    public event Action<NotificationVM>? NewNotification;
    // An alarm of a device that went on since the last poll; not for devices seen for the first time
    public event Action<DeviceVM, CapabilityVM>? AlarmStarted;

    public HomeyConfig? Config { get; private set; }

    string status = "offline";
    // offline, connecting, local, cloud, error
    public string Status { get => status; private set { if (Set(ref status, value)) OnPropertyChanged(nameof(IsConnected)); } }
    string statusText = "";
    public string StatusText { get => statusText; private set => Set(ref statusText, value); }
    public bool IsConnected => Status is "local" or "cloud";

    string homeyName = "Homey";
    public string HomeyName { get => homeyName; private set => Set(ref homeyName, value); }

    string? error;
    public string? Error { get => error; private set => Set(ref error, value); }

    // Messages about parts the API key may not see, per feature
    readonly Dictionary<string, string> featureErrors = [];
    public string? FeatureError(string feature) => featureErrors.GetValueOrDefault(feature);
    public string? FlowsError => FeatureError("flows");
    public string? MoodsError => FeatureError("moods");
    public string? VariablesError => FeatureError("variables");
    public string? NotificationsError => FeatureError("notifications");
    public string? EnergyError => FeatureError("energy");
    public string? SystemError => FeatureError("system");
    public string? AppsError => FeatureError("apps");

    int visibleWindows;
    public bool EnergyPageVisible { get; set; }
    public bool SystemPageVisible { get; set; }
    public bool EnergyReportRequested { get; set; }

    // A window that opens shows the camera pictures as they are now, not as they were when it last closed
    public void WindowShown() { visibleWindows++; camerasRequested = true; Kick(); }
    public void WindowHidden() => visibleWindows = Math.Max(0, visibleWindows - 1);

    public void Kick() => kick.TrySetResult();

    public void ShowError(string message)
    {
        Error = message;
        errorTimer.Stop();
        errorTimer.Start();
    }

    public void Start(HomeyConfig? config)
    {
        loop?.Cancel();
        Clear();
        Config = config;
        if (config == null)
        {
            Status = "offline";
            StatusText = Loc.T("Nog geen Homey ingesteld");
            HomeyName = "HomeWindow";
            return;
        }
        HomeyName = config.Name;
        client = new HomeyClient(config);
        client.CredentialsChanged += () => App.Current.Dispatcher.BeginInvoke(() => App.Settings.Save());
        loop = new CancellationTokenSource();
        _ = RunAsync(client, loop.Token);
    }

    public void Stop() => loop?.Cancel();

    void Clear()
    {
        foreach (var d in new System.Collections.IDictionary[] { devices, zones, flows, folders, moods, variables, users, apps, notifications }) d.Clear();
        Devices.Clear(); Zones.Clear(); Flows.Clear(); Folders.Clear(); Moods.Clear(); Cameras.Clear(); cameras.Clear(); Variables.Clear();
        Users.Clear(); Apps.Clear(); Notifications.Clear(); FavoriteDevices.Clear(); FavoriteFlows.Clear();
        FlowGroups.Clear(); BatteryDevices.Clear(); Energy.Consumers.Clear(); Energy.Days.Clear(); Energy.TodayDevices.Clear();
        Energy.ReportLoaded = false;
        Theme.SetMood(null);
        featureErrors.Clear();
        lastNotification = null;
        insightLogs = null;
        DevicesChanged?.Invoke();
    }

    async Task RunAsync(HomeyClient c, CancellationToken ct)
    {
        DateTime slow = DateTime.MinValue, mid = DateTime.MinValue, weather = DateTime.MinValue, system = DateTime.MinValue,
            report = DateTime.MinValue, localProbe = DateTime.MinValue;
        var backoff = 2;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (c.BaseUrl == null)
                {
                    Status = "connecting";
                    StatusText = Loc.T("Verbinden…");
                    await c.ConnectAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    App.Settings.Save();
                    SetConnected(c);
                    backoff = 2;
                    slow = mid = weather = system = DateTime.MinValue;
                    localProbe = DateTime.UtcNow;
                    // A Homey account may not read the name; then the one from the settings stays
                    if (!c.Config.UsesAccount)
                        await Feature("name", async () => HomeyName = (await c.GetAsync("/api/manager/system/name", ct))?.GetValue<string>() ?? HomeyName);
                }

                var now = DateTime.UtcNow;
                if (now - slow > TimeSpan.FromMinutes(2))
                {
                    await LoadZones(c, ct);
                    await Feature("flows", () => LoadFlows(c, ct));
                    await Feature("moods", () => LoadMoods(c, ct));
                    slow = now;
                }

                await LoadDevices(c, ct);
                Weather.SetDevice(WeatherFromDevices(), App.Settings.FlyoutWeather
                    || App.Settings.TaskbarEnergy && App.Settings.TaskbarItems.Contains("weather"));
                await Feature("favorites", () => TakeOverFavoritesOnce(c, ct));

                if (now - mid > TimeSpan.FromSeconds(30))
                {
                    await Feature("notifications", () => LoadNotifications(c, ct));
                    await Feature("variables", () => LoadVariables(c, ct));
                    await Feature("users", () => LoadUsers(c, ct));
                    await Feature("energy", () => LoadEnergyLive(c, ct));
                    if (visibleWindows > 0) await LoadCameras(c, ct);
                    mid = now;
                }
                if (camerasRequested && visibleWindows > 0)
                {
                    camerasRequested = false;
                    await LoadCameras(c, ct);
                }
                if (now - weather > TimeSpan.FromMinutes(10))
                {
                    await Feature("weather", () => LoadWeather(c, ct));
                    Weather.MarkLoaded();
                    weather = now;
                }
                if (SystemPageVisible && now - system > TimeSpan.FromSeconds(10))
                {
                    await Feature("system", () => LoadSystem(c, ct));
                    await Feature("apps", () => LoadApps(c, ct));
                    system = now;
                }
                if ((EnergyPageVisible && now - report > TimeSpan.FromMinutes(5)) || EnergyReportRequested)
                {
                    EnergyReportRequested = false;
                    await Feature("energy", () => LoadEnergyReport(c, ct));
                    report = now;
                }

                // On the cloud, check now and then whether the local address works again
                if (c.IsCloud && c.Config.Mode == "auto" && now - localProbe > TimeSpan.FromMinutes(2))
                {
                    localProbe = now;
                    if (await c.TryLocalAsync(ct)) SetConnected(c);
                }

                await Wait(visibleWindows > 0 ? 2500 : 15000, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (HomeyOfflineException e)
            {
                c.Disconnect();
                Status = "offline";
                StatusText = e.Message;
                await Wait(backoff * 1000, ct, kickable: true);
                backoff = Math.Min(backoff * 2, 30);
            }
            catch (HomeyApiException e) when (e.Status == 401)
            {
                c.Disconnect();
                Status = "error";
                StatusText = c.Config.UsesAccount ? e.Message : Loc.T("De API-key is ongeldig of ingetrokken");
                await Wait(30000, ct, kickable: true);
            }
            catch (HomeyApiException e) when (e.Status == 403)
            {
                c.Disconnect();
                Status = "error";
                StatusText = Loc.T(c.Config.UsesAccount ? "Dit Homey-account mag de apparaten niet bekijken" : "De API-key mag de apparaten niet bekijken");
                await Wait(30000, ct, kickable: true);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                ShowError(e.Message);
                await Wait(5000, ct);
            }
        }
    }

    void SetConnected(HomeyClient c)
    {
        Status = c.IsCloud ? "cloud" : "local";
        StatusText = Loc.T(c.Config.Mode == "demo" ? "Demomodus" : c.IsCloud ? "Verbonden via de cloud" : "Lokaal verbonden");
    }

    async Task Wait(int ms, CancellationToken ct, bool kickable = true)
    {
        if (kick.Task.IsCompleted)
        {
            // Someone asked for fresh data while this poll ran
            kick = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (kickable) return;
        }
        var delay = Task.Delay(ms, ct);
        await Task.WhenAny(delay, kickable ? kick.Task : delay);
        ct.ThrowIfCancellationRequested();
    }

    // Runs a part that may be missing (an older Homey) or not allowed (the API key's rights)
    async Task Feature(string name, Func<Task> load)
    {
        try
        {
            await load();
            if (featureErrors.Remove(name)) OnPropertyChanged(string.Empty);
        }
        catch (HomeyApiException e) when (e.Status is 401 or 403 or 404)
        {
            featureErrors[name] = e.Status == 404
                ? Loc.T("Deze Homey ondersteunt dit niet")
                : NoRights();
            OnPropertyChanged(string.Empty);
        }
    }

    // Signed in with a Homey account, HomeWindow gets the rights Athom allows a third-party client, which do not
    // cover everything (the system, updates, deleting notifications); more rights cannot be given there
    string NoRights() => Loc.T(Config?.UsesAccount == true
        ? "Niet beschikbaar bij inloggen met een Homey-account. Gebruik een API-key als je Homey die kan maken."
        : "Geen toegang. Geef de API-key meer rechten in my.homey.app.");

    // ---- Loading ----

    async Task LoadZones(HomeyClient c, CancellationToken ct)
    {
        var node = await c.GetAsync("/api/manager/zones/zone", ct);
        ct.ThrowIfCancellationRequested();
        var all = J.Items(node).Select(z => (id: J.Str(z, "id"), name: J.Str(z, "name"), parent: J.Str(z, "parent"))).Where(z => z.id != null).ToList();
        var ordered = new List<(string id, string name, string? parent, int depth)>();
        void Walk(string? parent, int depth)
        {
            foreach (var z in all.Where(z => z.parent == parent).OrderBy(z => z.name, StringComparer.CurrentCultureIgnoreCase))
            {
                ordered.Add((z.id!, z.name ?? "", z.parent, depth));
                Walk(z.id, depth + 1);
            }
        }
        Walk(null, 0);
        // Zones whose parent is missing still show up
        foreach (var z in all.Where(z => !ordered.Any(o => o.id == z.id))) ordered.Add((z.id!, z.name ?? "", z.parent, 0));

        // Unchanged zones (the usual case every two minutes) leave the lists alone
        if (Zones.Select(z => (z.Id, z.Name, z.ParentId, z.Depth)).SequenceEqual(ordered.Select(z => (z.id, z.name, z.parent, z.depth)))) return;

        Zones.Clear();
        zones.Clear();
        var order = 0;
        foreach (var z in ordered)
        {
            var vm = new ZoneVM(z.id) { Name = z.name, ParentId = z.parent, Depth = z.depth, Order = order++ };
            zones[z.id] = vm;
            Zones.Add(vm);
        }
        foreach (var d in Devices) d.ZoneName = ZoneName(d.ZoneId);
        foreach (var m in Moods) m.ZoneName = ZoneName(m.ZoneId);
        DevicesChanged?.Invoke();
    }

    public string ZoneName(string? id) => id != null && zones.TryGetValue(id, out var z) ? z.Name : "";
    public ZoneVM? Zone(string? id) => id != null ? zones.GetValueOrDefault(id) : null;

    async Task LoadDevices(HomeyClient c, CancellationToken ct)
    {
        var node = await c.GetAsync("/api/manager/devices/device", ct);
        ct.ThrowIfCancellationRequested();
        var seen = new HashSet<string>();
        var membership = false;
        var cfg = Config!;
        var started = new List<(DeviceVM device, string capability)>();
        foreach (var d in J.Items(node))
        {
            if (J.Str(d, "id") is not { } id) continue;
            seen.Add(id);
            IReadOnlySet<string>? alarmsBefore = null;
            if (devices.TryGetValue(id, out var vm)) alarmsBefore = vm.ActiveAlarms;
            else
            {
                vm = new DeviceVM(id)
                {
                    IsFavorite = cfg.FavoriteDevices.Contains(id),
                    CustomGlyph = cfg.CustomIcons.GetValueOrDefault(id),
                    TileDetails = cfg.TileDetails.GetValueOrDefault(id),
                };
                devices[id] = vm;
                Devices.Add(vm);
                membership = true;
            }
            var (zone, name) = (vm.ZoneId, vm.Name);
            vm.Update(d);
            vm.ZoneName = ZoneName(vm.ZoneId);
            membership |= zone != vm.ZoneId || name != vm.Name;
            if (alarmsBefore != null) started.AddRange(Alarms.Started(alarmsBefore, vm.ActiveAlarms).Select(a => (vm, a)));
        }
        foreach (var gone in devices.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            Devices.Remove(devices[gone]);
            devices.Remove(gone);
            membership = true;
        }

        if (membership)
        {
            RebuildFavorites();
            DevicesChanged?.Invoke();
        }
        RebuildBatteries();
        ComputeLiveEnergy(null);
        foreach (var (device, capability) in started)
            if (device.Cap(capability) is { } cap) AlarmStarted?.Invoke(device, cap);
        LoadNewDeviceIcons(c);
    }

    // ---- Device icons from Homey ----

    // Each icon file once: from memory, from the disk when fetched before, otherwise from Homey (or Athom's icon library)
    static readonly Dictionary<string, ImageSource?> deviceIcons = [];
    static string IconFolder => Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "icons");

    void LoadNewDeviceIcons(HomeyClient c)
    {
        if (!App.Settings.HomeyIcons) return;
        var list = Devices.Where(d => !d.IconRequested && d.IconUrls.Count > 0).ToList();
        if (list.Count > 0) _ = LoadDeviceIcons(c, list);
    }

    // W or kW chosen in the settings
    public void PowerUnitChanged()
    {
        foreach (var d in Devices)
        {
            foreach (var cap in d.Capabilities.Where(c => c.Units == "W")) cap.Refresh();
            d.Refresh();
        }
        ComputeLiveEnergy(null);
    }

    // Switched on or off in the settings
    public void HomeyIconsChanged()
    {
        foreach (var d in Devices) d.IconSettingChanged();
        if (client is { BaseUrl: not null } c) LoadNewDeviceIcons(c);
    }

    // One after the other, so Homey is not flooded
    async Task LoadDeviceIcons(HomeyClient c, List<DeviceVM> list)
    {
        // Claimed up front, so the next poll does not start on the same devices while this one runs
        foreach (var d in list) d.IconRequested = true;
        // A relative address belongs to this Homey; the same path on another Homey can be another icon
        var homey = Config?.Id ?? "";
        for (var i = 0; i < list.Count; i++)
        {
            foreach (var url in list[i].IconUrls)
            {
                var key = url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : homey + url;
                if (!deviceIcons.TryGetValue(key, out var image))
                {
                    var file = Path.Combine(IconFolder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key))) + ".icon");
                    // The demo home leaves nothing on the disk
                    try { if (!c.IsDemo && File.Exists(file)) image = Icons.FromFile(await File.ReadAllBytesAsync(file)); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    if (image == null)
                    {
                        byte[]? data;
                        try { data = await c.GetBytesAsync(url); }
                        catch (HomeyOfflineException)
                        {
                            // Gone offline: the rest get another try after reconnecting
                            for (var j = i; j < list.Count; j++) list[j].IconRequested = false;
                            return;
                        }
                        image = data is { Length: > 0 } ? Icons.FromFile(data) : null;
                        if (image != null && !c.IsDemo)
                        {
                            try
                            {
                                Directory.CreateDirectory(IconFolder);
                                await File.WriteAllBytesAsync(file, data!);
                            }
                            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                        }
                    }
                    deviceIcons[key] = image;
                }
                if (image != null)
                {
                    list[i].HomeyIcon = image;
                    break;
                }
            }
        }
    }

    // A new HomeWindow starts with the favourites of the Homey app, so the panel is not empty. Only once, and only
    // while there are none of its own; after that the user decides.
    async Task TakeOverFavoritesOnce(HomeyClient c, CancellationToken ct)
    {
        var cfg = Config;
        if (cfg == null || cfg.FavoritesChecked || devices.Count == 0) return;
        cfg.FavoritesChecked = true;
        App.Settings.Save();
        if (cfg.FavoriteDevices.Count > 0 || cfg.FavoriteFlows.Count > 0) return;
        await TakeOverFavorites(c, ct);
    }

    async Task<(int devices, int flows)> TakeOverFavorites(HomeyClient c, CancellationToken ct)
    {
        var cfg = Config!;
        var (favDevices, favFlows) = Favorites.FromHomey(await c.GetAsync("/api/manager/users/user/me", ct));
        var addedDevices = Favorites.Merge(cfg.FavoriteDevices, favDevices, devices.ContainsKey);
        var addedFlows = Favorites.Merge(cfg.FavoriteFlows, favFlows, flows.ContainsKey);
        foreach (var id in addedDevices) devices[id].IsFavorite = true;
        foreach (var id in addedFlows) flows[id].IsFavorite = true;
        if (addedDevices.Count + addedFlows.Count > 0)
        {
            App.Settings.Save();
            RebuildFavorites();
        }
        return (addedDevices.Count, addedFlows.Count);
    }

    // The button: adds what is in the Homey app and not yet here; nothing is removed. Null when it failed.
    public async Task<(int devices, int flows)?> ImportHomeyFavoritesAsync()
    {
        (int, int)? result = null;
        await Act(async c => result = await TakeOverFavorites(c, CancellationToken.None));
        return result;
    }

    void RebuildFavorites()
    {
        var cfg = Config;
        if (cfg == null) return;
        Sync(FavoriteDevices, cfg.FavoriteDevices.Select(id => devices.GetValueOrDefault(id)).OfType<DeviceVM>().ToList());
        Sync(FavoriteFlows, cfg.FavoriteFlows.Select(id => flows.GetValueOrDefault(id)).OfType<FlowVM>().ToList());
    }

    public int LowBatteryCount => BatteryDevices.Count(d => d.BatteryLow);
    public string LowBatteryText => Loc.F(LowBatteryCount == 1 ? "{0} batterij bijna leeg" : "{0} batterijen bijna leeg", LowBatteryCount);

    int shownLowBatteries;

    void RebuildBatteries()
    {
        Sync(BatteryDevices, Devices.Where(d => d.HasBattery).OrderBy(d => d.BatteryLevel ?? (d.BatteryAlarm ? 5 : 101)).ThenBy(d => d.Name).ToList());
        if (shownLowBatteries != LowBatteryCount)
        {
            shownLowBatteries = LowBatteryCount;
            OnPropertyChanged(nameof(LowBatteryCount));
            OnPropertyChanged(nameof(LowBatteryText));
        }
    }

    // Replaces the contents only when they differ, so lists do not flicker on every poll
    static void Sync<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
    {
        if (target.SequenceEqual(items)) return;
        target.Clear();
        foreach (var item in items) target.Add(item);
    }

    async Task LoadFlows(HomeyClient c, CancellationToken ct)
    {
        var folderNode = await c.GetAsync("/api/manager/flow/flowfolder", ct);
        var flowNode = await c.GetAsync("/api/manager/flow/flow", ct);
        JsonNode? advancedNode = null;
        try { advancedNode = await c.GetAsync("/api/manager/flow/advancedflow", ct); }
        catch (HomeyApiException e) when (e.Status is 403 or 404) { }
        ct.ThrowIfCancellationRequested();

        var all = J.Items(folderNode).Select(f => (id: J.Str(f, "id"), name: J.Str(f, "name"), parent: J.Str(f, "parent"))).Where(f => f.id != null).ToList();
        Folders.Clear();
        folders.Clear();
        void Walk(string? parent, int depth)
        {
            foreach (var f in all.Where(f => f.parent == parent).OrderBy(f => f.name, StringComparer.CurrentCultureIgnoreCase))
            {
                var vm = new FolderVM(f.id!) { Name = f.name ?? "", ParentId = f.parent, Depth = depth };
                folders[vm.Id] = vm;
                Folders.Add(vm);
                Walk(f.id, depth + 1);
            }
        }
        Walk(null, 0);
        foreach (var f in all.Where(f => !folders.ContainsKey(f.id!)))
        {
            var vm = new FolderVM(f.id!) { Name = f.name ?? "" };
            folders[vm.Id] = vm;
            Folders.Add(vm);
        }

        var seen = new HashSet<string>();
        var changed = false;
        void Take(JsonNode? node, bool advanced)
        {
            foreach (var f in J.Items(node))
            {
                if (J.Str(f, "id") is not { } id) continue;
                seen.Add(id);
                if (!flows.TryGetValue(id, out var vm))
                {
                    vm = new FlowVM(id, advanced) { IsFavorite = Config!.FavoriteFlows.Contains(id) };
                    flows[id] = vm;
                    Flows.Add(vm);
                    changed = true;
                }
                changed |= vm.Update(f);
                vm.FolderName = vm.FolderId != null && folders.TryGetValue(vm.FolderId, out var folder) ? folder.Name : "";
            }
        }
        Take(flowNode, false);
        Take(advancedNode, true);
        foreach (var gone in flows.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            Flows.Remove(flows[gone]);
            flows.Remove(gone);
            changed = true;
        }
        if (changed || FlowGroups.Count == 0)
        {
            var sorted = Flows.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Sync(Flows, sorted);
            RebuildFlowGroups();
            RebuildFavorites();
        }
    }

    void RebuildFlowGroups()
    {
        var collapsed = Config?.CollapsedFolders ?? [];
        void Persist(FlowGroup g)
        {
            if (Config == null) return;
            if (g.IsExpanded) Config.CollapsedFolders.Remove(g.Key);
            else if (!Config.CollapsedFolders.Contains(g.Key)) Config.CollapsedFolders.Add(g.Key);
            App.Settings.Save();
        }
        var shown = App.Settings.OnlyStartableFlows ? Flows.Where(f => f.Startable).ToList() : Flows.ToList();
        var groups = new List<FlowGroup>();
        foreach (var folder in Folders)
        {
            var items = shown.Where(f => f.FolderId == folder.Id).ToList();
            if (items.Count == 0) continue;
            var title = folder.Depth > 0 ? string.Join(" › ", Ancestors(folder).Select(a => a.Name)) : folder.Name;
            groups.Add(new FlowGroup(folder.Id, title, items, !collapsed.Contains(folder.Id), Persist));
        }
        var loose = shown.Where(f => f.FolderId == null || !folders.ContainsKey(f.FolderId)).ToList();
        if (loose.Count > 0) groups.Add(new FlowGroup("", Loc.T("Zonder map"), loose, !collapsed.Contains(""), Persist));
        FlowGroups.Clear();
        foreach (var g in groups) FlowGroups.Add(g);
    }

    IEnumerable<FolderVM> Ancestors(FolderVM folder)
    {
        var chain = new List<FolderVM>();
        for (var f = folder; f != null; f = f.ParentId != null ? folders.GetValueOrDefault(f.ParentId) : null)
        {
            chain.Insert(0, f);
            if (chain.Count > 10) break;
        }
        return chain;
    }

    // The pictures apps such as Eufy, Reolink and Ring give Homey for a camera device. A device lists the ids of its
    // camera pictures; the picture itself belongs to the app. An older Homey, or a key without the right, simply has
    // none: this never shows an error, and the Overview then has no cameras section.
    async Task LoadCameras(HomeyClient c, CancellationToken ct)
    {
        var owners = new Dictionary<string, (DeviceVM device, CameraImage picture)>();
        var hidden = Config?.HiddenCameras ?? [];
        var hiddenCount = 0;
        foreach (var d in Devices)
            foreach (var picture in d.CameraImages)
            {
                if (hidden.Contains(CameraVM.KeyOf(d.Id, picture.Slot)) || d.AppId is { } app && hidden.Contains(CameraVM.AppKeyOf(app))) hiddenCount++;
                else owners.TryAdd(picture.ImageId, (d, picture));
            }
        HiddenCameraCount = hiddenCount;
        if (owners.Count == 0) { SyncCameras([]); return; }
        JsonNode? node;
        try { node = await c.GetAsync("/api/manager/images/image", ct); }
        catch (HomeyApiException) { return; }
        ct.ThrowIfCancellationRequested();
        var list = new List<CameraVM>();
        foreach (var img in J.Items(node))
        {
            if (J.Str(img, "id") is not { } id || J.Str(img, "url") is not { } url || !owners.TryGetValue(id, out var owner)) continue;
            var (device, picture) = owner;
            var deviceId = device.Id;
            if (!cameras.TryGetValue(id, out var vm)) cameras[id] = vm = new CameraVM(id);
            vm.Key = CameraVM.KeyOf(deviceId, picture.Slot);
            vm.AppKey = device.AppId is { } appId ? CameraVM.AppKeyOf(appId) : "";
            // A camera with more than one picture (Eufy: event and person) says which one this is
            vm.Name = device.CameraImages.Count > 1 && picture.Title.Length > 0 ? $"{device.Name} · {picture.Title}" : device.Name;
            vm.ZoneName = ZoneName(device.ZoneId);
            vm.DeviceId = deviceId;
            var updated = J.Str(img, "lastUpdated") ?? "";
            // Homey's time only changes when the app stores a new picture. Apps that take a snapshot when the picture
            // is asked for leave it as it is, so the picture is asked for again once it is a minute old.
            if (vm.Image == null || vm.Url != url || vm.Updated != updated || DateTime.UtcNow - vm.FetchedAt >= CameraVM.MaxAge)
            {
                byte[]? data = null;
                try { data = await c.GetBytesAsync(url, ct, 8_000_000); }
                catch (HomeyOfflineException) { return; }
                vm.FetchedAt = DateTime.UtcNow;
                // The same picture again keeps the time it first came in
                if (data is { Length: > 0 } && CameraVM.HashOf(data) is var hash && !hash.SequenceEqual(vm.Hash) && Icons.FromFile(data) is { } image)
                {
                    vm.Image = image;
                    vm.Hash = hash;
                    vm.TimeText = DateTime.Now.ToString("t", Loc.Culture);
                }
            }
            vm.Url = url;
            vm.Updated = updated;
            if (vm.Image != null) list.Add(vm);
        }
        SyncCameras(list.OrderBy(v => v.ZoneName).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    void SyncCameras(List<CameraVM> list)
    {
        Sync(Cameras, list);
        OnPropertyChanged(nameof(HasCameraSection));
    }

    // Right-click on a camera picture on the Overview: leave it off, e.g. the second picture of a camera, or every
    // picture of its app (a weather app's maps are no camera)
    public void HideCamera(CameraVM camera, bool wholeApp = false)
    {
        var key = wholeApp ? camera.AppKey : camera.Key;
        if (Config == null || key.Length == 0) return;
        if (!Config.HiddenCameras.Contains(key)) Config.HiddenCameras.Add(key);
        App.Settings.Save();
        var gone = wholeApp ? Cameras.Where(c => c.AppKey == key).ToList() : [camera];
        foreach (var c in gone) Cameras.Remove(c);
        HiddenCameraCount += gone.Count;
        OnPropertyChanged(nameof(HasCameraSection));
    }

    // Right-click on a consumer on the Energy page: leave it off both lists and the taskbar widget
    public void HideConsumer(string deviceId)
    {
        if (Config == null || deviceId.Length == 0) return;
        if (!Config.HiddenConsumers.Contains(deviceId)) Config.HiddenConsumers.Add(deviceId);
        App.Settings.Save();
        foreach (var list in new[] { Energy.Consumers, Energy.TodayDevices })
            foreach (var x in list.Where(x => x.DeviceId == deviceId).ToList()) list.Remove(x);
        Energy.HiddenConsumerCount = Config.HiddenConsumers.Count;
        Energy.Changed();
    }

    public void ShowHiddenConsumers()
    {
        if (Config == null) return;
        Config.HiddenConsumers.Clear();
        App.Settings.Save();
        Energy.HiddenConsumerCount = 0;
        Energy.Changed();
        EnergyReportRequested = true;
        Kick();
    }

    public void ShowHiddenCameras()
    {
        if (Config == null) return;
        Config.HiddenCameras.Clear();
        App.Settings.Save();
        // Pictures seen before come back at once; the next load brings any new ones and newer pictures
        var known = cameras.Values.Where(v => v.Image != null && v.Key.Length > 0).Union(Cameras).ToList();
        SyncCameras(known.OrderBy(v => v.ZoneName).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
        HiddenCameraCount = 0;
        RefreshCameras(known);
    }

    // Asks for these pictures again at once, e.g. one shown large
    public void RefreshCameras(IEnumerable<CameraVM> list)
    {
        foreach (var c in list) c.FetchedAt = DateTime.MinValue;
        camerasRequested = true;
        Kick();
    }

    async Task LoadMoods(HomeyClient c, CancellationToken ct)
    {
        var node = await c.GetAsync("/api/manager/moods/mood", ct);
        ct.ThrowIfCancellationRequested();
        var list = new List<MoodVM>();
        foreach (var m in J.Items(node))
        {
            if (J.Str(m, "id") is not { } id) continue;
            if (!moods.TryGetValue(id, out var vm)) moods[id] = vm = new MoodVM(id);
            vm.Name = J.Str(m, "name") ?? id;
            vm.ZoneId = J.Str(m, "zone");
            vm.ZoneName = ZoneName(vm.ZoneId);
            list.Add(vm);
        }
        Sync(Moods, list.OrderBy(m => Zone(m.ZoneId)?.Order ?? int.MaxValue).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    async Task LoadVariables(HomeyClient c, CancellationToken ct)
    {
        var node = await c.GetAsync("/api/manager/logic/variable", ct);
        ct.ThrowIfCancellationRequested();
        var list = new List<VariableVM>();
        foreach (var v in J.Items(node))
        {
            if (J.Str(v, "id") is not { } id) continue;
            if (!variables.TryGetValue(id, out var vm)) variables[id] = vm = new VariableVM(id);
            vm.Update(v);
            list.Add(vm);
        }
        Sync(Variables, list.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    async Task LoadUsers(HomeyClient c, CancellationToken ct)
    {
        var node = await c.GetAsync("/api/manager/users/user", ct);
        ct.ThrowIfCancellationRequested();
        var list = new List<UserVM>();
        foreach (var u in J.Items(node))
        {
            if (J.Str(u, "id") is not { } id) continue;
            if (J.Str(u, "role") == "guest" && J.Bool(u, "present") != true) continue;
            if (!users.TryGetValue(id, out var vm)) users[id] = vm = new UserVM(id);
            vm.Name = J.Str(u, "name") ?? "?";
            vm.Present = J.Bool(u, "present") == true;
            vm.Asleep = J.Bool(u, "asleep") == true;
            list.Add(vm);
        }
        Sync(Users, list.OrderBy(u => u.Name).ToList());
    }

    async Task LoadNotifications(HomeyClient c, CancellationToken ct)
    {
        var node = await c.GetAsync("/api/manager/notifications/notification", ct);
        ct.ThrowIfCancellationRequested();
        var list = new List<NotificationVM>();
        foreach (var n in J.Items(node))
        {
            if (J.Str(n, "id") is not { } id) continue;
            if (!notifications.TryGetValue(id, out var vm))
            {
                vm = new NotificationVM(id)
                {
                    Text = Clean(J.Str(n, "excerpt") ?? ""),
                    Owner = J.Str(n, "ownerName") ?? Owner(J.Str(n, "ownerUri")),
                    Date = J.Date(n, "dateCreated") ?? DateTime.Now,
                };
                notifications[id] = vm;
            }
            list.Add(vm);
        }
        list = list.OrderByDescending(n => n.Date).Take(300).ToList();
        var newest = list.FirstOrDefault()?.Date;
        if (lastNotification != null)
            foreach (var n in list.Where(n => n.Date > lastNotification).Reverse()) NewNotification?.Invoke(n);
        if (newest != null && (lastNotification == null || newest > lastNotification)) lastNotification = newest;
        lastNotification ??= DateTime.Now;
        Sync(Notifications, list);
    }

    // Homey marks names in a notification with **
    static string Clean(string s) => s.Replace("**", "").Trim();

    static string Owner(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return "Homey";
        var last = uri.Split(':').Last();
        return last switch { "flow" => "Flow", "energy" => Loc.T("Energie"), "updates" => "Updates", "apps" => "Apps", _ => last };
    }

    // The weather from devices: temperature, condition and humidity from a weather device (the first by name that
    // measures the temperature and also rain or wind, so not a sensor indoors), its feels-like temperature, and rain
    // and wind, each from the first device that measures it. A sub-capability such as measure_rain.next_1_hour keeps
    // the title its app gave it, with its chance when the app gives one (yr.no: measure_rain_next_1_hour in %); a
    // second one drops the word rain ("Next 6 hours"). Wind comes with its direction and gusts. Some apps number their
    // own capabilities (measure_wind_strength1). Rain shows one decimal, wind none.
    DeviceWeather? WeatherFromDevices()
    {
        var devices = Devices.Where(d => d.Available).OrderBy(d => d.Name).ToList();
        var station = devices.FirstOrDefault(d => Number(d, "measure_temperature") != null
            && d.Capabilities.Any(k => Measures(k, "measure_rain") || Measures(k, "measure_wind_strength")));
        var ci = Loc.Culture;
        var feels = station?.Capabilities.FirstOrDefault(k => Measures(k, "measure_temperature") && k.Id.Contains("feel", StringComparison.OrdinalIgnoreCase))?.Value as double?;
        var rain = new List<string>();
        var rainDevice = devices.FirstOrDefault(d => d.Capabilities.Any(k => Measures(k, "measure_rain")));
        foreach (var k in rainDevice?.Capabilities.Where(k => Measures(k, "measure_rain")).Take(2) ?? [])
        {
            var chance = k.Id.Contains('.') ? rainDevice!.Cap("measure_rain_" + k.Id[(k.Id.IndexOf('.') + 1)..]) : null;
            var title = !k.Id.Contains('.') ? Loc.T("Regen") : rain.Count == 0 ? k.Title : WithoutRain(k.Title);
            rain.Add(title + " " + Amount((double)k.Value!, "0.0", k.Units)
                + (chance is { Value: double p, Units: "%" } ? $" ({p.ToString("0", ci)} %)" : ""));
        }
        string? windText = null;
        var windDevice = devices.FirstOrDefault(d => d.Capabilities.Any(k => Measures(k, "measure_wind_strength")));
        if (windDevice?.Capabilities.First(k => Measures(k, "measure_wind_strength")) is { } wind)
        {
            var gust = windDevice.Capabilities.FirstOrDefault(k => Measures(k, "measure_gust_strength"));
            var direction = Direction(windDevice);
            windText = (wind.Id.Contains('.') ? wind.Title : Loc.T("Wind"))
                + (direction != null ? " " + direction : "") + " " + Amount((double)wind.Value!, "0", wind.Units)
                + (gust != null ? " (" + Loc.F("stoten {0}", Amount((double)gust.Value!, "0", gust.Units)) + ")" : "");
        }
        if (station == null && rain.Count == 0 && windText == null) return null;
        var state = new[] { "conditioncode_text", "weatherCondition", "weather_description", "conditioncode", "description" }
            .Select(id => station?.Cap(id)?.Value as string).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        return new DeviceWeather(station == null ? null : Number(station, "measure_temperature"), state,
            station == null ? null : Number(station, "measure_humidity"), rain, windText) { FeelsLike = feels };

        string Amount(double v, string format, string? units) => v.ToString(format, ci) + (string.IsNullOrEmpty(units) ? "" : " " + units);
        // "Rain next 6 hours" behind the rain of the next hour
        static string WithoutRain(string title)
        {
            foreach (var word in new[] { "Rain", "Regen" })
                if (title.Length > word.Length + 1 && title.StartsWith(word + " ", StringComparison.OrdinalIgnoreCase))
                    return char.ToUpper(title[word.Length + 1], Loc.Culture) + title[(word.Length + 2)..];
            return title;
        }

        // The capability itself, a sub-capability (prefix.x) or one the app numbered (prefix1)
        static bool Measures(CapabilityVM k, string prefix) =>
            k.Value is double && k.Id.StartsWith(prefix, StringComparison.Ordinal)
            && (k.Id.Length == prefix.Length || k.Id[prefix.Length] == '.' || k.Id[prefix.Length..].All(char.IsAsciiDigit));
        static double? Number(DeviceVM d, string id) => d.Cap(id)?.Value as double?;
    }

    // Where the wind comes from as a compass point (ZZW in Dutch, SSW in English): from the angle in degrees, or from
    // the text an app gives (yr.no: measure_wind_direction)
    static string? Direction(DeviceVM d)
    {
        var points = new[] { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };
        var text = d.Cap("measure_wind_angle")?.Value is double angle
            ? points[(int)Math.Round(((angle % 360) + 360) % 360 / 22.5) % 16]
            : (d.Cap("measure_wind_direction")?.Value as string)?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(text) || !points.Contains(text)) return null;
        return Loc.Lang == "nl" ? text.Replace('E', 'O').Replace('S', 'Z') : text;
    }

    async Task LoadWeather(HomeyClient c, CancellationToken ct)
    {
        var now = await c.GetAsync("/api/manager/weather/weather", ct);
        JsonNode? hourly = null;
        try { hourly = await c.GetAsync("/api/manager/weather/forecast/hourly", ct); }
        catch (HomeyApiException) { }
        ct.ThrowIfCancellationRequested();
        Weather.Update(now, hourly);
    }

    async Task LoadEnergyLive(HomeyClient c, CancellationToken ct)
    {
        var node = await c.GetAsync("/api/manager/energy/live", ct);
        ct.ThrowIfCancellationRequested();
        ComputeLiveEnergy(node);
    }

    JsonNode? lastLive;

    // For the diagnostics report: what Homey's live energy report holds and why a device does or does not count as a consumer
    public string LiveSummary()
    {
        var items = J.Arr(lastLive, "items") ?? (lastLive as JsonArray);
        var list = items?.OfType<JsonObject>().ToList() ?? [];
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Live energy report: {(lastLive == null ? "none (not read, or not allowed)" : list.Count + " items")}; feature error: {FeatureError("energy") ?? "-"}");
        foreach (var g in list.GroupBy(i => J.Str(i, "type") ?? "?"))
            sb.AppendLine($"  type {g.Key}: {g.Count()}");
        var counted = list.Where(i => J.Str(i, "type") == "device").Select(i => J.Str(i, "id")).OfType<string>().ToHashSet();
        var withPower = Devices.Where(d => d.PowerW is > 0.5).ToList();
        sb.AppendLine($"Devices with measure_power over 0.5 W: {withPower.Count}; of those in the live report: {withPower.Count(d => counted.Contains(d.Id))}; grid/solar/battery: {withPower.Count(d => d.IsGridMeter || d.IsSolar || d.IsHomeBattery || d.Class == "battery")}");
        var estimated = list.Where(i => J.Str(i, "type") == "device" && J.Num(J.Obj(i, "values"), "W") is > 0.5)
            .Select(i => J.Str(i, "id")).OfType<string>().Select(id => devices.GetValueOrDefault(id)).OfType<DeviceVM>()
            .Where(d => d.PowerW is not > 0.5).ToList();
        sb.AppendLine($"Devices in the live report without a power reading of their own: {estimated.Count}; of those with an empty power capability: {estimated.Count(d => d.Has("measure_power"))}");
        sb.AppendLine($"Consumers shown now: {Energy.Consumers.Count}; estimated: {Energy.Consumers.Count(x => x.Estimated)}");
        return sb.ToString();
    }

    // The grid meters Homey knows, best first: ones that count imported kWh come before those that only read watts
    public List<DeviceVM> GridMeters() => Devices
        .Where(d => d.IsGridMeter && (d.PowerW != null || d.ImportCapability != null || d.Has("meter_power.imported") || d.Has("meter_power")))
        .OrderByDescending(d => d.PowerW != null && (d.ImportCapability != null || d.Has("meter_power.imported") || d.Has("meter_power")))
        .ToList();

    // One meter is the grid: the chosen one, otherwise the best. Adding several would count the same supply twice.
    // With "none" chosen there is no grid meter: the devices are added up.
    DeviceVM? GridMeter()
    {
        if (NoGridMeter) return null;
        var meters = GridMeters();
        return meters.FirstOrDefault(d => d.Id == Config?.GridMeterId) ?? meters.FirstOrDefault();
    }

    bool NoGridMeter => Config?.GridMeterId == HomeyConfig.NoGridMeter;

    // A meter of the whole home is no consumer; once the user said there is no grid meter, a device Homey or its
    // name calls a meter (a plug marked as one) counts as a consumer again
    bool CountsAsConsumer(DeviceVM d) => (!d.IsGridMeter || NoGridMeter) && !d.IsSolar && !d.IsHomeBattery && d.Class != "battery";

    // The solar devices Homey knows, and the ones that count: all of them, except those the user left out
    public List<DeviceVM> SolarPanels() => Devices.Where(d => d.IsSolar).ToList();

    List<DeviceVM> CountedSolar() => SolarPanels().Where(d => Config?.ExcludedSolar.Contains(d.Id) != true).ToList();

    // The home batteries Homey knows, and the ones that count: a battery and its inverter can both say they are one
    public List<DeviceVM> HomeBatteries() => Devices.Where(d => d.IsHomeBattery).ToList();

    List<DeviceVM> CountedBatteries() => HomeBatteries().Where(d => Config?.ExcludedBatteries.Contains(d.Id) != true).ToList();

    public void CountBattery(string id, bool counted)
    {
        if (Config == null) return;
        Config.ExcludedBatteries.Remove(id);
        if (!counted) Config.ExcludedBatteries.Add(id);
        App.Settings.Save();
        ComputeLiveEnergy(null);
        EnergyReportRequested = true;
        Kick();
    }

    public void CountSolar(string id, bool counted)
    {
        if (Config == null) return;
        Config.ExcludedSolar.Remove(id);
        if (!counted) Config.ExcludedSolar.Add(id);
        App.Settings.Save();
        ComputeLiveEnergy(null);
        EnergyReportRequested = true;
        Kick();
    }

    public void ChooseGridMeter(string id)
    {
        if (Config == null) return;
        Config.GridMeterId = id;
        App.Settings.Save();
        ComputeLiveEnergy(null);
        EnergyReportRequested = true;
        Kick();
    }

    // Power right now: the grid meter, solar panels and home batteries, then the devices.
    // Homey Energy's live report adds devices that only have an estimated use (lights).
    void ComputeLiveEnergy(JsonNode? live)
    {
        if (live != null) lastLive = live;
        var e = Energy;
        var gridMeter = GridMeter();
        var solar = CountedSolar();
        var batteries = CountedBatteries();
        e.GridW = gridMeter?.PowerW;
        e.GridMeterCount = GridMeters().Count;
        e.SolarPanelCount = SolarPanels().Count;
        e.BatteryCount = HomeBatteries().Count;
        e.HasSolar = solar.Count > 0;
        e.SolarW = solar.Sum(d => Math.Abs(d.PowerW ?? 0));
        e.HasBattery = batteries.Count > 0;
        e.BatteryW = batteries.Sum(d => d.PowerW ?? 0);
        e.BatteryPercent = EnergyMath.StateOfCharge(batteries.Select(d => d.BatteryLevel));
        var chargers = Devices.Where(d => d.IsEvCharger).ToList();
        e.HasCharger = chargers.Count > 0;
        e.ChargerW = chargers.Sum(d => Math.Max(0, d.PowerW ?? 0));
        e.CarPercent = EnergyMath.StateOfCharge(chargers.Select(d => d.BatteryLevel));

        var items = J.Arr(lastLive, "items") ?? (lastLive as JsonArray);
        // Homey Energy's live report only lists devices that count in Energy; one it leaves out stays out here too
        var counted = EnergyMath.CountedFilter(
            items?.OfType<JsonObject>().Where(i => J.Str(i, "type") == "device").Select(i => J.Str(i, "id")).OfType<string>().ToHashSet(),
            Devices.Where(d => d.PowerW is > 0.5).Select(d => d.Id));
        // A meter the user turned into a consumer is not in Homey's list of consumers, so it counts without it
        var consumers = Devices
            .Where(d => CountsAsConsumer(d) && d.PowerW is > 0.5 && (counted == null || counted.Count == 0 || counted.Contains(d.Id) || d.IsGridMeter))
            .Select(d => (id: d.Id, name: d.Name, watts: d.PowerW!.Value, estimated: false, glyph: d.Glyph))
            .ToList();
        // A device that reads no power of its own counts with Homey's estimate: a light, or a camera with a fixed use set
        // in Homey; that includes a device with a power capability that stays empty
        var measured = consumers.Select(x => x.id).ToHashSet();
        foreach (var item in items?.OfType<JsonObject>() ?? [])
        {
            if (J.Str(item, "type") != "device" || J.Num(J.Obj(item, "values"), "W") is not > 0.5) continue;
            var id = J.Str(item, "id");
            if (id == null || measured.Contains(id) || !devices.TryGetValue(id, out var d) || d.PowerW is > 0.5 || !CountsAsConsumer(d)) continue;
            consumers.Add((d.Id, d.Name, J.Num(J.Obj(item, "values"), "W")!.Value, true, d.Glyph));
        }
        consumers = consumers.OrderByDescending(x => x.watts).ToList();
        e.HomeW = e.GridW is { } g ? Math.Max(0, g + e.SolarW - e.BatteryW) : consumers.Count > 0 ? consumers.Sum(x => x.watts) : null;
        if (e.HomeW is { } homeW) EnergyMath.Record(e.HomeHistory, DateTime.UtcNow, homeW);

        // Hidden devices still count in the home's use, they are only left off the list
        var hidden = Config?.HiddenConsumers ?? [];
        e.HiddenConsumerCount = hidden.Count;
        consumers = consumers.Where(x => !hidden.Contains(x.id)).ToList();
        var max = consumers.Count > 0 ? consumers[0].watts : 1;
        var list = consumers.Take(12).Select(x => new ConsumerVM
        {
            DeviceId = x.id,
            Name = x.name,
            Value = x.watts,
            Fraction = x.watts / max,
            Estimated = x.estimated,
            Glyph = x.glyph,
            ValueText = EnergyVM.Watts(x.watts) + (x.estimated ? " *" : ""),
        }).ToList();
        if (!e.Consumers.Select(x => (x.Name, x.ValueText)).SequenceEqual(list.Select(x => (x.Name, x.ValueText))))
        {
            e.Consumers.Clear();
            foreach (var x in list) e.Consumers.Add(x);
        }
        e.Changed();
        Theme.SetMood(e.Mood);
    }

    // ---- Energy history from Insights ----

    async Task<List<(DateTime t, double v)>> Entries(HomeyClient c, string deviceId, string capability, string resolution, CancellationToken ct)
    {
        if (insightLogs == null || DateTime.UtcNow - insightLogsAt > TimeSpan.FromMinutes(10))
        {
            insightLogs = await c.GetAsync("/api/manager/insights/log", ct);
            insightLogsAt = DateTime.UtcNow;
        }
        var log = J.Items(insightLogs).FirstOrDefault(l => J.Str(l, "ownerUri") == $"homey:device:{deviceId}" && J.Str(l, "ownerId") == capability)
            ?? J.Items(insightLogs).FirstOrDefault(l => J.Str(l, "id") == $"homey:device:{deviceId}:{capability}");
        if (log == null || J.Str(log, "id") is not { } id) return [];
        // Same addressing as homey-api: /log/<owner uri>/<full log id>/entry
        var uri = string.Join(':', id.Split(':').Take(3));
        var node = await c.GetAsync($"/api/manager/insights/log/{uri}/{id}/entry?resolution={resolution}", ct);
        return (J.Arr(node, "values") ?? [])
            .OfType<JsonObject>()
            .Select(v => (t: J.Date(v, "t"), v: J.Num(v, "v")))
            .Where(x => x.t != null && x.v != null)
            .Select(x => (x.t!.Value, x.v!.Value))
            .OrderBy(x => x.Item1)
            .ToList();
    }

    static Dictionary<DateTime, double> PerDay(List<(DateTime t, double v)> entries) => EnergyMath.PerDay(entries);
    static double Sum(Dictionary<DateTime, double> days, Func<DateTime, bool> pick) => EnergyMath.Sum(days, pick);

    async Task LoadEnergyReport(HomeyClient c, CancellationToken ct)
    {
        var e = Energy;
        e.ReportStatus = Loc.T("Rapport wordt geladen…");
        e.Changed();

        var meter = GridMeter();
        var importCap = meter?.ImportCapability ?? (meter?.Has("meter_power.imported") == true ? "meter_power.imported" : meter?.Has("meter_power") == true ? "meter_power" : null);
        var exportCap = meter?.ExportCapability ?? (meter?.Has("meter_power.exported") == true ? "meter_power.exported" : null);

        Dictionary<DateTime, double> import = [], export = [], solar = [], gas = [];
        if (meter != null && importCap != null) import = PerDay(await Entries(c, meter.Id, importCap, "last31Days", ct));
        if (meter != null && exportCap != null) export = PerDay(await Entries(c, meter.Id, exportCap, "last31Days", ct));
        if (meter != null && meter.Has("meter_gas")) gas = PerDay(await Entries(c, meter.Id, "meter_gas", "last31Days", ct));
        foreach (var panel in CountedSolar().Where(d => d.Has("meter_power")))
            foreach (var (day, kwh) in PerDay(await Entries(c, panel.Id, "meter_power", "last31Days", ct)))
                solar[day] = solar.GetValueOrDefault(day) + kwh;
        // Home batteries count their charged and discharged kWh; without them, charging would read as use
        Dictionary<DateTime, double> charged = [], discharged = [];
        var homeBatteries = CountedBatteries().Where(d => d.ChargedCapability != null && d.DischargedCapability != null).ToList();
        foreach (var battery in homeBatteries)
        {
            foreach (var (day, kwh) in PerDay(await Entries(c, battery.Id, battery.ChargedCapability!, "last31Days", ct)))
                charged[day] = charged.GetValueOrDefault(day) + kwh;
            foreach (var (day, kwh) in PerDay(await Entries(c, battery.Id, battery.DischargedCapability!, "last31Days", ct)))
                discharged[day] = discharged.GetValueOrDefault(day) + kwh;
        }
        // What the EV chargers put into the car; part of the home's use, shown on its own as well
        Dictionary<DateTime, double> charger = [];
        var chargers = Devices.Where(d => d.IsEvCharger && d.ChargerMeterCapability != null).ToList();
        foreach (var ev in chargers)
            foreach (var (day, kwh) in PerDay(await Entries(c, ev.Id, ev.ChargerMeterCapability!, "last31Days", ct)))
                charger[day] = charger.GetValueOrDefault(day) + kwh;
        ct.ThrowIfCancellationRequested();

        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        bool IsToday(DateTime d) => d == today;
        bool IsMonth(DateTime d) => d >= monthStart;
        var hasMeter = meter != null;
        e.TodayImport = hasMeter ? EnergyVM.Kwh(Sum(import, IsToday)) : "–";
        e.TodayExport = exportCap != null ? EnergyVM.Kwh(Sum(export, IsToday)) : "–";
        e.TodaySolar = solar.Count > 0 ? EnergyVM.Kwh(Sum(solar, IsToday)) : "–";
        double Use(Func<DateTime, bool> pick) =>
            EnergyMath.Use(Sum(import, pick), Sum(solar, pick), Sum(export, pick), Sum(charged, pick), Sum(discharged, pick));
        e.TodayUse = hasMeter ? EnergyVM.Kwh(Use(IsToday)) : "–";
        e.MonthImport = hasMeter ? EnergyVM.Kwh(Sum(import, IsMonth)) : "–";
        e.MonthExport = exportCap != null ? EnergyVM.Kwh(Sum(export, IsMonth)) : "–";
        e.MonthSolar = solar.Count > 0 ? EnergyVM.Kwh(Sum(solar, IsMonth)) : "–";
        e.MonthUse = hasMeter ? EnergyVM.Kwh(Use(IsMonth)) : "–";
        e.HasBatteryTotals = homeBatteries.Count > 0;
        e.TodayCharged = EnergyVM.Kwh(Sum(charged, IsToday));
        e.TodayDischarged = EnergyVM.Kwh(Sum(discharged, IsToday));
        e.MonthCharged = EnergyVM.Kwh(Sum(charged, IsMonth));
        e.MonthDischarged = EnergyVM.Kwh(Sum(discharged, IsMonth));
        e.HasChargerTotals = chargers.Count > 0;
        e.TodayCharger = EnergyVM.Kwh(Sum(charger, IsToday));
        e.MonthCharger = EnergyVM.Kwh(Sum(charger, IsMonth));
        e.TodayGas = gas.Count > 0 ? Sum(gas, IsToday).ToString("0.00", Loc.Culture) + " m³" : "";
        e.MonthGas = gas.Count > 0 ? Sum(gas, IsMonth).ToString("0.0", Loc.Culture) + " m³" : "";

        e.Days.Clear();
        var span = Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).ToList();
        var maxDay = span.Select(d => Math.Max(import.GetValueOrDefault(d), solar.GetValueOrDefault(d))).DefaultIfEmpty(0).Max();
        if (maxDay <= 0) maxDay = 1;
        foreach (var day in span)
        {
            var imp = import.GetValueOrDefault(day);
            var sol = solar.GetValueOrDefault(day);
            var tooltip = $"{day.ToString("ddd d MMM", Loc.Culture)}\n{Loc.T("Van het net")}: {EnergyVM.Kwh(imp)}\n{Loc.T("Zon")}: {EnergyVM.Kwh(sol)}";
            if (homeBatteries.Count > 0)
                tooltip += $"\n{Loc.T("Batterij geladen")}: {EnergyVM.Kwh(charged.GetValueOrDefault(day))}\n{Loc.T("Batterij ontladen")}: {EnergyVM.Kwh(discharged.GetValueOrDefault(day))}";
            if (chargers.Count > 0)
                tooltip += $"\n{Loc.T("Laadpaal")}: {EnergyVM.Kwh(charger.GetValueOrDefault(day))}";
            e.Days.Add(new BarVM
            {
                Label = day.ToString("dd", Loc.Culture),
                Tooltip = tooltip,
                Import = imp,
                Solar = sol,
                ImportHeight = imp / maxDay * 120,
                SolarHeight = sol / maxDay * 120,
            });
        }

        // Use per device today, from their own kWh counters
        // An EV charger counts with the meter Homey Energy uses for it, which need not be meter_power
        static string? MeterOf(DeviceVM d) => d.ChargerMeterCapability ?? (d.Has("meter_power") ? "meter_power" : null);
        var consumers = Devices.Where(d => MeterOf(d) != null && CountsAsConsumer(d)).Take(40).ToList();
        var perDevice = new List<(DeviceVM d, double kwh)>();
        foreach (var d in consumers)
        {
            try
            {
                var kwh = Sum(PerDay(await Entries(c, d.Id, MeterOf(d)!, "today", ct)), IsToday);
                if (kwh > 0.005) perDevice.Add((d, kwh));
            }
            catch (HomeyApiException) { }
        }
        ct.ThrowIfCancellationRequested();
        var hiddenToday = Config?.HiddenConsumers ?? [];
        perDevice = perDevice.Where(x => !hiddenToday.Contains(x.d.Id)).OrderByDescending(x => x.kwh).ToList();
        e.TodayDevices.Clear();
        var top = perDevice.Count > 0 ? perDevice[0].kwh : 1;
        foreach (var (d, kwh) in perDevice.Take(15))
            e.TodayDevices.Add(new ConsumerVM { DeviceId = d.Id, Name = d.Name, Value = kwh, Fraction = kwh / top, Glyph = d.Glyph, ValueText = kwh.ToString("0.00", Loc.Culture) + " kWh" });

        e.ReportLoaded = true;
        e.ReportStatus = meter != null ? ""
            : NoGridMeter ? Loc.T("Geen meter voor het net gekozen; alleen apparaten met een kWh-meter worden geteld.")
            : Loc.T("Geen slimme meter gevonden; alleen apparaten met een kWh-meter worden geteld.");
        e.Changed();
    }

    // ---- System ----

    async Task LoadSystem(HomeyClient c, CancellationToken ct)
    {
        var info = await c.GetAsync("/api/manager/system/", ct);
        JsonNode? memory = null, storage = null, updates = null;
        try { memory = await c.GetAsync("/api/manager/system/memory", ct); } catch (HomeyApiException) { }
        try { storage = await c.GetAsync("/api/manager/system/storage", ct); } catch (HomeyApiException) { }
        try { updates = await c.GetAsync("/api/manager/updates/update", ct); } catch (HomeyApiException) { }
        ct.ThrowIfCancellationRequested();

        var s = System;
        s.Model = J.Str(info, "homeyModelName") ?? J.Str(info, "modelName") ?? J.Str(info, "homeyModelId") ?? "Homey";
        s.Version = J.Str(info, "homeyVersion") ?? J.Str(info, "version") ?? "";
        s.Address = J.Str(info, "address") ?? J.Str(info, "ipAddress") ?? "";
        s.Wifi = J.Str(info, "wifiSsid") ?? "";
        if (J.Num(info, "uptime") is { } up)
        {
            var t = TimeSpan.FromSeconds(up);
            s.Uptime = t.TotalDays >= 1 ? Loc.F("{0} d {1} u", (int)t.TotalDays, t.Hours) : Loc.F("{0} u {1} min", t.Hours, t.Minutes);
        }

        (s.MemoryUsed, s.MemoryTotal) = Usage(memory);
        (s.StorageUsed, s.StorageTotal) = Usage(storage);

        s.UpdateVersion = J.Items(updates).Select(u => J.Str(u, "version")).FirstOrDefault(v => v != null)
            ?? (updates as JsonArray)?.OfType<JsonObject>().Select(u => J.Str(u, "version")).FirstOrDefault(v => v != null);
        s.Loaded = true;
        s.Changed();
    }

    static (double? used, double? total) Usage(JsonNode? n)
    {
        if (n == null) return (null, null);
        var total = J.Num(n, "total") ?? J.Num(n, "size");
        var free = J.Num(n, "free") ?? J.Num(n, "available");
        var used = J.Num(n, "used");
        if (used == null && total != null && free != null) used = total - free;
        if (used == null && J.Obj(n, "types") is { } types)
            used = types.Sum(p => J.Num(p.Value, "size") ?? (J.Raw(p.Value) as double?) ?? 0);
        return (used, total);
    }

    async Task LoadApps(HomeyClient c, CancellationToken ct)
    {
        var node = await c.GetAsync("/api/manager/apps/app", ct);
        ct.ThrowIfCancellationRequested();
        var list = new List<AppVM>();
        foreach (var a in J.Items(node))
        {
            if (J.Str(a, "id") is not { } id) continue;
            if (!apps.TryGetValue(id, out var vm)) apps[id] = vm = new AppVM(id);
            vm.Update(a);
            list.Add(vm);
        }
        Sync(Apps, list.OrderByDescending(a => a.IsCrashed).ThenByDescending(a => a.HasUpdate).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
        _ = LoadAppIcons(c, list.Where(a => !a.IconRequested).ToList());
    }

    // Each icon once per app, one after the other so Homey is not flooded
    static async Task LoadAppIcons(HomeyClient c, List<AppVM> list)
    {
        // Claimed up front, so the next poll does not start on the same apps while this one runs
        foreach (var app in list) app.IconRequested = true;
        for (var i = 0; i < list.Count; i++)
        {
            foreach (var url in list[i].IconUrls)
            {
                byte[]? data;
                try { data = await c.GetBytesAsync(url); }
                catch (HomeyOfflineException)
                {
                    // Gone offline: the rest get another try after reconnecting
                    for (var j = i; j < list.Count; j++) list[j].IconRequested = false;
                    return;
                }
                catch (Exception e)
                {
                    Log.Error("App icon " + url, e);
                    continue;
                }
                if (data is { Length: > 0 } && Icons.FromFile(data) is { } image) { list[i].Icon = image; break; }
            }
        }
    }

    // ---- Actions ----

    // refused: a chance to explain a refusal better than Homey's own words; true when it did
    async Task Act(Func<HomeyClient, Task> action, Action? onError = null, Func<HomeyApiException, bool>? refused = null)
    {
        if (client is not { BaseUrl: not null } c)
        {
            ShowError(Loc.T("Niet verbonden met Homey"));
            onError?.Invoke();
            return;
        }
        try { await action(c); }
        catch (HomeyApiException e) when (refused?.Invoke(e) == true)
        {
            onError?.Invoke();
        }
        catch (HomeyApiException e) when (e.Status == 403)
        {
            // Homey also answers 403 when it refuses one action; only speak of rights when it is about them
            ShowError(AlwaysOn.IsMissingRights(e.Message) ? NoRights() : e.Message);
            onError?.Invoke();
        }
        catch (Exception e) when (e is HomeyApiException or HomeyOfflineException)
        {
            ShowError(e.Message);
            onError?.Invoke();
        }
    }

    public Task SetCapabilityAsync(CapabilityVM cap, object? value)
    {
        if (value == null) return Task.CompletedTask;
        return Act(async c =>
        {
            await c.PutAsync($"/api/manager/devices/device/{cap.Device.Id}/capability/{Uri.EscapeDataString(cap.Id)}", new { value });
            Kick();
        }, () => { cap.Release(); Kick(); }, e =>
        {
            // Homey keeps this device always on: remember it, so the switch is no longer offered
            if (cap.Id != "onoff" || !AlwaysOn.IsRefusal(e.Message)) return false;
            cap.Device.LearnAlwaysOn();
            ShowError(AlwaysOn.Message(cap.Device.Name));
            return true;
        });
    }

    public Task RunFlowAsync(FlowVM flow) => Act(async c =>
    {
        flow.State = "running";
        try
        {
            await c.PostAsync($"/api/manager/flow/{(flow.IsAdvanced ? "advancedflow" : "flow")}/{flow.Id}/trigger");
            flow.State = "done";
        }
        catch { flow.State = "failed"; throw; }
        finally { _ = ResetLater(flow); }
    });

    static async Task ResetLater(FlowVM flow)
    {
        await Task.Delay(2000);
        flow.State = "";
    }

    public Task SetMoodAsync(MoodVM mood) => Act(async c =>
    {
        mood.Busy = true;
        try { await c.PostAsync($"/api/manager/moods/mood/{mood.Id}/set"); }
        finally { mood.Busy = false; }
        Kick();
    });

    public Task SetVariableAsync(VariableVM variable, object value) =>
        Act(c => c.PutAsync($"/api/manager/logic/variable/{variable.Id}", new { value }));

    public Task DeleteNotificationAsync(NotificationVM n) => Act(async c =>
    {
        await c.DeleteAsync($"/api/manager/notifications/notification/{n.Id}");
        notifications.Remove(n.Id);
        Notifications.Remove(n);
    });

    public Task RestartAppAsync(AppVM app) => Act(async c =>
    {
        app.Busy = true;
        try { await c.PostAsync($"/api/manager/apps/app/{Uri.EscapeDataString(app.Id)}/restart"); }
        finally { app.Busy = false; }
        await LoadApps(c, CancellationToken.None);
    });

    public void ToggleFavorite(DeviceVM d)
    {
        if (Config == null) return;
        d.IsFavorite = !d.IsFavorite;
        if (d.IsFavorite) Config.FavoriteDevices.Add(d.Id); else Config.FavoriteDevices.Remove(d.Id);
        App.Settings.Save();
        RebuildFavorites();
    }

    public void ToggleFavorite(FlowVM f)
    {
        if (Config == null) return;
        f.IsFavorite = !f.IsFavorite;
        if (f.IsFavorite) Config.FavoriteFlows.Add(f.Id); else Config.FavoriteFlows.Remove(f.Id);
        App.Settings.Save();
        RebuildFavorites();
    }

    public void MoveFavorite(DeviceVM d, int delta)
    {
        if (Config == null || !Favorites.Move(Config.FavoriteDevices, devices.ContainsKey, d.Id, delta)) return;
        App.Settings.Save();
        RebuildFavorites();
    }

    public void MoveFavorite(FlowVM f, int delta)
    {
        if (Config == null || !Favorites.Move(Config.FavoriteFlows, flows.ContainsKey, f.Id, delta)) return;
        App.Settings.Save();
        RebuildFavorites();
    }

    public bool CanMoveFavorite(DeviceVM d, int delta) => Config != null && Favorites.CanMove(Config.FavoriteDevices, devices.ContainsKey, d.Id, delta);
    public bool CanMoveFavorite(FlowVM f, int delta) => Config != null && Favorites.CanMove(Config.FavoriteFlows, flows.ContainsKey, f.Id, delta);

    public void SetCustomIcon(DeviceVM d, string? glyph)
    {
        if (Config == null) return;
        if (string.IsNullOrEmpty(glyph)) Config.CustomIcons.Remove(d.Id); else Config.CustomIcons[d.Id] = glyph;
        d.CustomGlyph = string.IsNullOrEmpty(glyph) ? null : glyph;
        App.Settings.Save();
    }

    // The user's choice of tile details; an empty list means none at all
    public void SetTileDetails(DeviceVM d, List<string> ids)
    {
        if (Config == null) return;
        Config.TileDetails[d.Id] = ids;
        d.TileDetails = ids;
        App.Settings.Save();
    }

    public void Reconnect()
    {
        client?.Disconnect();
        Kick();
    }
}
