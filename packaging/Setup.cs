using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

partial class Setup : SetupView
{
    string folder=DefaultFolder(Assembly.GetExecutingAssembly().Location);
    static string DefaultFolder(string installer)
    {
        string here=Path.GetDirectoryName(installer);
        return Installed(here)||OnlySetup(here,installer)?here:Path.Combine(here,"Fader");
    }
    static bool OnlySetup(string location,string installer)
    {
        try{return Directory.EnumerateFileSystemEntries(location).All(f=>String.Equals(f,installer,StringComparison.OrdinalIgnoreCase));}
        catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    static long PendingSize(){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Voice.zip"))return stream.Length;
    }
    bool voices,updating,keepPack;
    Action back;
    readonly long coreSize=SizeOf("Core.zip"), voiceSize=SizeOf("Voice.zip");
    static long SizeOf(string resource)
    {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
            return zip.Entries.Sum(e=>e.Length);
    }
    static string SizeLabel(long bytes){return (bytes/1048576.0).ToString("0.#")+" MB";}
    static void Extract(string resource,string folder,Action<int> advance)
    {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
        {
            string root=Path.GetFullPath(folder).TrimEnd('\\')+"\\";
            byte[] buffer=new byte[65536];
            foreach(var entry in zip.Entries)
            {
                string dest=Path.GetFullPath(Path.Combine(root,entry.FullName));
                if(!dest.StartsWith(root,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                if(entry.Name=="") continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                using(var input=entry.Open())
                using(var file=new FileStream(dest,FileMode.CreateNew,FileAccess.Write))
                {
                    int n;
                    while((n=input.Read(buffer,0,buffer.Length))>0){file.Write(buffer,0,n);advance(n);}
                }
            }
        }
    }
    static bool CableInstalled()
    {
        try{
            using(var driver=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\VBAudioVACMME"))
                return driver!=null;
        }catch(UnauthorizedAccessException){return false;}
        catch(System.Security.SecurityException){return false;}
        catch(IOException){return false;}
    }
    bool shortcut = true;
    bool shortcutFailed;
    Setup():base(true){Home();}
    protected override void Back(){if(back!=null)back();else Close();}
    static FrameworkElement FolderIcon()
    {
        return new System.Windows.Shapes.Path{Data=Geometry.Parse("M1 4 Q1 2 3 2 H7 L10 5 H17 Q19 5 19 7 V14 Q19 16 17 16 H3 Q1 16 1 14 Z"),
            Stroke=ColorOf(Lilac),StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,Width=20,Height=18,
            VerticalAlignment=VerticalAlignment.Center};
    }
    void Home(){ShowHome(CableInstalled());}
    void ShowHome(bool cable)
    {
        ClearPage();back=null;
        var form=new StackPanel();
        form.Children.Add(LabelText(T("Location"),15,White,true));
        var path=new TextBox{Text=folder,TextAlignment=TextAlignment.Left,HorizontalContentAlignment=HorizontalAlignment.Left,
            Padding=new Thickness(8,0,8,0),FontSize=13,Height=38,VerticalContentAlignment=VerticalAlignment.Center};

        path.Loaded+=(s,e)=>path.ScrollToEnd();
        var browse=ActionButton(FolderIcon(),()=>Browse(folder));browse.ToolTip=T("Browse");
        form.Children.Add(Space(Pair(path,browse,8),8));
        var size=LabelText("",13,Muted);
        var message=LabelText("",13,Muted);
        var install=ActionButton(T("Install"),Install,true);install.MinWidth=136;install.IsDefault=true;
        Action update=()=>{
            string location=folder.Trim();
            updating=Installed(location);
            keepPack=updating&&HasPack(location);
            voices=keepPack;
            install.Content=T(updating?"Update":"Install");
            message.Text=updating?T("Keep")+(keepPack?" "+T("UpdateVoice"):""):T("Offer");
            size.Text=T("Space")+" · "+SizeLabel(coreSize+(voices?voiceSize:PendingSize()));
        };
        path.TextChanged+=(s,e)=>{folder=path.Text;update();};
        update();Page.Children.Add(Card(form));
        var status=new DockPanel();
        var mark=Glyph(cable?"\uE73E":"\uE946",cable?Mint:Lilac,14);
        mark.Margin=new Thickness(0,0,8,0);
        status.Children.Add(mark);
        status.Children.Add(LabelText(cable?T("Installed"):T("Approval"),14,cable?Mint:Lilac,true));
        var link=new CheckBox{Content=T("Shortcut"),IsChecked=shortcut,Foreground=ColorOf(White),
            FontSize=14,Cursor=System.Windows.Input.Cursors.Hand};
        link.Click+=(s,e)=>shortcut=link.IsChecked==true;
        Page.Children.Add(Space(link,12));
        Page.Children.Add(Space(status,14));
        Page.Children.Add(Space(message,6));
        Page.Children.Add(Space(Pair(size,install),18));
    }
    void Browse(string current)
    {
        ClearPage();back=Home;
        try{
            if(!Directory.Exists(current))current=Path.GetDirectoryName(current);
            if(!Directory.Exists(current))current=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            current=Path.GetFullPath(current);
            var entries=Directory.EnumerateDirectories(current).Where(p=>(File.GetAttributes(p)&FileAttributes.Hidden)==0)
                .OrderBy(p=>p,StringComparer.CurrentCultureIgnoreCase).ToArray();
            var title=LabelText(current,14,White,true);title.TextTrimming=TextTrimming.CharacterEllipsis;title.TextWrapping=TextWrapping.NoWrap;title.ToolTip=current;
            var up=ActionButton(Glyph("\uE74A",Lilac,14),()=>Browse(Path.GetDirectoryName(current)??current));
            up.ToolTip=T("Parent");
            Page.Children.Add(Pair(title,up));
            var items=new StackPanel();
            foreach(var dir in Directory.GetLogicalDrives().Concat(entries)){
                var line=new StackPanel{Orientation=Orientation.Horizontal};
                var icon=Path.GetFileName(dir)==""?(FrameworkElement)Glyph("\uEDA2",Lilac,15):FolderIcon();
                icon.Margin=new Thickness(0,0,10,0);line.Children.Add(icon);
                line.Children.Add(LabelText(Path.GetFileName(dir)==""?dir:Path.GetFileName(dir)));
                var row=ActionButton(line,()=>Browse(dir));
                row.HorizontalContentAlignment=HorizontalAlignment.Left;row.Height=32;row.Background=Brushes.Transparent;
                items.Children.Add(row);
            }
            var scroller=new ScrollViewer{Content=items,Height=184,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            scroller.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=System.Windows.Markup.XamlReader.Parse(
                @"<Style TargetType='ScrollBar' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
                <Setter Property='Width' Value='9'/><Setter Property='Template'><Setter.Value>
                <ControlTemplate TargetType='ScrollBar'>
                    <Track Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
                        <Track.Thumb><Thumb Cursor='Hand'><Thumb.Template><ControlTemplate TargetType='Thumb'>
                            <Border Background='#625570' CornerRadius='3' Margin='2,0'/>
                        </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                    </Track>
                </ControlTemplate></Setter.Value></Setter></Style>");
            Page.Children.Add(Space(Card(scroller,"#292536",8),10));
            var dest=Installed(current)||OnlySetup(current,Assembly.GetExecutingAssembly().Location)||String.Equals(Path.GetFileName(current),"Fader",StringComparison.OrdinalIgnoreCase)?current:Path.Combine(current,"Fader");
            var caption=LabelText(dest,13,Muted);caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;caption.ToolTip=dest;
            Page.Children.Add(Space(caption,10));
            Page.Children.Add(Space(Pair(ActionButton(T("Cancel"),Home),ActionButton(T("Choose"),()=>{folder=dest;Home();},true)),12));
        }catch(Exception e){Problem(e.Message);}
    }
    void Problem(string text)
    {
        back=Home;
        if(text==InUse)Result("\uE7BA",Pink,T("Update"),T("CloseApp"),T("Back"),Home);
        else Result("\uE7BA",Pink,T("Check"),text==Occupied?T("Occupied"):text,T("Back"),Home);
    }
    TextBlock status,percent,detail;
    Border fill;
    void ProgressView()
    {
        ClearPage(true);back=null;
        var area=new StackPanel();
        area.Children.Add(LabelText(updating?T("Updating"):T("Installing"),22,White,true));
        status=LabelText(T("Files"),15,Muted);percent=LabelText("0%",15,Mint,true);
        area.Children.Add(Space(Pair(status,percent),20));
        fill=Card(null,Mint,0,5);fill.Width=0;fill.Height=8;fill.HorizontalAlignment=HorizontalAlignment.Left;
        var bar=Card(fill,"#49425b",0,5);bar.Width=400;
        area.Children.Add(Space(bar,11));
        detail=LabelText("",13,Muted);area.Children.Add(Space(detail,11));
        Page.Children.Add(Card(area,"#292536",24));
    }
    void Progress(long bytes,long total)
    {
        int pct=(int)(100*bytes/total);
        percent.Text=pct+"%";fill.Width=400.0*bytes/total;
        status.Text=T(bytes>coreSize?"Pack":"Files");
        detail.Text=SizeLabel(bytes)+" / "+SizeLabel(total);
    }
    void DriverStage(string message)
    {
        status.Text=T(message=="Downloading VB-CABLE"?"Download":message=="Verifying driver files"?"Verify":
            message=="Waiting for VB-Audio setup"?"Wait":"CheckCable");percent.Text="";detail.Text=T("Follow");
        fill.Width=104;
        var move=new TranslateTransform();fill.RenderTransform=move;
        move.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(0,296,TimeSpan.FromSeconds(1)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
    }
    void OpenFolder(){Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});Close();}
    void Finish(int code)
    {
        back=null;
        if(code==3010)Restart();
        else if(code!=0)Result("\uE7BA",Pink,T("Incomplete"),T("Retry"),T("TryAgain"),RetryDriver,OpenFolder);
        else{
            Result("\uE73E",Mint,updating?T("Updated"):T("Ready"),
                updating?T("Preserved"):T("ChooseMic"),
                T("Launch"),()=>{Process.Start(Path.Combine(folder,"fader.exe"));Close();},OpenFolder);
            var tip=new DockPanel{HorizontalAlignment=HorizontalAlignment.Center};
            var icon=Glyph("\uE777",Lilac,15);
            icon.Margin=new Thickness(0,0,9,0);
            tip.Children.Add(icon);
            var message=LabelText(T("Tip"),14,Muted);
            message.TextAlignment=TextAlignment.Center;
            tip.Children.Add(message);
            Page.Children.Insert(1,Space(tip,15));
        }
    }
    async void RetryDriver()
    {
        if(Busy)return;
        ProgressView();
        await SetupDriver();
    }
    async void Install()
    {
        if(Busy)return;
        try{
            folder=folder.Trim();
            if(!Path.IsPathRooted(folder)||folder.Length<3||folder[1]!=':'||folder[2]!='\\')
                throw new IOException(T("FullPath"));
            folder=Path.GetFullPath(folder);
            if(updating!=Installed(folder) || keepPack!=(updating&&HasPack(folder))){Home();return;}
            ProgressView();
            long total=coreSize+(voices?voiceSize:PendingSize()),done=0,reported=-1;
            Progress(0,total);
            await Task.Run(()=>Unpack(folder,voices,n=>{
                done+=n;long pct=done*100/total;
                if(pct!=reported){reported=pct;long snapshot=done;Dispatcher.InvokeAsync(()=>Progress(snapshot,total));}
            }));
            Progress(total,total);
            await Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Background);
        }catch(Exception e){Problem(e.Message);return;}
        shortcutFailed=false;
        if(shortcut){
            try { MakeShortcut(folder,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); }
            catch(Exception){ shortcutFailed=true; }
        }
        await SetupDriver();
    }
    async Task SetupDriver()
    {
        DriverStage("Checking VB-CABLE");
        int result;
        try{result=await Task.Run(()=>Driver(msg=>Dispatcher.InvokeAsync(()=>DriverStage(msg))));}
        catch(Exception){result=1;}
        Finish(result);
        if(shortcutFailed)Page.Children.Add(Space(LabelText(T("LinkError"),13,Pink),10));
    }
    [STAThread]
    static void Main(string[] args)
    {
#if CHECK_SETUP
        if(args.Length==1 && args[0]=="--verify-driver"){
            Driver(Console.WriteLine,true);
            Console.WriteLine("Driver verification passed. No installation.");
            return;
        }
        if(args.Length==1){
            if(!Installed(args[0]))throw new Exception("Expected a Fader installation");
            Unpack(args[0],false,n=>{});return;
        }
        foreach(bool include in new[]{false,true}){
            long bytes=0;
            Unpack(args[include?1:0],include,n=>bytes+=n);
            if(bytes!=SizeOf("Core.zip")+(include?SizeOf("Voice.zip"):PendingSize()))throw new InvalidDataException("Progress mismatch");
        }
        CheckUpdates(args[0],args[1]);
#else
        var app=new Application();var window=new Setup();
#if CAPTURE_SETUP
        window.Loaded+=window.Preview;
#endif
        app.Run(window);
#endif
    }
}
