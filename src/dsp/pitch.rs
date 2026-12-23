// Variable delay at 48 kHz. Advance the read head by the pitch ratio
// while consuming and returning exactly one sample per frame.
const SIZE: usize = 2048;
const FADE: usize = 192;
const LOW: f32 = 480.;
const HIGH: f32 = 1680.;

pub(super) struct Pitch {
    ring: [f32; SIZE],
    cursor: usize,
    delay: f32,
    previous: f32,
    remaining: usize,
    step: f32,
    wet: f32,
    enabled: bool,
    fresh: bool,
}

impl Default for Pitch {
    fn default() -> Self {
        Self {
            ring: [0.; SIZE],
            cursor: 0,
            delay: 960.,
            previous: 0.,
            remaining: 0,
            step: 0.,
            wet: 0.,
            enabled: false,
            fresh: true,
        }
    }
}

impl Pitch {
    pub(super) fn configure(&mut self, semitones: f64) {
        self.enabled = semitones != 0.;
        if self.fresh {
            self.wet = if self.enabled { 1. } else { 0. };
            self.fresh = false;
        }
        if self.enabled {
            self.step = 1. - (semitones as f32 / 12.).exp2();
        }
    }

    fn read(&self, delay: f32) -> f32 {
        let n = delay as usize;
        let idx = self.cursor + SIZE - n;
        let a = self.ring[idx & (SIZE - 1)];
        a + (self.ring[(idx - 1) & (SIZE - 1)] - a) * (delay - n as f32)
    }

    // At the delay boundary, find a similar waveform for the next head.
    // Both overlap windows are already buffered, even at double speed.
    fn restart(&mut self) {
        self.previous = self.delay;
        self.remaining = FADE;
        let center = if self.step < 0. { 1350. } else { 810. };
        let mut best = f32::NEG_INFINITY;
        let stride = 4. * (1. - self.step);
        let reference: [f32; FADE / 4] =
            std::array::from_fn(|i| self.read(self.previous - stride * i as f32));
        let energy = reference.iter().map(|x| x * x).sum::<f32>();
        self.delay = center;
        if energy < 1e-10 {
            return;
        }
        for offset in (-320..=320).step_by(4) {
            let candidate = center + offset as f32;
            let mut dot = 0.;
            let mut power = energy;
            for (i, x) in reference.iter().enumerate() {
                let y = self.read(candidate - stride * i as f32);
                dot += x * y;
                power += y * y;
            }
            let score = 2. * dot / power - 0.00002 * (offset as f32).abs();
            if score > best {
                best = score;
                self.delay = candidate;
            }
        }
    }

    pub(super) fn tick(&mut self, input: f32) -> f32 {
        // Keep history for live changes. At zero there is no read delay.
        self.cursor = (self.cursor + 1) & (SIZE - 1);
        self.ring[self.cursor] = input;
        if !self.enabled && self.wet == 0. {
            self.delay = 960.;
            self.remaining = 0;
            return input;
        }
        if self.remaining == 0 && !(LOW..=HIGH).contains(&self.delay) {
            self.restart();
        }
        let mut sample = self.read(self.delay);
        self.delay += self.step;
        if self.remaining != 0 {
            let t = self.remaining as f32 / FADE as f32;
            sample += (self.read(self.previous) - sample) * t * t * (3. - 2. * t);
            self.previous += self.step;
            self.remaining -= 1;
        }
        let delta = 1. / 256.;
        self.wet = if self.enabled {
            (self.wet + delta).min(1.)
        } else {
            (self.wet - delta).max(0.)
        };
        input + (sample - input) * self.wet
    }
}
