using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Reflection;
using Microsoft.Win32;
using Path = System.IO.Path;

partial class Studio : Window
{
    const string Pink = "#ffb1d4", Lilac = "#c7adff", Mint = "#86e5d0", Ink = "#201b2b", Muted = "#b3a9c5", White = "#f5f0fb", Card = "#292536";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] Palette = { Pink, "#ffb2c8", "#ffbfad", "#ffcf99", "#f2d995", "#badeaa", Mint, "#8bdfe7", "#9ecffa", "#b4baff", Lilac, "#e6b0f9" };
    static readonly double[] Hz = { 25, 50, 100, 200, 400, 600, 1000, 2000, 4000, 8000, 16000, 20000 };
    PortableLibrary data;
    string storageError;
    readonly Dictionary<string, string> prefs = new Dictionary<string, string>();
    readonly List<string> files = new List<string>();


    readonly Dictionary<int, string> paths = new Dictionary<int, string>();
    readonly List<string> sources = new List<string>(), outputs = new List<string>();
    readonly bool[] muted = new bool[3];
    readonly double[] v = new double[43];
    readonly Action<double>[] setters = new Action<double>[43];
    readonly DispatcherTimer timer = new DispatcherTimer();
    readonly StreamReader input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
    readonly StreamWriter output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
    bool live, loading = true, dirty, routeDirty, volumeDirty, saveNeeded, connected;
    int seq, padColumns = 2;
    TextBlock limit, notice, cable; Border switchTrack, switchDot, connection;
    Button settings, listen;
    ComboBox mic, phones, mode, preset;
    StackPanel pads;
    Border empty;
    TextBlock[] peakText = new TextBlock[2]; Border[] bars = new Border[2];
    bool monitoring;
    string preview;
    static SolidColorBrush B(string color) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Tone(color))); b.Freeze(); return b; }
    static T Add<T>(Panel p, T child, int col = 0, int row = 0) where T : UIElement { p.Children.Add(child); Grid.SetColumn(child, col); Grid.SetRow(child, row); return child; }
    static TextBlock Txt(string s, double size = 13, string color = White, bool bold = false)
    {
        return new TextBlock { Text = L(s), FontSize = size, Foreground = B(color), VerticalAlignment = VerticalAlignment.Center, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
    }
    static TextBlock Symbol(string icon, string color = Muted, double size = 15) { var t = Txt(icon, size, color); t.TextTrimming = TextTrimming.None; t.HorizontalAlignment = HorizontalAlignment.Center; t.FontFamily = new FontFamily("Segoe MDL2 Assets"); return t; }
    static StackPanel H() { return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; }
    static Grid Col(params double[] widths) { var g = new Grid(); foreach (double w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) }); return g; }
    static Grid Rows(params double[] heights) { var g = new Grid(); foreach (double h in heights) g.RowDefinitions.Add(new RowDefinition { Height = h == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(h) }); return g; }
    static T Gap<T>(T el, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement { el.Margin = new Thickness(left, top, right, bottom); return el; }
    static Border Box(UIElement child, string bg = Card, double pad = 14, double radius = 15)
    {
        return new Border { Background = B(bg), Child = child, CornerRadius = new CornerRadius(radius), BorderBrush = B("#393349"), BorderThickness = new Thickness(1), Padding = new Thickness(pad) };
    }
    static StackPanel Heading(string icon, string label, string color = Lilac)
    {
        // Align visible glyphs instead of mixing the icon and text font baselines.
        var h = H();
        var glyph = new FormattedText(icon, Inv, FlowDirection.LeftToRight,
            new Typeface("Segoe MDL2 Assets"), 16, B(color), 1.0).BuildGeometry(new Point());
        var slot = Add(h, new Grid { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center });
        double scale = 16 / Math.Max(glyph.Bounds.Width, glyph.Bounds.Height);
        Add(slot, new System.Windows.Shapes.Path {
            Data = glyph, Fill = B(color), Stretch = Stretch.Fill,
            Width = glyph.Bounds.Width * scale, Height = glyph.Bounds.Height * scale,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
        Add(h, Gap(Txt(label, 17, White, true), 8));
        return h;
    }
    static Button Btn(object text, Action click, string bg = "#3b354c", string fg = White)
    {
        var b = new Button { Content = text is string ? L((string)text) : text, Padding = new Thickness(8, 4, 8, 4), MinHeight = 29, Background = B(bg), Foreground = B(fg), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
        b.Click += (s, e) => click(); return b;
    }
    static Button IconButton(string icon, string hint, Action click)
    {
        var b = Btn(Symbol(icon, Muted, 14), click, "Transparent"); b.ToolTip = L(hint); b.Padding = new Thickness(0); b.Width = 26; b.Height = 26; b.MinHeight = 0; return b;
    }
    static ComboBox Choice(params string[] labels)
    {
        var c = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
        foreach (var s in labels) c.Items.Add(L(s)); if (labels.Length > 0) c.SelectedIndex = 0;
        c.SelectionChanged += (s, e) => c.ToolTip = c.SelectedItem; return c;
    }
    static string Num(double d) { return d.ToString("0.##", Inv); }
    string Get(string k) { return prefs.ContainsKey(k) ? prefs[k] : ""; }
    void LoadPrefs()
    {
        prefs["limiter"] = "off";
        v[1] = -6; v[2] = 100; v[40] = -18;
        for (int i = 0; i < 12; i++) { v[4 + i] = Hz[i]; v[28 + i] = 1.41; }
        try {
            data.Initialize(preview==null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Fader","desktop.txt") : null);
            foreach (string line in File.ReadAllLines(data.Config))
            {
                int n = line.IndexOf('\t'); if (n < 1) continue; string key = line.Substring(0, n), value = line.Substring(n + 1);
                if (key == "file") files.Add(data.Resolve(value)); else if (key != "steps" && key != "numbers" && key != "wheel" && key != "layerNew" && key != "voices" && key != "virtualName") prefs[key] = value;
            }
        }catch(Exception ex){storageError="Cannot prepare portable data. "+ex.Message;return;}
        var values = Get("levels").Split(',');
        if (values.Length == 41 || values.Length == v.Length) for (int i = 0; i < values.Length; i++) { double d; if (double.TryParse(values[i], NumberStyles.Float, Inv, out d) && !double.IsNaN(d) && !double.IsInfinity(d)) v[i] = d; }
        for (int i = 0; i < 3; i++) muted[i] = Get("mute" + i) == "1";
    }
    void Save()
    {
        if (loading) return;
        try
        {
            if(storageError!=null){Warn(storageError);return;}
            prefs["levels"] = String.Join(",", v.Select(Num));
            for (int i = 0; i < 3; i++) prefs["mute" + i] = muted[i] ? "1" : "0";
            StoreBoards();
            var lines = prefs.Select(k => k.Key + "\t" + k.Value).Concat(files.Select(f => "file\t" + data.Relative(f)));
            data.Write(lines);
            saveNeeded = false;
        }
        catch (Exception ex) { Warn(ex.Message); }
    }
    string Request(string command, string body = "")
    {
        output.WriteLine(command + "\t" + body);
        string line = input.ReadLine(); if (line == null) throw new IOException("Audio engine closed. Reopen Fader.");
        if (!line.StartsWith("ok\t")) throw new IOException(line.Substring(line.IndexOf('\t') + 1));
        return line.Substring(3);
    }
    void Warn(string text) { notice.Text = text; notice.ToolTip = text; notice.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible; }
    string Values() { return String.Join(",", v.Take(40).Concat(v.Skip(41)).Select((n, i) => i < 3 && muted[i] ? (i == 2 ? "0" : "-90") : Num(n))) + (Get("limiter") == "off" ? ",0" : ",1"); }
    string virtualName = "VB-CABLE";
    string namingError = "";
    void ApplyVirtualName()
    {
        namingError = "";
#if CHECK_UI
        if (preview != null && Environment.GetEnvironmentVariable("FADER_TEST_NAMING") != "1") return;
#endif
        try
        {
            Request("/name");
        }
        catch (IOException ex) { namingError = ex.Message; }
    }
    void RefreshDevices()
    {
        bool prev = loading; loading = true;
        try
        {
            string[] list = Request("/devices").Split('\t');
            connected = list[0] == "true";
            virtualName = String.IsNullOrWhiteSpace(list[1]) ? "VB-CABLE" : list[1];
            connection.ToolTip = L("Choose CABLE Output in your voice app").Replace("CABLE Output", virtualName);
            mode.ToolTip = virtualName;
            mic.Items.Clear(); sources.Clear(); mic.Items.Add(L("Soundboard only")); sources.Add("none"); mic.SelectedIndex = 0;
            foreach (string line in list.Skip(2))
            {
                int n = line.IndexOf(' '); if (n < 1) continue; string name = line.Substring(n + 1);
                sources.Add(line.Substring(0, n)); mic.Items.Add(name); if (name == Get("mic")) mic.SelectedIndex = mic.Items.Count - 1;
            }
            phones.Items.Clear(); outputs.Clear(); phones.Items.Add(L("Choose headphones")); outputs.Add(""); phones.SelectedIndex = 0;
            foreach (string line in Request("/outputs").Split('\t'))
            {
                int n = line.IndexOf(' '); if (n < 1) continue;
                string id = line.Substring(0, n); outputs.Add(id); phones.Items.Add(line.Substring(n + 1)); if (id == Get("phones")) phones.SelectedIndex = phones.Items.Count - 1;
            }
            Warn(connected ? namingError : L("No audio device") + " · VB-CABLE");
        }
        finally { loading = prev; }
        Paint();
    }
    void Paint()
    {
        PaintVoice();
        cable.Text = virtualName + "   ·   " + L(connected && live ? "Live" : "Offline");
        cable.Foreground = B(connected && live ? Mint : Muted);
        switchTrack.Background = B(monitoring ? Mint : "#49425b");
        switchDot.HorizontalAlignment = monitoring ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        switchDot.Background = B(monitoring ? Ink : White);
        listen.IsEnabled = live && (phones.SelectedIndex > 0 || monitoring);
        listen.ToolTip = L(phones.SelectedIndex <= 0 ? "Choose headphones" : "Only changes what you hear.");
        System.Windows.Automation.AutomationProperties.SetName(listen, L("Loopback") + " " + (monitoring ? "✓" : "–"));
    }
    void Start()
    {
        if (mic.SelectedIndex<=0) voiceOn=false;
        voiceState=voiceOn?"loading":"off";
        Warn(""); Request("/start", sources[mic.SelectedIndex] + (voiceOn ? " "+VoiceSpec : "") + ":" + Values()); live = true; routeDirty = monitoring;
        ResetPads(); Paint();
    }
    void Stop()
    {
        live = false; monitoring = false; Paint(); ResetPads(); Meter(0, 0); Meter(1, 0); SetLimiter(false); Request("/off");
    }
    void Tick()
    {
        if (!live) return;
        try
        {
            if (dirty) { dirty = false; Request("/settings", Values()); }
            string db = monitoring && (routeDirty || volumeDirty) ? Math.Round(v[40] * 10).ToString(Inv) : "";
            if (routeDirty)
            {
                routeDirty = volumeDirty = false;
                try { Request("/monitor", monitoring ? (mode.SelectedIndex == 0 ? "direct " : "cable ") + db + " " + outputs[phones.SelectedIndex] : "off"); }
                catch (Exception e) { monitoring = false; Paint(); Warn(e.Message); }
            }
            else if (volumeDirty && monitoring) { volumeDirty = false; Request("/volume", db); }
            var reply = Request("/meter").Split('\t'); var fields = reply[0].Split(' ');
            for (int i = 0; i < 2; i++) Meter(i, double.Parse(fields[i], Inv));
            SetLimiter(double.Parse(fields[2], Inv) > .01);
            foreach (string id in fields.Skip(3)) Finish(int.Parse(id));
            foreach (string msg in reply.Skip(1)) { if (msg.StartsWith("voice ")) { voiceState=msg.Substring(6); PaintVoice(); continue; } if (msg.StartsWith("@")) { Progress(msg); continue; } if (!msg.StartsWith("clip ")) { monitoring = false; Paint(); } Warn(msg.StartsWith("clip ") ? L("Cannot play") + " · " + msg.Substring(5) : L("Loopback") + " · " + msg); }
        }
        catch (Exception e) { try { Stop(); } catch { } Warn(e.Message); }
    }
    CheckBox limiterToggle;
    bool limiting;
    void SetLimiter(bool active)
    {
        if (limiting == active) return;
        limiting = active;
        limit.Text = L(active && Get("limiter") != "off" ? "Limiting" : "Limiter");
        limit.Foreground = B(Get("limiter") == "off" ? Muted : active ? Pink : Mint);
    }
    readonly double[] lastLevels = new double[2];
    void Meter(int i, double level)
    {
        if (lastLevels[i] == level) return;
        lastLevels[i] = level;
        double db = 20 * Math.Log10(level); peakText[i].Text = level > 0 ? db.ToString("0.0", Inv) + " dB" : "−∞ dB";
        if (i == 1) {
            bool clipped = level > 1;
            bars[i].Background = B(clipped ? "#ff505e" : Mint);
            peakText[i].Foreground = B(clipped ? "#ff505e" : White);
            if (clipped) peakText[i].Text = "0 dB";
        }
        ((ScaleTransform)bars[i].RenderTransform).ScaleX = Math.Max(0, Math.Min(1, (db + 60) / 60));
    }
    Slider Pair(int i, Panel host, int col, int row, double min, double max, double step, string label, string color, bool vertical = false)
    {
        var text = Add(host, new TextBox { ToolTip = L(label) + "   ·   ↑ ↓   ↵", Foreground = B(color), FontWeight = FontWeights.Medium }, col, row);
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 10, Foreground = B(color), Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal, ToolTip = L(label) };
        if (!vertical) slider.Height = 21;
        var initial = i == 2 ? 100 : i == 40 ? -18 : 0;
        Action paint = () =>
        {
            var line = slider.Template == null ? null : slider.Template.FindName("line", slider) as Border;
            if (line == null) return;
            var fill = new LinearGradientBrush { StartPoint = new Point(0, vertical ? 1 : 0), EndPoint = new Point(vertical ? 0 : 1, 0) };
            double f = (slider.Value - min) / (max - min), lo = vertical || i >= 41 ? Math.Min(.5, f) : 0, hi = vertical || i >= 41 ? Math.Max(.5, f) : f;
            Color shade = B("#49425b").Color, active = slider.Foreground is SolidColorBrush ? ((SolidColorBrush)slider.Foreground).Color : shade;
            fill.GradientStops.Add(new GradientStop(shade, lo)); fill.GradientStops.Add(new GradientStop(active, lo));
            fill.GradientStops.Add(new GradientStop(active, hi)); fill.GradientStops.Add(new GradientStop(shade, hi));
            line.Background = fill;
        };
        slider.Loaded += (s, e) => paint();
        Action<double> set = d =>
        {
            d = Math.Round(Math.Max(min, Math.Min(max, d)), step == 1 ? 0 : step == .01 ? 2 : 1);
            if (v[i] != d && !loading)
            {
                if (i == 40) volumeDirty = true; else dirty = true;

                saveNeeded = true;
            }
            v[i] = d; if (i >= 41) PaintPitch(); text.Text = Num(d); slider.Value = d;
            if (!loading && i >= 3 && i < 40 && preset != null) { loading = true; preset.SelectedIndex = CurrentPreset(); loading = false; }
        };
        setters[i] = set; set(v[i]);
        slider.ValueChanged += (s, e) => { set(e.NewValue); if (slider.IsLoaded) paint(); };
        slider.MouseDoubleClick += (s, e) => { set(initial); e.Handled = true; };
        text.GotKeyboardFocus += (s, e) => text.SelectAll();
        text.PreviewMouseLeftButtonDown += (s, e) => { if (!text.IsKeyboardFocusWithin) { e.Handled = true; text.Focus(); } };
        text.LostKeyboardFocus += (s, e) => { double d; set(double.TryParse(text.Text.Replace(',', '.').Replace('−', '-'), NumberStyles.Float, Inv, out d) && !double.IsNaN(d) && !double.IsInfinity(d) ? d : v[i]); };
        text.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape || e.Key == Key.Enter) { if (e.Key == Key.Escape) set(v[i]); if (i >= 41) overlay.Focus(); else settings.Focus(); e.Handled = true; }
            if (e.Key == Key.Up || e.Key == Key.Down) { set(v[i] + step * (e.Key == Key.Up ? 1 : -1) * (Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 1)); text.SelectAll(); e.Handled = true; }
        };
        MouseWheelEventHandler wheel = (sender, e) =>
        {
            var amount = step * 10;
            set(v[i] + Math.Sign(e.Delta) * amount); e.Handled = true;
        };
        text.PreviewMouseWheel += wheel; slider.PreviewMouseWheel += wheel;
        return slider;
    }
    Grid Level(int i, string name, string color)
    {
        var g = Rows(24, 20); g.VerticalAlignment = VerticalAlignment.Center; var line = Add(g, Col(i < 3 ? 27 : 0, 0, 49, 23));
        if (i < 3)
        {
            Button mute = null;
            Action draw = () => { mute.Content = Symbol(muted[i] ? "\uE74F" : "\uE767", muted[i] ? Pink : color, 14); mute.ToolTip = L(muted[i] ? "Unmute" : "Mute") + " · " + L(name); };
            mute = Add(line, IconButton("", "", () => { muted[i] = !muted[i]; dirty = saveNeeded = true; draw(); })); draw();
        }
        else line.ColumnDefinitions[0].Width = new GridLength(0);
        Add(line, Txt(name, 13, White, true), 1);
        Add(line, Gap(Txt(i == 2 ? "%" : "dB", 11, Muted), 4), 3);
        Add(g, Pair(i, line, 2, 0, i == 2 ? 0 : i == 40 ? -60 : -30, i == 2 ? 200 : i == 40 ? 0 : 30, i == 2 ? 1 : .1, name, color), 0, 1);
        return g;
    }
    Border Routing()
    {
        var g = Rows(28, 8, 32); var h = Add(g, Col(0, 30)); Add(h, Heading("\uE720", "Microphone", Pink));
        var refresh = Add(h, IconButton("", "Refresh devices", () => { RefreshDevices(); if (!live && connected) Start(); }), 1);
        refresh.Content = LineIcon("M14 6 A6.4 6.4 0 1 0 14 12 M14 2 V6 H10", Muted);
        mic = Add(g, Choice(), 0, 2);
        mic.SelectionChanged += (s, e) => { if (loading || mic.SelectedIndex < 0) return; prefs["mic"] = mic.SelectedIndex == 0 ? "" : mic.SelectedItem.ToString(); saveNeeded = true; if (connected) Start(); };
        return Box(g);
    }
    Button pitchButton;
    void PaintPitch()
    {
        bool active = v[41] != 0 || v[42] != 0;
        pitchButton.Background = B(active ? Lilac : "#3b354c");
        pitchButton.Foreground = B(active ? Ink : White);
    }
    void PitchPanel()
    {
        var body = new StackPanel();
        for (int channel = 0; channel < 2; channel++)
        {
            var name = channel == 0 ? "Microphone" : "Soundboard";
            var color = channel == 0 ? Pink : Lilac;
            var row = Add(body, Gap(Col(0, 56, 98), 0, 4));
            Add(row, Txt(name, 14, color, true));
            Add(row, Gap(Txt("Semitones", 12, Muted), 8), 2);
            var slider = Pair(41 + channel, row, 1, 0, -12, 12, .1, L(name) + " · " + L("Pitch"), color);
            Add(body, Gap(slider, 0, 5));
            var scale = Add(body, Gap(Col(0, 0, 0), 0, 0, 0, 10));
            Add(scale, Txt("−12", 11, Muted));
            Add(scale, Txt("0", 11, Muted), 1).HorizontalAlignment = HorizontalAlignment.Center;
            Add(scale, Txt("+12", 11, Muted), 2).HorizontalAlignment = HorizontalAlignment.Right;
        }
        var actions = Add(body, Gap(Col(0, 10, 0), 0, 8));
        Add(actions, Btn("Reset", () => { setters[41](0); setters[42](0); }));
        Add(actions, Btn("Close", CloseOverlay, Pink, Ink), 2);
        ShowPanel("Pitch", "\uE8D6", body);
    }
    Border Mixer()
    {
        var g = Rows(26, 0, 0, 0, 9, 27, 27); var h = Add(g, Col(0, 68, 88));
        Add(h, new Viewbox { Child = Heading("\uE9E9", "Mixer", Mint), StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,0,6,0) });
        pitchButton = Add(h, Btn("Pitch", PitchPanel), 1);
        pitchButton.MinHeight = 24; pitchButton.Padding = new Thickness(5, 1, 5, 1);
        pitchButton.ToolTip = L("Pitch") + " · " + L("Semitones");
        PaintPitch();
        limiting = false;
        limit = Txt("Limiter", 11.5, Get("limiter") == "off" ? Muted : Mint);
        limiterToggle = Add(h, new CheckBox {
            Content = new Viewbox { Child = limit, StretchDirection = StretchDirection.DownOnly, MaxWidth = 65 }, IsChecked = Get("limiter") != "off", Cursor = Cursors.Hand,
            VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, ToolTip = L("Loopback is always limited.")
        }, 2);
        limiterToggle.Click += (sender,e) => {
            prefs["limiter"] = limiterToggle.IsChecked == true ? "on" : "off";
            limiting = true;
            SetLimiter(false);
            dirty = saveNeeded = true;
        };
        string[] labels = { "Microphone", "Soundboard", "Output volume" };
        for (int i = 0; i < 3; i++) Add(g, Gap(Level(i, labels[i], new[] { Pink, Lilac, Mint }[i]), 0, 5), 0, i + 1);
        for (int i = 0; i < 2; i++)
        {
            var line = Add(g, Col(58, 0, 66), 0, 5 + i);
            Add(line, Txt(i == 0 ? "Mic" : "Output", 11.5, Muted));
            lastLevels[i] = double.NaN;
            bars[i] = new Border { RenderTransform = new ScaleTransform(0, 1), Background = B(i == 0 ? Pink : Mint), CornerRadius = new CornerRadius(4) };
            Add(line, new Border { Child = bars[i], Height = 7, Background = B("#463f54"), CornerRadius = new CornerRadius(4) }, 1);
            peakText[i] = Add(line, Txt("", 11.5, White), 2); peakText[i].HorizontalAlignment = HorizontalAlignment.Right; Meter(i, 0);
        }
        return Box(g);
    }
    Border Monitor()
    {
        var g = monitorBody = Rows(27, 40, 39, 51, 26);
        var h = Add(g, Col(0, 46)); Add(h, Heading("\uE7F6", "Loopback", Lilac));
        switchDot = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) };
        switchTrack = new Border { Width = 40, Height = 22, CornerRadius = new CornerRadius(11), Child = switchDot };
        listen = Add(h, Btn(switchTrack, () => { Warn(""); monitoring = !monitoring; routeDirty = true; Paint(); }, "Transparent"), 1);
        listen.Padding = new Thickness(0); listen.MinHeight = 25; listen.Height = 26;
        mode = Add(g, Choice("Direct mix", L("Virtual mic")), 0, 1);
        mode.SelectedIndex = Get("mode") == "1" ? 1 : 0;
        mode.SelectionChanged += (s, e) => { prefs["mode"] = mode.SelectedIndex.ToString(); saveNeeded = routeDirty = true; };
        phones = Add(g, Choice(), 0, 2); phones.SelectionChanged += (s, e) => { if (loading || phones.SelectedIndex < 0) return; prefs["phones"] = outputs[phones.SelectedIndex]; monitoring = false; saveNeeded = routeDirty = true; Paint(); };
        Add(g, Gap(Level(40, "Listen volume", Lilac), 0, 6), 0, 3); Add(g, Txt("Only changes what you hear.", 11.5, Muted), 0, 4); return Box(g);
    }
    static readonly double[][] Curves ={
        new double[12],
        new double[]{-9,-6,-3,-2,-1,0,1,3,3,1,0,0},
        new double[]{-4,-1,2,2,1,0,0,-1,-1,-2,-2,0},
        new double[]{1,3,2,0,-1,0,0,0,0,0,0,0},
        new double[]{-12,-9,-4,1,-2,-1,1,2,2,-1,-2,-4},
        new double[]{-3,-2,-1,-1,0,0,1,2,3,4,3,1}
    };
    static readonly int[] Bass = { 0, -3, 3, 7, -2, 0 };
    int CurrentPreset()
    {
        for (int k = 0; k < Curves.Length; k++)
            if (v[3] == Bass[k] && Enumerable.Range(0, 12).All(i => v[4 + i] == Hz[i] && v[16 + i] == Curves[k][i] && v[28 + i] == 1.41)) return k;
        return Curves.Length;
    }
    void SetPreset(int choice)
    {
        if (choice < 0 || choice >= Curves.Length) return;
        loading = true;
        try
        {
            for (int i = 0; i < 12; i++) { setters[4 + i](Hz[i]); setters[16 + i](Curves[choice][i]); setters[28 + i](1.41); }
            setters[3](Bass[choice]); preset.SelectedIndex = choice;
        }
        finally { loading = false; }
        dirty = saveNeeded = true;
    }
    Border Equalizer()
    {
        var g = Rows(32, 11, 0, 10, 31);
        var h = Add(g, Col(0, 166, 9, 105)); Add(h, Heading("\uE9D9", "Equalizer", Lilac));
        preset = Add(h, Choice("Flat", "Voice clarity", "Warm", "Bass boost", "Podcast", "Bright", "Custom"), 1);
        preset.SelectedIndex = CurrentPreset();
        preset.SelectionChanged += (s, e) => { if (loading) return; if (preset.SelectedIndex == Curves.Length) { loading = true; preset.SelectedIndex = CurrentPreset(); loading = false; } else SetPreset(preset.SelectedIndex); };
        Add(h, Btn("Reset", () => SetPreset(0)), 3);
        var bands = Add(g, Col(37, 0), 0, 2);
        var axis = Add(bands, Rows(26, 0, 27, 27));
        Add(axis, Txt("Hz", 11.5, Muted)); Add(axis, Txt("dB", 11.5, Muted), 0, 2); Add(axis, Txt("Q", 11.5, Muted), 0, 3);
        var ticks = Add(axis, Rows(0, 0, 0, 0, 0), 0, 1);
        var area = Add(bands, Rows(26, 0, 27, 27), 1);
        var lines = Add(area, Rows(0, 0, 0, 0, 0), 0, 1);
        for (int i = 0; i < 5; i++)
        {
            Add(ticks, Txt(new[] { "+60", "+30", "0", "−30", "−60" }[i], 11, Muted), 0, i);
            Add(lines, new Border { Height = 1, Background = B(i == 2 ? "#625570" : "#3b354a") }, 0, i);
        }
        var columns = Add(bands, new UniformGrid { Rows = 1, Columns = 12 }, 1);
        for (int i = 0; i < 12; i++)
        {
            var col = Add(columns, Gap(Rows(26, 0, 27, 27), 2, 0, 2));
            Pair(i + 4, col, 0, 0, 20, 20000, 1, L("Frequency") + " (Hz)", White);
            var fader = Pair(i + 16, col, 0, 2, -60, 60, .1, L("Gain") + " " + (i + 1) + " (dB)", Palette[i], true);
            Add(col, Gap(fader, 0, 7, 0, 7), 0, 1);
            Pair(i + 28, col, 0, 3, .2, 10, .01, L("Bandwidth") + " (Q)", Muted);
        }
        var bass = Add(g, Col(110, 0, 12, 49, 23), 0, 4);
        Add(bass, Txt("Bass gain", 13, White, true));
        Add(bass, Pair(3, bass, 3, 0, -20, 20, .1, "Bass gain", Pink), 1);
        Add(bass, Gap(Txt("dB", 11, Muted), 4), 4); return Box(g);
    }
    static readonly string[] AudioExtensions = ".wav;.mp3;.aac;.m4a;.flac;.wma;.ogg;.opus;.mp4;.aif;.aiff".Split(';');
    sealed class PickerOwner : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; set; }
    }
    void Browse()
    {
        var row = Col(0, 10, 0);
        Add(row, Btn("Audio files", () => {
            CloseOverlay();
            var filter = String.Join(";", AudioExtensions.Select(ext => "*" + ext));
            var dlg = new OpenFileDialog { Multiselect = true, Title = L("Add sounds"), Filter = L("Audio files") + "|" + filter + "|" + L("All files") + "|*.*" };
            if (dlg.ShowDialog(this) == true) ImportSounds(dlg.FileNames);
        }, Pink, Ink));
        Add(row, Btn("Choose folder", () => {
            CloseOverlay();
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = L("Choose folder"), ShowNewFolderButton = false })
            {
                if (dlg.ShowDialog(new PickerOwner { Handle = hwnd }) == System.Windows.Forms.DialogResult.OK)
                    ImportSounds(new[] { dlg.SelectedPath });
            }
        }), 2);
        ShowPanel("Add sounds", "\uE710", row);
    }
    Studio(string file)
    {
        preview = file;

        Title = "Fader"; FontFamily = new FontFamily("Segoe UI"); FontSize = 13; Foreground = B(White);
        Background = B("#191722"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = Math.Min(1040, SystemParameters.WorkArea.Width); Height = Math.Min(700, SystemParameters.WorkArea.Height); MinWidth = 620; MinHeight = 460;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(0), ResizeBorderThickness = new Thickness(5), CornerRadius = new CornerRadius(12) });
        UseLayoutRounding = true; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        data=new PortableLibrary(preview==null?Path.Combine(AppDir,"Data"):preview+".data");
        LoadPrefs();
        base.Icon = Brand.IconImage(64);
