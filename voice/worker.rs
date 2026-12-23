mod llvc;
mod quick;
use std::{
    ffi::{CStr, c_char, c_void},
    fs,
    io::{Read, Write},
};
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
unsafe extern "C" {
    fn create_vc(profile: *const f32, steps: i32) -> *mut c_void;
    fn process_vc(model: *mut c_void, input: *const f32, len: i32, output: *mut f32) -> i32;
    fn close_vc(model: *mut c_void);
    fn lab_error() -> *const c_char;
}
fn error() -> String {
    unsafe { CStr::from_ptr(lab_error()).to_string_lossy().into_owned() }
}
struct Engine(*mut c_void);
impl Drop for Engine {
    fn drop(&mut self) {
        unsafe { close_vc(self.0) }
    }
}
impl Engine {
    fn new(name: &str) -> Result<Self> {
        if !name.bytes().all(|c| c.is_ascii_lowercase() || c == b'_') {
            return Err("Invalid preset".into());
        }
        let data = fs::read(format!("profiles/{name}.bin"))?;
        let v: Vec<f32> = data
            .chunks_exact(4)
            .map(|b| f32::from_le_bytes(b.try_into().unwrap()))
            .collect();
        if v.len() != 16640 || !v.iter().all(|x| x.is_finite()) {
            return Err("Invalid voice profile".into());
        }
        // The native side copies the fixed-size profile before returning.
        const DETAIL_STEPS: i32 = 3;
        let p = unsafe { create_vc(v.as_ptr(), DETAIL_STEPS) };
        if p.is_null() {
            return Err(error().into());
        }
        Ok(Self(p))
    }
    fn run(&mut self, input: &[f32]) -> Result<Vec<f32>> {
        assert!(matches!(input.len(), 3280 | 1920));
        let mut v = vec![0.; 3840];
        // At most two 120 ms blocks are produced. The DLL also checks this bound.
        let n = unsafe { process_vc(self.0, input.as_ptr(), input.len() as i32, v.as_mut_ptr()) };
        if n < 0 {
            return Err(error().into());
        }
        v.truncate(n as usize);
        if v.iter().any(|v| !v.is_finite()) {
            return Err("Non-finite samples from model".into());
        }
        Ok(v)
    }
}
fn pcm(x: f32) -> i16 {
    (x * 32767.).clamp(-32767., 32767.) as i16
}

// Windowed sinc 3:1 FIR. Keep the filter history across inference calls.
struct Filter {
    coef: [f32; 63],
    history: [f32; 63],
    cursor: usize,
}
impl Filter {
    fn new() -> Self {
        let mut coef = std::array::from_fn(|i| {
            let x = i as f64 - 31.;
            let t = std::f64::consts::PI * x;
            let sinc = if i == 31 { 0.30 } else { (0.30 * t).sin() / t };
            (sinc * (0.54 + 0.46 * (t / 31.).cos())) as f32
        });
        let sum: f32 = coef.iter().sum();
        for x in &mut coef {
            *x /= sum
        }
        Self {
            coef,
            history: [0.; 63],
            cursor: 0,
        }
    }
    fn push(&mut self, v: f32) {
        self.history[self.cursor] = v;
        self.cursor = (self.cursor + 1) % 63;
    }
    fn read(&self) -> f32 {
        self.coef
            .iter()
            .enumerate()
            .map(|(i, c)| c * self.history[(self.cursor + i) % 63])
            .sum()
    }
}
fn main() -> Result<()> {
    let mut args = std::env::args().skip(1);
    let name = args.next().ok_or("Missing voice")?;
    let mut engine: Box<dyn FnMut(&[f32]) -> Result<Vec<f32>>> =
        if let Some(preset) = name.strip_prefix("quick_") {
            let mut vc = quick::Quick::new(preset)?;
            Box::new(move |samples| Ok(vc.run(samples)))
        } else {
            let mut vc = Engine::new(&name)?;
            Box::new(move |samples| vc.run(samples))
        };
    let quick = name.starts_with("quick_");
    let mut down = Filter::new();
    let mut up = Filter::new();
    let mut n = if quick { 160 } else { 3280 };
    let mut input = std::io::stdin().lock();
    let mut output = std::io::stdout().lock();
    output.write_all(if quick { b"HF01" } else { b"VC03" })?;
    output.flush()?;
    loop {
        let mut bytes = vec![0; n * 6];
        if input.read_exact(&mut bytes).is_err() {
            break;
        }
        let mut x = Vec::with_capacity(n);
        for frame in bytes.chunks_exact(6) {
            for pair in frame.chunks_exact(2) {
                down.push(i16::from_le_bytes([pair[0], pair[1]]) as f32 / 32768.);
            }
            x.push(down.read());
        }
        if !quick {
            n = 1920;
        }
        let y = engine(&x)?;
        if y.iter().any(|v| !v.is_finite()) {
            return Err("Non-finite voice".into());
        }
        let mut reply = Vec::with_capacity(4 + y.len() * 6);
        reply.extend_from_slice(&(y.len() as u32 * 3).to_le_bytes());
        for v in y {
            for sample in [3. * v, 0., 0.] {
                up.push(sample);
                reply.extend_from_slice(&pcm(up.read()).to_le_bytes());
            }
        }
        output.write_all(&reply)?;
        output.flush()?;
    }
    Ok(())
}
