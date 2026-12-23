use crate::dsp::FRAMES;
use std::{
    collections::VecDeque,
    io::{self, Read, Write},
    os::windows::process::CommandExt,
    process::{Command, Stdio},
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
        mpsc::{self, Receiver, SyncSender},
    },
    time::{Duration, Instant},
};
type Block = [i16; FRAMES];
pub struct Voice {
    input: Option<SyncSender<Block>>,
    output: Receiver<Block>,
    ready: Arc<AtomicBool>,
    queue: VecDeque<Block>,
    playing: bool,
    prefill: usize,
    quick: bool,
    last: Instant,
}
impl Voice {
    pub fn start(name: &str) -> Result<Box<Self>, String> {
        if name.is_empty() || !name.bytes().all(|c| c.is_ascii_lowercase() || c == b'_') {
            return Err("Invalid voice".into());
        }
        let (input, rx) = mpsc::sync_channel(48);
        let (tx, output) = mpsc::sync_channel(64);
        let ready = Arc::new(AtomicBool::new(false));
        let flag = ready.clone();
        let args = [name.to_owned()];
        std::thread::Builder::new()
            .name("voice".into())
            .spawn(move || {
                let _ = stream(args, rx, tx, flag);
            })
            .map_err(|e| e.to_string())?;
        Ok(Box::new(Self {
            input: Some(input),
            output,
            ready,
            queue: VecDeque::with_capacity(96),
            playing: false,
            prefill: 0,
            quick: name.starts_with("quick_"),
            last: Instant::now(),
        }))
    }
    pub fn status(&self) -> &'static str {
        if self.input.is_none() {
            "failed"
        } else if self.playing {
            "active"
        } else {
            "loading"
        }
    }
    // Never wait for neural inference on WASAPI's rendering thread. Fail closed.
    pub fn process(&mut self, block: Block) -> Block {
        let Some(sender) = &self.input else {
            return [0; FRAMES];
        };
        loop {
            match self.output.try_recv() {
                Ok(frame) if self.queue.len() < 96 => {
                    self.last = Instant::now();
                    self.queue.push_back(frame);
                }
                Err(mpsc::TryRecvError::Empty) => break,
                _ => {
                    self.input = None;
                    return [0; FRAMES];
                }
            }
        }
        if self.last.elapsed() > Duration::from_secs(20)
            || (self.ready.load(Ordering::Acquire) && sender.try_send(block).is_err())
        {
            self.input = None;
            return [0; FRAMES];
        }
        // First result is 100 ms, subsequent results are 120 ms apart.
        // Bridge that 20 ms gap and allow 20 ms for scheduling jitter.
        if self.playing && self.queue.is_empty() {
            self.playing = false;
            self.prefill = 0;
        }
        if !self.playing && !self.queue.is_empty() {
            self.prefill += 1;
            self.playing = self.prefill >= if self.quick { 2 } else { 5 };
        }
        if self.playing {
            self.queue.pop_front().unwrap()
        } else {
            [0; FRAMES]
        }
    }
}
fn stream(
    args: [String; 1],
    rx: Receiver<Block>,
    tx: SyncSender<Block>,
    ready: Arc<AtomicBool>,
) -> io::Result<()> {
    let exe = std::env::current_exe()?;
    let folder = exe.parent().unwrap();
    #[cfg(test)]
    let folder = if folder.ends_with("deps") {
        folder.parent().unwrap()
    } else {
        folder
    };
    let dir = folder.join("Runtime").join("Voice");
    let quick = args[0].starts_with("quick_");
    let mut child = Command::new(dir.join("fader-voice.exe"))
        .current_dir(dir)
        .args(args)
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::null())
        .creation_flags(0x08000000)
        .spawn()?;
    let result = (|| {
        let mut writer = child.stdin.take().unwrap();
        let mut reader = child.stdout.take().unwrap();
        let mut header = [0; 4];
        reader.read_exact(&mut header)?;
        if &header != if quick { b"HF01" } else { b"VC03" } {
            return Err(io::ErrorKind::InvalidData.into());
        }
        ready.store(true, Ordering::Release);
        let mut bytes = Vec::with_capacity(21000);
        let mut needed = if quick { FRAMES * 2 } else { 9840 * 2 };
        loop {
            while bytes.len() < needed {
                let Ok(block) = rx.recv() else { return Ok(()) };
                bytes.extend(block.into_iter().flat_map(i16::to_le_bytes));
            }
            writer.write_all(&bytes[..needed])?;
            bytes.drain(..needed);
            if !quick {
                needed = 5760 * 2;
            }
            reader.read_exact(&mut header)?;
            let count = u32::from_le_bytes(header) as usize;
            if (quick && count != FRAMES)
                || !(FRAMES..=11520).contains(&count)
                || !count.is_multiple_of(FRAMES)
            {
                return Err(io::ErrorKind::InvalidData.into());
            }
            for _ in 0..count / FRAMES {
                let mut raw = [0; FRAMES * 2];
                reader.read_exact(&mut raw)?;
                if tx
                    .send(std::array::from_fn(|i| {
                        i16::from_le_bytes([raw[2 * i], raw[2 * i + 1]])
                    }))
                    .is_err()
                {
                    return Ok(());
                }
            }
        }
    })();
    let _ = child.kill();
    let _ = child.wait();
    result
}
#[test]
#[ignore = "requires staged Voice folder"]
fn realtime() {
    run_test("en_female");
}
#[test]
#[ignore = "requires staged Voice folder"]
fn realtime_quick() {
    run_test("quick_dragon");
}
#[cfg(test)]
fn run_test(name: &str) {
    let mut vc = Voice::start(name).unwrap();
    let mut peak = 0;
    let mut mixer = crate::dsp::Mixer::default();
    let mut out = [0i16; FRAMES * 2];
    let mut ready_at = None;
    let mut start = None;
    let clock = Instant::now();
    for n in 0..1000 {
        let x = vc.process(std::array::from_fn(|i| {
            (((n * FRAMES + i) as f32 * 0.023).sin() * 9000.) as i16
        }));
        if vc.ready.load(Ordering::Acquire) {
            ready_at.get_or_insert(n);
        }
        mixer.render(
            crate::dsp::Settings::default(),
            &x,
            &[0.03125; FRAMES],
            &mut out,
        );
        for (pair, sample) in out.chunks_exact(2).zip(x) {
            assert_eq!(pair[0], pair[1]);
            assert!((i32::from(pair[0]) - i32::from(sample) - 1024).abs() <= 2);
        }
        peak = peak.max(x.into_iter().map(i16::unsigned_abs).max().unwrap());
        assert_ne!(vc.status(), "failed", "frame {n}");
        if vc.playing {
            start.get_or_insert(n);
        } else {
            assert!(start.is_none(), "underrun at {n}")
        }
        std::thread::sleep(
            Duration::from_millis((n + 1) as u64 * 10).saturating_sub(clock.elapsed()),
        );
    }
    println!("ready {ready_at:?}, first output block {start:?}, peak {peak}");
    assert!(peak > 0);
    if vc.quick {
        assert!(start.unwrap() - ready_at.unwrap() < 10);
    }
}

