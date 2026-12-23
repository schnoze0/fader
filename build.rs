use std::{env, path::PathBuf, process::Command};
fn main() {
    println!("cargo:rerun-if-changed=desktop");
    let dir = PathBuf::from(env::var_os("OUT_DIR").unwrap());
    let sdk = PathBuf::from(env::var_os("ProgramFiles(x86)").unwrap()).join(r"Windows Kits\10\bin");
    let rc = std::fs::read_dir(sdk)
        .expect("Windows SDK required")
        .flatten()
        .map(|entry| entry.path().join(r"x64\rc.exe"))
        .filter(|path| path.is_file())
        .max()
        .expect("Windows SDK resource compiler required");
    let resource = dir.join("fader.res");
    let result = Command::new(rc)
        .args(["/nologo", "/fo"])
        .arg(&resource)
        .arg("desktop/Fader.rc")
        .status()
        .expect("compile Fader icon");
    assert!(result.success(), "Fader icon compilation failed");
    println!("cargo:rustc-link-arg-bin=fader={}", resource.display());
    let target = dir
        .ancestors()
        .nth(3)
        .unwrap()
        .join("Runtime")
        .join("Fader.Desktop.exe");
    let fonts = target.parent().unwrap().join("Fonts");
    std::fs::create_dir_all(&fonts).unwrap();
    for name in [
        "SourceSans3-Regular.ttf",
        "SourceSans3-Semibold.ttf",
        "LICENSE.md",
    ] {
        let source = PathBuf::from("desktop/Fonts").join(name);
        let destination = fonts.join(name);
        if std::fs::read(&destination).ok() != Some(std::fs::read(&source).unwrap()) {
            std::fs::copy(source, destination).unwrap();
        }
    }
    let framework = PathBuf::from(env::var_os("SystemRoot").unwrap())
        .join(r"Microsoft.NET\Framework64\v4.0.30319");
    let mut cmd = Command::new(framework.join("csc.exe"));
    cmd.args([
        "/nologo",
        "/target:winexe",
        "/platform:x64",
        "/win32icon:desktop\\Fader.ico",
        "/optimize+",
        "/codepage:65001",
        "/resource:desktop\\SetupLanguages.txt,SetupLanguages.txt",
        "/resource:desktop\\Languages.txt,Languages.txt",
        "/resource:desktop\\Theme.xaml,Theme.xaml",
    ]);
    for lib in ["PresentationFramework", "PresentationCore", "WindowsBase"] {
        cmd.arg(format!(
            "/reference:{}",
            framework.join("WPF").join(format!("{lib}.dll")).display()
        ));
    }
    println!("cargo:rerun-if-env-changed=FADER_PACK_SHA");
    if let Ok(hash) = env::var("FADER_PACK_SHA") {
        let path = dir.join("voice.sha256");
        std::fs::write(&path, hash).unwrap();
        cmd.arg(format!("/resource:{},voice.sha256", path.display()));
    }
    cmd.arg(format!("/out:{}", target.display()));
    if env::var("PROFILE").unwrap() == "debug" {
        println!("cargo:rerun-if-changed=tests/DesktopChecks.cs");
        cmd.arg("/define:CHECK_UI").arg(r"tests\DesktopChecks.cs");
    }
    let result = cmd
        .arg("/reference:System.Windows.Forms.dll")
        .arg("/reference:System.Drawing.dll")
        .arg("desktop\\Tray.cs")
        .arg("/reference:System.Xaml.dll")
        .arg("desktop\\Studio.cs")
        .arg("desktop\\Workspace.cs")
        .arg("desktop\\PortableLibrary.cs")
        .arg("desktop\\Brand.cs")
        .arg("desktop\\SetupView.cs")
        .arg("desktop\\Voices.cs")
        .arg("desktop\\VoiceArchive.cs")
        .arg("desktop\\VoicePrompt.cs")
        .arg("/reference:System.IO.Compression.dll")
        .arg("desktop\\Options.cs")
        .arg("desktop\\Board.cs")
        .arg("desktop\\Panels.cs")
        .status()
        .unwrap();
    assert!(result.success(), "Desktop window compilation failed");
}
