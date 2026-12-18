"""Tests for the voice sidecar (stdlib unittest, no extra packages).

Run from the repository root (uses the sidecar's own environment and saves the output as evidence):
  bash backend/voice_api/test.sh

Group 1 uses a stand-in engine and always runs. Group 2 (A11) runs the REAL Kokoro engine with network access
blocked and fails if audio is not produced. Without the model files it is skipped, unless VOICE_REQUIRE_MODELS=1
(set by test.sh), which makes it fail so that a skip can never pass as evidence.
"""

import os
import socket
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

HERE = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(HERE))
os.environ.setdefault("VOICE_ENGINES", "kokoro")
os.environ["VOICE_DATA_DIR"] = tempfile.mkdtemp(prefix="voice-test-")

import numpy as np  # noqa: E402
from fastapi.testclient import TestClient  # noqa: E402

import main  # noqa: E402


class _Stub:
    name = "kokoro"

    def available(self):
        return True

    def speak(self, r):
        t = np.linspace(0, 1, 24000, endpoint=False)
        return (0.2 * np.sin(2 * np.pi * 220 * t)).astype(np.float32), 24000, 0.01


class SidecarEndpoints(unittest.TestCase):
    def setUp(self):
        self._orig = main._ENGINES["kokoro"]
        main._ENGINES["kokoro"] = _Stub()
        self.c = TestClient(main.app)

    def tearDown(self):
        main._ENGINES["kokoro"] = self._orig

    def test_speak_returns_wav_audio_with_engine_and_timing_headers(self):  # A4
        r = self.c.post("/speak", json={"engine": "kokoro", "text": "Sure, I can help with that."})
        self.assertEqual(r.status_code, 200)
        self.assertEqual(r.headers["content-type"], "audio/wav")
        self.assertEqual(r.content[:4], b"RIFF")
        self.assertEqual(r.headers["x-engine"], "kokoro")
        self.assertIn("x-generation-ms", r.headers)
        self.assertEqual(r.headers["x-audio-seconds"], "1.00")

    def test_unknown_engine_and_empty_text_are_refused(self):
        self.assertEqual(self.c.post("/speak", json={"engine": "orpheus", "text": "hi"}).status_code, 400)
        self.assertEqual(self.c.post("/speak", json={"engine": "kokoro", "text": ""}).status_code, 422)

    def test_reference_clip_is_stored_and_erased(self):  # privacy: erasure is real
        wav = b"RIFF" + b"\0" * 4 + b"WAVE" + b"\0" * 40
        self.assertEqual(self.c.put("/references/c1-a2", content=wav).status_code, 200)
        path = Path(os.environ["VOICE_DATA_DIR"]) / "references" / "c1-a2.wav"
        self.assertTrue(path.exists())
        self.assertEqual(self.c.delete("/references/c1-a2").status_code, 200)
        self.assertFalse(path.exists())
        self.assertEqual(self.c.delete("/references/c1-a2").status_code, 200)  # already gone is fine

    def test_reference_rejects_non_wav_and_bad_keys(self):
        self.assertEqual(self.c.put("/references/c1-a2", content=b"not a wav at all").status_code, 400)
        self.assertEqual(self.c.delete("/references/Bad_Key").status_code, 400)
        # an encoded slash is decoded before routing, so this never reaches the handler at all
        self.assertIn(self.c.delete("/references/..%2Fx").status_code, (400, 404))

    def test_delete_fails_loudly_when_the_peer_holding_the_clip_is_down(self):
        old_hosted, old_peer = main.HOSTED, main.PEER
        main.HOSTED, main.PEER = ["kokoro"], "http://127.0.0.1:9"  # nothing listens there
        try:
            self.assertEqual(self.c.delete("/references/c1-a3").status_code, 503)
        finally:
            main.HOSTED, main.PEER = old_hosted, old_peer


class OfflineSynthesis(unittest.TestCase):
    """A11: the real engine makes audio with the network blocked."""

    def test_kokoro_speaks_with_all_network_connections_blocked(self):
        if not main._ENGINES["kokoro"].available() or not (main.MODELS / "Kokoro-82M" / "kokoro-v1_0.pth").exists():
            missing = "Kokoro model files are not installed (run backend/voice_api/setup.sh)"
            if os.environ.get("VOICE_REQUIRE_MODELS") == "1":
                self.fail(missing)
            self.skipTest(missing)
        self.assertEqual(os.environ.get("HF_HUB_OFFLINE"), "1")

        def blocked(*a, **k):
            raise OSError("network blocked by the test")

        real_init = subprocess.Popen.__init__

        def no_pip(self_, args, *a, **k):
            # a child process would not see the socket patches, so refuse on-demand package downloads
            if "pip" in str(args):
                raise OSError("package download blocked by the test")
            real_init(self_, args, *a, **k)

        engine = main.Kokoro()  # nothing cached: the model and voice are loaded while the network is blocked
        with mock.patch.object(socket.socket, "connect", blocked), mock.patch.object(socket.socket, "connect_ex", blocked), \
                mock.patch.object(socket.socket, "sendto", blocked), mock.patch.object(socket, "getaddrinfo", blocked), \
                mock.patch.object(subprocess.Popen, "__init__", no_pip):
            with self.assertRaisesRegex(OSError, "blocked by the test"):  # the block really is in force
                socket.create_connection(("example.com", 443), timeout=1)
            audio, sr, _ = engine.speak(main.SpeakRequest(engine="kokoro", text="Sure, I can help with that.", voice="bf_emma"))
        self.assertGreater(audio.size / sr, 0.8)
        self.assertGreater(float(np.abs(audio).max()), 0.01)  # not silence


if __name__ == "__main__":
    unittest.main()
