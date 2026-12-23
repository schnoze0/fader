use super::*;
use std::{path::PathBuf, sync::mpsc, thread};
use windows::{Win32::Media::MediaFoundation::*, core::HSTRING};

use windows::Win32::System::{
    Com::StructuredStorage::{PROPVARIANT, PropVariantToUInt64},
    Variant::VT_I8,
};
pub struct Block {
    pub samples: [f32; FRAMES],
    pub time: u64,
    pub duration: u64,
}
pub type Clip = Receiver<Result<Option<Block>, String>>;
struct Foundation;
impl Drop for Foundation {
    fn drop(&mut self) {
        unsafe {
            let _ = MFShutdown();
        }
    }
}

// Keep at most half a second queued per voice. Dropping the receiver on stop
// cancels even a decoder blocked on a full queue.
pub fn open(path: PathBuf, mut start_ms: u64) -> Clip {
    let (tx, rx) = mpsc::sync_channel(50);
    let errors = tx.clone();
    if let Err(error) = thread::Builder::new().spawn(move || {
        // Queue a boundary between passes. The audio thread decides whether
        // to wrap at playback time, so toggling a loop never restarts a pad.
        loop {
            let mut any = false;
            let mut cancelled = false;
            let result = decode(&path, start_ms, |block| {
                any = true;
                cancelled = tx.send(Ok(Some(block))).is_err();
                !cancelled
            });
            start_ms = 0;
            if cancelled {
                break;
            }
            if let Err(e) = result {
                let _ = tx.send(Err(format!(
                    "{} ({})",
                    path.file_name().unwrap_or_default().to_string_lossy(),
                    e.message()
                )));
                break;
            }
            if !any || tx.send(Ok(None)).is_err() {
                break;
            }
        }
    }) {
        let _ = errors.send(Err(format!("Cannot start decoder: {error}")));
    }
    rx
}
fn decode(
    path: &std::path::Path,
    start_ms: u64,
    mut send: impl FnMut(Block) -> bool,
) -> WinResult<()> {
    let _com = Apartment::enter()?;
    let stream = MF_SOURCE_READER_FIRST_AUDIO_STREAM.0 as u32;
    let mut block = [0.; FRAMES];
    let mut pos = 0;
    let duration;
    let mut time = start_ms;
    unsafe {
        MFStartup(MF_VERSION, MFSTARTUP_FULL)?;
        let _mf = Foundation;
        let reader = MFCreateSourceReaderFromURL(&HSTRING::from(path.as_os_str()), None)?;
        reader.SetStreamSelection(MF_SOURCE_READER_ALL_STREAMS.0 as u32, false)?;
        reader.SetStreamSelection(stream, true)?;
        let format = MFCreateMediaType()?;
        format.SetGUID(&MF_MT_MAJOR_TYPE, &MFMediaType_Audio)?;
        format.SetGUID(&MF_MT_SUBTYPE, &MFAudioFormat_PCM)?;
        for (key, v) in [
            (MF_MT_AUDIO_NUM_CHANNELS, 1),
            (MF_MT_AUDIO_BITS_PER_SAMPLE, 16),
            (MF_MT_AUDIO_SAMPLES_PER_SECOND, 48000),
            (MF_MT_AUDIO_BLOCK_ALIGNMENT, 2),
            (MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 96000),
        ] {
            format.SetUINT32(&key, v)?
        }
        reader.SetCurrentMediaType(stream, None, &format)?;
        duration = reader
            .GetPresentationAttribute(MF_SOURCE_READER_MEDIASOURCE.0 as u32, &MF_PD_DURATION)
            .map(|mut value| {
                let ms = PropVariantToUInt64(&value).unwrap_or_default() / 10000;
                let _ = PropVariantClear(&mut value);
                ms
            })
            .unwrap_or_default();
        let target = (start_ms.min(i64::MAX as u64 / 10000) * 10000) as i64;
        let mut seeking = target > 0;
        if seeking {
            // Media Foundation takes signed 100 ns units in the default time format.
            let mut at = PROPVARIANT::default();
            let fields = &mut *at.Anonymous.Anonymous;
            fields.vt = VT_I8;
            fields.Anonymous.hVal = target;
            reader.SetCurrentPosition(&windows::core::GUID::zeroed(), &at)?;
        }
        loop {
            let mut flags = 0;
            let mut sample = None;
            let mut stamp = 0;
            reader.ReadSample(
                stream,
                0,
                None,
                Some(&mut flags),
                Some(&mut stamp),
                Some(&mut sample),
            )?;
            if flags & MF_SOURCE_READERF_ERROR.0 as u32 != 0 {
                return Err(windows::core::Error::from_hresult(MF_E_INVALIDMEDIATYPE));
            }
            if let Some(sample) = sample {
                let buffer = sample.ConvertToContiguousBuffer()?;
                let mut ptr = std::ptr::null_mut();
                let mut len = 0;
                buffer.Lock(&mut ptr, None, Some(&mut len))?;
                // The reader negotiated little-endian PCM16. Copy before releasing its buffer.
                let bytes = if len == 0 {
                    Vec::new()
                } else {
                    std::slice::from_raw_parts(ptr, len as usize).to_vec()
                };
                buffer.Unlock()?;
                // Some codecs land just before the requested frame.
                let skip = if seeking {
                    ((target.saturating_sub(stamp).max(0) as u128 * 48000) / 10000000) as usize
                } else {
                    0
                };
                if skip < bytes.len() / 2 {
                    seeking = false;
                }
                for pair in bytes.chunks_exact(2).skip(skip) {
                    block[pos] = i16::from_le_bytes([pair[0], pair[1]]) as f32 / 32768.;
                    pos += 1;
                    if pos == FRAMES {
                        time += 10;
                        if !send(Block {
                            samples: block,
                            time,
                            duration,
                        }) {
                            return Ok(());
                        }
                        pos = 0;
                        block = [0.; FRAMES];
                    }
                }
            }
            if flags & MF_SOURCE_READERF_ENDOFSTREAM.0 as u32 != 0 {
                break;
            }
        }
    }
    if pos > 0 {
        send(Block {
            samples: block,
            time: time + pos as u64 / 48,
            duration,
        });
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn streams_long_wav() {
        use std::io::Write;
        let path = std::env::temp_dir().join(format!("fader-{}-long.wav", std::process::id()));
        let mut file = std::fs::File::create_new(&path).unwrap();
        let n = 44100u32 * 4 * 301;
        file.write_all(b"RIFF").unwrap();
        file.write_all(&(36 + n).to_le_bytes()).unwrap();
        file.write_all(b"WAVEfmt \x10\0\0\0\x01\0\x02\0").unwrap();
        file.write_all(&44100u32.to_le_bytes()).unwrap();
        file.write_all(&176400u32.to_le_bytes()).unwrap();
        file.write_all(b"\x04\0\x10\0data").unwrap();
        file.write_all(&n.to_le_bytes()).unwrap();
        file.set_len(44 + n as u64).unwrap();
        drop(file);
        let near_end = open(path.clone(), 299000);
        let packet = near_end.recv().unwrap().unwrap().unwrap();
        assert_eq!(packet.duration, 301000);
        assert_eq!(packet.time, 299010);
        let rest = near_end
            .iter()
            .take_while(|item| item.as_ref().unwrap().is_some())
            .count();
        assert!(rest.abs_diff(199) < 4, "{rest} remaining blocks");
        assert_eq!(near_end.recv().unwrap().unwrap().unwrap().time, 10);
        drop(near_end);
        let rx = open(path.clone(), 0);
        let result = rx
            .iter()
            .take_while(|part| part.as_ref().unwrap().is_some())
            .count();
        assert!(rx.recv().unwrap().unwrap().is_some());
        drop(rx);
        std::fs::remove_file(path).unwrap();
        assert!(result.abs_diff(30100) < 4);
    }
}
