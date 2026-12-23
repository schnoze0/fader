using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;

partial class Setup
{
    async Task Shot(string name)
    {
        await Task.Delay(140);
        var view=(FrameworkElement)Content;
        view.UpdateLayout();
        var image=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
        image.Render(view);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using(var file=File.Create((Environment.GetEnvironmentVariable("FADER_SETUP_PREVIEW")==null?"Installation/":"target/SetupScreens/")+name+".png"))png.Save(file);
    }
    async void Preview(object sender,RoutedEventArgs e)
    {
        var option = Page.Children.OfType<CheckBox>().Single();
        if (option.IsChecked != true) throw new Exception("Shortcut should default to on");
        option.IsChecked = false;
        option.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Browse(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments));
        Back();
        if (Page.Children.OfType<CheckBox>().Single().IsChecked != false)
            throw new Exception("Folder navigation reset the shortcut choice");
        shortcut = true;
        if (Environment.GetEnvironmentVariable("FADER_SETUP_PREVIEW") != null) {
            Directory.CreateDirectory("target/SetupScreens");
            folder=AppDomain.CurrentDomain.BaseDirectory+"release";
            ShowHome(false);
            await Shot(T("Code")+"-update");
            Finish(0);
            await Shot(T("Code")+"-finish");
            Restart();
            await Shot(T("Code")+"-restart");
            Close();
            return;
        }
        Directory.CreateDirectory("Installation");
        folder=AppDomain.CurrentDomain.BaseDirectory+"release";Home();
        if(updating){
            await Shot("14-Update");
            ProgressView();Progress((coreSize+voiceSize)*45/100,coreSize+voiceSize);await Shot("15-Updating");
            Finish(0);await Shot("16-Updated");
            Problem(InUse);await Shot("17-In-use");
        }
        folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Fader");
        Home();
        await Shot("01-Setup");
        ShowHome(false);await Shot("18-Driver-needed");
        Browse(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments));await Shot("02-Browse");
        Home();
        ProgressView();Progress((coreSize+PendingSize())*61/100,coreSize+PendingSize());await Shot("04-Extracting");
        Progress(coreSize*3/4,coreSize);await Shot("04b-Base-only");
        DriverStage("Checking VB-CABLE");await Shot("05-Driver-check");
        DriverStage("Waiting for VB-Audio setup");await Shot("05b-Base-only");
        DriverStage("Downloading VB-CABLE");await Shot("11-Downloading");
        DriverStage("Verifying driver files");await Shot("12-Verifying");
        voices=false;
        Finish(0);await Shot("06-Installed");
        Finish(3010);await Shot("07-Restart");
        Finish(1);await Shot("08-Incomplete");
        Problem(Occupied);await Shot("09-Occupied-folder");
        Restart();await Shot("10-Launcher-restart");
        Close();
    }
}
