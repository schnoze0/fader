"""Generate the synthetic speaker profiles from the verified reference set."""
import ctypes as c
import json
import os
from pathlib import Path

import numpy as np
from scipy.io import wavfile
from scipy.signal import resample_poly

root = Path(__file__).resolve().parent.parent
os.chdir(root / "target/voice-sdk")
api = c.CDLL(str(Path("prepare.dll").resolve()))
api.prepare.argtypes = [c.c_void_p, c.c_int, c.c_void_p]
api.lab_error.restype = c.c_char_p
dest = root / "voice/pack/profiles"
dest.mkdir(exist_ok=True)
for item in json.loads((root / "voice/pack/licenses/voices.json").read_bytes())["Voices"]:
    path = Path("voices", Path(item["File"]).name)
    rate, samples = wavfile.read(path)
    if samples.ndim != 1 or samples.dtype != np.int16:
        raise ValueError(path)
    audio = np.ascontiguousarray(resample_poly(samples.astype(np.float32) / 32768, 16000, rate), dtype=np.float32)
    speaker = np.empty(16640, np.float32)
    if api.prepare(audio.ctypes.data, len(audio), speaker.ctypes.data):
        raise RuntimeError(api.lab_error())
    if not np.isfinite(speaker).all() or not speaker.std() > 0:
        raise ValueError(path)
    speaker.tofile(dest / (path.stem + ".bin"))
