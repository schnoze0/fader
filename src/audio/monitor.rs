use super::*;
use std::{
    sync::{
        Arc,
        atomic::{AtomicBool, AtomicI32, Ordering},
        mpsc::{self, SyncSender},
    },
    thread,
};

pub type Tap = SyncSender<[i16; FRAMES]>;

fn endpoint_id(dev: &IMMDevice) -> WinResult<String> {
    unsafe {
        let id = dev.GetId()?;
        let name = id.to_string();
        CoTaskMemFree(Some(id.0.cast()));
        Ok(name?)
    }
}
fn allowed(name: &str) -> bool {
    let n = name.to_lowercase();
    !n.contains("vb-audio") && !n.starts_with("cable in")
}
pub fn outputs() -> String {
    let Ok(_com) = Apartment::enter() else {
        return String::new();
    };
    endpoints(false)
        .unwrap_or_default()
        .into_iter()
        .filter(|(_, n, _)| allowed(n))
        .filter_map(|(_, name, dev)| {
            Some(format!(
                "{} {}",
                endpoint_id(&dev).ok()?,
                name.replace(['\r', '\n'], " ")
            ))
        })
        .collect::<Vec<_>>()
        .join("\n")
}
struct Control {
    stop: AtomicBool,
    level: AtomicI32,
}
pub struct Monitor {
    state: Arc<Control>,
    worker: Option<thread::JoinHandle<Result<(), String>>>,
}
impl Drop for Monitor {
    fn drop(&mut self) {
        self.state.stop.store(true, Ordering::Relaxed);
        if let Some(w) = self.worker.take() {
            let _ = w.join();
        }
    }
}
impl Monitor {
    pub fn start(
        cmd: &Sender<Command>,
        device: String,
        cable: bool,
        level: i32,
    ) -> Result<Self, String> {
        let (send, recv) = mpsc::sync_channel(4);
        let state = Arc::new(Control {
            stop: AtomicBool::new(false),
            level: AtomicI32::new(level),
        });
        let ctl = state.clone();
        let worker = thread::spawn(move || run_monitor(device, cable, recv, &ctl));
        let monitor = Self {
            state,
            worker: Some(worker),
        };
        cmd.send(Command::Tap((!cable).then_some(send)))
            .map_err(|_| "Mixer unavailable")?;
        Ok(monitor)
    }
    pub fn volume(&self, level: i32) {
        self.state.level.store(level, Ordering::Relaxed)
    }
    pub fn failure(&mut self) -> Option<String> {
        if !self.worker.as_ref()?.is_finished() {
            return None;
        }
        Some(
            self.worker
                .take()?
                .join()
                .ok()
                .and_then(Result::err)
                .unwrap_or_else(|| "Monitor stopped".into()),
        )
    }
}
fn run_monitor(
    device: String,
    cable: bool,
    recv: Receiver<[i16; FRAMES]>,
    ctl: &Control,
) -> Result<(), String> {
    let _com = Apartment::enter().map_err(|e| e.to_string())?;
    let (_, _, dev) = endpoints(false)
        .map_err(|e| e.to_string())?
        .into_iter()
        .find(|(_, name, d)| allowed(name) && endpoint_id(d).is_ok_and(|id| id == device))
        .ok_or("Select an available headphone output")?;
    let out = Stream::open(&dev, 2).map_err(|e| e.to_string())?;
    if out.size < FRAMES {
        return Err("Monitor buffer too small".into());
    }
    let input = if cable {
        let (_, _, dev) = endpoints(true)
            .map_err(|e| e.to_string())?
            .into_iter()
            .find(|(_, n, dev)| cable_capture(n, dev))
            .ok_or("VB-CABLE recording device unavailable")?;
        Some(Capture::start(&dev).map_err(|e| e.to_string())?)
    } else {
        None
    };
    listen(out, input, recv, ctl).map_err(|e| e.to_string())
}
fn scaled(
    block: [i16; FRAMES],
    level: i32,
    previous: &mut f64,
    cable_limit: Option<&mut crate::dsp::Limiter>,
) -> [i16; FRAMES * 2] {
    let target = if level <= -600 {
        0.
    } else {
        10f64.powf(level.min(0) as f64 / 200.)
    };
    let mut out = [0; FRAMES * 2];
    let mut cable_limit = cable_limit;
    for (i, x) in block.into_iter().enumerate() {
        let gain = *previous + (target - *previous) * (i + 1) as f64 / FRAMES as f64;
        let mut value = x as f64;
        if let Some(limiter) = cable_limit.as_deref_mut() {
            value = limiter.apply(value / 32768.) * 32768.;
        }
        out[i * 2..i * 2 + 2].fill((value * gain).round() as i16)
    }
    *previous = target;
    out
}
fn listen(
    out: Stream,
    input: Option<Capture>,
    recv: Receiver<[i16; FRAMES]>,
    ctl: &Control,
) -> WinResult<()> {
    let writer: IAudioRenderClient = unsafe { out.client.GetService()? };
    let mut fifo = VoiceQueue::default();
    let mut previous = 0.;
    let mut cable_limit = input.as_ref().map(|_| crate::dsp::Limiter::default());
    let mut started = false;
    let _priority = unsafe { AvSetMmThreadCharacteristicsW(w!("Audio"), &mut 0) }
        .ok()
        .map(AudioPriority);
    while !ctl.stop.load(Ordering::Relaxed) {
        if let Some(source) = &input {
            source.drain(&mut fifo.samples)?
        } else {
            for block in recv.try_iter() {
                fifo.samples.extend(block)
            }
        }
        let padding = unsafe { out.client.GetCurrentPadding()? } as usize;
        for _ in 0..out.size.min(2 * FRAMES).saturating_sub(padding) / FRAMES {
            let buf = scaled(
                fifo.read(),
                ctl.level.load(Ordering::Relaxed),
                &mut previous,
                cable_limit.as_mut(),
            );
            unsafe {
                // Same stereo PCM16 contract as the main render client.
                let dest = writer.GetBuffer(FRAMES as u32)?;
                std::ptr::copy_nonoverlapping(buf.as_ptr(), dest.cast::<i16>(), buf.len());
                writer.ReleaseBuffer(FRAMES as u32, 0)?;
            }
        }
        if !started {
            unsafe { out.client.Start()? };
            started = true
        }
        if unsafe { WaitForSingleObject(out.signal.0, 500) } != WAIT_OBJECT_0 {
            return Err(windows::core::Error::new(
                windows::core::HRESULT(0x800705b4u32 as i32),
                "Monitor device timed out",
            ));
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn local_gain() {
        let mut prev = 0.;
        let block = [10000; FRAMES];
        let out = scaled(block, -200, &mut prev, None);
        assert_eq!(out[FRAMES * 2 - 1], 1000);
        assert_eq!(scaled(block, -600, &mut prev, None)[FRAMES * 2 - 1], 0);
        assert_eq!(scaled(block, 200, &mut prev, None)[FRAMES * 2 - 1], 10000);
        let mut limiter = crate::dsp::Limiter::default();
        let loud = scaled([32767; FRAMES], 0, &mut prev, Some(&mut limiter));
        assert_eq!(loud[0], 32113);
        assert!(!allowed("CABLE Input (VB-Audio Virtual Cable)"));
        assert!(!allowed("CABLE In 16ch (VB-Audio Virtual Cable)"));
    }
}
