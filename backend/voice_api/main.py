"""ValuePulse voice sidecar: self-hosted text-to-speech with pluggable engines.

Runs locally next to the API (like decisioniq_api). Nothing here calls the network at synthesis time: models are
loaded from VOICE_MODELS_DIR (put there by setup.sh) and Hugging Face is forced offline.

Engines (each in its own module-level class below):
  kokoro      Kokoro-82M, Apache-2.0. Fixed voices, American and British English. Fast on CPU.
  chatterbox  Chatterbox Turbo, MIT. Tags such as [laugh]; zero-shot voice from a reference clip.
  qwen        Qwen3-TTS 1.7B VoiceDesign, Apache-2.0. Voice from a description.
Orpheus is not implemented here: it stays off until its licence is confirmed.

Chatterbox needs a newer transformers than Qwen, so it runs in its own Python environment: start a second copy with
VOICE_ENGINES=chatterbox and give the first one VOICE_PEER_URL pointing at it. Requests for an engine this copy does
not host are forwarded to the peer (still on this machine).
"""

import io
import os
import re
import threading
import time
from pathlib import Path

os.environ.setdefault("HF_HUB_OFFLINE", "1")  # never reach out at runtime
os.environ.setdefault("TRANSFORMERS_OFFLINE", "1")

import numpy as np  # noqa: E402
import soundfile as sf  # noqa: E402
from fastapi import FastAPI, HTTPException, Request, Response  # noqa: E402
from pydantic import BaseModel, Field  # noqa: E402

MODELS = Path(os.environ.get("VOICE_MODELS_DIR", "./models")).resolve()
DATA = Path(os.environ.get("VOICE_DATA_DIR", "./data")).resolve()
HOSTED = [e.strip() for e in os.environ.get("VOICE_ENGINES", "kokoro,qwen").split(",") if e.strip()]
PEER = os.environ.get("VOICE_PEER_URL", "").rstrip("/")
MAX_TEXT = 1200
MAX_CLIP_BYTES = 4 * 1024 * 1024

app = FastAPI(title="ValuePulse voice sidecar")
_locks: dict[str, threading.Lock] = {}


def _lock(name: str) -> threading.Lock:
    return _locks.setdefault(name, threading.Lock())


class SpeakRequest(BaseModel):
    engine: str = "kokoro"
    text: str = Field(min_length=1, max_length=MAX_TEXT)
    voice: str | None = None
    description: str | None = Field(default=None, max_length=400)
    speed: float = Field(default=1.0, ge=0.5, le=2.0)
    reference: str | None = Field(default=None, pattern=r"^[a-z0-9-]{1,64}$")


# ---------------------------------------------------------------- engines


class Kokoro:
    name = "kokoro"
    path = MODELS / "Kokoro-82M"

    def __init__(self):
        self._pipes = {}
        self._model = None

    def available(self) -> bool:
        return (self.path / "voices").is_dir()

    def speak(self, r: SpeakRequest):
        voice = r.voice or "af_heart"
        if not re.fullmatch(r"[a-z]{2}_[a-z]+", voice) or not (self.path / "voices" / f"{voice}.pt").exists():
            raise HTTPException(400, f"Unknown Kokoro voice '{voice}'.")
        lang = voice[0]  # a = American, b = British
        if lang not in ("a", "b"):
            raise HTTPException(400, "Only American and British English voices are offered.")
        if lang not in self._pipes:
            from kokoro import KModel, KPipeline

            if self._model is None:  # load the local files directly: no hub lookup
                self._model = KModel(config=str(self.path / "config.json"), model=str(self.path / "kokoro-v1_0.pth"))
            self._pipes[lang] = KPipeline(lang_code=lang, model=self._model)
        t0 = time.time()
        first = None
        chunks = []
        for _, _, audio in self._pipes[lang](r.text, voice=str(self.path / "voices" / f"{voice}.pt"), speed=r.speed):
            if first is None:
                first = time.time() - t0
            chunks.append(np.asarray(audio, dtype=np.float32))
        return np.concatenate(chunks), 24000, first or 0.0


