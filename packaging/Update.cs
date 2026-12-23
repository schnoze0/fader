using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

partial class Setup
{
    const string Occupied="This folder contains other files. Choose an existing Fader installation or an empty folder.";
    const string InUse="Close Fader and its voice changer, then try the update again.";
    // Releases before the updater have no manifest. Check both executables
    // and the desktop assembly identity, independent of the folder name.
    static bool Installed(string target)
    {
        try{
            if(String.IsNullOrWhiteSpace(target)||!Path.IsPathRooted(target))return false;
            var desktop=Path.Combine(target,"Runtime","Fader.Desktop.exe");
            if(!File.Exists(desktop))desktop=Path.Combine(target,"Fader.Desktop.exe");
            return File.Exists(Path.Combine(target,"fader.exe")) && File.Exists(desktop)
                && AssemblyName.GetAssemblyName(desktop).Name=="Fader.Desktop";
        }catch(Exception){return false;}
    }
    static bool HasPack(string target)
    {
        return File.Exists(Path.Combine(target,"Runtime","Voice","fader-voice.exe"))
            || (Legacy(target) && File.Exists(Path.Combine(target,"Voice","fader-voice.exe")));
    }
    static void CheckPath(string target,string relative)
    {
        var current=target;
        foreach(var part in new[]{""}.Concat(relative.Split(Path.DirectorySeparatorChar))){
            if(part!="")current=Path.Combine(current,part);
            try{
                if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException(T("Original"));
            }catch(FileNotFoundException){break;}
            catch(DirectoryNotFoundException){break;}
        }
    }
    static bool Legacy(string target)
    {
        return !File.Exists(Path.Combine(target,"Runtime","Fader.Desktop.exe"))
            && File.Exists(Path.Combine(target,"Fader.Desktop.exe"));
    }
    static void MigrateRuntime(string target,Stack<Action> undo)
    {
        var runtime=Path.Combine(target,"Runtime");
        CheckPath(target,"Runtime");
        if(!Directory.Exists(runtime)){
            Directory.CreateDirectory(runtime);
            undo.Push(()=>Directory.Delete(runtime));
        }
        // Move existing assets before replacing them so normal rollback restores
        // the original contents before returning each item to its old location.
        var names=new List<string>{"Fader.Desktop.exe","Fonts","Readme.txt","Notices.txt",VoiceArchive.Pending};
        if(HasPack(target))names.Add("Voice");
        foreach(var name in names){
            var src=Path.Combine(target,name);
            var dest=Path.Combine(runtime,name);
            CheckPath(target,name);
            if(!File.Exists(src)&&!Directory.Exists(src))continue;
            if(File.Exists(dest)||Directory.Exists(dest))throw new IOException(Occupied);
            if(Directory.Exists(src)){
                if(name!="Voice"&&name!="Fonts")throw new IOException(Occupied);
                Directory.Move(src,dest);
                undo.Push(()=>Directory.Move(dest,src));
            }else{
                File.Move(src,dest);
                undo.Push(()=>File.Move(dest,src));
            }
        }
    }
    static void Preflight(string target)
    {
        foreach(string name in new[]{"fader.exe",@"Runtime\Fader.Desktop.exe",@"Runtime\Voice\fader-voice.exe","Fader.Desktop.exe",@"Voice\fader-voice.exe"}){
            CheckPath(target,name);
            var file=Path.Combine(target,name);
            if(!File.Exists(file))continue;
            try{using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}}
            catch(IOException){throw new IOException(InUse);}
        }
    }

    static void RetireLauncher(string target,string backup,Stack<Action> undo,string name,string expected)
    {
        var file=Path.Combine(target,name);
        if(!File.Exists(file))return;
        CheckPath(target,name);
        if(Sha256(file)!=expected)return; // Leave customized launchers alone.
        Directory.CreateDirectory(backup);
        var old=Path.Combine(backup,name);
        File.Move(file,old);
        undo.Push(()=>File.Move(old,file));
    }

    // Stage the whole package before replacing any files. Keep backups on
    // the same volume and roll back in reverse order on a failed commit.
    static void Unpack(string target,bool include,Action<int> advance)
    {
        target=Path.GetFullPath(target);
        var update=Installed(target);
        if(!update&&Directory.Exists(target)&&!OnlySetup(target,Assembly.GetExecutingAssembly().Location))
            throw new IOException(Occupied);
        Directory.CreateDirectory(target);
        Preflight(target);
        var lockPath=Path.Combine(target,".fader-setup.lock");
        using(var guard=new FileStream(lockPath,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
            if(update && !Installed(target))throw new IOException(T("Changed"));
            include=include||(update&&HasPack(target));
            var work=Path.Combine(target,".fader-"+Guid.NewGuid().ToString("N"));
            var stage=Path.Combine(work,"new");
            var backup=Path.Combine(work,"previous");
            var undo=new Stack<Action>();
            bool keep=false;
            try{
                Extract("Core.zip",stage,advance);
                if(include)Extract("Voice.zip",Path.Combine(stage,"Runtime","Voice"),advance);
                else {
                    // Keep the optional payload inert until the user opts in.
                    using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("Voice.zip"))
                    using(var pending=File.Create(Path.Combine(stage,"Runtime",VoiceArchive.Pending))){
                        var buffer=new byte[65536];int n;
                        while((n=source.Read(buffer,0,buffer.Length))>0){pending.Write(buffer,0,n);advance(n);}
                    }
                }
                var files=Directory.GetFiles(stage,"*",SearchOption.AllDirectories)
                    .Select(f=>f.Substring(stage.Length+1))
                    .OrderBy(f=>f=="fader.exe"?1:0).ThenBy(f=>f,StringComparer.OrdinalIgnoreCase).ToArray();
                if(update && Legacy(target))MigrateRuntime(target,undo);
                foreach(var relative in files){
                    CheckPath(target,relative);
                    var dest=Path.Combine(target,relative);
                    if(Directory.Exists(dest)||(!update&&File.Exists(dest)))throw new IOException(Occupied);
                }
                Preflight(target);
                if(update){
                    RetireLauncher(target,backup,undo,"Start-Fader.cmd","B6D95EC89CC560D1DAA79D49B708783C37A2102DD6AE0FE4E4C6F5347155BCD1");
                    RetireLauncher(target,backup,undo,"Start-Fader.ps1","B48412D13BCE2A2AE013B7F124AF2081A020EDC20DA81F0F56BA2EC97EA3A09B");
                }
                foreach(var relative in files){
                    string dest=Path.Combine(target,relative),src=Path.Combine(stage,relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    if(update&&File.Exists(dest)){
                        var old=Path.Combine(backup,relative);
                        Directory.CreateDirectory(Path.GetDirectoryName(old));
                        File.Replace(src,dest,old);
                        undo.Push(()=>File.Replace(old,dest,null));
                    }else{
                        File.Move(src,dest);
                        undo.Push(()=>File.Delete(dest));
                    }
                }
            }catch(Exception failure){
                foreach(var restore in undo){
                    try{restore();}catch(Exception){keep=true;}
                }
                if(keep)throw new IOException(T("Recovery")+" · "+backup,failure);
                if(failure is IOException && (failure.HResult & 65535)==32)throw new IOException(InUse,failure);
                throw;
            }finally{
                if(!keep&&Directory.Exists(work)){
                    try{Directory.Delete(work,true);}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        }
    }
}
