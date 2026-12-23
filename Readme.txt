Fader for Windows x64

Setup and first launch use the Windows display language, with English as
the fallback. A saved language in Settings takes priority in Fader.

Run Fader-Setup.exe in the folder where you want Fader. If other
files are present, setup suggests a Fader subfolder. You can change
the location. Choose a writable folder, including on a removable drive.
On first launch choose Install or Skip for the optional voice changer.
Setup stages a temporary compressed pack for offline installation.
After your choice it is removed. To add voices later use the Voice
changer tab and select the matching Fader-Setup.exe if prompted.
To update, close Fader and select its existing folder. Setup keeps your
settings, sounds and shortcuts and updates installed voices automatically.
The portable Fader-Windows.zip contains the base mixer only.

Adding sounds
Choose Add sounds > Audio files or Choose folder. You can also drag files
or folders onto a tab. Fader imports supported files directly inside each
folder, skipping subfolders. Identical files reuse their existing pads and
move to the front of their group in the selected tab. New sounds are appended.

Favorites
Click the star beside a drag handle to mark a sound in every tab it appears
in. Favorites stay above other sounds. Drag within either group to set its
order separately for each tab. Click a filled star to unmark it.

Closing Fader
Click X or press Alt+F4 to choose Exit or Minimize to tray. Press Esc
to cancel. In the tray the mixer and enabled global shortcuts stay active.
Click the cat icon to restore Fader, or right-click for Open and Exit.
The regular minimize button still minimizes to the taskbar.

Pitch
Open Mixer > Pitch to shift the microphone and soundboard independently.
The microphone shift follows the optional voice changer. Soundboard pitch
applies to all pads together. Both shifts preserve playback speed and feed
the virtual mic and loopback. Enter -12 to +12 semitones, scroll a whole
semitone per step, or double-click a slider to reset it. Zero bypasses
the effect. Enabling a shift adds a short delay on that channel.

Voice changer (optional)
Choose your physical microphone, open Voice changer, select a voice and
click Turn On. In Discord or your chat app select Fader Microphone. Loopback
is optional and only controls monitoring. Return to Studio to use the
soundboard. Only the live microphone goes through AI, then the two
signals share the normal EQ, limiter and virtual microphone output.
Use headphones. Originals uses Detail on all 20 voices with about
250 ms of extra delay plus loading and device latency. Quick voices
uses one lower-latency LLVC-HFG voice, Lyra, with three tone variations
and eight fantasy effects. Select a preset and click Turn On. Switching
collections alone keeps the current voice active.
The language codes describe the voice
references, not translation. Use only with consent.
While loading or on a conversion failure, mic audio is silent. Turn Off restores
your normal microphone and unloads AI. Each launch starts with AI off.

Run fader.exe or use the optional desktop shortcut. Setup downloads and
verifies the official VB-CABLE package when needed. Approve the driver
installation, follow the VB-Audio prompts, then restart Windows before
opening Fader. If the driver step fails, use Retry in setup.
For the ZIP, extract everything and open fader.exe. If this PC needs
VB-CABLE, run Fader-Setup.exe and select the extracted folder.

VB-CABLE is donationware from VB-Audio at https://vb-audio.com/Cable/
Consult VB-Audio before integrating its driver into a distributed installer.

The mixer starts automatically. Choose your mic in Fader. In your voice app,
select Fader Microphone (VB-Audio Virtual Cable), or the name shown
in the Fader header. Choose headphones in Loopback and turn it on.
Direct mix monitors the final post-limiter signal with less delay.
Virtual mic monitors the recording endpoint, including other apps.
Loopback starts off and remembers its level. Set -60 dB for silence.
Avoid speaker feedback and duplicate monitoring in your voice app.