def _chunks(text: str, limit: int = 80) -> list[str]:
    """Splits text into short pieces: at sentence ends first, then at commas or between words."""
    out: list[str] = []
    for part in re.split(r"(?<=[.!?;:])\s+", text.strip()):
        while len(part) > limit:
            cut = part.rfind(", ", 0, limit) + 1 or part.rfind(" ", 0, limit)
            if cut <= 0:
                cut = limit
            out.append(part[:cut].strip())
            part = part[cut:].strip()
        if part:
            out.append(part)
    return out


class Chatterbox:
    name = "chatterbox"
    path = MODELS / "chatterbox-turbo"

    def __init__(self):
        self._m = None
        self._default_voice = None

    def available(self) -> bool:
        return self.path.is_dir()

    def _load(self):
        import torch
        from chatterbox.tts_turbo import ChatterboxTurboTTS

        return ChatterboxTurboTTS.from_local(str(self.path), "mps" if torch.backends.mps.is_available() else "cpu")

    def _use_reference(self, path: str) -> None:
        """Reads the voice from the clip on the CPU: the Apple GPU cannot process a clip of this length."""
        m = self._m
        device = getattr(m, "device", "cpu")
        if device == "cpu":
            m.prepare_conditionals(path)
            return
        try:
            m.s3gen.to("cpu")
            m.ve.to("cpu")
            m.device = "cpu"
            m.prepare_conditionals(path)
        finally:
            m.device = device
            m.s3gen.to(device)
            m.ve.to(device)
        m.conds = m.conds.to(device)

    def speak(self, r: SpeakRequest):
        ref = None
        if r.reference:
            p = _clip_path(r.reference)
            if not os.path.exists(p):
                raise HTTPException(404, "Reference clip not found.")
            ref = p
        if self._m is None:
            self._m = self._load()
            self._default_voice = self._m.conds
        t0 = time.time()
        first = None
        chunks = []
        sr = int(self._m.sr)
        try:
            # the model keeps the voice it was last given, so every request sets its own
            self._m.conds = self._default_voice
            if ref:
                try:
                    self._use_reference(ref)
                except AssertionError as e:
                    raise HTTPException(422, "The reference clip must be longer than 5 seconds.") from e
            # short pieces: the Apple GPU cannot decode a long line in one go
            for piece in _chunks(r.text):
                if chunks:
                    chunks.append(np.zeros(sr // 8, dtype=np.float32))
                chunks.append(self._m.generate(piece).squeeze().cpu().numpy().astype(np.float32))
                if first is None:
                    first = time.time() - t0
        finally:
            # never leave a reference voice loaded for the next caller, or after its clip is deleted
            self._m.conds = self._default_voice
        return np.concatenate(chunks), sr, first or 0.0


class Qwen:
    name = "qwen"
    path = MODELS / "Qwen3-TTS-12Hz-1.7B-VoiceDesign"

    def __init__(self):
        self._m = None

    def available(self) -> bool:
        return self.path.is_dir()

    def speak(self, r: SpeakRequest):
        if self._m is None:
            import torch
            from qwen_tts import Qwen3TTSModel

            # CPU on purpose: the MPS backend fails with a matmul shape error for this model
            self._m = Qwen3TTSModel.from_pretrained(str(self.path), device_map="cpu", dtype=torch.float32)
        t0 = time.time()
        wavs, sr = self._m.generate_voice_design(
            text=r.text, instruct=r.description or "Warm, friendly person, clear and calm.", language="English"
        )
        return np.asarray(wavs[0], dtype=np.float32), int(sr), time.time() - t0


_ENGINES = {c.name: c() for c in (Kokoro, Chatterbox, Qwen)}


# ---------------------------------------------------------------- routes


@app.get("/health")
def health():
    return {
        "ok": True,
        "engines": {n: {"hosted": n in HOSTED, "available": e.available()} for n, e in _ENGINES.items()},
        "peer": bool(PEER),
        "network": "none at synthesis time",
    }


def _wav(audio: np.ndarray, sr: int) -> bytes:
    buf = io.BytesIO()
    sf.write(buf, audio, sr, format="WAV", subtype="PCM_16")
    return buf.getvalue()


@app.post("/speak")
def speak(r: SpeakRequest):
    if r.engine not in _ENGINES:
        raise HTTPException(400, f"Unknown engine '{r.engine}'.")
    if r.engine not in HOSTED:
        return _forward(r)
    engine = _ENGINES[r.engine]
    if not engine.available():
        raise HTTPException(503, f"The {r.engine} model files are not installed (run setup.sh).")
    t0 = time.time()
    with _lock(r.engine):
        audio, sr, first = engine.speak(r)
    took = time.time() - t0
    if audio.size == 0:
        raise HTTPException(422, "The engine produced no audio for that text.")
    return Response(
        _wav(audio, sr),
        media_type="audio/wav",
        headers={
            "X-Engine": r.engine,
            "X-Generation-Ms": str(int(took * 1000)),
            "X-First-Audio-Ms": str(int(first * 1000)),
            "X-Audio-Seconds": f"{audio.size / sr:.2f}",
        },
    )


def _forward(r: SpeakRequest):
    """Hand the request to the peer sidecar (another venv on this machine)."""
    if not PEER:
        raise HTTPException(503, f"The {r.engine} engine is not hosted by this process and no peer is configured.")
    import httpx

    try:
        resp = httpx.post(f"{PEER}/speak", json=r.model_dump(), timeout=300)
    except httpx.HTTPError as e:
        raise HTTPException(503, f"The {r.engine} engine process is not reachable: {type(e).__name__}") from e
    keep = {k: v for k, v in resp.headers.items() if k.lower().startswith("x-")}
    return Response(resp.content, status_code=resp.status_code, media_type=resp.headers.get("content-type"), headers=keep)


def _clip_path(key: str) -> str:
    """The reference clip file for a key, refused unless it resolves inside the references folder."""
    if not re.fullmatch(r"[a-z0-9-]{1,64}", key):
        raise HTTPException(400, "Bad key.")
    base = os.path.realpath(str(DATA / "references"))
    path = os.path.realpath(os.path.join(base, key + ".wav"))
    if not path.startswith(base + os.sep):
        raise HTTPException(400, "Bad key.")
    return path


@app.put("/references/{key}")
async def put_reference(key: str, request: Request):
    """Store a reference clip (WAV) for zero-shot voices. It stays in this folder and is never sent anywhere."""
    if not re.fullmatch(r"[a-z0-9-]{1,64}", key):
        raise HTTPException(400, "Bad key.")
    body = await request.body()
    if len(body) > MAX_CLIP_BYTES or body[:4] != b"RIFF" or body[8:12] != b"WAVE":
        raise HTTPException(400, "Send a WAV file of at most 4 MB.")
    if "chatterbox" not in HOSTED and PEER:
        import httpx

        r = httpx.put(f"{PEER}/references/{key}", content=body, timeout=30)
        return Response(r.content, status_code=r.status_code, media_type="application/json")
    (DATA / "references").mkdir(parents=True, exist_ok=True)
    with open(_clip_path(key), "wb") as f:
        f.write(body)
    return {"ok": True}


@app.delete("/references/{key}")
def delete_reference(key: str):
    if not re.fullmatch(r"[a-z0-9-]{1,64}", key):
        raise HTTPException(400, "Bad key.")
    if "chatterbox" not in HOSTED and PEER:
        import httpx

        # the clip lives with the peer: report success only when the peer confirms it is gone
        try:
            r = httpx.delete(f"{PEER}/references/{key}", timeout=30)
        except httpx.HTTPError as e:
            raise HTTPException(503, f"The engine process holding the clip is not reachable: {type(e).__name__}") from e
        if r.status_code >= 400:
            raise HTTPException(503, "The engine process could not remove the clip.")
        return {"ok": True}
    p = _clip_path(key)
    if os.path.exists(p):
        os.remove(p)
    if os.path.exists(p):
        raise HTTPException(500, "The clip could not be removed.")
    return {"ok": True}
