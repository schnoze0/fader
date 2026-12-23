using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

partial class Studio
{
    static readonly string RuntimeDir=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string AppDir=new DirectoryInfo(RuntimeDir).Parent.FullName;
    static readonly string PendingPack=Path.Combine(RuntimeDir,VoiceArchive.Pending);
    bool packBusy;
    void OfferVoices()
    {
        if(installed||!File.Exists(PendingPack))return;
        if(Get("voiceSkipped")=="1"){
            try{VoiceArchive.Discard(RuntimeDir);}catch(IOException){}catch(UnauthorizedAccessException){}
            return;
        }
        VoicePrompt();
    }
    void VoicePrompt()
    {
        var panel=new StackPanel();
        Add(panel,Heading("\uE720","AI voice changer",Pink));
        var note=Add(panel,Gap(Txt("Install 32 voice presets for your live microphone? You can add them later in Voice changer.",15,White),0,14));
        note.TextWrapping=TextWrapping.Wrap;
        Add(panel,Gap(Txt("85 MB",13,Muted),0,8));
        var row=Add(panel,Gap(Col(0,10,0),0,20));
        var skip=Add(row,Btn("Skip",()=>{
            prefs["voiceSkipped"]="1";
            saveNeeded=true;
            try{VoiceArchive.Discard(RuntimeDir);}catch(IOException){}catch(UnauthorizedAccessException){}
            CloseOverlay();
        }));
        bool browse=false;
        Button install=null;
        install=Add(row,Btn("Install",async()=>{
            string source=null;
            if(browse||!File.Exists(PendingPack)){
                source=Path.Combine(AppDir,"Fader-Setup.exe");
                if(!File.Exists(source))source=Path.GetFullPath(Path.Combine(AppDir,"..","Fader-Setup.exe"));
                if(browse||!File.Exists(source)){
                    var dlg=new OpenFileDialog{Filter="Fader Setup|*.exe",FileName="Fader-Setup.exe"};
                    if(dlg.ShowDialog(this)!=true)return;
                    source=dlg.FileName;
                }
            }
            skip.IsEnabled=install.IsEnabled=false;packBusy=true;
            note.Text=L("Install")+"…";
            try{
                await Task.Run(()=>VoiceArchive.Install(RuntimeDir,source,pct=>Dispatcher.InvokeAsync(()=>note.Text=L("Install")+"   "+pct+"%")));
                installed=true;packBusy=false;prefs.Remove("voiceSkipped");saveNeeded=true;
                CloseOverlay();showVoices=true;PaintVoice();
            }catch(Exception ex){
                packBusy=false;skip.IsEnabled=install.IsEnabled=true;
                browse=true;note.Text=ex.Message;note.Foreground=B(Pink);
            }
        },Mint,Ink),2);
        skip.Height=install.Height=36;
        ShowCard(panel,416,22);
    }
}
