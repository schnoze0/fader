"""Restore verified build inputs for the optional Windows x64 voice pack."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import urllib.request
import zipfile

os.chdir(Path(__file__).resolve().parent.parent)
pack = Path("voice/pack")
sdk = Path("target/voice-sdk")
sdk.mkdir(parents=True, exist_ok=True)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def fetch(url, dest, expected):
    if dest.is_file() and digest(dest) == expected:
        return
    print("Downloading", dest, flush=True)
    dest.parent.mkdir(parents=True, exist_ok=True)
    tmp = dest.with_suffix(dest.suffix + ".part")
    urllib.request.urlretrieve(url, tmp)
    if digest(tmp) != expected:
        raise ValueError(f"Unexpected SHA-256 for {dest}")
    tmp.replace(dest)


ort = sdk / "ort.zip"
fetch("https://github.com/microsoft/onnxruntime/releases/download/v1.31.1/onnxruntime-win-x64-1.31.1.zip",
      ort, "5869e26bb25314375f2d5ef1877e3ea06b1543d6c710e6e4a1ec2f7177ab4b2c")
with zipfile.ZipFile(ort) as z:
    for entry in z.namelist():
        name = Path(entry).name
        if name in {"onnxruntime.dll", "onnxruntime.lib", "onnxruntime_providers_shared.dll"} or name.endswith((".h", ".hpp")):
            (sdk / name).write_bytes(z.read(entry))

models = "https://huggingface.co/kiarina/MeanVC2-ONNX/resolve/2db97430c6e315a819daa30e255e14615205a3d1/"
voices = "https://huggingface.co/ExNihilus/qwen3-tts-reference-voices/resolve/5103f8988ee936525fbfb6dc10061bbabd1d584e/"
manifest = pack / "licenses/manifest.json"
references = pack / "licenses/voices.json"
if digest(manifest) != "20e8c57848d670bcd6a2296ba02c7788d10cd972bb6645d92d75c1e313476a25" or digest(references) != "66af8120148b4630de191cbff7a6b52277f95458040aa3a3176b5e8142af9f8a":
    raise ValueError("Unexpected voice manifest")
files = json.loads(manifest.read_bytes())["files"]
for name in ["speaker/speaker.int8.onnx", "gtm.onnx", "fbank.onnx", "asr.int8.onnx", "dit.int8.onnx", "vocos.int8.onnx"]:
    folder = sdk / "assets" if name in ("gtm.onnx", "speaker/speaker.int8.onnx") else pack / "models"
    fetch(models + name, folder / Path(name).name, files[name]["sha256"])
for item in json.loads(references.read_bytes())["Voices"]:
    name = Path(item["File"]).name
    fetch(voices + name, sdk / "voices" / name, item["Sha256"].lower())

checkpoint = sdk / "model.pth"
fetch("https://huggingface.co/KoeAI/llvc_models/resolve/ebfe8c0fdeb974a7eeb463b3abbc8ce42a0e3851/models/checkpoints/llvc_hfg/G_500000.pth",
      checkpoint, "ca046f9a77b36ebfe473923503c5a69260af67f8a1dac317483f2e00ae28e4ed")
(pack / "fast").mkdir(exist_ok=True)
subprocess.run([sys.executable, "voice/prepare_llvc.py", checkpoint, pack / "fast/hfg.bin"], check=True)
os.environ["ORT_SDK"] = str(sdk.resolve())
subprocess.run(["cmd.exe", "/d", "/c", r"voice\Native.cmd"], check=True)
subprocess.run([sys.executable, "voice/profiles.py"], check=True)
