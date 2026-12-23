use crate::dsp::*;
pub mod file;
pub mod monitor;
pub mod naming;
pub mod voice;
use std::{
    collections::VecDeque,
    sync::mpsc::{Receiver, Sender},
};
use windows::{
    Win32::{
        Devices::FunctionDiscovery::{
            PKEY_Device_DeviceDesc, PKEY_Device_FriendlyName, PKEY_DeviceInterface_FriendlyName,
        },
        Foundation::{CloseHandle, HANDLE, WAIT_OBJECT_0},
        Media::Audio::*,
        System::{
            Com::{
                StructuredStorage::{PropVariantClear, PropVariantToStringAlloc},
                *,
            },
            Threading::*,
        },
    },
    core::{Result as WinResult, w},
};

struct Apartment;
impl Apartment {
    fn enter() -> WinResult<Self> {
        unsafe {
            CoInitializeEx(None, COINIT_MULTITHREADED).ok()?;
        }
        Ok(Self)
    }
}
impl Drop for Apartment {
    fn drop(&mut self) {
        unsafe { CoUninitialize() }
    }
}
struct AudioPriority(HANDLE);
impl Drop for AudioPriority {
    fn drop(&mut self) {
        unsafe {
            let _ = AvRevertMmThreadCharacteristics(self.0);
        }
    }
}
struct Signal(HANDLE);
impl Drop for Signal {
    fn drop(&mut self) {
        unsafe {
            let _ = CloseHandle(self.0);
        }
    }
}

fn property(
    device: &IMMDevice,
    key: &windows::Win32::Foundation::PROPERTYKEY,
) -> WinResult<String> {
    unsafe {
        let store = device.OpenPropertyStore(STGM_READ)?;
        let mut value = store.GetValue(key)?;
        let text = PropVariantToStringAlloc(&value);
        PropVariantClear(&mut value)?;
        let ptr = text?;
        let result = ptr.to_string();
        CoTaskMemFree(Some(ptr.0.cast()));
        Ok(result?)
    }
}
fn endpoints(input: bool) -> WinResult<Vec<(u32, String, IMMDevice)>> {
    unsafe {
        let mm: IMMDeviceEnumerator = CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL)?;
        let list =
            mm.EnumAudioEndpoints(if input { eCapture } else { eRender }, DEVICE_STATE_ACTIVE)?;
        let mut items = Vec::new();
        for i in 0..list.GetCount()? {
            let dev = list.Item(i)?;
            if let Ok(n) = property(&dev, &PKEY_Device_FriendlyName) {
                items.push((i, n, dev))
            }
        }
        Ok(items)
    }
}
// Recording labels can be changed in Windows. Match the adapter, not
// the editable endpoint label, for both monitoring and feedback prevention.
fn cable_capture(label: &str, dev: &IMMDevice) -> bool {
    property(dev, &PKEY_DeviceInterface_FriendlyName)
        .is_ok_and(|adapter| adapter.eq_ignore_ascii_case("VB-Audio Virtual Cable"))
        || label.ends_with(" (VB-Audio Virtual Cable)")
}

type RecordingDevices = (String, Vec<(u32, String)>);
pub fn recording_devices() -> WinResult<RecordingDevices> {
    let _com = Apartment::enter()?;
    let mut label = String::new();
    let mut microphones = Vec::new();
    for (i, n, dev) in endpoints(true)? {
        if cable_capture(&n, &dev) {
            label = property(&dev, &PKEY_Device_DeviceDesc)
                .ok()
                .filter(|v| !v.is_empty())
                .unwrap_or(n);
        } else if !n.starts_with("CABLE Output") {
            microphones.push((i, n));
        }
    }
    Ok((label, microphones))
}
pub fn devices(input: bool) -> Vec<(u32, String)> {
    let Ok(_com) = Apartment::enter() else {
        return vec![];
    };
    endpoints(input)
        .unwrap_or_default()
        .into_iter()
        .map(|(i, n, _)| (i, n))
        .collect()
}
const CABLE: &str = "CABLE Input (VB-Audio";
pub fn cable() -> Option<u32> {
    devices(false)
        .into_iter()
        .find(|(_, n)| n.starts_with(CABLE))
        .map(|x| x.0)
}

