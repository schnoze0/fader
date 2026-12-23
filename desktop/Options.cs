using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Markup;
using System.Runtime.InteropServices;

partial class Studio
{
    static readonly Dictionary<string, string> words = new Dictionary<string, string>();
    static string[][] languages;
    static bool light, black;
    static readonly Dictionary<string, string> charcoal = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase){
        {"#191722","#000000"},{Card,"#101011"},{"#393349","#272729"},{White,"#fafafa"},{Muted,"#b3b3bb"},
        {Ink,"#101011"},{"#3b354c","#252526"},{"#403851","#343438"},{"#463f54","#303035"},{"#49425b","#333336"},
        {"#3b354a","#252529"},{"#625570","#464649"},{"#383248","#1c1c1e"},{"#544061","#33232b"},{"#221f30","#090909"},
        {"#393347","#212122"},{"#1e1b29","#060607"},{"#40384f","#323233"},{"#201d2b","#080809"},
        {"#443e53","#303034"},{"#332e42","#1b1b1e"},{"#534a65","#3b3b40"},{"#544863","#38383d"},{"#e6def5","#ededf1"}
    };
    static string L(string key) { string result; return key != null && words.TryGetValue(key, out result) ? result : key; }
    static readonly Dictionary<string, string> paper = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase){
        {"#191722","#f3f0fa"},{Card,"#ffffff"},{"#393349","#ddd7eb"},{White,"#282239"},{Muted,"#645b78"},
        {Pink,"#b33672"},{Lilac,"#704ab1"},{Mint,"#117962"},{Ink,"#ffffff"},
        {"#3b354c","#eee8fa"},{"#403851","#e6e0ef"},{"#463f54","#e8e3ef"},{"#49425b","#ded8eb"},
        {"#3b354a","#ebe8f3"},{"#625570","#c5bad6"},{"#383248","#f3effb"},{"#544061","#efdef7"},{"#221f30","#faf8ff"},
        {"#f4eef9","#312943"},{"#393347","#efebf7"},{"#1e1b29","#faf9fd"},{"#e6def5","#312a49"},{"#ffc0dc","#75357a"},{"#40384f","#ded6eb"},
        {"#eee8fc","#312a49"},{"#201d2b","#f8f6fc"},{"#443e53","#ded6eb"},{"#ccbcdc","#66577c"},{"#332e42","#ffffff"},{"#534a65","#dcd3ee"},{"#f3eefa","#292136"},{"#544863","#e8dff7"},
        {"#ffb2c8","#b63567"},{"#ffbfad","#b94929"},{"#ffcf99","#a35518"},{"#f2d995","#946116"},{"#badeaa","#46812d"},{"#8bdfe7","#147682"},{"#9ecffa","#336ba9"},{"#b4baff","#525abe"},{"#e6b0f9","#9444ac"}
    };
    static string Tone(string color) { string value; return (light && paper.TryGetValue(color, out value)) || (black && charcoal.TryGetValue(color, out value)) ? value : color; }
    void Appearance()
    {
        var asm = Assembly.GetExecutingAssembly();
        if (languages == null) using (var r = new StreamReader(asm.GetManifestResourceStream("Languages.txt")))
        {
            languages = r.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('|')).ToArray();
        }
        if (String.IsNullOrEmpty(Get("language"))) prefs["language"] = SetupLanguage.Text("Name");
        var target = languages.FirstOrDefault(x => x[0] == Get("language")) ?? languages[0];
        words.Clear(); for (int i = 1; i < target.Length; i++) words[languages[0][i]] = target[i];
        light = Get("theme") == "light"; black = Get("theme") == "black";
        string xaml; using (var r = new StreamReader(asm.GetManifestResourceStream("Theme.xaml"))) xaml = r.ReadToEnd();
        xaml = System.Text.RegularExpressions.Regex.Replace(xaml, @"#[0-9A-Fa-f]{6}\b", m => Tone(m.Value));
        Resources = (ResourceDictionary)XamlReader.Parse(xaml);
        Background = B("#191722"); Foreground = B(White);
        FontFamily = new FontFamily(new Uri(AppDomain.CurrentDomain.BaseDirectory), "./Fonts/#Source Sans 3, Segoe UI, " + (target[0] == "繁體中文" ? "Microsoft JhengHei UI" : target[0] == "简体中文" ? "Microsoft YaHei UI" : target[0] == "日本語" ? "Yu Gothic UI" : "Malgun Gothic") + ", Nirmala UI, Leelawadee UI");
    }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr monitor, ref DisplayInfo info);
    [StructLayout(LayoutKind.Sequential)] struct DisplayInfo { public int size, left, top, right, bottom, x, y, endX, endY, flags; }
    IntPtr hwnd;
    string KeyFor(string kind, int id) { return kind + ":" + data.Relative(paths[id]); }
    bool Looping(int id) { return Get(KeyFor("repeat", id)) == "1"; }
    const int StopAllId = 0;
    string ShortcutKey(int id) { return id == StopAllId ? "stopAll" : KeyFor("key", id); }
    int Binding(int id)
    {
        int chord;
        if (int.TryParse(Get(ShortcutKey(id)), out chord)) return chord;
        return id == StopAllId ? 27 : 0;
    }
    static string Describe(int chord)
    {
        if (chord == 0) return L("Shortcut");
        if (chord == 27) return "Esc";
        var mods = (ModifierKeys)(chord >> 16);
        return ((mods & ModifierKeys.Control) != 0 ? "Ctrl+" : "") + ((mods & ModifierKeys.Alt) != 0 ? "Alt+" : "") + ((mods & ModifierKeys.Shift) != 0 ? "Shift+" : "") + ((mods & ModifierKeys.Windows) != 0 ? "Win+" : "") + new KeyConverter().ConvertToInvariantString(KeyInterop.KeyFromVirtualKey(chord & 65535));
    }
    IntPtr WindowMessage(IntPtr window, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (msg == 0x24)
        {
            // WM_GETMINMAXINFO uses pixel coordinates relative to this monitor.
            var info = new DisplayInfo { size = Marshal.SizeOf(typeof(DisplayInfo)) };
            if (GetMonitorInfo(MonitorFromWindow(window, 2), ref info))
            {
                Marshal.WriteInt32(lp, 8, info.endX - info.x); Marshal.WriteInt32(lp, 12, info.endY - info.y);
                Marshal.WriteInt32(lp, 16, info.x - info.left); Marshal.WriteInt32(lp, 20, info.y - info.top);
                var source=HwndSource.FromHwnd(window);
                if(source==null||source.CompositionTarget==null)return IntPtr.Zero;
                var dpi=source.CompositionTarget.TransformToDevice;
                Marshal.WriteInt32(lp,24,(int)Math.Ceiling(MinWidth*dpi.M11));
                Marshal.WriteInt32(lp,28,(int)Math.Ceiling(MinHeight*dpi.M22));
                handled = true;
            }
        }
        return IntPtr.Zero;
    }
}
