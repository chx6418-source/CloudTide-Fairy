"""Offline selection and transcription for one explicitly enabled voice.
No provider endpoint, persistent audio, global directory scan or model download.
"""
import json
import os
from pathlib import Path
import sys

os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", HF_HUB_DISABLE_TELEMETRY="1")
import numpy as np
import soundfile as sf
from scipy.signal import resample_poly


def choose(filename):
    path = Path(filename)
    if (not path.is_absolute() or path.drive.startswith("\\\\") or path.suffix.lower() != ".wav"
            or not path.is_file() or path.stat().st_size > 32 * 1024 ** 2):
        return None
    with sf.SoundFile(str(path)) as f:
        sr = f.samplerate
        if not (1 <= f.channels <= 2 and 8000 <= sr <= 192000 and f.format in ("WAV", "WAVEX")):
            return None
        # Cap per-file work on long takes. The selected window stays in source frames.
        x = f.read(min(len(f), 75 * sr), dtype="float32", always_2d=True).mean(axis=1)
    if len(x) < 1.6 * sr or not np.isfinite(x).all():
        return None
    block = sr // 50
    frame = x[:len(x) // block * block].reshape(-1, block)
    rms = np.sqrt(np.mean(frame * frame, axis=1))
    top = np.percentile(rms, 95)
    if top < 0.002:
        return None
    active = rms > max(top * .09, .001)
    speech = np.flatnonzero(active)
    if not len(speech):
        return None
    # Split on pauses, then join neighbouring phrases up to about 11 s.
    gaps = np.flatnonzero(np.diff(speech) >= 10)
    starts = np.r_[speech[0], speech[gaps + 1]]
    stops = np.r_[speech[gaps] + 1, speech[-1] + 1]
    best = None
    for i, start in enumerate(starts):
        for stop in stops[i:]:
            if stop - start > 540:
                break
            if stop - start < 80:
                continue
            voiced = active[start:stop]
            if voiced.mean() < .43 or voiced.sum() < 65:
                continue
            a, b = max(0, (start - 5) * block), min(len(x), (stop + 7) * block)
            clip = x[a:b]
            overload = np.mean(np.abs(clip) >= .998)
            if overload > .035:
                continue
            noise = np.percentile(rms[start:stop], 8) / top
            score = voiced.mean() - .075 * abs((b - a) / sr - 7) - 15 * overload - .7 * noise
            if best is None or score > best[0]:
                best = (score, a, b - a, sr)
    # Continuous speech with no clear sentence break. Use its quietest short gap.
    if best is None and speech[-1] - speech[0] > 540:
        start = max(0, speech[0] - 5)
        stop = start + 340 + np.argmin(rms[start+340:start+530])
        segment = x[start*block:stop*block]
        if np.mean(np.abs(segment) >= .998) < .035 and active[start:stop].mean() > .5:
            best = (-1., start*block, len(segment), sr)
    return best


def identify(files):
    candidates = []
    for i, path in enumerate(files[:24]):
        try:
            item = choose(path)
            if item:
                candidates.append((float(item[0]), i, *map(int, item[1:])))
        except (RuntimeError, OSError, ValueError, TypeError):
            continue
    if not candidates:
        return {"error": "audio"}
    model_path = Path.cwd() / "tools/whisper/base.pt"
    if not model_path.is_file():
        return {"error": "model"}
    import torch
    import whisper
    # Never use a symbolic model name, which can trigger an implicit download.
    torch.set_num_threads(min(4, os.cpu_count() or 1))
    model = whisper.load_model(str(model_path), device="cpu")
    for _, index, start, frames, sr in sorted(candidates, key=lambda x: -x[0])[:3]:
        signal, rate = sf.read(files[index], start=start, frames=frames, dtype="float32", always_2d=True)
        if rate != sr or len(signal) != frames:
            continue
        speech = resample_poly(signal.mean(axis=1), 16000, sr).astype(np.float32)
        speech *= min(10., .85 / max(.001, np.max(np.abs(speech))))
        result = model.transcribe(speech, fp16=False, verbose=None, temperature=0, beam_size=3,
                                  condition_on_previous_text=False)
        text = result["text"].strip()
        segs = result["segments"]
        if (2 <= len(text) <= 400 and segs and "<|" not in text
                and np.mean([s["no_speech_prob"] for s in segs]) < .6
                and np.mean([s["avg_logprob"] for s in segs]) > -1.2
                and max(s["compression_ratio"] for s in segs) < 2.4):
            return {"Index": index, "Start": start, "Frames": frames, "Rate": sr, "Text": text}
    return {"error": "unclear"}


if __name__ == "__main__":
    try:
        reply = identify(json.loads(sys.stdin.buffer.readline()))
    except Exception:
        reply = {"error": "environment"}
    print(json.dumps(reply, ensure_ascii=True))
