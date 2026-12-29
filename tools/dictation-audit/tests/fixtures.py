from array import array
import hashlib
import json
from pathlib import Path
import sys
from uuid import UUID
import wave

SAMPLES = 160


def trace(capture=1, flagged=False, captured_at="2026-12-28T22:00:00Z"):
    heard = "Navi stage text."
    cleaned = "Navi output."
    return {
        "schema_version": 1, "capture_id": str(UUID(int=capture)), "history_item_id": None,
        "captured_at": captured_at, "platform": "macos", "app_version": "1", "build": "2",
        "os_version": "26", "source_app": {"name": "PRIVATE APP", "bundle_id": "private.app"},
        "engine": "parakeet", "model_version": None, "locale": "en-US",
        "audio": {"sample_rate_hz": 16000, "channels": 1, "sample_count": SAMPLES},
        "formatting": {
            "numbers": True, "lists": True, "punctuation": True, "protected_terms": ["PRIVATE TERM"],
        },
        "vocabulary": [{"id": 7, "terms": [{
            "text": "PRIVATE BOOST", "sounds_like": ["private sounds"], "learned": False,
        }]}],
        "timing": {
            "release_ms": 3, "tail_end_ms": None, "heard_ms": 7,
            "text_ready_ms": 8, "release_to_text_ms": 5, "queue_duration_ms": None,
        },
        "passes": [{
            "id": 0, "trigger": "whole", "start_sample": 0, "end_sample": SAMPLES,
            "started_ms": 1.5, "duration_ms": 5, "status": "applied",
            "cut_after_sample": None, "committed_count": 0, "vocabulary_id": 7,
            "vocabulary_result": "unchanged", "raw_asr": heard, "post_vocab": heard,
            "post_vocab_seam": [heard],
            "tokens": [{"text": "Navi", "start_sample": 1, "end_sample": 20}],
        }],
        "segments": [{
            "pass_id": 0, "sentence_index": 0, "selected_by": "whole", "post_vocab_seam": heard,
            "post_rules": cleaned, "model_candidate": "PRIVATE REJECTED CANDIDATE",
            "model_decision": "unsaid_words", "unsaid_words": ["REJECTED"],
            "post_model": cleaned, "cleanup_duration_ms": 1.5,
        }],
        "reused_pass_id": None, "raw_asr": heard, "post_vocab_seam": heard, "post_rules": cleaned,
        "post_model": cleaned, "final_output": cleaned, "flagged": flagged,
        "flag_note": "PRIVATE FLAG" if flagged else None,
    }


def write_trace(path, data):
    (path / "trace.json").write_text(json.dumps(data), encoding="utf-8")


def write_bundle(root: Path, data):
    path = root / data["capture_id"]
    path.mkdir(parents=True)
    write_trace(path, data)
    samples = array("h", (i - SAMPLES // 2 for i in range(SAMPLES)))
    if sys.byteorder != "little":
        samples.byteswap()
    with wave.open(str(path / "audio.wav"), "wb") as wav:
        wav.setparams((1, 2, 16000, SAMPLES, "NONE", "not compressed"))
        wav.writeframes(samples.tobytes())
    return path


def review_for(path):
    return {
        "capture_id": path.name,
        "audio_sha256": hashlib.sha256((path / "audio.wav").read_bytes()).hexdigest(),
        "verbatim_ref": "Navi, uh, output.", "ideal_polished": "Navi output.",
        "listened": True, "retention_consent": True, "uncertain_spans_resolved": True,
        "tags": ["ordinary"], "reference_revision": 1, "reviewer": "Local reviewer",
        "split": "held-out",
    }
