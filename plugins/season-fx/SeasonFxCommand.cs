using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Form = System.Windows.Forms.Form;
using ComboBox = System.Windows.Forms.ComboBox;
using Color = System.Drawing.Color;
using Control = System.Windows.Forms.Control;
using TextBox = System.Windows.Forms.TextBox;
using Autodesk.Revit.DB.ExternalService;
using KaifaTools.SeasonFx;

namespace KaifaTools.Commands;

/// <summary>
/// 四季特效: draws rain / snow / petals / leaves on top of the Revit view as a transparent, click-through
/// overlay window. It never calls into the model and never asks Revit to redraw, so it cannot slow a big model down.
/// </summary>
[Transaction(TransactionMode.Manual)]
public class SeasonFxCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        // the panel (and the effect) survives between clicks: find it again instead of making a second one
        var open = System.Windows.Forms.Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.GetType().FullName == typeof(SeasonPanel).FullName);
        if (open is not null)
        {
            // the host loads the plugin afresh from memory each click; a panel left over from an older build must be replaced, not reused
            if (open.GetType().Assembly.ManifestModule.ModuleVersionId == typeof(SeasonPanel).Assembly.ManifestModule.ModuleVersionId)
            {
                RemoveStaleServers((open as SeasonPanel)?.ServerId);
                if (!open.Visible) open.Show();
                open.Activate();
                return Result.Succeeded;
            }
            Retire(open);
        }
        RemoveStaleServers(null);      // 3D displays left behind by older builds (the "old map" that would not go away)

#if NETFRAMEWORK
        IntPtr main = Process.GetCurrentProcess().MainWindowHandle;
#else
        IntPtr main = commandData.Application.MainWindowHandle;
#endif
        var bridge = new WeatherBridge();
        bridge.Event = ExternalEvent.Create(bridge);
        var panel = new SeasonPanel(main, bridge);
        panel.Show(new RevitOwner(main));
        return Result.Succeeded;
    }

    /// <summary>Shut down a panel that belongs to an older build: its engine, timers and overlay window, not just the form.</summary>
    private static void Retire(Form f)
    {
        var t = f.GetType();
        var fl = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        try { t.GetMethod("Shutdown", fl)?.Invoke(f, null); } catch (Exception) { }
        foreach (var name in new[] { "_ui", "_suggest" })
        {
            try { if (t.GetField(name, fl)?.GetValue(f) is System.Windows.Forms.Timer tm) { tm.Stop(); tm.Dispose(); } } catch (Exception) { }
        }
        try { (t.GetField("_engine", fl)?.GetValue(f) as IDisposable)?.Dispose(); } catch (Exception) { }
        try { if (!f.IsDisposed) f.Dispose(); } catch (Exception) { }
    }

    /// <summary>Remove every 3D display server of this plugin (vendor "THL") except the one in use.</summary>
    internal static void RemoveStaleServers(Guid? keep)
    {
        try
        {
            var svc = (MultiServerService)ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService);
            var active = new List<Guid>(svc.GetActiveServerIds());
            var kill = new List<Guid>();
            foreach (var id in svc.GetRegisteredServerIds())
            {
                if (keep.HasValue && id == keep.Value) continue;
                IExternalServer? srv = null;
                try { srv = svc.GetServer(id); } catch (Exception) { }
                if (srv is not null && srv.GetVendorId() == "THL") kill.Add(id);
            }
            if (kill.Count == 0) return;
            foreach (var id in kill) active.Remove(id);
            svc.SetActiveServers(active);
            foreach (var id in kill) { try { svc.RemoveServer(id); } catch (Exception) { } }
        }
        catch (Exception) { }
    }

    private sealed class RevitOwner : IWin32Window
    {
        public RevitOwner(IntPtr h) { Handle = h; }
        public IntPtr Handle { get; }
    }
}

/// <summary>Runs queued actions on Revit's main thread (the only place the Revit API may be used).</summary>
internal sealed class WeatherBridge : IExternalEventHandler
{
    private readonly Queue<Action<UIApplication>> _q = new Queue<Action<UIApplication>>();
    public ExternalEvent? Event;
    public WeatherHub? Hub;

    public void Post(Action<UIApplication> a) { lock (_q) _q.Enqueue(a); Event?.Raise(); }

    public void Execute(UIApplication app)
    {
        while (true)
        {
            Action<UIApplication>? a;
            lock (_q) { if (_q.Count == 0) return; a = _q.Dequeue(); }
            try { a(app); } catch (Exception ex) { if (Hub is not null) Hub.Status = "出错：" + ex.Message; }
        }
    }

    public string GetName() => "THL 项目场景";
}

/// <summary>Small modeless control window: pick the season (or live weather), density, what the weather lands on, and see what it costs.</summary>
internal sealed class SeasonPanel : Form
{
    internal const string Version = "v1.0.6";
    internal Guid? ServerId => _server?.GetServerId();
    private readonly SeasonEngine _engine;
    private readonly WeatherBridge _bridge;
    private readonly WeatherHub _hub;
    private WeatherServer? _server;
    private readonly Label _status = new Label();
    private readonly List<(Button Btn, int Mode)> _buttons = new List<(Button, int)>();
    private readonly ComboBox _density = new ComboBox();
    private Place? _cur;               // the place both the weather and the map use
    private readonly CheckBox _mood = new CheckBox();
    // map
    private readonly TextBox _place = new TextBox();
    private readonly ListBox _results = new ListBox();
    private readonly ComboBox _radius = new ComboBox();
    private readonly MapView _map = new MapView();
    private bool _programmatic;
    private readonly System.Windows.Forms.Timer _suggest = new System.Windows.Forms.Timer();
    private int _searchSeq;
    private bool _quietText;
    private readonly Button _searchBtn = new Button(), _importBtn = new Button(), _removeBtn = new Button();
    private readonly CheckBox _mapShow = new CheckBox();
    private readonly NumericUpDown _mapE = new NumericUpDown(), _mapN = new NumericUpDown(), _mapRot = new NumericUpDown(), _mapZ = new NumericUpDown();
    private List<Place> _places = new List<Place>();
    private volatile bool _mapBusy;
    private bool _mapSetting;
    private string _lastMapFile = "";
    private double _lastMapSide;
    private readonly Button _realBtn = new Button(), _refitBtn = new Button();
    private readonly CheckBox _sheets = new CheckBox(), _cover = new CheckBox(), _land = new CheckBox(), _debug = new CheckBox();
    private readonly System.Windows.Forms.Timer _ui = new System.Windows.Forms.Timer();
    private Font? _bold, _regular;
    private int _mode = -1;            // -1 off, 0 auto(date), 1 live weather, 2 spring, 3 summer, 4 autumn, 5 winter
    private long _attemptedView = long.MinValue;

