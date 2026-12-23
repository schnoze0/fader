param([switch]$TestSetup,[switch]$Preview,[switch]$OnlyInstaller)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
[Environment]::CurrentDirectory=$pwd.Path
Add-Type -AssemblyName System.IO.Compression.FileSystem
function New-FaderArchive($Folder,$Zip) {
    $stream = [IO.File]::Create($Zip)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in Get-ChildItem -LiteralPath $Folder -Recurse -File | Where-Object { $_.Extension -ne '.pdb' }) {
                $relative = $file.FullName.Substring($Folder.Length+1).Replace('\','/')
                # Never include portable user settings or sound libraries in distributions.
                if ($relative -like 'Data/*' -or $relative -like '*/Data/*' -or $file.Name -eq 'Fader-Voice.pending.zip') {continue}
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$relative)
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
}
Add-Type -AssemblyName System.IO.Compression
if ((Get-FileHash voice/pack/fast/hfg.bin).Hash -ne '53ae8c663e14450272581848e03304512865b35a695f54a741f191e871ccb3ae') {throw 'LLVC weights mismatch'}
$manifest=Get-Content voice/pack/licenses/manifest.json -Raw | ConvertFrom-Json
foreach ($file in Get-ChildItem voice/pack/models/*.onnx) {
    if ((Get-FileHash $file.FullName).Hash -ne $manifest.files.($file.Name).sha256) { throw "Model mismatch $file" }
}
foreach ($file in Get-ChildItem voice/pack/onnxruntime*.dll) {
    $auth=Get-AuthenticodeSignature $file.FullName
    if ($auth.Status -ne 'Valid' -or $auth.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') { throw "Runtime verification failed $file" }
}
$cargoRoot=if ($env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR } else { "$pwd\target" }
$dest="$cargoRoot\release\Runtime\Voice"
$base="$pwd\target\Fader-Windows"
if (!$OnlyInstaller) {
    New-Item -ItemType Directory -Force $dest|Out-Null
    Copy-Item voice/pack/*.dll,voice/pack/fast,voice/pack/models,voice/pack/profiles,voice/pack/licenses -Destination $dest -Recurse -Force
    rustc --edition 2024 -O voice/worker.rs -L native=voice -l dylib=neural -C strip=symbols -o "$dest\fader-voice.exe"
    if ($LASTEXITCODE) {throw 'Voice build failed'}
    New-FaderArchive $dest "$pwd\target\Voice.zip"
    $env:FADER_PACK_SHA=(Get-FileHash "$pwd\target\Voice.zip").Hash
    cargo build --release --frozen
    if ($LASTEXITCODE) {throw 'Core build failed'}
    $runtime="$base\Runtime"
    New-Item -ItemType Directory -Force $runtime|Out-Null
    Copy-Item "$cargoRoot\release\fader.exe" -Destination $base -Force
    Copy-Item "$cargoRoot\release\Runtime\Fader.Desktop.exe","$cargoRoot\release\Runtime\Fonts",Readme.txt,packaging/Notices.txt -Destination $runtime -Recurse -Force
    New-FaderArchive $base "$pwd\Fader-Windows.zip"
}
$coreZip=[IO.Compression.ZipFile]::OpenRead("$pwd\Fader-Windows.zip")
try {
    if (!$coreZip.GetEntry('Runtime/Fader.Desktop.exe') -or ($coreZip.Entries.FullName -notmatch '^(fader\.exe|Runtime/)')) { throw 'Rebuild the core package with the Runtime layout.' }
    if ($coreZip.Entries.FullName -match '\.(cmd|ps1)$') { throw 'Launcher scripts found. Rebuild the core package.' }
} finally { $coreZip.Dispose() }
$hashFile="$pwd\target\voice.sha256"
[IO.File]::WriteAllText($hashFile,(Get-FileHash "$pwd\target\Voice.zip").Hash)
$csc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$opts=@('/nologo','/codepage:65001','/optimize+','/platform:x64','/win32icon:desktop\Fader.ico','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:Microsoft.CSharp.dll','/resource:Fader-Windows.zip,Core.zip','/resource:target\Voice.zip,Voice.zip')
$opts+=@("/resource:$hashFile,voice.sha256",'/r:System.Xaml.dll' ,'/resource:desktop\Theme.xaml,Theme.xaml','/resource:desktop\SetupLanguages.txt,SetupLanguages.txt')
$sources=@('desktop\VoiceArchive.cs','desktop\Brand.cs','desktop\SetupView.cs','packaging\Setup.cs','packaging\Update.cs','packaging\WindowsSetup.cs')
foreach($lib in 'WindowsBase','PresentationFramework','PresentationCore'){
    $opts+="/r:$(Split-Path $csc)\WPF\$lib.dll"
}
$fontFile="$pwd\target\Fonts.resources"
$writer=[System.Resources.ResourceWriter]::new($fontFile)
try {
    foreach($font in Get-ChildItem desktop/Fonts/*.ttf){
        $writer.AddResource("fonts/"+$font.Name.ToLowerInvariant(),[IO.File]::OpenRead($font.FullName),$true)
    }
} finally { $writer.Dispose() }
& $csc @opts /target:winexe /out:Fader-Setup.exe "/resource:$fontFile,Fader-Setup.g.resources" @sources
if ($LASTEXITCODE) { throw 'Setup build failed' }
if ($TestSetup) {
    & $csc @opts /define:CHECK_SETUP /out:target\CheckSetup.exe @sources tests\SetupUpdate.cs
    if ($LASTEXITCODE) {throw 'Test build failed'}
    $test="$pwd\target\setup-$([guid]::NewGuid())"
    & .\target\CheckSetup.exe "$test\Core" "$test\Full"
    if ($LASTEXITCODE -or (Test-Path "$test\Core\Runtime\Voice")) {throw 'Install check failed'}
    foreach ($pair in @(@($base,"$test\Core"),@($base,"$test\Full"),@($dest,"$test\Full\Runtime\Voice"))) {
        foreach ($file in Get-ChildItem $pair[0] -Recurse -File | Where-Object { $_.Extension -ne '.pdb' }) {
            $copy=$pair[1]+$file.FullName.Substring($pair[0].Length)
            if ((Get-FileHash $copy).Hash -ne (Get-FileHash $file.FullName).Hash) {throw "Mismatch $copy"}
        }
    }
    Write-Output "Base and full installs verified in $test"
}



if ($Preview) {
    & $csc @opts /define:CAPTURE_SETUP /out:target\PreviewSetup.exe "/resource:$fontFile,PreviewSetup.g.resources" @sources tests\SetupPreview.cs
    if ($LASTEXITCODE) {throw 'Preview build failed'}
    & .\target\PreviewSetup.exe
    if ($LASTEXITCODE) {throw 'Preview failed'}
}
