//! One LLVC-HFG speaker, plus locally synthesized variations.
//! All delays are measured in samples at 16 kHz.
use super::llvc;
use std::{collections::VecDeque, io};

struct Pitch {
    read: f32,
    old: f32,
    phase: usize,
    step: f32,
}
impl Pitch {
    fn new(semitones: f32) -> Self {
        Self {
            read: 320.,
            old: 320.,
            phase: 0,
            step: 1. - 2f32.powf(semitones / 12.),
        }
    }
    // Each grain reads backwards from the write cursor. Match the overlap
    // to the previous grain so voiced vowels retain their periodicity.
    fn tick(&mut self, ring: &[f32; 2048], pos: usize) -> f32 {
        if self.step == 0. {
            return ring[pos];
        }
        let at = |delay: f32| {
            let d = delay as usize;
            let j = (pos + 2048 - d) & 2047;
            ring[j] + delay.fract() * (ring[(j + 2047) & 2047] - ring[j])
        };
        if self.phase == 0 {
            self.old = self.read;
            let mut best = -2.;
            let center = 320. - self.step * 96. + (-self.step - 0.7).max(0.) * 240.;
            for offset in (-116i32..=116).step_by(2) {
                let candidate = center + offset as f32;
                let (mut dot, mut energy) = (0., 1e-7);
                for i in (0..80).step_by(3) {
                    let shift = i as f32 * (self.step - 1.);
                    let a = at(self.old + shift);
                    let b = at(candidate + shift);
                    dot += a * b;
                    energy += a * a + b * b;
                }
                let score = 2. * dot / energy - 0.00025 * offset.abs() as f32;
                if score > best {
                    best = score;
                    self.read = candidate;
                }
            }
        }
        let mut v = at(self.read);
        if self.phase < 80 {
            let t = self.phase as f32 / 80.;
            let a = at(self.old);
            v = a + t * t * (3. - 2. * t) * (v - a);
        }
        self.phase = (self.phase + 1) % 192;
        self.read += self.step;
        self.old += self.step;
        v
    }
}
pub struct Quick {
    model: llvc::Model,
    input: VecDeque<f32>,
    output: VecDeque<f32>,
    lead: Pitch,
    double: Pitch,
    blend: f32,
    tone: f32,
    room: f32,
    growl: f32,
    ring: [f32; 2048],
    echo: [f32; 4096],
    pos: usize,
    low: f32,
    dc: f32,
    phase: f32,
}
impl Quick {
    pub fn new(name: &str) -> io::Result<Self> {
        // Lead semitones, harmony semitones, harmony mix, warmth, ambience, modulation.
        let (lead, second, blend, tone, room, growl) = match name {
            "lyra" => (0., 0., 0., 0., 0., 0.),
            "nova" => (2., 0., 0., -0.22, 0., 0.),
            "sage" => (-2.5, 0., 0., 0.38, 0., 0.),
            "ember" => (-5., 0., 0., 0.25, 0.04, 0.),
            "sprite" => (5., 12., 0.12, -0.24, 0.18, 0.),
            "elf" => (1., 8., 0.16, -0.12, 0.22, 0.),
            "oracle" => (0., -5., 0.30, 0.14, 0.31, 0.),
            "siren" => (2., -10., 0.23, -0.22, 0.35, 0.),
            "wraith" => (-2., 5., 0.25, -0.25, 0.43, 0.36),
            "goblin" => (4., -3., 0.18, 0.25, 0.06, 0.42),
            "dragon" => (-7., -12., 0.38, 0.47, 0.17, 0.46),
            "titan" => (-10., -5., 0.25, 0.55, 0.21, 0.14),
            _ => return Err(io::ErrorKind::InvalidInput.into()),
        };
        Ok(Self {
            model: llvc::Model::new()?,
            input: VecDeque::with_capacity(368),
            // 12 ms bridges the mismatch between 10 ms WASAPI and 13 ms LLVC.
            output: VecDeque::from(vec![0.; 192]),
            lead: Pitch::new(lead),
            double: Pitch::new(second),
            blend,
            tone,
            room,
            growl,
            ring: [0.; 2048],
            echo: [0.; 4096],
            pos: 0,
            low: 0.,
            dc: 0.,
            phase: 0.,
        })
    }
    pub fn run(&mut self, input: &[f32]) -> Vec<f32> {
        self.input.extend(input);
        while self.input.len() >= 208 {
            let audio = self.model.run(&self.input.make_contiguous()[..208]);
            self.input.drain(..208);
            self.output.extend(audio);
        }
        let mut out = Vec::with_capacity(input.len());
        for _ in input {
            let v = self.output.pop_front().unwrap();
            self.dc += 0.012 * (v - self.dc);
            let i = self.pos & 2047;
            self.ring[i] = v - self.dc;
            let mut sample = self.lead.tick(&self.ring, i);
            if self.blend > 0. {
                sample = (sample + self.blend * self.double.tick(&self.ring, i))
                    / (1. + 0.5 * self.blend);
            }
            self.low += 0.18 * (sample - self.low);
            sample += self.tone * (self.low - 0.42 * sample);
            self.phase = (self.phase + 0.01414) % std::f32::consts::TAU;
            sample *= 1. + self.growl * self.phase.sin();
            if self.growl > 0. {
                sample = (sample * (1. + self.growl * 3.)).tanh() / (1. + self.growl * 2.);
            }
            let tap = |d| self.echo[(self.pos + 4096 - d) & 4095];
            let space = 0.39 * tap(587) + 0.31 * tap(1061) - 0.27 * tap(1733) + 0.19 * tap(2381);
            self.echo[self.pos] = sample + 0.58 * space;
            self.pos = (self.pos + 1) & 4095;
            out.push((1.35 * (sample + self.room * space)).clamp(-0.98, 0.98));
        }
        out
    }
}