    // live weather
    private volatile LiveWeather? _live;
    private LiveWeather? _liveApplied;
    private volatile string _liveError = "";
    private DateTime _liveAt = DateTime.MinValue;
    private bool _fetching;

    private static readonly string[] Names = { "自动", "实时", "春", "夏", "秋", "冬", "关" };

    private static string SettingsPath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "season-fx.json");

    public SeasonPanel(IntPtr revitMain, WeatherBridge bridge)
    {
        _engine = SeasonEngine.ForWindow(revitMain);
        _hub = _engine.Hub;
        _bridge = bridge; bridge.Hub = _hub;

        Text = "项目场景 " + Version;
        Font = new Font("Microsoft YaHei UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 624);

        int x = 6;
        for (int i = 0; i < Names.Length; i++)
        {
            int mode = i == 6 ? -1 : i;
            var b = new Button { Text = Names[i], Left = x, Top = 8, Width = 58, Height = 30, FlatStyle = FlatStyle.System };
            b.Click += (_, _) => SetMode(mode);
            _buttons.Add((b, mode));
            x += 62;
        }

        // ── two pages: place + map, and weather options ──
        var tabs = new TabControl { Left = 12, Top = 8, Width = 536, Height = 534 };
        var tabMap = new TabPage("地点与地图") { UseVisualStyleBackColor = true };
        var tabWx = new TabPage("天气选项") { UseVisualStyleBackColor = true };
        tabs.TabPages.Add(tabMap); tabs.TabPages.Add(tabWx);

        // search box (suggestions drop down while typing)
        _place.SetBounds(6, 8, 330, 24);
        _place.TextChanged += (_, _) => { if (_quietText) return; _suggest.Stop(); _suggest.Start(); };
        _place.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _suggest.Stop(); SearchPlace(true); }
            else if (e.KeyCode == Keys.Down && _results.Visible && _results.Items.Count > 0) { e.SuppressKeyPress = true; _results.Focus(); _programmatic = true; _results.SelectedIndex = 0; _programmatic = false; }
            else if (e.KeyCode == Keys.Escape) _results.Visible = false;
        };
        _suggest.Interval = 400;
        _suggest.Tick += (_, _) => { _suggest.Stop(); if (_place.Text.Trim().Length >= 2) SearchPlace(false); };
        _searchBtn.Text = "搜地名"; _searchBtn.SetBounds(342, 6, 80, 28); _searchBtn.FlatStyle = FlatStyle.System;
        _searchBtn.Click += (_, _) => { _suggest.Stop(); SearchPlace(true); };
        var fromProject = new Button { Text = "项目位置", Left = 428, Top = 6, Width = 92, Height = 28, FlatStyle = FlatStyle.System };
        fromProject.Click += (_, _) => _bridge.Post(app => ReadProjectLocation(app));

        _map.SetBounds(6, 40, 516, 330);
        _map.Picked += (la, lo) => MapPicked(la, lo);
        _map.MouseDown += (_, _) => _results.Visible = false;

        var rl = new Label { Text = "范围", Left = 6, Top = 380, Width = 36, Height = 22 };
        _radius.DropDownStyle = ComboBoxStyle.DropDownList;
        _radius.Items.AddRange(new object[] { "600 米见方", "1000 米见方", "1600 米见方", "2400 米见方" });
        _radius.SelectedIndex = 1; _radius.SetBounds(44, 376, 110, 24);
        _map.SideMeters = RadiusM * 2;
        _radius.SelectedIndexChanged += (_, _) => { _map.SideMeters = RadiusM * 2; _map.Invalidate(); };
        _importBtn.Text = "导入地图"; _importBtn.SetBounds(162, 374, 100, 28); _importBtn.FlatStyle = FlatStyle.System;
        _importBtn.Click += (_, _) => ImportMap();
        _removeBtn.Text = "移除"; _removeBtn.SetBounds(268, 374, 80, 28); _removeBtn.FlatStyle = FlatStyle.System;
        _removeBtn.Click += (_, _) => RemoveMap();
        _mapShow.Text = "显示已导入的地图"; _mapShow.Checked = true; _mapShow.SetBounds(356, 376, 166, 24);
        _mapShow.CheckedChanged += (_, _) => { _hub.MapOn = _mapShow.Checked; Redraw(); };

        _realBtn.Text = "放成真图片（常规模型，会写进项目）"; _realBtn.SetBounds(6, 404, 300, 28); _realBtn.FlatStyle = FlatStyle.System;
        _realBtn.Click += (_, _) => PlaceRealImage();
        _refitBtn.Text = "按板大小重贴图（改了边长后点）"; _refitBtn.SetBounds(312, 404, 210, 28); _refitBtn.FlatStyle = FlatStyle.System;
        _refitBtn.Click += (_, _) => RefitSlabs();

        var nl = new[] { "东移(米)", "北移(米)", "旋转(°)", "高度(米)" };
        var nc = new[] { _mapE, _mapN, _mapRot, _mapZ };
        for (int i = 0; i < 4; i++)
        {
            int cx = 6 + i * 130;
            var lb = new Label { Text = nl[i], Left = cx, Top = 440, Width = 120, Height = 20, ForeColor = Color.Gray };
            var n = nc[i];
            n.DecimalPlaces = 1; n.Minimum = -100000; n.Maximum = 100000; n.Increment = i == 2 ? 1 : 5;
            n.SetBounds(cx, 462, 120, 24);
            n.ValueChanged += (_, _) => MapNudged();
            tabMap.Controls.Add(lb);
        }
        _mapRot.Minimum = -360; _mapRot.Maximum = 360;

        // the suggestion list floats over the map, under the search box
        _results.SetBounds(6, 33, 330, 132); _results.IntegralHeight = false; _results.Visible = false;
        _results.SelectedIndexChanged += (_, _) => PlaceChosen();
        tabMap.Controls.AddRange(new Control[] { _place, _searchBtn, fromProject, _map, rl, _radius, _importBtn, _removeBtn, _mapShow, _realBtn, _refitBtn, _mapE, _mapN, _mapRot, _mapZ, _results });
        _results.BringToFront();
        LoadSettings();

        var dl = new Label { Text = "密度", Left = 6, Top = 56, Width = 40, Height = 22 };
        _density.DropDownStyle = ComboBoxStyle.DropDownList;
        _density.Items.AddRange(new object[] { "稀疏", "适中", "密集" });
        _density.SelectedIndex = 1;
        _density.SetBounds(50, 52, 80, 24);
        _density.SelectedIndexChanged += (_, _) => ApplyCurrent();

        _sheets.Text = "图纸、明细表上不显示";
        _sheets.Checked = true;
        _sheets.SetBounds(6, 84, 320, 24);
        _sheets.CheckedChanged += (_, _) => _engine.HideOnSheets = _sheets.Checked;

        _cover.Text = "三维视图：构件顶面盖雪 / 变湿";
        _cover.Checked = true;
        _cover.SetBounds(6, 112, 320, 24);
        _cover.CheckedChanged += (_, _) => { _hub.CoverOn = _cover.Checked && _hub.Season != Season.None; Redraw(); };

        _land.Text = "三维视图：雨雪落到构件上（溅水花、积雪）";
        _land.Checked = true;
        _land.SetBounds(6, 140, 330, 24);
        _land.CheckedChanged += (_, _) => _hub.LandOn = _land.Checked;

        _mood.Text = "整体蒙一层薄雾（更像真的雨雪天）";
        _mood.Checked = true;
        _mood.SetBounds(6, 168, 330, 24);
        _mood.CheckedChanged += (_, _) => _engine.Mood = _mood.Checked;

        var reload = new Button { Text = "重新读取模型", Left = 6, Top = 202, Width = 110, Height = 28, FlatStyle = FlatStyle.System };
        reload.Click += (_, _) => PostBuild();
        _debug.Text = "显示识别到的顶面（调试）";
        _debug.SetBounds(124, 204, 210, 24);
        _debug.CheckedChanged += (_, _) => _hub.Debug = _debug.Checked;
        var wxNote = new Label { Text = "自动 = 按本机日期的季节；实时 = 按地图上选的点此刻的真实天气。雨雪是屏幕上叠的动画，盖雪/湿润层是三维视图里的临时显示，都不改模型。", Left = 6, Top = 244, Width = 516, Height = 56, ForeColor = Color.Gray };
        tabWx.Controls.AddRange(new Control[] { dl, _density, _sheets, _cover, _land, _mood, reload, _debug, wxNote });
        foreach (var (btn, _) in _buttons) tabWx.Controls.Add(btn);

        _status.SetBounds(12, 548, 536, 68);
        _status.ForeColor = Color.FromArgb(90, 90, 90);
        Controls.AddRange(new Control[] { tabs, _status });

        DpiFit.Apply(this);
        Refresh2();

        _ui.Interval = 700;
        _ui.Tick += (_, _) => { Tick(); };
        _ui.Start();

        tabs.SelectedIndex = 0;
        SetMode(_cur is not null ? 1 : 0);   // real weather for the saved place, otherwise the season by date
    }

    // ───────────── modes ─────────────

    private float UserDensity => _density.SelectedIndex == 0 ? 0.5f : _density.SelectedIndex == 2 ? 1.8f : 1f;

    private void SetMode(int mode)
    {
        _mode = mode;
        if (mode < 0)
        {
            _hub.CoverOn = false; _hub.Season = Season.None;
            if (_hub.Map is null) _engine.Stop(); else _engine.SetWeather(Season.None, 1f, float.NaN, 0.3f);
            Redraw(); Refresh2(); return;
        }
        if (mode == 1)
        {
            if (_cur is null) { _hub.Status = "实时天气要先选地点：输入地名点「搜地名」，或点「项目位置」。"; _mode = -1; _engine.Stop(); Refresh2(); return; }
            _liveApplied = null; _liveAt = DateTime.MinValue;       // fetch right away
            Fetch();
            _hub.Status = "正在取实时天气…";
        }
        else ApplyCurrent();
        _bridge.Post(app => { EnsureServer(); });
        if (_hub.Scene is null) PostBuild(); else Redraw();
        Refresh2();
    }

    /// <summary>Apply the season for fixed modes; live mode re-applies the last reading with the new density.</summary>
    private void ApplyCurrent()
    {
        if (_mode == 1) { _liveApplied = null; return; }
        if (_mode < 0) return;
        var s = ResolveSeason(_mode);
        _hub.Season = s;
        _hub.CoverOn = _cover.Checked;
        _engine.SetWeather(s, UserDensity, float.NaN, 0.3f);
        Redraw();
    }

    private static Season ResolveSeason(int mode)
    {
        if (mode == 2) return Season.Spring;
        if (mode == 3) return Season.Summer;
        if (mode == 4) return Season.Autumn;
        if (mode == 5) return Season.Winter;
        int m = DateTime.Now.Month;
        return m >= 3 && m <= 5 ? Season.Spring : m >= 6 && m <= 8 ? Season.Summer : m >= 9 && m <= 11 ? Season.Autumn : Season.Winter;
    }

    private void Tick()
    {
        if (_mode == 1)
        {
            if (!_fetching && (DateTime.Now - _liveAt).TotalMinutes >= 10) Fetch();
            var w = _live;
            if (w is not null && !ReferenceEquals(w, _liveApplied)) ApplyLive(w);
        }
        Refresh2();
        AutoBuild();
    }

    private void ApplyLive(LiveWeather w)
    {
        _liveApplied = w;
        _hub.Season = w.Effect;
        _hub.CoverOn = _cover.Checked && w.Effect != Season.None;
        _engine.SetWeather(w.Effect, w.Density * UserDensity, w.WindSlant(), Math.Min(1f, Math.Max(0.15f, (float)w.WindKmh / 35f)));
        Redraw();
    }

    // ───────────── live weather ─────────────

    private void Fetch()
    {
        var pl = _cur;
        if (pl is null || _fetching) return;
        _fetching = true; _liveAt = DateTime.Now;
        System.Threading.Tasks.Task.Run(async () =>
        {
            try { _live = await WeatherFeed.FetchAsync(pl.Lat, pl.Lon); _liveError = ""; }
            catch (Exception ex) { _liveError = ex.Message; }
            finally { _fetching = false; }
        });
    }

    /// <summary>The user clicked a suggestion.</summary>
    private void PlaceChosen()
    {
        if (_programmatic) return;
        int i = _results.SelectedIndex;
        if (i < 0 || i >= _places.Count) return;
        ChoosePlace(_places[i], 16);
    }

    /// <summary>Latitude / longitude of the project's site (Manage ▸ Location). Revit's default for an unset project is Boston.</summary>
    private void ReadProjectLocation(UIApplication app)
    {
        var doc = app.ActiveUIDocument?.Document;
        if (doc is null) { _hub.Status = "没有打开的项目。"; return; }
        var loc = doc.SiteLocation;
        double lat = loc.Latitude * 180.0 / Math.PI, lon = loc.Longitude * 180.0 / Math.PI;
        bool boston = Math.Abs(lat - 42.36) < 0.05 && Math.Abs(lon + 71.06) < 0.05;
        if (boston) { _hub.Status = "项目位置还是 Revit 默认的波士顿，没设过。请直接输入地名搜索。"; return; }
        var pl = new Place { Name = "项目位置", Detail = lat.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + ", " + lon.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture), Lat = lat, Lon = lon };
        BeginInvoke(new Action(() => { ShowPlaces(new List<Place> { pl }, true); }));
    }

    private void ShowPlaces(List<Place> list, bool pick)
    {
        _places = list;
        _programmatic = true;
        _results.Items.Clear();
        foreach (var p in list) _results.Items.Add(p.ToString());
        _results.SelectedIndex = -1;
        _programmatic = false;
        if (list.Count == 0) { _results.Visible = false; return; }
        if (pick) ChoosePlace(list[0], 16);
        else { _results.Visible = true; _results.BringToFront(); }
    }

    private void LoadSettings()
    {
        try
        {
            if (!System.IO.File.Exists(SettingsPath)) return;
            using var d = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(SettingsPath));
            var r = d.RootElement;
            if (r.TryGetProperty("lat", out var la) && r.TryGetProperty("lon", out var lo))
            {
                var pl = new Place { Lat = la.GetDouble(), Lon = lo.GetDouble() };
                if (r.TryGetProperty("name", out var nm)) pl.Name = nm.GetString() ?? "";
                if (r.TryGetProperty("detail", out var dt)) pl.Detail = dt.GetString() ?? "";
                _cur = pl; _places = new List<Place> { pl };
                _map.SetView(pl.Lat, pl.Lon, 15); _map.Select(pl.Lat, pl.Lon);
                _quietText = true; _place.Text = pl.Name; _quietText = false;
            }
        }
        catch (Exception) { }
    }

    private void SaveSettings()
    {
        var pl = _cur;
        if (pl is null) return;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsPath)!);
            System.IO.File.WriteAllText(SettingsPath, System.Text.Json.JsonSerializer.Serialize(new { name = pl.Name, detail = pl.Detail, lat = pl.Lat, lon = pl.Lon }));
        }
        catch (Exception) { }
    }

    // ───────────── map ─────────────

    /// <summary>pick = true (Enter / button): choose the first hit right away; false (typing): just show the suggestions.</summary>
    private void SearchPlace(bool pick)
    {
        string q = _place.Text.Trim();
        if (q.Length == 0) return;
        int seq = ++_searchSeq;
        System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                var list = await GeoSearch.SearchAsync(q);
                if (seq != _searchSeq) return;                       // a newer search is under way
                BeginInvoke(new Action(() =>
                {
                    if (seq != _searchSeq) return;
                    ShowPlaces(list, pick);
                    if (list.Count == 0) _hub.Status = "没搜到「" + q + "」。换个写法，或加上城市名；也可以直接填 纬度,经度，或在地图上点选。";
                }));
            }
            catch (Exception ex) { if (seq == _searchSeq) _hub.Status = ex.Message; }
        });
    }

    /// <summary>Move the map to a place and make it the chosen centre (weather and map both use it).</summary>
    private void ChoosePlace(Place pl, int zoom)
    {
        _cur = pl;
        SaveSettings();
        _map.SetView(pl.Lat, pl.Lon, zoom); _map.Select(pl.Lat, pl.Lon);
        _results.Visible = false;
        OnPlaceChanged("已选：" + pl.Name + (pl.Detail.Length > 0 ? "（" + pl.Detail + "）" : "") + "。红框是导入范围，在地图上点别处可以换中心点。");
    }

    private void MapPicked(double lat, double lon)
    {
        _cur = new Place { Name = "地图选点", Detail = lat.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + ", " + lon.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture), Lat = lat, Lon = lon };
        SaveSettings();
        OnPlaceChanged("已选地图上的点：" + _cur.Detail + "。位置对了就点「导入地图」。");
    }

    private void OnPlaceChanged(string status)
    {
        _hub.Status = status;
        if (_mode == 1 && _cur is not null) { _live = null; _liveApplied = null; _liveAt = DateTime.MinValue; _fetching = false; Fetch(); }
    }

    private double RadiusM => _radius.SelectedIndex == 0 ? 300 : _radius.SelectedIndex == 2 ? 800 : _radius.SelectedIndex == 3 ? 1200 : 500;

    private void ImportMap()
    {
        if (_mapBusy) return;
        var pl = _cur;
        if (pl is null) { _hub.Status = "先输入地名（或 纬度,经度），点「搜地名」。"; return; }
        double radius = RadiusM;
        _mapBusy = true; _hub.Status = "正在下载影像…";
        System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                using var img = await MapTiles.FetchAsync(pl.Lat, pl.Lon, radius, 2048, msg => _hub.Status = msg);
                _hub.Status = "正在生成显示网格…";
                var mesh = MapMesh.FromImage(img, Math.Min(img.Bmp.Width, 900));
                try
                {
                    string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tianheluo", "map-export");
                    System.IO.Directory.CreateDirectory(dir);
                    string file = System.IO.Path.Combine(dir, $"map_{pl.Lat:0.0000}_{pl.Lon:0.0000}_{img.SideMeters:0}m.jpg");
                    img.Bmp.Save(file, System.Drawing.Imaging.ImageFormat.Jpeg);
                    _lastMapFile = file; _lastMapSide = img.SideMeters;
                }
                catch (Exception) { _lastMapFile = ""; }
                BeginInvoke(new Action(() => AttachMap(mesh, pl)));
            }
            catch (Exception ex) { _hub.Status = "导入失败：" + ex.Message; }
            finally { _mapBusy = false; }
        });
    }

    /// <summary>Put the picture into the scene: centred on the model, at the lowest surface, turned by the project's true-north angle. All three can be nudged by hand.</summary>
    private void AttachMap(MapMesh mesh, Place pl)
    {
        _bridge.Post(app =>
        {
            EnsureServer();
            double e = 0, n = 0, z = 0, rot = 0;
            var sc = _hub.Scene;
            if (sc is not null && sc.TopCount > 0) { e = (sc.MinX + sc.MaxX) / 2 * 0.3048; n = (sc.MinY + sc.MaxY) / 2 * 0.3048; z = sc.MinZ * 0.3048 - 0.1; }
            string tn = "";
            try
            {
                var doc = app.ActiveUIDocument?.Document;
                if (doc is not null)
                {
                    rot = doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero).Angle * 180.0 / Math.PI;
                    tn = Math.Abs(rot) > 0.05 ? $"，已按项目正北角 {rot:0.#}° 摆放（方向反了就把旋转改成 {-rot:0.#}）" : "";
                }
            }
            catch (Exception) { }
            BeginInvoke(new Action(() =>
            {
                _mapSetting = true;
                _mapE.Value = (decimal)Math.Round(e, 1); _mapN.Value = (decimal)Math.Round(n, 1);
                _mapRot.Value = (decimal)Math.Round(rot, 1); _mapZ.Value = (decimal)Math.Round(z, 1);
                _mapSetting = false;
                _hub.MapE = e; _hub.MapN = n; _hub.MapRot = rot; _hub.MapZ = z;
                _hub.MapOn = true; _mapShow.Checked = true;
                _hub.Map = mesh;
                _engine.Credit = mesh.Credit;
                if (!_engine.Running) _engine.SetWeather(Season.None, 1f, float.NaN, 0.3f);
                _hub.Status = $"地图已导入：{pl.Name}，{mesh.SideMeters:0} 米见方，{mesh.Zoom} 级影像{tn}。位置不对用下面四个框微调。";
                Redraw();
            }));
        });
    }

    /// <summary>
    /// Puts the imported picture into the project as a real element that shows in 3D: a thin square slab (Generic Model) whose top face carries
    /// the satellite picture as its material texture. It can be selected, moved, rotated and deleted like any element.
    /// This WRITES to the project (one slab type, one slab, one material with its appearance asset); Ctrl+Z undoes all of it.
    /// </summary>
    private void PlaceRealImage()
    {
        if (_lastMapFile.Length == 0 || !System.IO.File.Exists(_lastMapFile)) { _hub.Status = "先「导入地图」，再放成真图片。"; return; }
        var ask = MessageBox.Show(this,
            "这会在项目里新建一块很薄的板（常规模型族，边长可在属性栏改），顶面贴上这张卫星图，三维视图里能看到，也能选中、移动、旋转、删除。\n\n"
            + "它会修改项目（新增 1 个族「项目场景_卫星图板」、1 个构件、1 个材质），协同模型之后要同步。Ctrl+Z 可以整体撤销。\n"
            + "图片文件放在本机 " + System.IO.Path.GetDirectoryName(_lastMapFile) + "，别的电脑打开项目时需要同一路径才显示图。\n\n"
            + "位置、旋转、高度用面板里的当前值。继续吗？",
            "放成真图片", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ask != DialogResult.Yes) return;
        string file = _lastMapFile; double side = _lastMapSide;
        double e = _hub.MapE, n = _hub.MapN, rot = _hub.MapRot, z = _hub.MapZ;
        _hub.Status = "正在创建…";
        _bridge.Post(app =>
        {
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc is null) { _hub.Status = "没有打开的项目。"; return; }
            const double Ft = 1 / 0.3048;
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string slabFile;
            try { slabFile = PrepareSlabFamilyFile(app); }
            catch (Exception ex) { _hub.Status = "做板族失败：" + ex.Message; return; }
            // Revit 2026: the appearance-asset edit scope only works INSIDE an open transaction (checked in Revit), so everything is one transaction = one Ctrl+Z
            using var grp = new Transaction(doc, "项目场景：放置卫星图");
            try
            {
                grp.Start();
                var slabFamily = EnsureSlabFamily(doc, slabFile);
                // 1) a copy of an existing appearance asset to hold the texture, and the material that uses it
                AppearanceAssetElement? src = null;
                foreach (AppearanceAssetElement ae in new FilteredElementCollector(doc).OfClass(typeof(AppearanceAssetElement)))
                {
                    var ra = ae.GetRenderingAsset();
                    if (ra is not null && ra.FindByName("generic_diffuse") is not null) { src = ae; break; }
                }
                if (src is null) throw new InvalidOperationException("项目里没有可复制的外观资源（材质库里没有通用材质）。先在材质浏览器里新建一个通用材质再试。");
                var copy = src.Duplicate("项目场景_卫星图_" + stamp);
                var assetElemId = copy.Id;
                var matId = Material.Create(doc, "项目场景_卫星图_" + stamp);
                var mat = (Material)doc.GetElement(matId);
                mat.AppearanceAssetId = assetElemId;
                try { mat.Color = AverageColor(file); } catch (Exception) { }
                try { mat.UseRenderAppearanceForShading = true; } catch (Exception) { }

                // 2) put the picture into the copied asset
                var scope = new Autodesk.Revit.DB.Visual.AppearanceAssetEditScope(doc);
                try
                {
                    var ed = scope.Start(assetElemId);
                    var diffuse = ed.FindByName("generic_diffuse");
                    var bmp = diffuse.NumberOfConnectedProperties > 0 ? diffuse.GetSingleConnectedAsset() : null;
                    if (bmp is null) { diffuse.AddConnectedAsset("UnifiedBitmap"); bmp = diffuse.GetSingleConnectedAsset(); }
                    ((Autodesk.Revit.DB.Visual.AssetPropertyString)bmp.FindByName("unifiedbitmap_Bitmap")).Value = file;
                    // verified in Revit 2026 with a test picture: these distances are in INCHES; for the family slab whose origin is its centre and
                    // whose picture is exactly as big as the slab, an offset of minus half a tile plus a 90 degree W angle gives an upright, unmirrored picture
                    FitTexture(bmp, side * Ft);
                    scope.Commit(false);
                }
                catch (Exception) { try { scope.Cancel(); } catch (Exception) { } throw; }
                finally { try { scope.Dispose(); } catch (Exception) { } }

                // 3) a real Generic Model family instance (thin slab, 宽度/长度 are ordinary instance parameters, blue grips work), made at the origin
                //    and then moved/rotated into place; the picture belongs to the family geometry so it follows
                {
                    var sym = (FamilySymbol)doc.GetElement(new List<ElementId>(slabFamily.GetFamilySymbolIds())[0]);
                    if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }
                    Level? lvl = uidoc!.ActiveView.GenLevel;
                    if (lvl is null) foreach (Level l in new FilteredElementCollector(doc).OfClass(typeof(Level))) { lvl = l; break; }
                    if (lvl is null) throw new InvalidOperationException("项目里没有标高，先建一个标高再放。");
                    var inst = doc.Create.NewFamilyInstance(XYZ.Zero, sym, lvl, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                    inst.LookupParameter(SlabSide)?.Set(side * Ft);
                    inst.LookupParameter(SlabMat)?.Set(matId);
                    try { inst.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("项目场景卫星图 " + file); } catch (Exception) { }
                    doc.Regenerate();
                    var bb = inst.get_BoundingBox(null);
                    double topZ = bb is null ? 0 : bb.Max.Z;
                    // the slab is centred on its origin: move the centre to (e, n) and the top face to height z, then turn about the centre
                    ElementTransformUtils.MoveElement(doc, inst.Id, new XYZ(e * Ft, n * Ft, z * Ft - topZ));
                    if (Math.Abs(rot) > 1e-9)
                        ElementTransformUtils.RotateElement(doc, inst.Id,
                            Line.CreateBound(new XYZ(e * Ft, n * Ft, 0), new XYZ(e * Ft, n * Ft, 1)), rot * Math.PI / 180.0);
                    // the picture only shows in the Realistic visual style: switch the current 3D view (unless a view template locks it)
                    try
                    {
                        if (uidoc.ActiveView is View3D av && av.DisplayStyle != DisplayStyle.Realistic && av.ViewTemplateId == ElementId.InvalidElementId)
                            av.DisplayStyle = DisplayStyle.Realistic;
                    }
                    catch (Exception) { }
                    grp.Commit();
                    uidoc.Selection.SetElementIds(new List<ElementId> { inst.Id });
                }
                _hub.Status = "已放置卫星图板（常规模型，已选中）：在属性栏改「边长」改大小，改完点面板里的「按板大小重贴图」让图重新铺满。可移动、旋转、删除，Ctrl+Z 撤销。当前三维视图已切到「真实」样式（有视图样板锁定时请手动切）。";
                BeginInvoke(new Action(() => { _mapShow.Checked = false; }));     // the temporary display would only double it
                uidoc.RefreshActiveView();
            }
            catch (Exception ex)
            {
                try { if (grp.HasStarted() && grp.GetStatus() == TransactionStatus.Started) grp.RollBack(); } catch (Exception) { }
                _hub.Status = "放置失败：" + ex.Message;
            }
        });
    }

    // ───────────── the editable slab family ─────────────

    private const string SlabFamilyName = "项目场景_卫星图板_v2", SlabSide = "边长", SlabMat = "卫星图材质";

    /// <summary>Picture fitted to a square slab with the given side (feet): one picture = one slab, centred. Asset distances are in inches.</summary>
    private static void FitTexture(Autodesk.Revit.DB.Visual.Asset bmp, double sideFt)
    {
        void Dist(string name, double v) { if (bmp.FindByName(name) is Autodesk.Revit.DB.Visual.AssetPropertyDistance d) d.Value = v; }
        double t = sideFt * 12.0;
        Dist("texture_RealWorldScaleX", t); Dist("texture_RealWorldScaleY", t);
        Dist("texture_RealWorldOffsetX", -t / 2); Dist("texture_RealWorldOffsetY", -t / 2);
        if (bmp.FindByName("texture_WAngle") is Autodesk.Revit.DB.Visual.AssetPropertyDouble wa) wa.Value = 0.0;
    }

    private sealed class WarnEater : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor fa) { fa.DeleteAllWarnings(); return FailureProcessingResult.Continue; }
    }

    private sealed class OverwriteLoad : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) { overwriteParameterValues = false; return true; }
        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        { source = FamilySource.Family; overwriteParameterValues = false; return true; }
    }

    /// <summary>The project's slab family; built once (a thin Generic Model slab with 边长/卫星图材质 instance parameters) and loaded.</summary>
    private static string PrepareSlabFamilyFile(UIApplication app)
    {
        string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tianheluo", "map-export");
        System.IO.Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, SlabFamilyName + ".rfa");
        if (!System.IO.File.Exists(path)) BuildSlabFamily(app.Application, path);
        return path;
    }

    /// <summary>Must be called inside the project transaction (Revit 2026 returns false for LoadFamily outside one).</summary>
    private static Family EnsureSlabFamily(Document doc, string path)
    {
        foreach (Family f in new FilteredElementCollector(doc).OfClass(typeof(Family)))
            if (f.Name == SlabFamilyName) return f;
        if (!doc.LoadFamily(path, new OverwriteLoad(), out Family fam) || fam is null)
            throw new InvalidOperationException("族载入失败：" + path);
        return fam;
    }

    private static string FindGenericTemplate(string dir)
    {
        if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir)) throw new InvalidOperationException("找不到族样板目录：" + dir);
        string? best = null;
        foreach (var f in System.IO.Directory.GetFiles(dir, "*.rft"))
        {
            string nm = System.IO.Path.GetFileName(f);
            bool generic = nm.Contains("常规模型") || nm.IndexOf("Generic Model", StringComparison.OrdinalIgnoreCase) >= 0;
            bool bad = nm.Contains("基于") || nm.Contains("自适应") || nm.IndexOf("based", StringComparison.OrdinalIgnoreCase) >= 0
                       || nm.IndexOf("adaptive", StringComparison.OrdinalIgnoreCase) >= 0 || nm.IndexOf("pattern", StringComparison.OrdinalIgnoreCase) >= 0;
            if (generic && !bad && (best is null || nm.Length < System.IO.Path.GetFileName(best).Length)) best = f;
        }
        return best ?? throw new InvalidOperationException("族样板目录里没有「常规模型」样板：" + dir);
    }

    private static void BuildSlabFamily(Autodesk.Revit.ApplicationServices.Application rapp, string path)
    {
        var fd = rapp.NewFamilyDocument(FindGenericTemplate(rapp.FamilyTemplatePath));
        if (fd is null) throw new InvalidOperationException("新建族文档失败。");
        try
        {
            Transaction Begin(string name)
            {
                var t = new Transaction(fd, name);
                var o = t.GetFailureHandlingOptions(); o.SetFailuresPreprocessor(new WarnEater()); t.SetFailureHandlingOptions(o);
                t.Start(); return t;
            }
            void End(Transaction t)
            {
                var st = t.Commit();
                if (st != TransactionStatus.Committed) throw new InvalidOperationException("做族失败（" + t.GetName() + "）。");
            }

            var fm = fd.FamilyManager;
            var view = new FilteredElementCollector(fd).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().First(v => !v.IsTemplate);
            const double H = 5.0;   // starting half size in feet; the formulas take over below

            // stage 1: parameters, reference planes, the extrusion (top face at the reference level, 6 mm thick)
            ReferencePlane left, right, front, back, cx = null!, cy = null!;
            Extrusion ex;
            FamilyParameter pw, hw, pm;
            var t1 = Begin("a");
#if NETFRAMEWORK
            pw = AddParamCompat(fm, SlabSide, "Geometry", "Length");
            hw = AddParamCompat(fm, "半边", "Geometry", "Length");
            pm = AddParamCompat(fm, SlabMat, "Materials", "Material");
#else
            pw = fm.AddParameter(SlabSide, GroupTypeId.Geometry, SpecTypeId.Length, true);
            hw = fm.AddParameter("半边", GroupTypeId.Geometry, SpecTypeId.Length, true);
            pm = fm.AddParameter(SlabMat, GroupTypeId.Materials, SpecTypeId.Reference.Material, true);
#endif
            fm.NewType("卫星图");
            fm.Set(pw, 2 * H); fm.Set(hw, H);     // non-zero before the formulas, else the sketch collapses
            foreach (ReferencePlane rp in new FilteredElementCollector(fd).OfClass(typeof(ReferencePlane)))
            {
                if (!(rp.Name.Contains("中心") || rp.Name.IndexOf("center", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                if (Math.Abs(rp.Normal.X) > 0.5) cx = rp; else if (Math.Abs(rp.Normal.Y) > 0.5) cy = rp;
            }
            if (cx is null || cy is null) throw new InvalidOperationException("族样板里没有中心参照平面。");
            ReferencePlane Mk(string name, XYZ b, XYZ f)
            {
                var rp = fd.FamilyCreate.NewReferencePlane(b, f, XYZ.BasisZ, view); rp.Name = name; return rp;
            }
            left = Mk("左", new XYZ(-H, 0, 0), new XYZ(-H, 1, 0)); right = Mk("右", new XYZ(H, 0, 0), new XYZ(H, 1, 0));
            front = Mk("前", new XYZ(0, -H, 0), new XYZ(1, -H, 0)); back = Mk("后", new XYZ(0, H, 0), new XYZ(1, H, 0));
            var sp = SketchPlane.Create(fd, view.GenLevel.Id);
            var loop = new CurveArray();
            var pts = new[] { new XYZ(-H, -H, 0), new XYZ(H, -H, 0), new XYZ(H, H, 0), new XYZ(-H, H, 0) };
            for (int i = 0; i < 4; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
            var prof = new CurveArrArray(); prof.Append(loop);
            ex = fd.FamilyCreate.NewExtrusion(true, prof, sp, 0.02);
            ex.get_Parameter(BuiltInParameter.EXTRUSION_START_PARAM).Set(-0.02);
            ex.get_Parameter(BuiltInParameter.EXTRUSION_END_PARAM).Set(0.0);
            End(t1);

            // stage 2: lock the sketch edges to the planes and dimension centre-to-edge
            var t2 = Begin("b");
            foreach (ElementId id in ex.Sketch.GetDependentElements(new ElementClassFilter(typeof(CurveElement))))
            {
                if (fd.GetElement(id) is not ModelCurve mc) continue;
                var c = mc.GeometryCurve; var p0 = c.GetEndPoint(0); var p1 = c.GetEndPoint(1);
                var tgt = Math.Abs(p0.X - p1.X) < 1e-6 ? (p0.X < 0 ? left : right) : (p0.Y < 0 ? front : back);
                fd.FamilyCreate.NewAlignment(view, tgt.GetReference(), c.Reference);
            }
            Dimension Dim(ReferencePlane a, ReferencePlane b, XYZ q0, XYZ q1)
            {
                var ra = new ReferenceArray(); ra.Append(a.GetReference()); ra.Append(b.GetReference());
                return fd.FamilyCreate.NewDimension(view, Line.CreateBound(q0, q1), ra);
            }
            var d1 = Dim(cx, right, new XYZ(0, -H - 2, 0), new XYZ(H, -H - 2, 0));
            var d2 = Dim(left, cx, new XYZ(-H, -H - 3, 0), new XYZ(0, -H - 3, 0));
            var d3 = Dim(cy, back, new XYZ(-H - 2, 0, 0), new XYZ(-H - 2, H, 0));
            var d4 = Dim(front, cy, new XYZ(-H - 3, -H, 0), new XYZ(-H - 3, 0, 0));
            End(t2);

            // stage 3: half sizes drive the planes, the full 宽度/长度 drive the half sizes; the material belongs to a parameter
            var t3 = Begin("c");
            d1.FamilyLabel = hw; d2.FamilyLabel = hw; d3.FamilyLabel = hw; d4.FamilyLabel = hw;
            fm.SetFormula(hw, SlabSide + " / 2");
            fm.AssociateElementParameterToFamilyParameter(ex.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), pm);
            End(t3);

            // stage 4: a sensible default size (100 m x 100 m)
            var t4 = Begin("d");
            fm.Set(pw, 100 / 0.3048);
            End(t4);

            fd.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
        }
        finally { try { fd.Close(false); } catch (Exception) { } }
    }

    /// <summary>After the user changed 宽度/长度 (or dragged the grips): stretch the picture again over the whole slab.</summary>
    private void RefitSlabs()
    {
        _hub.Status = "正在重贴图…";
        _bridge.Post(app =>
        {
            var uidoc = app.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc is null) { _hub.Status = "没有打开的项目。"; return; }
            using var tr = new Transaction(doc, "项目场景：按板大小重贴图");
            try
            {
                tr.Start();
                int n = 0;
                var ids = new List<ElementId>(uidoc!.Selection.GetElementIds());
                if (ids.Count == 0)
                    foreach (FamilyInstance fi0 in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance))) ids.Add(fi0.Id);
                foreach (var id in ids)
                {
                    if (doc.GetElement(id) is not FamilyInstance fi || fi.Symbol?.Family?.Name != SlabFamilyName) continue;
                    double w = fi.LookupParameter(SlabSide)?.AsDouble() ?? 0;
                    var mid = fi.LookupParameter(SlabMat)?.AsElementId();
                    if (w <= 0 || mid is null || doc.GetElement(mid) is not Material m || m.AppearanceAssetId == ElementId.InvalidElementId) continue;
                    var scope = new Autodesk.Revit.DB.Visual.AppearanceAssetEditScope(doc);
                    try
                    {
                        var ed = scope.Start(m.AppearanceAssetId);
                        var bmp = ed.FindByName("generic_diffuse").GetSingleConnectedAsset();
                        if (bmp is null) { scope.Cancel(); continue; }
                        FitTexture(bmp, w);
                        scope.Commit(false); n++;
                    }
                    catch (Exception) { try { scope.Cancel(); } catch (Exception) { } throw; }
                    finally { try { scope.Dispose(); } catch (Exception) { } }
                }
                tr.Commit();
                uidoc.RefreshActiveView();
                _hub.Status = n == 0 ? "没找到卫星图板：先选中板，或先点「放成真图片」。" : $"已按板大小重贴 {n} 块图。";
            }
            catch (Exception ex)
            {
                try { if (tr.HasStarted() && tr.GetStatus() == TransactionStatus.Started) tr.RollBack(); } catch (Exception) { }
                _hub.Status = "重贴图失败：" + ex.Message;
            }
        });
    }

    /// <summary>Mean colour of the picture, so the slab also looks right in Shaded views.</summary>
    private static Autodesk.Revit.DB.Color AverageColor(string file)
    {
        using var src = new Bitmap(file);
        using var small = new Bitmap(src, new Size(16, 16));
        long r = 0, g = 0, b = 0;
        for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) { var c = small.GetPixel(x, y); r += c.R; g += c.G; b += c.B; }
        return new Autodesk.Revit.DB.Color((byte)(r / 256), (byte)(g / 256), (byte)(b / 256));
    }

    private void RemoveMap()
    {
        _hub.Map = null; _engine.Credit = "";
        if (_mode < 0 && _hub.Season == Season.None) _engine.Stop();
        _hub.Status = "地图已移除。";
        Redraw();
    }

    private void MapNudged()
    {
        if (_mapSetting) return;
        _hub.MapE = (double)_mapE.Value; _hub.MapN = (double)_mapN.Value; _hub.MapRot = (double)_mapRot.Value; _hub.MapZ = (double)_mapZ.Value;
        Redraw();
    }

    // ───────────── 3D view data ─────────────

    private void EnsureServer()
    {
        if (_server is null)
        {
            _server = new WeatherServer(_hub);
            var svc = (MultiServerService)ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService);
            svc.AddServer(_server);
            var ids = new List<Guid>(svc.GetActiveServerIds()) { _server.GetServerId() };
            svc.SetActiveServers(ids);
        }
        _server.Enabled = true;
    }

    /// <summary>Read the active 3D view's geometry (read-only; takes a few seconds on big models).</summary>
    private void PostBuild()
    {
        _hub.Status = "正在读取模型…（大模型要几秒）";
        _bridge.Post(app =>
        {
            EnsureServer();
            var uidoc = app.ActiveUIDocument;
            if (uidoc?.ActiveView is not View3D v3)
            {
                _hub.Status = "当前不是三维视图：切到三维视图后点「重新读取模型」。";
                return;
            }
            _attemptedView = v3.Id.V();
            var cache = SceneBuilder.Build(uidoc.Document, v3);
            _hub.Scene = cache;
            _server!.Invalidate();
            _hub.Status = cache.Summary;
            uidoc.RefreshActiveView();
        });
    }

    /// <summary>The user switched to another 3D view: read it once automatically.</summary>
    private void AutoBuild()
    {
        if (!_engine.Running || (!_hub.CoverOn && !_hub.LandOn)) return;
        var cam = _hub.Camera;
        if (cam is null || WeatherHub.SecondsSince(_hub.CameraChangedTicks) > 3) return;
        if (cam.ViewId != _attemptedView && (_hub.Scene is null || _hub.Scene.ViewId != cam.ViewId)) PostBuild();
    }

    private void Redraw()
    {
        _bridge.Post(app => { app.ActiveUIDocument?.RefreshActiveView(); });
    }

    private void Refresh2()
    {
        _regular ??= new Font(Font, FontStyle.Regular);
        _bold ??= new Font(Font, FontStyle.Bold);
        foreach (var (btn, mode) in _buttons) btn.Font = mode == _mode ? _bold : _regular;
        if (!_engine.Running) { _status.Text = "已关闭。\n" + _hub.Status; return; }
        _searchBtn.Enabled = !_mapBusy; _importBtn.Enabled = !_mapBusy;

        string head;
        if (_mode == 1)
        {
            var w = _live;
            if (w is null) head = _liveError.Length > 0 ? "取天气失败：" + _liveError : "正在取实时天气…";
            else
            {
                string eff = w.Effect == Season.None ? "无降水，不画雨雪" : EffectName(w.Effect);
                head = $"实时（{_cur?.Name}）：{w.Text} {w.TempC:0.#}°C 风 {w.WindKmh:0}km/h（{w.Time}）→ {eff}"
                     + (_liveError.Length > 0 ? "\n（最近一次刷新失败：" + _liveError + "）" : "");
            }
        }
        else if (_mode < 0) head = "天气特效已关" + (_hub.Map is not null ? "，地图还在" : "");
        else head = EffectName(_engine.Season) + (_mode == 0 ? "（按本机日期）" : "");
        string land = _engine.MaskActive ? " · 已落到构件" : "";
        _status.Text = $"{head}\n{_engine.ParticleCount} 粒子 · {_engine.Fps} 帧/秒 · 每帧约 {_engine.FrameCostMs:0.0} 毫秒{land}\n{_hub.Status}";
    }

    private static string EffectName(Season s) => s switch
    {
        Season.Spring => "春雨与花瓣", Season.Summer => "大雨", Season.Autumn => "落叶", Season.Winter => "下雪", Season.Drizzle => "毛毛雨", _ => "无",
    };

    private bool _forceClose;
    /// <summary>Close for good (used when a newer build of the plugin takes over).</summary>
    public void Shutdown() { _forceClose = true; Close(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_forceClose && e.CloseReason == CloseReason.UserClosing && _engine.Running) { e.Cancel = true; Hide(); return; }
        _ui.Stop(); _ui.Dispose(); _suggest.Stop(); _suggest.Dispose();
        _engine.Dispose();
        var server = _server;
        if (server is not null)
        {
            server.Enabled = false;
            _bridge.Post(app =>
            {
                var svc = (MultiServerService)ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService);
                var ids = new List<Guid>(svc.GetActiveServerIds()); ids.Remove(server.GetServerId());
                svc.SetActiveServers(ids);
                svc.RemoveServer(server.GetServerId());
                app.ActiveUIDocument?.RefreshActiveView();
            });
        }
        _bold?.Dispose(); _regular?.Dispose();
        base.OnFormClosing(e);
    }