struct Stream {
    client: IAudioClient,
    signal: Signal,
    size: usize,
}
impl Stream {
    fn open(dev: &IMMDevice, channels: u16) -> WinResult<Self> {
        // Shared mode lets the engine convert e.g. 16 kHz headset capture to 48 kHz.
        let format = WAVEFORMATEX {
            wFormatTag: 1,
            nChannels: channels,
            nSamplesPerSec: 48000,
            nAvgBytesPerSec: 96000 * channels as u32,
            nBlockAlign: channels * 2,
            wBitsPerSample: 16,
            cbSize: 0,
        };
        unsafe {
            let signal = Signal(CreateEventW(None, false, false, None)?);
            let client: IAudioClient = dev.Activate(CLSCTX_ALL, None)?;
            client.Initialize(
                AUDCLNT_SHAREMODE_SHARED,
                AUDCLNT_STREAMFLAGS_EVENTCALLBACK
                    | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM
                    | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
                200000,
                0,
                &format,
                None,
            )?;
            client.SetEventHandle(signal.0)?;
            let size = client.GetBufferSize()? as usize;
            Ok(Self {
                client,
                signal,
                size,
            })
        }
    }
}
impl Drop for Stream {
    fn drop(&mut self) {
        unsafe {
            let _ = self.client.Stop();
        }
    }
}

struct Capture {
    reader: IAudioCaptureClient,
    stream: Stream,
}
impl Capture {
    fn start(dev: &IMMDevice) -> WinResult<Self> {
        let stream = Stream::open(dev, 1)?;
        unsafe {
            let reader = stream.client.GetService()?;
            stream.client.Start()?;
            Ok(Self { reader, stream })
        }
    }
    fn drain(&self, queue: &mut VecDeque<i16>) -> WinResult<()> {
        unsafe {
            while self.reader.GetNextPacketSize()? > 0 {
                let (mut ptr, mut n, mut flags) = (std::ptr::null_mut(), 0, 0);
                self.reader
                    .GetBuffer(&mut ptr, &mut n, &mut flags, None, None)?;
                if n == 0 {
                    break;
                }
                if flags & AUDCLNT_BUFFERFLAGS_SILENT.0 as u32 != 0 || ptr.is_null() {
                    queue.resize(queue.len() + n as usize, 0);
                } else {
                    // GetBuffer lends exactly n mono PCM frames until ReleaseBuffer.
                    queue.extend(std::slice::from_raw_parts(ptr.cast::<i16>(), n as usize));
                }
                self.reader.ReleaseBuffer(n)?;
            }
        }
        Ok(())
    }
}

