using System;
using System.IO;
using System.Linq;

partial class Setup
{
    static void Check(bool ok,string detail){
        if(!ok)throw new Exception(detail);
    }
    static void MustReject(Action attempt,string message)
    {
        try{attempt();}
        catch(IOException ex){
            if(message!=null)Check(ex.Message==message,ex.Message);
            return;
        }
        throw new Exception("Unexpected update success");
    }
    static void CheckUpdates(string core,string full)
    {
        foreach (string code in "en-US es-MX ja-JP zh-CN zh-TW fr-FR de-DE pt-BR it-IT ru-RU ko-KR tr-TR pl-PL nl-NL id-ID vi-VN th-TH hi-IN uk-UA sv-SE".Split(' ')) {
            var row = SetupLanguage.Resolve(code);
            string expected = code=="zh-TW"?"zh-Hant":code=="zh-CN"?"zh-Hans":code.Split('-')[0];
            Check(row[0]==expected && row.Length==48 && row.All(x=>!String.IsNullOrWhiteSpace(x)),code);
        }
        Check(SetupLanguage.Resolve("zh-HK")[0]=="zh-Hant" && SetupLanguage.Resolve("zh-SG")[0]=="zh-Hans" && SetupLanguage.Resolve("fi-FI")[0]=="en","Language fallback");
        foreach(var key in new[]{"Open","Retry","TryAgain","LinkError","Shortcut"})
            Check(!String.IsNullOrWhiteSpace(T(key)) && !T(key).Contains(".cmd"),key);
        string isolated=core+"-isolated";
        Directory.CreateDirectory(isolated);
        string exe=Path.Combine(isolated,"Fader-Setup.exe");
        File.WriteAllText(exe,"test");
        Check(DefaultFolder(exe)==isolated,"Installer-only location");
        File.WriteAllText(Path.Combine(isolated,"notes.txt"),"keep");
        Check(DefaultFolder(exe)==Path.Combine(isolated,"Fader"),"Shared folder fallback");
        Check(DefaultFolder(Path.Combine(core,"Setup.exe"))==core,"Existing location");
        Check(!HasPack(core)&&File.Exists(Path.Combine(core,"Runtime",VoiceArchive.Pending)),"Expected a pending first-launch choice");
        var other=core+"-not-fader";
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other,"fader.exe"),"unrelated");
        File.WriteAllText(Path.Combine(other,"Fader.Desktop.exe"),"unrelated");
        MustReject(()=>Unpack(other,false,n=>{}),Occupied);
        Check(File.ReadAllText(Path.Combine(other,"fader.exe"))=="unrelated","Foreign file changed");
        Check(!Directory.GetFiles(core).Any(x=>x.EndsWith(".cmd")||x.EndsWith(".ps1")),"Script installed");
        var desktop=Directory.CreateDirectory(core+"-desktop").FullName;
        MakeShortcut(core,desktop);
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        string linkPath=Path.Combine(desktop,"Fader.lnk");
        dynamic shortcut=shell.CreateShortcut(linkPath);
        string expectedIcon=Path.Combine(core,"fader.exe");
        Check(((string)shortcut.IconLocation).StartsWith(expectedIcon+","),"New shortcut icon");
        shortcut.IconLocation=Path.Combine(core,"Fader.Desktop.exe")+",0";
        shortcut.Save();
        MakeShortcut(core,desktop);
        Check(((string)shell.CreateShortcut(linkPath).IconLocation).StartsWith(expectedIcon+","),"Shortcut icon upgrade");
        Check(File.Exists(Path.Combine(desktop,"Fader.lnk")),"Missing shortcut");
        MustReject(()=>MakeShortcut(full,desktop),null);
        var customScript=Path.Combine(core,"Start-Fader.cmd");
        File.WriteAllText(customScript,"custom");
        var readme=Path.Combine(core,"Runtime","Readme.txt");
        File.WriteAllText(readme,"old release");
        using(File.Open(Path.Combine(core,"fader.exe"),FileMode.Open,FileAccess.Read,FileShare.None)){
            MustReject(()=>Unpack(core,false,n=>{}),InUse);
        }
        // Hold a late file open so some earlier replacements must be undone.
        using(File.Open(Path.Combine(core,"Runtime","Readme.txt"),FileMode.Open,FileAccess.Read,FileShare.None)){
            MustReject(()=>Unpack(core,false,n=>{}),null);
        }
        Check(File.Exists(Path.Combine(core,"Start-Fader.cmd")),"Rollback lost launcher");
        Check(File.ReadAllText(readme)=="old release","Failed update lost previous release");
        Check(!Directory.EnumerateFileSystemEntries(core,".fader-*").Any(),"Staging files remain");
        Unpack(core,false,n=>{});
        Check(File.ReadAllText(customScript)=="custom","Update removed a customized launcher");
        Check(File.ReadAllText(readme)!="old release"&&!HasPack(core),"Core upgrade failed");

        var added=core+"-add-pack";
        Unpack(added,false,n=>{});
        int last=0;
        VoiceArchive.Install(Path.Combine(added,"Runtime"),null,pct=>{Check(pct>=last,"Progress moved backwards");last=pct;});
        Check(last==100&&!File.Exists(Path.Combine(added,"Runtime",VoiceArchive.Pending)),"Pack activation incomplete");
        var later=core+"-later";
        Directory.CreateDirectory(Path.Combine(later,"Runtime"));
        var pending=Path.Combine(later,"Runtime",VoiceArchive.Pending);
        File.WriteAllText(pending,"modified");
        try{VoiceArchive.Install(Path.Combine(later,"Runtime"),null,pct=>{});throw new Exception("Tampered archive accepted");}
        catch(InvalidDataException){}
        Check(!HasPack(later),"Untrusted files installed");
        File.Copy(Path.Combine(core,"Runtime",VoiceArchive.Pending),pending,true);
        VoiceArchive.Discard(Path.Combine(later,"Runtime"));
        Check(!File.Exists(pending)&&!HasPack(later),"Skipping left files");
        VoiceArchive.Install(Path.Combine(later,"Runtime"),Path.GetFullPath("Fader-Setup.exe"),pct=>{});
        Check(HasPack(later),"Could not install later");
        Console.WriteLine("Verified portable location, first-launch install, skip, add later and tamper rejection.");
        Check(HasPack(added),"Adding a pack to an existing installation failed");

        Check(Directory.GetFiles(core,"*.exe").Length==1 && Installed(core),"Single root executable");
        var library=Path.Combine(full,"Data","Sounds");
        Directory.CreateDirectory(library);
        File.WriteAllText(Path.Combine(library,"keep.mp3"),"audio");
        File.WriteAllText(Path.Combine(full,"Data","desktop.txt"),"prefs");
        var custom=Path.Combine(full,"Runtime","Voice","personal.wav");
        File.WriteAllText(custom,"keep");
        File.WriteAllText(Path.Combine(full,"Runtime","Voice","fader-voice.exe"),"old");
        // Simulate an installed pre-Runtime release, including a custom voice file.
        var runtime=Path.Combine(full,"Runtime");
        foreach(var file in Directory.GetFiles(runtime))File.Move(file,Path.Combine(full,Path.GetFileName(file)));
        foreach(var dir in Directory.GetDirectories(runtime))Directory.Move(dir,Path.Combine(full,Path.GetFileName(dir)));
        Directory.Delete(runtime);
        Check(Installed(full)&&HasPack(full)&&Legacy(full),"Legacy recognition");
        using(File.Open(Path.Combine(full,"Readme.txt"),FileMode.Open,FileAccess.Read,FileShare.None)){
            MustReject(()=>Unpack(full,false,n=>{}),null);
        }
        Check(!Directory.Exists(runtime)&&Installed(full)&&HasPack(full),"Legacy rollback");
        Unpack(full,false,n=>{});
        Check(Directory.GetFiles(full,"*.exe").Length==1 && Installed(full) && HasPack(full) && !Legacy(full),"Legacy migration");
        Check(File.ReadAllText(Path.Combine(library,"keep.mp3"))=="audio"&&File.ReadAllText(Path.Combine(full,"Data","desktop.txt"))=="prefs","Update changed portable data");
        Check(File.ReadAllText(custom)=="keep","User sound changed");
        Check(new FileInfo(Path.Combine(full,"Runtime","Voice","fader-voice.exe")).Length>3,"Existing pack missed update");
        Console.WriteLine("Verified location protection, locked application, rollback, base upgrade, adding and retaining voices, unrelated files.");
    }
}