#if NETFRAMEWORK
    /// <summary>族参数（实例）：同一个 net472 DLL 要在 2018~2024 都能跑。2022 起用 GroupTypeId / SpecTypeId（ForgeTypeId）重载，
    /// 更早用 BuiltInParameterGroup / ParameterType（2023 起 ParameterType 已删）。两种都用反射按「在不在」挑，不在编译期绑死。</summary>
    static FamilyParameter AddParamCompat(FamilyManager fm, string name, string group, string spec)
    {
        var asm = typeof(FamilyManager).Assembly;
        const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        object? Stat(System.Type? t, string n) => t == null ? null : (t.GetProperty(n, S)?.GetValue(null) ?? t.GetField(n, S)?.GetValue(null));
        var gt = asm.GetType("Autodesk.Revit.DB.GroupTypeId");
        var st = asm.GetType(spec == "Material" ? "Autodesk.Revit.DB.SpecTypeId+Reference" : "Autodesk.Revit.DB.SpecTypeId");
        object? g = Stat(gt, group), sp = Stat(st, spec);
        if (g != null && sp != null)
        {
            var m = typeof(FamilyManager).GetMethod("AddParameter", new[] { typeof(string), g.GetType(), sp.GetType(), typeof(bool) });
            if (m != null) return (FamilyParameter)m.Invoke(fm, new object[] { name, g, sp, true })!;
        }
        var pg = asm.GetType("Autodesk.Revit.DB.BuiltInParameterGroup")!;
        var pt = asm.GetType("Autodesk.Revit.DB.ParameterType")!;
        var gv = System.Enum.Parse(pg, group == "Materials" ? "PG_MATERIALS" : "PG_GEOMETRY");
        var sv = System.Enum.Parse(pt, spec);
        var m2 = typeof(FamilyManager).GetMethod("AddParameter", new[] { typeof(string), pg, pt, typeof(bool) })!;
        return (FamilyParameter)m2.Invoke(fm, new object[] { name, gv, sv, true })!;
    }
#endif
}