// The capture and cable clocks run independently. Keep one block in reserve,
// correcting sustained drift gradually instead of deleting whole voice blocks.
#[derive(Default)]
struct VoiceQueue {
    samples: VecDeque<i16>,
    started: bool,
    phase: f64,
    drift: f64,
    last: f64,
}
impl VoiceQueue {
    fn read(&mut self) -> [i16; FRAMES] {
        let mut result = [0; FRAMES];
        if self.samples.len() > FRAMES * 7 {
            self.samples.drain(..self.samples.len() - FRAMES * 2);
            self.started = false;
        }
        let fade_in = !self.started;
        if !self.started {
            if self.samples.len() < FRAMES * 2 {
                return result;
            }
            self.started = true;
            self.phase = 0.;
            self.drift = 0.;
        }
        let error = self.samples.len() as f64 / FRAMES as f64 - 2.;
        self.drift += (error - self.drift) * 0.02;
        let step = 1. + (self.drift * 0.002).clamp(-0.003, 0.003);
        for (i, sample) in result.iter_mut().enumerate() {
            if self.samples.len() < 2 {
                self.started = false;
                self.last *= 0.85;
            } else {
                let v = self.samples[0] as f64 * (1. - self.phase)
                    + self.samples[1] as f64 * self.phase;
                self.last = if fade_in && i < 32 {
                    self.last + (v - self.last) * ((i + 1) as f64 / 32.).min(1.)
                } else {
                    v
                };
                self.phase += step;
                while self.phase >= 1. {
                    self.samples.pop_front();
                    self.phase -= 1.;
                }
            }
            *sample = self.last.round() as i16;
        }
        result
    }
}
pub enum Command {
    Voice(Option<Box<voice::Voice>>),
    Tap(Option<monitor::Tap>),
    Settings(Box<Settings>),
    Play(u32, file::Clip, bool),
    Repeat(u32, bool),
    Stop(u32),
    Quit,
}
pub enum Event {
    Voice(&'static str),
    Peaks([f64; 3]),
    Position(u32, u64, u64),
    Ended(u32),
    ClipError(String),
    Error(String),
}

pub fn run(id: Option<u32>, rx: Receiver<Command>, tx: &Sender<Event>) -> Result<(), String> {
    let _com = Apartment::enter().map_err(|e| e.to_string())?;
    let (_, _, dev) = endpoints(false)
        .map_err(|e| e.to_string())?
        .into_iter()
        .find(|(_, n, _)| n.starts_with(CABLE))
        .ok_or("VB-CABLE Input unavailable")?;
    let output = Stream::open(&dev, 2).map_err(|e| format!("Cannot open VB-CABLE: {e}"))?;
    let input = if let Some(id) = id {
        let (_, _, mic) = endpoints(true)
            .map_err(|e| e.to_string())?
            .into_iter()
            .find(|(i, n, dev)| {
                *i == id && !cable_capture(n, dev) && !n.starts_with("CABLE Output")
            })
            .ok_or("Refresh and choose a microphone")?;
        Some(Capture::start(&mic).map_err(|e| format!("Cannot open microphone: {e}"))?)
    } else {
        None
    };
    if output.size < FRAMES {
        return Err("Cable buffer too small".into());
    }
    pump(output, input, rx, tx).map_err(|e| format!("Audio stream interrupted: {e}"))
}
fn pump(
    output: Stream,
    input: Option<Capture>,
    rx: Receiver<Command>,
    tx: &Sender<Event>,
) -> WinResult<()> {
    let writer: IAudioRenderClient = unsafe { output.client.GetService()? };
    let mut handles = vec![output.signal.0];
    if let Some(s) = &input {
        handles.push(s.stream.signal.0)
    }
    let mut mix = Mixer::default();
    let mut effect = None;
    let mut status = "off";
    let mut tap: Option<monitor::Tap> = None;
    let mut settings = Settings::default();
    let mut voices: Vec<(u32, file::Clip, bool)> = Vec::new();
    let mut fifo = VoiceQueue {
        samples: VecDeque::with_capacity(FRAMES * 12),
        ..Default::default()
    };
    let _priority = unsafe { AvSetMmThreadCharacteristicsW(w!("Audio"), &mut 0) }
        .ok()
        .map(AudioPriority);
    let mut started = false;
    loop {
        while let Ok(c) = rx.try_recv() {
            match c {
                Command::Voice(next) => {
                    effect = next;
                    status = "";
                }
                Command::Tap(next) => tap = next,
                Command::Quit => return Ok(()),
                Command::Settings(s) => settings = *s,
                Command::Stop(i) => {
                    voices.retain(|v| i != 0 && v.0 != i);
                    if voices.is_empty() {
                        mix.flush_board();
                    }
                }
                Command::Repeat(id, enabled) => {
                    if let Some(voice) = voices.iter_mut().find(|v| v.0 == id) {
                        voice.2 = enabled;
                    }
                }
                Command::Play(i, data, repeat) => {
                    voices.retain(|v| v.0 != i);
                    voices.push((i, data, repeat))
                }
            }
        }

        if let Some(capture) = &input {
            capture.drain(&mut fifo.samples)?
        }
        let padding = unsafe { output.client.GetCurrentPadding()? } as usize;
        // At most two 10 ms blocks outstanding, even when Windows allocates more.
        let available = output.size.min(FRAMES * 2).saturating_sub(padding);
        for _ in 0..available / FRAMES {
            let mut mic = fifo.read();
            let next = if let Some(vc) = &mut effect {
                mic = vc.process(if settings.mic <= -90.0 {
                    [0; FRAMES]
                } else {
                    mic
                });
                vc.status()
            } else {
                "off"
            };
            if status != next {
                status = next;
                let _ = tx.send(Event::Voice(status));
            }
            let mut pad = [0.; FRAMES];
            voices.retain_mut(|(id, clip, repeat)| {
                loop {
                    match clip.try_recv() {
                        Ok(Ok(None)) if *repeat => continue,
                        Ok(Ok(None)) => {}
                        Ok(Ok(Some(block))) => {
                            if block.time % 50 < 10 || block.time == 10 {
                                let _ = tx.send(Event::Position(*id, block.time, block.duration));
                            }
                            for (dest, x) in pad.iter_mut().zip(block.samples) {
                                *dest += x
                            }
                            return true;
                        }
                        Ok(Err(e)) => {
                            let _ = tx.send(Event::ClipError(e));
                        }
                        Err(std::sync::mpsc::TryRecvError::Empty) => return true,
                        Err(std::sync::mpsc::TryRecvError::Disconnected) => {}
                    }
                    let _ = tx.send(Event::Ended(*id));
                    break false;
                }
            });
            let mut buffer = [0i16; FRAMES * 2];
            let levels = mix.render(settings, &mic, &pad, &mut buffer);
            unsafe {
                // The initialized render format is stereo PCM16 (four bytes per frame).
                let dest = writer.GetBuffer(FRAMES as u32)?;
                std::ptr::copy_nonoverlapping(buffer.as_ptr(), dest.cast::<i16>(), buffer.len());
                writer.ReleaseBuffer(FRAMES as u32, 0)?;
            }
            // The direct monitor always receives the protected branch.
            if let Some(dest) = &tap {
                let _ = dest.try_send(mix.direct);
            }
            if tx.send(Event::Peaks(levels)).is_err() {
                return Ok(());
            }
        }
        if !started {
            unsafe { output.client.Start()? }
            started = true;
        }
        let event = unsafe { WaitForMultipleObjects(&handles, false, 500) };
        if event.0 >= WAIT_OBJECT_0.0 + handles.len() as u32 {
            return Err(windows::core::Error::new(
                windows::core::HRESULT(0x800705b4u32 as i32),
                "Device timed out",
            ));
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::{Duration, Instant};
    #[test]
    fn independent_clocks() {
        for direction in [-1, 1] {
            let mut q = VoiceQueue::default();
            q.samples.resize(FRAMES, 1234);
            for i in 0..6000 {
                let frames = if i % 10 == 0 {
                    (FRAMES as i32 + direction) as usize
                } else {
                    FRAMES
                };
                q.samples.extend(std::iter::repeat_n(1234, frames));
                let output = q.read();
                if i > 1 {
                    assert!(output.iter().all(|x| *x == 1234))
                }
                assert!(q.samples.len() < FRAMES * 2);
            }
        }
    }
    #[test]
    #[ignore = "Requires VB-CABLE and sends a quiet tone to the cable"]
    fn cable_roundtrip() {
        let _com = Apartment::enter().unwrap();
        let (_, _, dev) = endpoints(true)
            .unwrap()
            .into_iter()
            .find(|(_, n, dev)| cable_capture(n, dev))
            .unwrap();
        let capture = Capture::start(&dev).unwrap();
        let session = crate::Session::start(None, None);
        let tone: Vec<f32> = (0..96000)
            .map(|i| (i as f32 * std::f32::consts::TAU / 48.).sin() * 0.015)
            .collect();
        std::thread::sleep(Duration::from_millis(150));
        let mut samples = VecDeque::new();
        capture.drain(&mut samples).unwrap();
        samples.clear();
        let start = Instant::now();
        let (tx, clip) = std::sync::mpsc::channel();
        for block in tone.chunks_exact(FRAMES) {
            tx.send(Ok(Some(file::Block {
                samples: block.try_into().unwrap(),
                time: 0,
                duration: 2000,
            })))
            .unwrap()
        }
        drop(tx);
        session.cmd.send(Command::Play(1, clip, false)).unwrap();
        let mut onset = None;
        while start.elapsed() < Duration::from_millis(2700) {
            std::thread::sleep(Duration::from_millis(4));
            capture.drain(&mut samples).unwrap();
            if onset.is_none()
                && samples
                    .iter()
                    .rev()
                    .take(960)
                    .any(|s| s.unsigned_abs() > 50)
            {
                onset = Some(start.elapsed())
            }
            for e in session.events.try_iter() {
                if let Event::Error(s) = e {
                    panic!("{s}")
                }
            }
        }
        session.stop();
        let blocks = samples
            .make_contiguous()
            .chunks_exact(FRAMES)
            .map(|block| {
                let (mut re, mut im) = (0., 0.);
                for (i, x) in block.iter().enumerate() {
                    let (s, c) = (i as f64 * std::f64::consts::TAU / 48.).sin_cos();
                    re += *x as f64 * s;
                    im += *x as f64 * c;
                }
                re.hypot(im) > 20000.
            })
            .collect::<Vec<_>>();
        let first = blocks.iter().position(|x| *x).unwrap();
        let last = blocks.iter().rposition(|x| *x).unwrap();
        let gaps = blocks[first..=last].iter().filter(|x| !**x).count();
        println!("onset {onset:?}, {} blocks, {gaps} gaps", last - first + 1);
        assert!(last - first >= 196 && gaps == 0);
    }
    #[test]
    #[ignore = "Requires FADER_TEST_INPUT. Checks capture timing without recording or playback."]
    fn capture_timing() {
        let _com = Apartment::enter().unwrap();
        let target =
            std::env::var("FADER_TEST_INPUT").expect("Set FADER_TEST_INPUT to an input name");
        let mut matches = endpoints(true)
            .unwrap()
            .into_iter()
            .filter(|(_, name, dev)| name == &target && !cable_capture(name, dev));
        let (_, _, dev) = matches.next().expect("No matching microphone");
        assert!(matches.next().is_none(), "Ambiguous microphone");
        let capture = Capture::start(&dev).unwrap();
        let mut fifo = VoiceQueue::default();
        let mut gaps = 0;
        let mut captured = 0;
        let mut next = Instant::now() + Duration::from_millis(10);
        for i in 0..300 {
            std::thread::sleep(next.saturating_duration_since(Instant::now()));
            let before = fifo.samples.len();
            capture.drain(&mut fifo.samples).unwrap();
            captured += fifo.samples.len() - before;
            fifo.read();
            if i > 10 && !fifo.started {
                gaps += 1
            }
            next += Duration::from_millis(10);
        }
        println!("Captured {captured} frames, {gaps} gaps");
        assert!(captured > 135000 && gaps == 0);
    }
}
