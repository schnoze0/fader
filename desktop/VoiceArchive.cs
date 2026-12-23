using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

// The archive hash is pinned in the desktop executable at packaging time.
static class VoiceArchive
{
    internal const string Pending="Fader-Voice.pending.zip";
    internal static bool Matches(Stream source)
    {
        using(var expected=Assembly.GetExecutingAssembly().GetManifestResourceStream("voice.sha256"))
        using(var sha=SHA256.Create()){
            if(expected==null)return false;
            string hash=BitConverter.ToString(sha.ComputeHash(source)).Replace("-","");
            source.Position=0;
            using(var r=new StreamReader(expected))return String.Equals(hash,r.ReadToEnd().Trim(),StringComparison.OrdinalIgnoreCase);
        }
    }
    internal static void Discard(string folder)
    {
        var file=Path.Combine(folder,Pending);
        if(!File.Exists(file))return;
        using(var input=File.OpenRead(file))if(!Matches(input))return;
        File.Delete(file);
    }
    internal static void Install(string folder,string setup,Action<int> progress)
    {
        var pending=Path.Combine(folder,Pending);
        var dest=Path.Combine(folder,"Voice");
        if(Directory.Exists(dest)||File.Exists(dest))
            throw new IOException("The Voice folder already exists. Close Fader and update with setup to repair it.");
        // Open a matching installer as data only. Never run the selected file.
        using(var input=setup==null?File.OpenRead(pending):
            Assembly.ReflectionOnlyLoad(File.ReadAllBytes(setup)).GetManifestResourceStream("Voice.zip")){
            if(input==null||!Matches(input))throw new InvalidDataException("Use the matching Fader installer or update Fader first.");
            string stage=Path.Combine(folder,".voice-"+Guid.NewGuid().ToString("N"));
            try{
                using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
                    long total=zip.Entries.Sum(x=>x.Length),done=0;
                    int last=-1;
                    byte[] buffer=new byte[65536];
                    foreach(var e in zip.Entries){
                        if(e.Name=="")continue;
                        string path=Path.GetFullPath(Path.Combine(stage,e.FullName));
                        if(!path.StartsWith(stage+"\\",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using(var reader=e.Open())
                        using(var writer=new FileStream(path,FileMode.CreateNew,FileAccess.Write)){
                            int n;
                            while((n=reader.Read(buffer,0,buffer.Length))>0){
                                writer.Write(buffer,0,n);done+=n;
                                int pct=(int)(100*done/total);
                                if(pct!=last){last=pct;progress(pct);}
                            }
                        }
                    }
                    if(done!=total||!File.Exists(Path.Combine(stage,"fader-voice.exe")))throw new InvalidDataException();
                }
                Directory.Move(stage,dest);
            }finally{
                if(Directory.Exists(stage))Directory.Delete(stage,true);
            }
        }
        try{Discard(folder);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
