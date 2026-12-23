mod pitch;
use pitch::Pitch;
use std::f64::consts::TAU;
pub const FRAMES: usize = 480;
pub const BANDS: usize = 12;
#[derive(Clone, Copy, PartialEq)]
pub struct Settings {
    pub mic: f64,
    pub board: f64,
    pub master: f64,
    pub limiter: bool,
    pub pitch: [f64; 2],
    pub bass: f64,
    pub hz: [f64; BANDS],
    pub db: [f64; BANDS],
    pub q: [f64; BANDS],
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            mic: 0.,
            board: 0.,
            master: 0.,
            limiter: false,
            pitch: [0.; 2],
            bass: 0.,
            hz: [
                25., 50., 100., 200., 400., 600., 1000., 2000., 4000., 8000., 16000., 20000.,
            ],
            db: [0.; BANDS],
            q: [1.41; BANDS],
        }
    }
}
impl Settings {
    pub fn parse(s: &str) -> Option<Self> {
        let v = s
            .split(',')
            .map(str::parse::<f64>)
            .collect::<Result<Vec<_>, _>>()
            .ok()?;
        let base = 4 + BANDS * 3;
        if (v.len() != base && v.len() != base + 2 && v.len() != base + 3)
            || v.iter().any(|x| !x.is_finite())
        {
            return None;
        }
        let mut a = Self {
            limiter: v.get(base + 2) != Some(&0.),
            mic: v[0].clamp(-90., 30.),
            board: v[1].clamp(-90., 30.),
            master: if v[2] <= 0. {
                -90.
            } else {
                20. * (v[2].min(200.) / 100.).log10()
            },
            bass: v[3].clamp(-20., 20.),
            ..Self::default()
        };
        for i in 0..BANDS {
            a.hz[i] = v[4 + i].clamp(20., 20000.);
            a.db[i] = v[4 + BANDS + i].clamp(-60., 60.);
            a.q[i] = v[4 + 2 * BANDS + i].clamp(0.2, 10.);
        }
        for (dst, value) in a.pitch.iter_mut().zip(&v[base..]) {
            *dst = value.clamp(-12., 12.);
        }
        Some(a)
    }
}
#[derive(Default, Clone, Copy)]
struct Biquad {
    c: [f64; 5],
    z: [f64; 2],
}
impl Biquad {
    fn new(hz: f64, db: f64, q: f64, shelf: bool) -> Self {
        let a = 10f64.powf(db / 40.);
        let (s, c) = (TAU * hz / 48000.).sin_cos();
        let alpha = s / (2. * q);
        let p = a + 1.;
        let m = a - 1.;
        let b = 2. * a.sqrt() * alpha;
        let [b0, b1, b2, a0, a1, a2] = if shelf {
            [
                a * (p - m * c + b),
                2. * a * (m - p * c),
                a * (p - m * c - b),
                p + m * c + b,
                -2. * (m + p * c),
                p + m * c - b,
            ]
        } else {
            [
                1. + alpha * a,
                -2. * c,
                1. - alpha * a,
                1. + alpha / a,
                -2. * c,
                1. - alpha / a,
            ]
        };
        Self {
            c: [b0, b1, b2, a1, a2].map(|x| x / a0),
            z: [0.; 2],
        }
    }
    fn tick(&mut self, x: f64) -> f64 {
        let [a, b, c, d, e] = self.c;
        let y = x * a + self.z[0];
        self.z = [x * b - d * y + self.z[1], x * c - e * y];
        y
    }
}
type Bank = [Biquad; BANDS + 1];
fn bank(s: Settings) -> Bank {
    std::array::from_fn(|i| {
        if i == BANDS {
            Biquad::new(120., s.bass, std::f64::consts::FRAC_1_SQRT_2, true)
        } else {
            Biquad::new(s.hz[i], s.db[i], s.q[i], false)
        }
    })
}
fn gain(db: f64) -> f64 {
    if db <= -90. { 0. } else { 10f64.powf(db / 20.) }
}
pub(crate) struct Limiter(f64);
impl Default for Limiter {
    fn default() -> Self {
        Self(1.)
    }
}
impl Limiter {
    pub(crate) fn apply(&mut self, sample: f64) -> f64 {
        self.0 = (self.0 + (1. - self.0) / 4800.).min(0.98 / sample.abs());
        sample * self.0
    }
}
pub struct Mixer {
    settings: Settings,
    eq: Bank,
    pitch: [Pitch; 2],
    limit: Limiter,
    pub(crate) direct: [i16; FRAMES],
}
impl Default for Mixer {
    fn default() -> Self {
        let settings = Settings::default();
        Self {
            settings,
            eq: bank(settings),
            pitch: Default::default(),
            limit: Limiter::default(),
            direct: [0; FRAMES],
        }
    }
}
impl Mixer {
    pub fn flush_board(&mut self) {
        self.pitch[1] = Pitch::default();
    }
    pub fn render(
        &mut self,
        s: Settings,
        mic: &[i16; FRAMES],
        board: &[f32; FRAMES],
        out: &mut [i16; FRAMES * 2],
    ) -> [f64; 3] {
        let old = self.settings;
        let changed = s.db != old.db || s.hz != old.hz || s.q != old.q || s.bass != old.bass;
        let mut prev = self.eq;
        if changed {
            self.eq = bank(s)
        }
        let mut peaks = [0f64; 3];
        let from = [old.mic, old.board, old.master].map(gain);
        let to = [s.mic, s.board, s.master].map(gain);
        for (k, shift) in self.pitch.iter_mut().enumerate() {
            if to[k] == 0. || to[2] == 0. {
                if from[k] != 0. && from[2] != 0. {
                    *shift = Pitch::default();
                }
            } else {
                shift.configure(s.pitch[k]);
            }
        }
        for i in 0..FRAMES {
            let t = (i + 1) as f64 / FRAMES as f64;
            let [m, b, g] = std::array::from_fn(|k| {
                if to[k] == 0. {
                    0.
                } else {
                    from[k] + (to[k] - from[k]) * t
                }
            });
            let voice = if m == 0. || g == 0. {
                0.
            } else {
                self.pitch[0].tick(mic[i] as f32 / 32768.) as f64 * m
            };
            peaks[0] = peaks[0].max(voice.abs());
            let x = voice
                + if b == 0. || g == 0. {
                    0.
                } else {
                    self.pitch[1].tick(board[i]) as f64 * b
                };
            let mut y = self.eq.iter_mut().fold(x, |v, f| f.tick(v));
            if changed {
                y = t * y + (1. - t) * prev.iter_mut().fold(x, |v, f| f.tick(v));
            }
            y *= g;
            // Split before PCM conversion so a clipped cable never feeds the direct monitor.
            let protected = self.limit.apply(y);
            self.direct[i] = (protected * 32767.) as i16;
            if s.limiter {
                peaks[2] = peaks[2].max(1. - self.limit.0);
                y = protected;
            }
            peaks[1] = peaks[1].max(y.abs());
            out[2 * i..2 * i + 2].fill((y * 32767.) as i16);
        }
        self.settings = s;
        peaks
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn desktop_volume_and_eq_limits() {
        for (volume, factor) in [(0, 0.), (50, 0.5), (100, 1.), (200, 2.), (201, 2.)] {
            let mut values = vec!["0".to_string(); 40];
            values[2] = volume.to_string();
            values[16] = "-61".into();
            values[27] = "61".into();
            let s = Settings::parse(&values.join(",")).unwrap();
            assert_eq!((s.db[0], s.db[11]), (-60., 60.));
            assert!((gain(s.master) - factor).abs() < 1e-8);
        }
    }
    #[test]
    fn pitch_settings() {
        let old = ["0"; 40].join(",");
        assert_eq!(Settings::parse(&old).unwrap().pitch, [0., 0.]);
        assert_eq!(
            Settings::parse(&format!("{old},-13,14")).unwrap().pitch,
            [-12., 12.]
        );
        assert!(Settings::parse(&format!("{old},1,NaN")).is_none());
    }

    #[test]
    fn independent_pitch_in_final_mix() {
        for shifts in [[12., -12.], [-7., 7.], [0., 3.5], [-1., 0.]] {
            let mut mix = Mixer::default();
            let s = Settings {
                pitch: shifts,
                ..Default::default()
            };
            let mut out = [0; FRAMES * 2];
            let mut samples = Vec::new();
            for block in 0..110 {
                let tone =
                    |i: usize, hz: f64| (TAU * hz * (block * FRAMES + i) as f64 / 48000.).sin();
                let mic = std::array::from_fn(|i| (6000. * tone(i, 220.)) as i16);
                let board = std::array::from_fn(|i| (0.2 * tone(i, 700.)) as f32);
                mix.render(s, &mic, &board, &mut out);
                if block >= 10 {
                    for pair in out.chunks_exact(2) {
                        assert_eq!(pair[0], pair[1]);
                        samples.push(pair[0] as f64 / 32768.);
                    }
                }
            }
            assert_eq!(samples.len(), 48000);
            for (hz, shift) in [220., 700.].into_iter().zip(shifts) {
                let expected = hz * (shift / 12.).exp2();
                // Short windows tolerate phase changes between overlapping grains.
                let amplitude = |freq: f64| {
                    samples
                        .chunks_exact(4800)
                        .map(|chunk| {
                            let (mut re, mut im) = (0., 0.);
                            for (i, x) in chunk.iter().enumerate() {
                                let (sin, cos) = (TAU * freq * i as f64 / 48000.).sin_cos();
                                re += x * cos;
                                im += x * sin;
                            }
                            re.hypot(im) / 2400.
                        })
                        .sum::<f64>()
                        / 10.
                };
                assert!(
                    amplitude(expected) > 0.13,
                    "{shifts:?}: {expected} measured {}",
                    amplitude(expected)
                );
                if shift != 0. {
                    assert!(amplitude(hz) < 0.06);
                }
            }
        }
    }

    #[test]
    fn pitch_bypass_and_mute() {
        let mut mix = Mixer::default();
        let mut s = Settings {
            pitch: [12., -12.],
            ..Default::default()
        };
        let mut out = [0; FRAMES * 2];
        for _ in 0..6 {
            mix.render(s, &[5000; FRAMES], &[0.2; FRAMES], &mut out);
        }
        mix.flush_board();
        s.mic = -90.;
        mix.render(s, &[5000; FRAMES], &[0.; FRAMES], &mut out);
        assert_eq!(out, [0; FRAMES * 2]);
        s.mic = 0.;
        for _ in 0..6 {
            mix.render(s, &[0; FRAMES], &[0.; FRAMES], &mut out);
            assert_eq!(out, [0; FRAMES * 2]);
        }
        for _ in 0..2 {
            mix.render(
                Settings::default(),
                &[4096; FRAMES],
                &[0.125; FRAMES],
                &mut out,
            );
        }
        assert_eq!(out, [8191; FRAMES * 2]);
    }

    #[test]
    fn separate_monitor_ceiling() {
        let legacy = ["0"; 42].join(",");
        assert!(Settings::parse(&legacy).unwrap().limiter);
        assert!(!Settings::parse(&format!("{legacy},0")).unwrap().limiter);
        let mut mix = Mixer::default();
        let mut out = [0; FRAMES * 2];
        let mut s = Settings::default();
        assert!(!s.limiter);
        for sample in [2., -2.] {
            let peaks = mix.render(s, &[0; FRAMES], &[sample; FRAMES], &mut out);
            assert!(peaks[1] > 1. && peaks[2] == 0.);
            assert!(out[0].unsigned_abs() >= 32767);
            assert!(mix.direct[0].unsigned_abs() <= 32113);
        }
        s.limiter = true;
        let peaks = mix.render(s, &[0; FRAMES], &[2.; FRAMES], &mut out);
        assert!(peaks[1] <= 0.981 && peaks[2] > 0.5);
        assert_eq!(out[0], mix.direct[0]);
    }
    #[test]
    fn levels() {
        let mut mix = Mixer::default();
        let mut out = [0; FRAMES * 2];
        let s = Settings {
            mic: -90.,
            board: 6.,
            master: -6.,
            limiter: true,
            ..Settings::default()
        };
        for _ in 0..2 {
            mix.render(s, &[32000; FRAMES], &[0.25; FRAMES], &mut out);
        }
        assert!((out[100] - 8192).abs() <= 2);
        assert_eq!(out[100], out[101]);
        let p = mix.render(s, &[0; FRAMES], &[4.; FRAMES], &mut out);
        assert!(p[1] <= 0.981 && p[2] > 0.5);
    }
    #[test]
    fn filters() {
        fn response(mut f: Biquad, hz: f64) -> f64 {
            (0..4800)
                .map(|i| f.tick((i as f64 * TAU * hz / 48000.).sin()).abs())
                .skip(2400)
                .fold(0., f64::max)
        }
        assert!((response(Biquad::new(1000., 6., 1., false), 1000.) - 2.).abs() < 0.02);
        let bass = Biquad::new(120., 12., 0.707, true);
        assert!(response(bass, 40.) > 3.5 && response(bass, 2000.) < 1.01);
    }
}