Virtual microphone name
On launch Fader automatically names the standard VB-CABLE recording
input Fader Microphone, replacing any previous label. The name is
fixed in Fader and stays after exit. This reuses the existing
input and leaves the default audio devices and playback labels alone.
If an app cached the old name, reopen its device list or restart the app.
The rename uses an undocumented Windows audio policy interface. If
unavailable, select the existing Windows device name shown by Fader.

Keep Runtime beside fader.exe. It contains the desktop UI, fonts and optional voices.
Source Sans 3 is bundled under the SIL Open Font License (Fonts/LICENSE.md).
The Rust audio engine
starts the native Windows desktop window. No browser or network server
is used. The app requires Windows Media Foundation and .NET Framework
4.8. On Windows N editions, Media Feature Pack may be required.

Add sounds or drag local files onto the window. Playback uses installed
Windows audio codecs. Fader copies imported sounds to Data\Sounds.
Playback streams from those copies. Leave space for them on the drive.

Output volume ranges from 0% to 200%. 100% is unity gain. The Mixer
limiter is off by default. With it off, the virtual mic can clip at
full scale, shown in red. Both loopback modes always limit peaks. Direct
mix uses the signal before clipping. Virtual mic monitoring cannot undo
distortion already present on the cable. Each EQ band has an editable frequency, gain
(-60 to +60 dB) and Q. Start with small changes. Click a value to type,
then press Enter. Arrow keys adjust it. Double-click a slider to reset.

Moving Fader
Close Fader and copy the entire folder containing fader.exe, including
Data and Runtime. Data\desktop.txt stores settings,
shortcuts, tabs and relative clip paths. Data\Sounds holds the audio.
The first launch without local data imports your old configuration from
%LOCALAPPDATA%\Fader\desktop.txt and copies available sounds. Originals
are left intact. Re-add missing sounds by the same filename to reconnect
pads. Do not rename files inside Data\Sounds.
On another PC run Fader-Setup.exe for the virtual cable driver and select
the available microphone and headphones. Drivers remain machine-specific.
For compact windows use the Mixer tab for routing, volume and loopback.

Startup and controls
Fader starts mixing with your saved mic when VB-CABLE is available.
Choose Soundboard only to leave the physical mic closed, or mute the mic.
The refresh arrow updates devices without restarting an active mixer.
Changing the microphone source restarts the audio session.

Soundboard
Drag the six dots or sound name onto another pad to reorder the tab.
Use + to create a tab, then drop a sound on the tab to add a reference.
A sound can appear in several tabs and keeps the same controls in each.
The pencil renames or deletes the selected custom tab. Use the mouse
wheel over the tabs to scroll. Dropping local files onto a tab imports
them into that tab and All sounds. Fader asks before removing a sound.
Removing a pad from a custom tab
leaves it in All sounds. Removing it from All sounds removes it from
all tabs. No audio file is deleted.

Click a key badge on a pad to assign a shortcut. Clear and Apply removes
it. Global shortcuts still work while minimized. Fader checks only the
assigned keys and modifiers. It does not reserve them, so typing still
works and other apps may also respond to your shortcut. A single letter
will trigger the pad while you type in other apps. Use a key combination
or change Shortcut scope to Fader or Off in Settings to prevent this.
Click a sound or use its assigned shortcut to play it.
Esc stops all sounds while Fader has focus by default. Click the badge
beside Stop all to assign a shortcut or clear it. Assigned stop shortcuts
follow Shortcut scope, including Global when Fader is minimized.

Repeat arrows loop the sound. The stacked layers icon lets you trigger
additional copies while it plays. Overlap starts off for each new sound. The square stops all copies on that
pad. The timeline controls the latest copy. Click or drag to seek, or
scroll for ten-second jumps. Seeking depends on file and
codec support. Fader has no fixed playback count limit. The number of
sounds that play smoothly depends on available system resources.

Settings
Click the gear to choose the language and Dark, Light or Black theme.
Use the sidebar to set shortcut scope.
The wheel adjusts sliders and their number fields by ten steps per tick.
