//! Streaming LLVC-HFG for the 16 kHz speaker 8312 checkpoint.
//! Based on Koe AI's LLVC architecture (MIT, see licenses/LLVC.txt).
use std::{
    collections::HashMap,
    io::{self, Read},
};
type F = Vec<f32>;
type Weights = HashMap<String, F>;
const DEC: &str = "mask_gen.decoder.tf_dec_layers.0.";

// Blocks of 32 output channels, shared across all 13 frames. This avoids
// repeatedly fetching the entire matrix for each 1 ms feature vector.
fn dense(x: &[f32], w: &[f32], bias: &[f32], width: usize) -> F {
    let cols = bias.len();
    assert_eq!(w.len(), width * cols);
    let mut out = bias.repeat(x.len() / width);
    for (b, block) in w.chunks_exact(width * 32).enumerate() {
        for (frame, row) in x.chunks_exact(width).zip(out.chunks_exact_mut(cols)) {
            let dst = &mut row[b * 32..b * 32 + 32];
            for (a, weights) in frame.iter().zip(block.chunks_exact(32)) {
                for i in 0..32 {
                    dst[i] += a * weights[i];
                }
            }
        }
    }
    out
}
fn norm(x: &mut [f32], w: &Weights, p: &str, relu: bool) {
    let gain = &w[&format!("{p}.weight")];
    let bias = &w[&format!("{p}.bias")];
    for row in x.chunks_exact_mut(gain.len()) {
        let mean = row.iter().sum::<f32>() / row.len() as f32;
        let inv = (row.iter().map(|a| (a - mean).powi(2)).sum::<f32>() / row.len() as f32 + 1e-5)
            .sqrt()
            .recip();
        for (i, a) in row.iter_mut().enumerate() {
            *a = (*a - mean) * inv * gain[i] + bias[i];
            if relu {
                *a = a.max(0.)
            }
        }
    }
}
fn linear(x: &[f32], w: &Weights, p: &str, width: usize) -> F {
    dense(
        x,
        &w[&format!("{p}.weight")],
        &w[&format!("{p}.bias")],
        width,
    )
}
fn read_weights() -> io::Result<Weights> {
    let mut f = std::fs::File::open("fast/hfg.bin")?;
    if f.metadata()?.len() != 13246990 {
        return Err(io::ErrorKind::InvalidData.into());
    }
    let mut head = [0; 4];
    f.read_exact(&mut head)?;
    assert_eq!(&head, b"HFG1");
    let mut w = Weights::new();
    let mut data = Vec::new();
    f.read_to_end(&mut data)?;
    let mut src = &data[..];
    while !src.is_empty() {
        let n = u32::from_le_bytes(src[..4].try_into().unwrap()) as usize;
        let size = u32::from_le_bytes(src[4..8].try_into().unwrap()) as usize;
        let key = std::str::from_utf8(&src[8..8 + n]).unwrap().to_owned();
        let mut a: F = src[8 + n..8 + n + size]
            .chunks_exact(4)
            .map(|b| f32::from_le_bytes(b.try_into().unwrap()))
            .collect();
        src = &src[8 + n + size..];
        assert!(a.iter().all(|x| x.is_finite()));
        let width = match key.as_str() {
            "in_conv.0.weight" => 48,
            "out_conv.0.weight" => {
                // Transposed convolution is overlap-add with 16 sample shifts.
                w.insert(key, a);
                continue;
            }
            "label_embedding.3.weight" => 512,
            k if k.contains("dcc_") && k.ends_with("3.weight") => 512,
            k if k.ends_with("linear2.weight") => 512,
            k if k.ends_with("linear1.weight")
                || k.ends_with("proj_weight")
                || k.ends_with("out_proj.weight") =>
            {
                256
            }
            _ => 0,
        };
        if width > 0 {
            for block in a.chunks_exact_mut(width * 32) {
                let orig = block.to_vec();
                for j in 0..width {
                    for i in 0..32 {
                        block[j * 32 + i] = orig[i * width + j];
                    }
                }
            }
        }
        w.insert(key, a);
    }
    Ok(w)
}
fn project(w: &Weights, x: &[f32], suffix: &str) -> F {
    let a = &w[&format!("mask_gen.proj_e2d_{suffix}.0.weight")];
    let b = &w[&format!("mask_gen.proj_e2d_{suffix}.0.bias")];
    x.chunks_exact(2)
        .enumerate()
        .map(|(i, pair)| {
            let j = i % 256;
            (pair[0] * a[2 * j] + pair[1] * a[2 * j + 1] + b[j]).max(0.)
        })
        .collect()
}
fn attention(w: &Weights, x: &mut F, context: &[f32], layer: &str, norm_index: u8) {
    let p = format!("{DEC}{layer}");
    let a = &w[&format!("{p}.in_proj_weight")];
    let b = &w[&format!("{p}.in_proj_bias")];
    let q = dense(x, &a[..65536], &b[..256], 256);
    let kv = dense(context, &a[65536..], &b[256..], 256);
    let mut mixed = vec![0.; x.len()];
    for (i, (q, dest)) in q
        .chunks_exact(32)
        .zip(mixed.chunks_exact_mut(32))
        .enumerate()
    {
        let head = (i % 8) * 32;
        let mut scores = [0f32; 26];
        for (score, row) in scores.iter_mut().zip(kv.chunks_exact(512)) {
            *score = q.iter().zip(&row[head..]).map(|(a, b)| a * b).sum::<f32>() / 32f32.sqrt();
        }
        let max = scores.iter().copied().fold(f32::NEG_INFINITY, f32::max);
        for s in &mut scores {
            *s = (*s - max).exp();
        }
        let sum = scores.iter().sum::<f32>();
        for (score, row) in scores.iter().zip(kv.chunks_exact(512)) {
            for j in 0..32 {
                dest[j] += score / sum * row[256 + head + j];
            }
        }
    }
    let out = linear(&mixed, w, &format!("{p}.out_proj"), 256);
    for (a, b) in x.iter_mut().zip(out) {
        *a += b;
    }
    norm(x, w, &format!("{DEC}norm{norm_index}"), false);
}
pub struct Model {
    w: Weights,
    label: F,
    pre: [[f32; 2]; 12],
    history: Vec<F>,
    target: F,
    memory: F,
    tail: [f32; 64],
    last: [f32; 32],
}
impl Model {
    pub fn new() -> io::Result<Self> {
        let w = read_weights()?;
        // The released checkpoint has a single constant zero speaker label.
        let mut label = w["label_embedding.0.bias"].clone();
        norm(&mut label, &w, "label_embedding.1", true);
        label = linear(&label, &w, "label_embedding.3", 512);
        norm(&mut label, &w, "label_embedding.4", true);
        Ok(Self {
            w,
            label,
            pre: [[0.; 2]; 12],
            history: (0..8).map(|i| vec![0.; 1024 << i]).collect(),
            target: vec![0.; 13 * 256],
            memory: vec![0.; 13 * 256],
            tail: [0.; 64],
            last: [0.; 32],
        })
    }
    pub fn run(&mut self, input: &[f32]) -> F {
        assert_eq!(input.len(), 208);
        let w = &self.w;
        let mut audio = self.last.to_vec();
        audio.extend_from_slice(input);
        self.last.copy_from_slice(&input[176..]);
        let mut pre = audio.clone();
        for (i, cache) in self.pre.iter_mut().enumerate() {
            let p = format!("convnet_pre.down_convs.{i}");
            let a = &w[&format!("{p}.filter.weight")];
            let b = w[&format!("{p}.filter.bias")][0];
            let g = &w[&format!("{p}.gate.weight")];
            let h = w[&format!("{p}.gate.bias")][0];
            for v in &mut pre {
                let filter = b + a[0] * cache[0] + a[1] * cache[1] + a[2] * *v;
                let gate = h + g[0] * cache[0] + g[1] * cache[1] + g[2] * *v;
                *cache = [cache[1], *v];
                *v += filter.tanh() / (1. + (-gate).exp());
            }
        }
        for (v, a) in audio.iter_mut().zip(pre) {
            *v += a;
        }
        let windows: F = audio.windows(48).step_by(16).flatten().copied().collect();
        let mut raw = dense(&windows, &w["in_conv.0.weight"], &[0.; 512], 48);
        for a in &mut raw {
            *a = a.max(0.)
        }
        let mut x = raw.clone();
        for (level, hist) in self.history.iter_mut().enumerate() {
            let p = format!("mask_gen.encoder.dcc_layers.dcc_{level}.layers");
            let k = &w[&format!("{p}.0.weight")];
            let bias = &w[&format!("{p}.0.bias")];
            let d = 512 << level;
            hist.extend_from_slice(&x);
            let mut z = vec![0.; x.len()];
            for (i, v) in z.iter_mut().enumerate() {
                let j = i % 512;
                *v = bias[j]
                    + k[3 * j] * hist[i]
                    + k[3 * j + 1] * hist[i + d]
                    + k[3 * j + 2] * hist[i + 2 * d];
            }
            hist.drain(..x.len());
            norm(&mut z, w, &format!("{p}.1"), true);
            z = linear(&z, w, &format!("{p}.3"), 512);
            norm(&mut z, w, &format!("{p}.4"), true);
            for (a, b) in x.iter_mut().zip(z) {
                *a += b;
            }
        }
        let mut mem = std::mem::replace(&mut self.memory, project(w, &x, "e"));
        for (a, b) in x.iter_mut().zip(self.label.iter().cycle()) {
            *a *= b;
        }
        let mut tgt = std::mem::replace(&mut self.target, project(w, &x, "l"));
        mem.extend_from_slice(&self.memory);
        tgt.extend_from_slice(&self.target);
        for ((t, m), pos) in tgt
            .iter_mut()
            .zip(&mut mem)
            .zip(&w["mask_gen.decoder.pos_enc.pe"])
        {
            *t += pos;
            *m += pos;
        }
        let mut y = tgt[13 * 256..].to_vec();
        attention(w, &mut y, &tgt, "self_attn", 1);
        attention(w, &mut y, &mem, "multihead_attn", 2);
        let mut ff = linear(&y, w, &format!("{DEC}linear1"), 256);
        for a in &mut ff {
            *a = a.max(0.)
        }
        for (a, b) in y
            .iter_mut()
            .zip(linear(&ff, w, &format!("{DEC}linear2"), 512))
        {
            *a += b;
        }
        norm(&mut y, w, &format!("{DEC}norm3"), false);
        let a = &w["mask_gen.proj_d2e.0.weight"];
        let b = &w["mask_gen.proj_d2e.0.bias"];
        let kernel = &w["out_conv.0.weight"];
        let mut output = vec![0f32; 272];
        output[..64].copy_from_slice(&self.tail);
        for i in 0..x.len() {
            let j = i % 512;
            let start = i / 512 * 16;
            let value = raw[i] * (x[i] + (y[i / 2] * a[j] + b[j]).max(0.));
            for (dst, k) in output[start..start + 80].iter_mut().zip(&kernel[j * 80..]) {
                *dst += value * k;
            }
        }
        self.tail.copy_from_slice(&output[208..]);
        output.truncate(208);
        for v in &mut output {
            *v = v.tanh();
        }
        output
    }
}
