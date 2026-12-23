using System;
using System.IO;
using System.Linq;

class PortableChecks
{
    static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static void Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--import-local"){
            var app=Path.GetFullPath("Fader");
            Check(File.Exists(Path.Combine(app,"Runtime","Fader.Desktop.exe")),"Missing portable install");
            var data=new PortableLibrary(Path.Combine(app,"Data"));
            var legacyProfile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Fader","desktop.txt");
            data.Initialize(legacyProfile);
            var originals=File.ReadAllLines(legacyProfile).Where(l=>l.StartsWith("file\t")).Select(l=>l.Substring(5)).ToArray();
            var copies=File.ReadAllLines(data.Config).Where(l=>l.StartsWith("file\t")).Select(l=>data.Resolve(l.Substring(5))).ToArray();
            Check(copies.Length==originals.Length,"Library count");
            for(int i=0;i<copies.Length;i++)
                Check(File.ReadAllBytes(originals[i]).SequenceEqual(File.ReadAllBytes(copies[i])),"Sound changed");
            Console.WriteLine("Verified all "+copies.Length+" local copies.");
            return;
        }
        var area=Path.GetFullPath(args[0]);
        var first=Path.Combine(area,"source");
        var second=Path.Combine(area,"second");
        Directory.CreateDirectory(first);Directory.CreateDirectory(second);
        var a=Path.Combine(first,"Tone.wav");
        var b=Path.Combine(second,"Tone.wav");
        File.WriteAllText(a,"one"); File.WriteAllText(b,"two");
        var legacy=Path.Combine(first,"desktop.txt");
        File.WriteAllLines(legacy,new[]{"file\t"+a,"file\t"+b,"key:"+a+"\t70","layer:"+a+"\t1","repeat:"+b+"\t1","stopAll\t119","boards\t1","board1\tStars\t1\t0","selected\t1","voiceSkipped\tC:\\Users\\Example","theme\tblack"});
        var library=new PortableLibrary(Path.Combine(area,"old","Data"));
        library.Initialize(legacy);
        Check(library.Import(a)==Path.Combine(library.Sounds,"Tone.wav"),"Duplicate");
        Check(library.Import(b)==Path.Combine(library.Sounds,"Tone (2).wav"),"Collision");
        Check(File.ReadAllText(a)=="one"&&File.ReadAllText(b)=="two","Changed originals");
        Directory.Move(first,Path.Combine(area,"unavailable"));
        Directory.Move(second,Path.Combine(area,"disconnected"));
        var moved=Path.Combine(area,"Moved library.png.data");
        Directory.Move(library.Root,moved);
        var reload=new PortableLibrary(moved);
        reload.Initialize(legacy);
        Check(!File.ReadAllText(reload.Config).Contains(area),"Absolute paths saved");
        var lines=File.ReadAllLines(reload.Config);
        Check(lines.Contains("key:Sounds\\Tone.wav\t70")&&lines.Contains("voiceSkipped\t1"),"Shortcut migration");
        Check(File.ReadAllText(reload.Resolve("Sounds\\Tone (2).wav"))=="two","Moved file");
        reload.Write(lines);
        Check(File.ReadAllLines(reload.Config).SequenceEqual(lines),"Atomic save");
        try{reload.Resolve("Sounds\\..\\outside.wav");throw new Exception("Unsafe path accepted");}catch(InvalidDataException){}
        Console.WriteLine("Portable migration, duplicate, collision, shortcuts, relocation and save passed.");
    }
}