#[test]
fn rejects_invalid_presets() {
    for spec in ["../file 1", "en_female 0", "en_male 4", "en_female 3 2", ""] {
        assert!(Voice::start(spec).is_err());
    }
}
#[test]
fn missing_worker_never_passes_raw_mic() {
    let mut vc = Voice::start("missing").unwrap();
    for _ in 0..300 {
        assert_eq!(vc.process([1234; FRAMES]), [0; FRAMES]);
        if vc.status() == "failed" {
            return;
        }
        std::thread::sleep(Duration::from_millis(10));
    }
    panic!("missing worker did not fail");
}

// Optional offline regression fixture. Test-only, never connected to any device.
#[test]
#[ignore = "requires staged LLVC and a 48 kHz mono PCM16 speech fixture"]
fn speech_delay() {
    let fixture = std::fs::read(std::env::var("FADER_SPEECH_PCM").unwrap()).unwrap();
    let frames: Vec<Block> = fixture
        .chunks_exact(FRAMES * 2)
        .map(|b| std::array::from_fn(|i| i16::from_le_bytes([b[2 * i], b[2 * i + 1]])))
        .collect();
    assert!(frames.len() >= 500);
    let envelope = |b: &Block| -> Vec<f64> {
        b.chunks_exact(48)
            .map(|row| (row.iter().map(|v| (*v as f64).powi(2)).sum::<f64>() / 48.).ln_1p())
            .collect()
    };
    let input: Vec<_> = frames.iter().flat_map(envelope).collect();
    for preset in ["quick_lyra", "quick_dragon"] {
        let mut vc = Voice::start(preset).unwrap();
        let deadline = Instant::now() + Duration::from_secs(3);
        while !vc.ready.load(Ordering::Acquire) {
            assert!(Instant::now() < deadline);
            std::thread::sleep(Duration::from_millis(1));
        }
        let mut response = Vec::new();
        let clock = Instant::now();
        for (i, block) in frames.iter().enumerate() {
            let out = vc.process(*block);
            if i > 6 {
                assert!(vc.playing, "gap at {i}");
            }
            response.extend(envelope(&out));
            std::thread::sleep(
                Duration::from_millis((i + 1) as u64 * 10).saturating_sub(clock.elapsed()),
            );
        }
        let span = input.len() - 250;
        let mean = |x: &[f64]| x.iter().sum::<f64>() / x.len() as f64;
        let x = &input[..span];
        let mx = mean(x);
        let corr = |delay: usize| {
            let y = &response[delay..delay + span];
            let my = mean(y);
            let mut xy = 0.;
            let mut xx = 0.;
            let mut yy = 0.;
            for (a, b) in x.iter().zip(y) {
                xy += (a - mx) * (b - my);
                xx += (a - mx).powi(2);
                yy += (b - my).powi(2);
            }
            xy / (xx * yy).sqrt()
        };
        let lag = (0..250)
            .max_by(|a, b| corr(*a).total_cmp(&corr(*b)))
            .unwrap();
        println!(
            "{preset}: lag {lag} ms, envelope correlation {:.3}",
            corr(lag)
        );
        assert!(corr(lag) > 0.6 && lag < 100);
    }
}
