using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Runtime.InteropServices;

partial class Studio
{
    bool suspended, shortcutsStarted;
    Grid host, overlay;
    Action<KeyEventArgs> captureKey;
    readonly DispatcherTimer shortcutTimer = new DispatcherTimer();
    readonly Dictionary<int, int> bindings = new Dictionary<int, int>();
    readonly HashSet<int> held = new HashSet<int>();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    static bool Down(int key) { return GetAsyncKeyState(key) < 0; }
    IEnumerable<int> ShortcutIds { get { return paths.Keys.Concat(new[] { StopAllId }); } }
    bool DefaultStop { get { return !prefs.ContainsKey("stopAll"); } }
    void ReloadShortcuts()
    {
        bindings.Clear(); held.Clear();
        foreach (var id in ShortcutIds)
        {
            if (id == StopAllId && DefaultStop) continue;
            int chord = Binding(id);
            if ((chord & 65535) > 0 && (chord & 65535) < 256)
            {
                bindings[id] = chord;
                if (Down(chord & 65535)) held.Add(id);
            }
        }
        shortcutTimer.IsEnabled = shortcutsStarted && bindings.Count != 0 && Get("scope") != "off";
    }
    void StartShortcuts()
    {
        shortcutTimer.Interval = TimeSpan.FromMilliseconds(12);
        shortcutTimer.Tick += (s, e) =>
        {
            if (bindings.Count == 0) return;
            bool enabled = live && overlay == null && IsEnabled && Get("scope") != "off"
                && (IsActive || Get("scope") != "local") && !(IsActive && Keyboard.FocusedElement is TextBox);
            if (!enabled) { suspended = true; return; }
            if (suspended) { ReloadShortcuts(); suspended = false; }
            // Query the configured buttons only. Windows still delivers all normal input.
            foreach (var pair in bindings)
            {
                int vk = pair.Value & 65535;
                bool pressed = Down(vk);
                if (!pressed) { held.Remove(pair.Key); continue; }
                if (held.Contains(pair.Key)) continue;
                int mods = (Down(18) ? 1 : 0) | (Down(17) ? 2 : 0) | (Down(16) ? 4 : 0) | ((Down(91) || Down(92)) ? 8 : 0);
                ProcessShortcut(pair.Key, true, mods == (pair.Value >> 16));
            }
        };
        shortcutsStarted = true;
        ReloadShortcuts();
    }
    void ProcessShortcut(int id, bool down, bool matches)
    {
        if (!down) held.Remove(id);
        else if (held.Add(id) && matches)
        {
            if (id == StopAllId) StopSounds();
            else Trigger(id);
        }
    }
    void CloseOverlay()
    {
        if (packBusy || overlay == null) return;
        host.Children.Remove(overlay); overlay = null; captureKey = null;
        foreach (UIElement child in host.Children) child.IsEnabled = true;
        settings.Focus(); ReloadShortcuts();
    }
    void ShowPanel(string title, string glyph, FrameworkElement body, double width = 440)
    {
        var content = new StackPanel();
        var head = Add(content, Gap(Col(0, 28), 0, 0, 0, 15));
        Add(head, Heading(glyph, L(title), Pink));
        Add(head, IconButton("\uE8BB", "Close", CloseOverlay), 1);
        Add(content, body);
        ShowCard(content, width, 21);
    }
    void ShowCard(FrameworkElement content, double width, double padding)
    {
        if (overlay != null) CloseOverlay();
        foreach (UIElement child in host.Children) child.IsEnabled = false;
        overlay = Add(host, new Grid { Background = B("#9b080811"), Focusable = true });
        Grid.SetRowSpan(overlay, host.RowDefinitions.Count);
        var card = Add(overlay, Box(content, Card, padding, 18));
        card.Width = width; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        overlay.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource == overlay) CloseOverlay(); };
        overlay.Focus();
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
    }
    Grid Actions(Action apply)
    {
        var buttons = Gap(Col(0, 10, 0), 0, 18);
        Add(buttons, Btn("Cancel", CloseOverlay));
        Add(buttons, Btn("Apply", apply, Pink, Ink), 2);
        return buttons;
    }
    void Bind(int id)
    {
        int chord = Binding(id);
        var body = new StackPanel();
        Add(body, Txt(id == StopAllId ? "Stop all" : System.IO.Path.GetFileNameWithoutExtension(paths[id]), 14, White, true));
        var label = Txt(chord == 0 ? L("Press a key combination") : Describe(chord), 15, Lilac, true);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        Add(body, Gap(Box(label, "#221f30", 16, 10), 0, 12, 0, 8));
        var row = Add(body, Col(0, 108));
        var error = Add(row, Txt("", 12, Pink));
        Add(row, Btn("Clear", () => { chord = 0; label.Text = "—"; error.Text = ""; }), 1);
        Add(body, Actions(() =>
        {
            if (chord != 0 && ShortcutIds.Any(other => other != id && Binding(other) == chord)) { error.Text = L("Shortcut unavailable"); return; }
            prefs[ShortcutKey(id)] = chord.ToString(); saveNeeded = true;
            if (id == StopAllId) UpdateStopShortcut();
            CloseOverlay(); DrawPads();
        }));
        ShowPanel("Shortcut", "\uE765", body);
        captureKey = e =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab) return;
            e.Handled = true;
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk <= 0) return;
            chord = ((int)Keyboard.Modifiers << 16) | vk;
            label.Text = Describe(chord); error.Text = "";
        };
    }
    ComboBox Setting(Panel body, string name, int value, params string[] choices)
    {
        var row = Add(body, Gap(Col(0, 206), 0, 4, 0, 4));
        Add(row, Gap(Txt(name, 13, White, true), 0, 0, 8)).TextWrapping = TextWrapping.Wrap; var box = Add(row, Choice(choices), 1);
        box.SelectedIndex = value; return box;
    }
    void Settings()
    {
        var shell = Col(196, 0); shell.Height = 254;
        var menu = Rows(44, 0, 35);
        var sidebar = Add(shell, Box(menu, "#221f30", 12, 17));
        sidebar.CornerRadius = new CornerRadius(17, 0, 0, 17);
        sidebar.BorderThickness = new Thickness(0, 0, 1, 0);
        Add(menu, Gap(Heading("\uE713", "Settings", Pink), 9));
        var nav = Add(menu, Gap(new StackPanel(), 0, 10), 0, 1);
        var repo = Add(menu, Gap(H(), 10), 0, 2);
        Add(repo, new System.Windows.Shapes.Path {
            Width = 18, Height = 18, Stretch = Stretch.Uniform, Fill = B(Muted),
            Data = Geometry.Parse("M12 0 A12 12 0 0 0 8.2 23.4 Q9 23.6 9 22.8 V20.7 C5 21.6 5.6 18.6 4 18 Q3 17 4.5 17.3 C6 17.5 6 20.4 9 19.1 Q9 18 9.8 17.5 C4 17 3.1 11.8 5.9 8.9 Q5.3 7.2 6.1 5.6 Q7.5 5.5 9.4 6.8 Q12 6.1 14.6 6.8 Q16.5 5.5 17.9 5.6 Q18.7 7.2 18.1 8.9 C20.9 11.8 20 17 14.2 17.5 Q15 18.2 15 19.8 V22.8 Q15 23.6 15.8 23.4 A12 12 0 0 0 12 0 Z")
        });
        Add(repo, Gap(Txt("GitHub", 12, Muted, true), 8));
        const string projectUrl = "https://github.com/schnoze0/fader";
        repo.ToolTip = projectUrl;
        repo.Cursor = Cursors.Hand;
        repo.MouseLeftButtonUp += (sender, args) =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(projectUrl) { UseShellExecute = true });
        var main = Add(shell, Gap(Rows(36, 0, 54), 24, 16, 24, 20), 1);
        var top = Add(main, Col(0, 28));
        var title = Add(top, Txt("", 18, White, true));
        Add(top, IconButton("\uE8BB", "Close", CloseOverlay), 1);
        var pages = new[] { new StackPanel(), new StackPanel() };
        var labels = new[] { "Appearance", "Shortcut" };
        var icons = new[] { "\uE790", "\uE765" };
        Action<int> select = index =>
        {
            title.Text = L(labels[index]);
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
                ((Button)nav.Children[i]).Background = B(i == index ? "#403851" : "Transparent");
            }
        };
        for (int i = 0; i < pages.Length; i++)
        {
            int page = i;
            var label = Col(24, 0);
            Add(label, Symbol(icons[i], Lilac, 15));
            Add(label, Gap(Txt(labels[i], 13, White, true), 7), 1);
            var button = Add(nav, Gap(Btn(label, () => select(page)), 0, 0, 0, 5));
            button.Height = 38; button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Add(main, Gap(pages[i], 0, 20), 0, 1);
        }
        var lang = Setting(pages[0], "Language", Math.Max(0, Array.FindIndex(languages, a => a[0] == Get("language"))), languages.Select(a => a[0]).ToArray());
        var theme = Setting(pages[0], "Theme", light ? 1 : black ? 2 : 0, "Dark", "Light", "Black");
        var scope = Setting(pages[1], "Shortcut scope", Get("scope") == "local" ? 1 : Get("scope") == "off" ? 2 : 0, "Global", "Fader", "Off");
        Add(pages[1], Gap(Txt("Only assigned shortcuts play sounds.", 12, Muted), 0, 10)).TextWrapping = TextWrapping.Wrap;
        select(0);
        Add(main, Actions(() =>
        {
            prefs["language"] = languages[lang.SelectedIndex][0];
            prefs["theme"] = new[] { "dark", "light", "black" }[theme.SelectedIndex];
            prefs["scope"] = new[] { "global", "local", "off" }[scope.SelectedIndex];
            CloseOverlay(); Save(); BuildView();
        }), 0, 2);
        ShowCard(shell, 658, 0);
    }
}
