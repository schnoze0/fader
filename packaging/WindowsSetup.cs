using System;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

partial class Setup
{
    static string Sha256(string path)
    {
        using(var sha=SHA256.Create())
        using(var file=File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct TrustFile {
        public uint size;
        [MarshalAs(UnmanagedType.LPWStr)] public string path;
        public IntPtr handle,subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        public uint size;
        public IntPtr policy,sip;
        public uint ui,revocation,choice;
        public IntPtr file;
        public uint action;
        public IntPtr state,url;
        public uint flags,context;
        public IntPtr signature;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr window,ref Guid policy,ref TrustData data);

    static void VerifyPublisher(string path,string thumbprint)
    {
        var file=new TrustFile{size=(uint)Marshal.SizeOf(typeof(TrustFile)),path=path};
        var trust=new TrustData{size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,
            file=Marshal.AllocHGlobal((int)file.size)};
        var policy=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        try {
            Marshal.StructureToPtr(file,trust.file,false);
            try {
                if(WinVerifyTrust(new IntPtr(-1),ref policy,ref trust)!=0)
                    throw new InvalidDataException(Path.GetFileName(path));
                var signer=X509Certificate.CreateFromSignedFile(path);
                if(signer.GetCertHashString()!=thumbprint)throw new InvalidDataException(Path.GetFileName(path));
            } finally { Marshal.DestroyStructure(trust.file,typeof(TrustFile)); }
        } finally { Marshal.FreeHGlobal(trust.file); }
    }

    static void PrepareCable(string work,Action<string> stage)
    {
        const string url="https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip";
        var archive=Path.Combine(work,"cable.zip");
        stage("Downloading VB-CABLE");
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request=(HttpWebRequest)WebRequest.Create(url);
        request.AllowAutoRedirect=false;
        request.Timeout=request.ReadWriteTimeout=60000;
        using(var response=(HttpWebResponse)request.GetResponse())
        using(var input=response.GetResponseStream())
        using(var output=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            if(response.StatusCode!=HttpStatusCode.OK)throw new WebException(response.StatusDescription);
            var buffer=new byte[65536];int count;
            while((count=input.Read(buffer,0,buffer.Length))>0){
                if(output.Length+count>8*1024*1024)throw new InvalidDataException();
                output.Write(buffer,0,count);
            }
        }
        stage("Verifying driver files");
        if(Sha256(archive)!="BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90")
            throw new InvalidDataException("VB-CABLE SHA-256");
        System.IO.Compression.ZipFile.ExtractToDirectory(archive,work);
        VerifyPublisher(Path.Combine(work,"VBCABLE_Setup_x64.exe"),"A77952D93229D0EC36E2543081EEA7D125732B9C");
        VerifyPublisher(Path.Combine(work,"vbaudio_cable64_win10.cat"),"6022340C9F4CB00307DF8DB036D392ADAC766212");
    }
    static int Driver(Action<string> stage,bool verifyOnly=false)
    {
        if(!verifyOnly && CableInstalled())return 0;
        var work=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"Fader-"+Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(work);
        try {
            PrepareCable(work,stage);
            if(verifyOnly || CableInstalled())return 0;
            stage("Waiting for VB-Audio setup");
            var setup=new ProcessStartInfo(Path.Combine(work,"VBCABLE_Setup_x64.exe")){
                WorkingDirectory=work,UseShellExecute=true,Verb="runas"};
            using(var process=Process.Start(setup))process.WaitForExit();
            return CableInstalled()?3010:1;
        } finally {
            try { Directory.Delete(work,true); } catch(IOException){} catch(UnauthorizedAccessException){}
        }
    }

    // Use the Windows shortcut COM object in-process. No shell commands.
    static void MakeShortcut(string target,string desktop)
    {
        if(!Directory.Exists(desktop))throw new DirectoryNotFoundException(desktop);
        string path=Path.Combine(desktop,"Fader.lnk"), exe=Path.Combine(target,"fader.exe");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        try {
            dynamic link=shell.CreateShortcut(path);
            try {
                if(File.Exists(path)){
                    if(!String.Equals((string)link.TargetPath,exe,StringComparison.OrdinalIgnoreCase))throw new IOException(path);
                }
                link.TargetPath=exe;
                link.WorkingDirectory=target;
                link.Description="Fader";
                link.IconLocation=exe+",0";
                link.Save();
            } finally { Marshal.ReleaseComObject((object)link); }
        } finally { Marshal.ReleaseComObject((object)shell); }
    }
}