#if CHECK_UI
        if(preview!=null){
          if(Environment.GetEnvironmentVariable("FADER_SIZE")!=null){
              string[] size=Environment.GetEnvironmentVariable("FADER_SIZE").Split('x');
              Width=int.Parse(size[0]);Height=int.Parse(size[1]);
          }
          if(Environment.GetEnvironmentVariable("FADER_LANG")!=null)prefs["language"]=Environment.GetEnvironmentVariable("FADER_LANG");
          if(Environment.GetEnvironmentVariable("FADER_BLACK")!=null)prefs["theme"]="black";
          if(Environment.GetEnvironmentVariable("FADER_LIGHT")!=null)prefs["theme"]="light";
          if(Environment.GetEnvironmentVariable("FADER_MAX")!=null)WindowState=WindowState.Maximized;

        }
#endif
        ApplyVirtualName();
        LoadBoards();
        SourceInitialized += (s, e) => { hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle; System.Windows.Interop.HwndSource.FromHwnd(hwnd).AddHook(WindowMessage); };
        BuildView();
        AllowDrop = true; Drop += (s, e) => { if (!showVoices && overlay == null && e.Data.GetDataPresent(DataFormats.FileDrop)) ImportSounds((string[])e.Data.GetData(DataFormats.FileDrop)); };
        PreviewKeyDown += (s, e) =>
        {
            if (overlay != null)
            {
                if (captureKey != null) captureKey(e);
                else if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; }
                return;
            }
            if (e.OriginalSource is TextBox || mic.IsDropDownOpen || preset.IsDropDownOpen || mode.IsDropDownOpen || phones.IsDropDownOpen || e.IsRepeat || Keyboard.Modifiers != ModifierKeys.None) return;
            if (DefaultStop && e.Key == Key.Escape) { StopSounds(); e.Handled = true; }

        };
        Loaded += (s, e) =>
        {
            if (preview == null)
            {
                if (connected) Start();
                if (namingError != "") Warn(namingError);
                StartShortcuts();
                DrawPads();
                if(storageError!=null)Warn(storageError);
                else if(paths.Values.Any(p=>!File.Exists(p)))Warn("Missing audio · Add the missing sounds again");
                OfferVoices();
            }
#if CHECK_UI
            if (preview != null) { RunPreview(); return; }
#endif
            int count = 0; timer.Interval = TimeSpan.FromMilliseconds(44); timer.Tick += (a, b) => { Tick(); if (++count % 24 == 0 && saveNeeded) Save(); }; timer.Start();
        };
        exitRequested = preview != null;
        Closing += (s,e)=>{
            if(packBusy){e.Cancel=true;return;}
            if(!exitRequested){
                e.Cancel=true;
                ShowCloseChoice();
                return;
            }
            if(importing>0){closeAfterImports=e.Cancel=true;Warn("Finishing sound import…");}
        };
        Closed += (s, e) => { DisposeTray(); timer.Stop(); shortcutTimer.Stop(); if (preview == null) Save(); try { Request("/quit"); } catch { } };
    }
    static Viewbox LineIcon(string geometry, string color)
    {
        var shape = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Stroke = B(color), StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        var canvas = new Canvas { Width = 16, Height = 17 }; Add(canvas, shape);
        return new Viewbox { Child = canvas, Width = 16, Height = 17 };
    }
    void BuildView()
    {
        loading = true; Appearance();
        var root = Rows(60, 0, 15); root.Background = Background;
        var viewport = new Grid { Background = Background, ClipToBounds=true };
        Add(viewport,root);
        Content = viewport; host = root;
        viewport.SizeChanged += (s,e)=>{
            double scale=Math.Min(1,Math.Min(e.NewSize.Width/744,e.NewSize.Height/550));
            if(scale>0)root.LayoutTransform=scale<1?new ScaleTransform(scale,scale):Transform.Identity;
        };
        var header = topBar = Add(root, Gap(Col(51, 94, 0, 222, 12, 38, 12, 36, 36, 36), 13, 0, 11));
        header.Background = Brushes.Transparent;
        header.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) Maximize(); else DragMove(); };
        Add(header, Brand.Cat()); Add(header, Gap(Txt("Fader", 25, White, true), 6), 1);
        var tabs=workspaceTabs=Add(header,Col(92,4,0,0,156,0),2);
        studioTab=Add(tabs,Btn("Studio",()=>SwitchPage(false,false)));
        mixerTab=Add(tabs,Btn("Mixer",()=>SwitchPage(true,false)),2);
        voiceTab=Add(tabs,Btn("Voice changer",()=>SwitchPage(false,true)),4);
        notice=Add(tabs,Gap(Txt("",12,Pink),8),5);
        cable = Txt("", 12, Mint, true); cable.HorizontalAlignment = HorizontalAlignment.Center;
        connection = Add(header, Box(cable, Card, 0, 15), 3); connection.Height = 30; connection.Padding = new Thickness(9, 0, 9, 0); connection.ToolTip = L("Choose CABLE Output in your voice app");
        settings = Add(header, IconButton("\uE713", "Settings", Settings), 5);
        settings.Content = Symbol("\uE713", White, 17); settings.Width = 32; settings.Height = 32;
        Add(header, IconButton("\uE921", "Minimize", () => WindowState = WindowState.Minimized), 7);
        Add(header, IconButton("\uE922", "Maximize", Maximize), 8);
        Add(header, IconButton("\uE8BB", "Close", Close), 9);
        BuildWorkspace(root);
        RefreshDevices(); loading = false;
    }
    void Maximize() { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
    [STAThread]
    public static void Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--restart-required"){
            var setupApp = new Application();
            var dialog = new SetupView(false);
            dialog.Restart();
            setupApp.Run(dialog);
            return;
        }
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected)
        {
            System.Diagnostics.Process.Start(Path.Combine(AppDir, "fader.exe")); return;
        }
        var app = new Application();
        app.DispatcherUnhandledException += (s, e) => { var w = app.MainWindow as Studio; if (w != null && w.notice != null) { w.Warn(e.Exception.Message); e.Handled = true; } };
        string previewPath = null;
#if CHECK_UI
        if (args.Length == 2 && args[0] == "--preview") previewPath = args[1];
#endif
        try { app.Run(new Studio(previewPath)); }
        catch (Exception e) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "Fader-launch-error.txt"), e.ToString()); Environment.ExitCode = 1; }
    }
}

