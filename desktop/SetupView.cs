using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Input;

static class SetupLanguage
{
    static readonly string[] keys;
    static readonly string[][] translations;
    static readonly string[] current;

    static SetupLanguage()
    {
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("SetupLanguages.txt")))
        {
            keys = reader.ReadLine().Split('|');
            var rows = new System.Collections.Generic.List<string[]>();
            while (!reader.EndOfStream) rows.Add(reader.ReadLine().Split('|'));
            translations = rows.ToArray();
        }
        current = Resolve(System.Globalization.CultureInfo.CurrentUICulture.Name);
#if CAPTURE_SETUP
        string testLanguage = Environment.GetEnvironmentVariable("FADER_SETUP_PREVIEW");
        if (testLanguage != null) current = Resolve(testLanguage);
#endif
    }

    internal static string[] Resolve(string culture)
    {
        var parts = culture.ToLowerInvariant().Split('-');
        string code = parts[0];
        if (code == "zh") {
            bool traditional = Array.Exists(parts, p => p == "hant" || p == "cht" || p == "tw" || p == "hk" || p == "mo");
            code = traditional && !Array.Exists(parts, p => p == "hans") ? "zh-Hant" : "zh-Hans";
        }
        return Array.Find(translations, row => row[0] == code) ?? translations[0];
    }
    internal static string Text(string key) { return current[Array.IndexOf(keys, key)]; }
}

class SetupView : Window
{
    protected static string T(string key) { return SetupLanguage.Text(key); }
    protected const string White="#f5f0fb", Muted="#b3a9c5", Mint="#86e5d0", Pink="#ffb1d4", Lilac="#c7adff", Ink="#201b2b";
    protected readonly StackPanel Page = new StackPanel();
    protected bool Busy;
    readonly Button close;
    protected static Brush ColorOf(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
    protected static TextBlock LabelText(string text,double size=14,string color=White,bool bold=false)
    {
        return new TextBlock{Text=text,Foreground=ColorOf(color),FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
    }
    protected static T Space<T>(T element,double gap) where T:FrameworkElement
    {
        element.Margin=new Thickness(0,gap,0,0);return element;
    }
    protected static TextBlock Glyph(string code,string color,double size=16)
    {
        var icon=LabelText(code,size,color);
        icon.FontFamily=new FontFamily("Segoe MDL2 Assets");icon.HorizontalAlignment=HorizontalAlignment.Center;
        return icon;
    }
    protected static Border Card(UIElement child,string fill="#292536",double pad=16,double radius=13)
    {
        return new Border{Child=child,Background=ColorOf(fill),Padding=new Thickness(pad),CornerRadius=new CornerRadius(radius)};
    }
    protected static Button ActionButton(object label,Action run,bool primary=false)
    {
        var b=new Button{Content=label,Height=38,FontSize=14,Background=ColorOf(primary?Mint:"#3b354c"),Foreground=ColorOf(primary?Ink:White),Padding=new Thickness(16,0,16,0)};
        b.Click+=(s,e)=>run();return b;
    }
    protected static DockPanel Pair(UIElement left,UIElement right,double gap=12)
    {
        var row=new DockPanel();
        var slot=new Border{Margin=new Thickness(gap,0,0,0),Child=right,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(slot,Dock.Right);
        row.Children.Add(slot);row.Children.Add(left);return row;
    }
    public SetupView(bool embedded)
    {
        Title="Fader · "+T("Setup");
        Width=496;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;
        UseLayoutRounding=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
            Resources=(ResourceDictionary)XamlReader.Load(stream);
        FontFamily=new FontFamily(embedded?new Uri("pack://application:,,,/"):new Uri(AppDomain.CurrentDomain.BaseDirectory),"./Fonts/#Source Sans 3, Segoe UI, "+(T("Code")=="zh-Hant"?"Microsoft JhengHei UI":T("Code")=="zh-Hans"?"Microsoft YaHei UI":T("Code")=="ja"?"Yu Gothic UI":"Malgun Gothic")+", Nirmala UI, Leelawadee UI");
        var root=new StackPanel();
        var logo=Brand.Cat();logo.Width=42;logo.Height=40;
        logo.Measure(new Size(42,40));logo.Arrange(new Rect(0,0,42,40));
        var icon=new RenderTargetBitmap(42,40,96,96,PixelFormats.Pbgra32);icon.Render(logo);Icon=icon;
        var brand=new StackPanel{Orientation=Orientation.Horizontal};
        brand.Children.Add(logo);
        var name=LabelText("Fader",24,White,true);name.Margin=new Thickness(8,0,12,0);
        brand.Children.Add(name);
        brand.Children.Add(LabelText(T("Setup"),15,Muted));
        close=ActionButton(Glyph("\uE8BB",Muted,13),Close);
        close.Background=Brushes.Transparent;close.Width=32;close.Height=32;close.Padding=new Thickness(0);
        var header=Pair(brand,close);header.Background=Brushes.Transparent;
        header.MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed) DragMove();};
        root.Children.Add(header);root.Children.Add(Space(Page,18));
        var shell=Card(root,"#191722",22,18);shell.BorderThickness=new Thickness(1);shell.BorderBrush=ColorOf("#40384f");
        Content=shell;
        Closing+=(s,e)=>e.Cancel=Busy;
        PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&!Busy){Back();e.Handled=true;}};
    }
    protected virtual void Back(){Close();}
    protected void ClearPage(bool busy=false)
    {
        Busy=busy;close.IsEnabled=!busy;Page.Children.Clear();
    }
    protected void Result(string glyph,string color,string title,string body,string action,Action finish,Action alternative=null)
    {
        ClearPage();
        var area=new StackPanel();
        var badge=Card(Glyph(glyph,Ink,21),color,0,23);badge.Width=badge.Height=46;
        area.Children.Add(badge);
        var heading=LabelText(title,23,White,true);heading.TextAlignment=TextAlignment.Center;
        area.Children.Add(Space(heading,12));
        var note=LabelText(body,15,Muted);note.MaxWidth=366;note.TextAlignment=TextAlignment.Center;
        area.Children.Add(Space(note,6));Page.Children.Add(Card(area,"#292536",24));
        var accept=ActionButton(action,finish,true);accept.IsDefault=true;
        if(alternative==null) Page.Children.Add(Space(accept,16));
        else {
            var buttons=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            var secondary=ActionButton(T("Open"),alternative);
            secondary.Margin=new Thickness(0,0,5,0);accept.Margin=new Thickness(5,0,0,0);
            buttons.Children.Add(secondary);buttons.Children.Add(accept);
            Page.Children.Add(Space(buttons,16));
        }
    }
    public void Restart()
    {
        Result("\uE777",Lilac,T("Restart"),T("SaveWork"),T("OK"),Close);
    }
}
