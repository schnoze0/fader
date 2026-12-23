using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// Configuration and sound keys are relative to Data. Only the player and
// file picker use absolute paths, resolved for the current installation.
sealed class PortableLibrary
{
    internal readonly string Root,Config,Sounds;
    internal PortableLibrary(string root)
    {
        Root=Path.GetFullPath(root);
        Config=Path.Combine(Root,"desktop.txt");
        Sounds=Path.Combine(Root,"Sounds");
    }
    internal string Resolve(string entry)
    {
        if(Path.IsPathRooted(entry) || entry.IndexOf(':')>=0) throw new InvalidDataException("Invalid sound path");
        string path=Path.GetFullPath(Path.Combine(Root,entry));
        if(!path.StartsWith(Sounds+"\\",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Sound outside Data\\Sounds");
        return path;
    }
    internal string Relative(string path)
    {
        if(!path.StartsWith(Sounds+"\\",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Sound outside Data\\Sounds");
        return path.Substring(Root.Length+1);
    }
    static byte[] Fingerprint(string path)
    {
        using(var hash=SHA256.Create())
        using(var input=File.OpenRead(path))return hash.ComputeHash(input);
    }
    // Scope the index to a single import so edited files are rechecked next time.
    internal sealed class ImportBatch
    {
        readonly PortableLibrary library;
        readonly Dictionary<long,List<string>> sizes = new Dictionary<long,List<string>>();
        readonly Dictionary<string,string> hashes = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal ImportBatch(PortableLibrary library, IEnumerable<string> files)
        {
            this.library = library;
            foreach (var path in files) {
                var info = new FileInfo(path);
                if (info.Exists) Remember(info.Length, path);
            }
        }
        void Remember(long size, string path)
        {
            List<string> group;
            if (!sizes.TryGetValue(size, out group)) sizes[size] = group = new List<string>();
            group.Add(path);
        }
        string Digest(string path)
        {
            string digest;
            if (!hashes.TryGetValue(path, out digest))
                hashes[path] = digest = Convert.ToBase64String(Fingerprint(path));
            return digest;
        }
        internal string Copy(string source)
        {
            var info = new FileInfo(source);
            long size = info.Length;
            List<string> candidates;
            if (sizes.TryGetValue(size, out candidates))
                foreach (var path in candidates)
                    if (String.Equals(info.FullName, path, StringComparison.OrdinalIgnoreCase) ||
                        (File.Exists(path) && Digest(source) == Digest(path))) return path;
            var result = library.Import(source);
            Remember(size, result);
            return result;
        }
    }

    internal string Import(string source)
    {
        source=Path.GetFullPath(source);
        var info=new FileInfo(source);
        if(!info.Exists)throw new FileNotFoundException("Sound unavailable",source);
        Directory.CreateDirectory(Sounds);
        if(source.StartsWith(Sounds+"\\",StringComparison.OrdinalIgnoreCase))return source;
        string dest=Path.Combine(Sounds,info.Name);
        byte[] digest=null;
        for(int n=2;File.Exists(dest)||Directory.Exists(dest);n++){
            if(File.Exists(dest)&&new FileInfo(dest).Length==info.Length){
                if(digest==null)digest=Fingerprint(source);
                if(digest.SequenceEqual(Fingerprint(dest)))return dest;
            }
            dest=Path.Combine(Sounds,Path.GetFileNameWithoutExtension(source)+" ("+n+")"+info.Extension);
        }
        string temp=Path.Combine(Sounds,Guid.NewGuid().ToString("N")+".part");
        try{
            File.Copy(source,temp,false);
            File.SetAttributes(temp,FileAttributes.Normal);
            File.Move(temp,dest);
            return dest;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }

    // Same-volume rename works on removable Windows drives as well as NTFS.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool MoveFileEx(string from,string to,int flags);
    internal void Write(IEnumerable<string> lines,bool replace=true)
    {
        Directory.CreateDirectory(Root);
        var temp=Path.Combine(Root,Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllLines(temp,lines);
            if(!MoveFileEx(temp,Config,8|(replace?1:0)))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal void Initialize(string legacy)
    {
        if(File.Exists(Config))return;
        Directory.CreateDirectory(Sounds);
        var lines=new List<string>();
        var mapped=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var old=legacy!=null&&File.Exists(legacy)?File.ReadAllLines(legacy):new string[0];
        foreach(string line in old.Where(s=>s.StartsWith("file\t"))){
            string source=line.Substring(5);
            string local;
            if(File.Exists(source))local=Import(source);
            else{
                // Reserve the original tab slot and bindings until the user
                // reimports a missing clip. Don't save a machine-specific path.
                local=Path.Combine(Sounds,"Missing",Guid.NewGuid().ToString("N"),Path.GetFileName(source));
            }
            mapped[source]=Relative(local);
            lines.Add("file\t"+mapped[source]);
        }
        foreach(string line in old){
            int split=line.IndexOf('\t');if(split<1)continue;
            string key=line.Substring(0,split),value=line.Substring(split+1);
            if(key=="file")continue;
            if(key=="voiceSkipped"){lines.Add("voiceSkipped\t1");continue;}
            if(key.StartsWith("key:")||key.StartsWith("layer:")||key.StartsWith("repeat:")){
                int colon=key.IndexOf(':');string entry;
                if(mapped.TryGetValue(key.Substring(colon+1),out entry))
                    lines.Add(key.Substring(0,colon+1)+entry+"\t"+value);
            }else lines.Add(line);
        }
        Write(lines,false);
    }
}
