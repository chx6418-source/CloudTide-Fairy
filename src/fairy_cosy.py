"""Fairy's local CosyVoice worker. Only stdin/stdout are connected to Fairy."""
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
    if not torch.cuda.is_available():
        send(-2)
        raise SystemExit(2)
    torch.set_num_threads(4)
    model = AutoModel(model_dir=str(root / "CosyVoice/pretrained_models/Fun-CosyVoice3-0.5B"), fp16=True)
    return model


def voice(model):
    config = json.loads((root / "default_voice.json").read_text(encoding="utf-8-sig"))
    path = root / config["prompt_wav"]
    if not path.is_file() or not config["prompt_text"].strip():
        raise ValueError("Missing local voice")
    prompt = config["prompt_text"]
    if "<|endofprompt|>" not in prompt:
        prompt = "You are a helpful assistant.<|endofprompt|>" + prompt
    prompt = model.frontend.text_normalize(prompt, split=False, text_frontend=True)
    # Cache speaker features in this process only. Never update the model directory.
    model.add_zero_shot_spk(prompt, str(path), "fairy-local")


def render(model, text):
    with torch.inference_mode():
        chunks = [part["tts_speech"].detach().cpu() for part in model.inference_zero_shot(
            text, "", "", zero_shot_spk_id="fairy-local", stream=False, speed=1.0)]
    if not chunks:
        raise ValueError("No audio")
    wave = torch.cat(chunks, dim=1).squeeze(0).float().numpy()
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
                voice(model)
            except Exception:
                send(-1)
                return
        try:
            value = json.loads(line)
            if value is None:
                # Initialization can run in parallel with the model request.
                send(0)
                continue
            if not isinstance(value, str) or not 0 < len(value) <= 4096:
                raise ValueError("Empty or oversized utterance")
            data = render(model, value)
        except Exception:
            send(-4)
            continue
        send(len(data), data)


if __name__ == "__main__":
    main()
