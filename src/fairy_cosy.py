"""Fairy's local CosyVoice worker. Only stdin/stdout are connected to Fairy."""
import hashlib
import io
import json
import os
import msvcrt
import _winapi
import threading
import time
from pathlib import Path
import struct
import sys

root = Path.cwd()
# Keep library progress and any text logged by upstream code out of the audio pipe.
audio = os.fdopen(os.dup(sys.stdout.fileno()), "wb")
with open(os.devnull, "wb") as sink:
    os.dup2(sink.fileno(), sys.stdout.fileno())
    os.dup2(sink.fileno(), sys.stderr.fileno())
os.environ.update(
    HF_HOME=str(root / "cache/huggingface"),
    MODELSCOPE_CACHE=str(root / "cache/modelscope"),
    XDG_CACHE_HOME=str(root / "cache"),
    HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", HF_HUB_DISABLE_TELEMETRY="1",
)
os.environ["PATH"] = os.pathsep.join([str(root / ".venv/Scripts"), str(root / "tools/ffmpeg/bin"), os.environ["PATH"]])
sys.path[:0] = [str(root), str(root / "CosyVoice"), str(root / "CosyVoice/third_party/Matcha-TTS")]


def send(code, payload=b""):
    audio.write(struct.pack("<i", code))
    audio.write(payload)
    audio.flush()


def setup():
    global sf, torch
    import soundfile as sf
    import torch
    import onnxruntime
    onnxruntime.preload_dlls()
    from local_frontend import configure
    configure()
    from cosyvoice.cli.cosyvoice import AutoModel
    from cosyvoice.cli import frontend
    # The frontend opens its prompt three times for different features. Supply
    # an independent cursor each time so a selected excerpt stays entirely in RAM.
    load_wav = frontend.load_wav
    def load_prompt(wav, *args, **kwargs):
        return load_wav(io.BytesIO(wav) if isinstance(wav, bytes) else wav, *args, **kwargs)
    frontend.load_wav = load_prompt
    if not torch.cuda.is_available():
        send(-2)
        raise SystemExit(2)
    torch.set_num_threads(4)
    model = AutoModel(model_dir=str(root / "CosyVoice/pretrained_models/Fun-CosyVoice3-0.5B"), fp16=True)
    return model


def voice(model, contact=None):
    level = 0
    if contact is None:
        config = json.loads((root / "default_voice.json").read_text(encoding="utf-8-sig"))
        path, prompt = root / config["prompt_wav"], config["prompt_text"]
        # Follow the installed preset's own reference hash gate. The caller
        # path below never inherits Fairy's mechanical treatment.
        if config.get("mechanical") and (root / "fairy_voice.py").is_file():
            from fairy_voice import mechanical_level
            level = mechanical_level(config, path)
    else:
        path, prompt = Path(contact["wav"]), contact["transcript"]
        if not path.is_absolute() or path.drive.startswith("\\\\") or path.suffix.lower() != ".wav":
            raise ValueError("Expected a local WAV")
    if not path.is_file() or not prompt.strip():
        raise ValueError("Missing local voice")
    # Keep Fairy and at most one caller resident, even with a large address book.
    # A re-record at the same path must also invalidate the cached features.
    stat = path.stat()
    slot = "ct003-call-" if contact is not None else "ct003-fairy-"
    start = contact.get("start", 0) if contact else 0
    frames = contact.get("frames", 0) if contact else 0
    identity = (str(path), stat.st_size, stat.st_mtime_ns, prompt, start, frames)
    speaker = slot + hashlib.sha256(repr(identity).encode()).hexdigest()
    speakers = model.frontend.spk2info
    if speaker in speakers:
        return speaker, level
    if "<|endofprompt|>" not in prompt:
        prompt = "You are a helpful assistant.<|endofprompt|>" + prompt
    prompt = model.frontend.text_normalize(prompt, split=False, text_frontend=True)
    # Cache speaker features in this process only. Never update the model directory.
    source = str(path)
    if contact and frames:
        from scipy.signal import resample_poly
        signal, rate = sf.read(source, start=start, frames=frames, dtype="float32", always_2d=True)
        if rate != contact["rate"] or len(signal) != frames or frames > rate * 15:
            raise ValueError("Reference changed")
        signal = resample_poly(signal.mean(axis=1), 24000, rate)
        signal *= min(10., .85 / max(.001, abs(signal).max()))
        data = io.BytesIO()
        sf.write(data, signal, 24000, format="WAV", subtype="PCM_16")
        source = data.getvalue()
    model.add_zero_shot_spk(prompt, source, speaker)
    for old in list(speakers):
        if old.startswith(slot) and old != speaker:
            del speakers[old]
    return speaker, level


def render(model, text, speaker, level):
    with torch.inference_mode():
        chunks = [part["tts_speech"].detach().cpu() for part in model.inference_zero_shot(
            text, "", "", zero_shot_spk_id=speaker, stream=False, speed=1.0)]
    if not chunks:
        raise ValueError("No audio")
    wave = torch.cat(chunks, dim=1).squeeze(0).float().numpy()
    if level:
        from fairy_voice import render_fairy
        wave = render_fairy(wave, model.sample_rate, level)
    out = io.BytesIO()
    sf.write(out, wave, model.sample_rate, format="WAV", subtype="PCM_16")
    return out.getvalue()


def watch_input():
    # A blocking CRT read on another thread can stall NumPy DLL loading
    # on Windows. Check for a disconnected pipe without consuming any data.
    pipe = msvcrt.get_osfhandle(sys.stdin.fileno())
    try:
        while True:
            time.sleep(0.25)
            _winapi.PeekNamedPipe(pipe, 0)
    except OSError:
        os._exit(0)


def main():
    model = None
    threading.Thread(target=watch_input, daemon=True).start()
    for line in sys.stdin.buffer:
        if model is None:
            try:
                model = setup()
            except Exception:
                send(-3)
                return
        try:
            value = json.loads(line)
            contact = value if isinstance(value, dict) else None
            if contact is not None:
                value = contact["text"]
            try:
                speaker, level = voice(model, contact)
            except Exception:
                send(-5 if contact is not None else -1)
                continue
            if value is None:
                # Initialization can run in parallel with the model request.
                send(0)
                continue
            if not isinstance(value, str) or not 0 < len(value) <= 4096:
                raise ValueError("Empty or oversized utterance")
            data = render(model, value, speaker, level)
        except Exception:
            send(-4)
            continue
        send(len(data), data)


if __name__ == "__main__":
    main()
