<h1 align="center">
  <img src="docs/images/fader.svg" width="100%" alt="Fader">
</h1>

<p align="center">
  <strong>One mic for your voice, your soundboard, and the occasional dragon.</strong><br>
  Fader is a lightweight alternative to Voicemod and standalone soundboards.<br>
  Mix your own clips, shape your voice, and send both to your favorite chat app or game.
</p>

<p align="center">
  <a href="https://github.com/schnoze0/fader/releases/latest"><strong>Download Fader</strong></a>
  &nbsp; · &nbsp; <a href="Readme.txt">User guide</a>
  &nbsp; · &nbsp; <a href="https://github.com/schnoze0/fader/issues">Report an issue</a><br>
  <sub>Tested on Windows 10 and 11 · 64-bit only</sub>
</p>

[![Fader Studio with a 12-band equalizer, live meters, headphone monitoring and two favorite sounds playing](docs/images/studio.png)](docs/images/studio.png)

**Try a soundboard combo.** In this example, <kbd>F1</kbd> loops *Rainy window* under your voice. Tap <kbd>F2</kbd> to play *Level up* over it. Drag the timeline to skip ahead, or press <kbd>Esc</kbd> to stop both. You choose the shortcuts.

<p align="center">
  <a href="docs/images/voices.png"><img src="docs/images/voices.png" width="49%" alt="Quick voices with the Dragon fantasy preset active on the live microphone"></a>
  <a href="docs/images/light.png"><img src="docs/images/light.png" width="49%" alt="Fader Studio in the light theme with the Warm equalizer preset"></a>
</p>

**Change your voice.** Pick *Dragon* under **Quick voices** and turn it on. Your microphone gets the effect while your clips keep their original sound. Use **Loopback** with headphones to hear the mix.

**Make it yours.** Open **Settings → Appearance** to switch themes. The light Studio preview shows the *Warm* EQ preset. Select any screenshot to see it full size.

## Get started

1. Download **Fader-Setup.exe** from the [Releases page](https://github.com/schnoze0/fader/releases). Choose a writable folder.
2. If [VB-CABLE](https://vb-audio.com/Cable/) is missing, setup downloads and verifies the driver. Approve the VB-Audio installer and restart Windows after installing the driver.
3. Open Fader and choose your physical microphone. You can install or skip the optional voice pack on first launch.
4. Select **Fader Microphone** as the input in your game, chat app, or recording software. If Windows kept the original device name, select **CABLE Output**.
5. Drop audio files or a folder onto the soundboard. Click a pad to play it or assign a shortcut. Use headphones for loopback.

The **Fader-Windows.zip** download contains the portable mixer without the voice pack. Extract the entire ZIP and run `fader.exe`. The virtual microphone still requires VB-CABLE on each PC. GitHub's automatic source archives are for building the app.

## What you can do

- Organize clips with tabs, favorites, and drag ordering. Seek, loop, overlap, or stop sounds without leaving the mixer.
- Use global shortcuts while Fader runs in the tray. Single-letter bindings also trigger while typing, so choose combinations or change the shortcut scope in Settings.
- Adjust microphone and soundboard volume and pitch independently. Shape the combined signal with a 12-band equalizer, bass gain, peak meters, and an optional output limiter.
- Hear the mix through headphones with independent volume and always-on loopback limiting.
- Choose from 20 languages and three themes. Move the entire Fader folder to keep your settings, sounds, and shortcuts.

### Voice changer

The optional pack has **20 Original voices and 12 Quick presets**. The Quick presets share a lower-latency voice model with tone and fantasy effects. Voice conversion runs locally on the live microphone, leaving soundboard clips unchanged. It starts off and adds processing time when enabled. Use voices and recordings with permission.

## Build from source

Use Windows x64, Rust stable with the MSVC toolchain (tested with Rust 1.93.1), Visual Studio 2022 C++ Build Tools, the Windows SDK, and .NET Framework 4.8 with WPF. The Rust build script compiles the desktop UI and embeds the icon.

```powershell
cargo build --release --locked
cargo test --release --locked
.\target\release\fader.exe
```

Keep `Runtime` beside the executable. The base mixer builds without the optional voice dependencies. See [test instructions](tests/README.md) for device-specific checks.

### Build the full installer

Use a clean checkout. Run the base build first to populate Cargo’s cache. Voice preparation additionally needs Python 3.11 or later with NumPy and SciPy (tested with Python 3.13, NumPy 2.2.5 and SciPy 1.15.3).

```powershell
python voice/restore.py
powershell.exe -NoProfile -File packaging/Build.ps1 -TestSetup
```

The restore script downloads pinned model inputs, synthetic references, and the Microsoft ONNX Runtime SDK, verifies their hashes, compiles the native library, and generates speaker profiles. The packaging script produces `Fader-Setup.exe` and `Fader-Windows.zip` and tests installation, upgrades, and rollback. Generated binaries and model assets stay outside Git.

## Credits

Fader uses [Microsoft Windows bindings for Rust](https://github.com/microsoft/windows-rs), [Source Sans 3](desktop/Fonts/LICENSE.md), and the separately installed VB-CABLE driver from VB-Audio. The optional pack uses MeanVC2, LLVC-HFG, synthetic reference voices, and ONNX Runtime. See the [voice credits and licenses](voice/pack/licenses/Attribution.txt) and [dependency notices](packaging/Notices.txt). Fader is independent of Voicemod and VB-Audio.
