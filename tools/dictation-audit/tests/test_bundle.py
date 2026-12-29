from copy import deepcopy
import json
from pathlib import Path
import struct
import tempfile
import unittest

from audit.bundle import ValidationError, load_bundle, validate_trace, validate_wav
from fixtures import SAMPLES, trace, write_bundle


class BundleTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = write_bundle(Path(temp.name), trace())

    def test_valid_wav_and_trace(self):
        bundle = load_bundle(self.path)
        self.assertEqual(bundle.trace, trace())
        self.assertEqual(len(bundle.wav), 44 + SAMPLES * 2)
        self.assertEqual(struct.unpack_from("<h", bundle.wav, 44)[0], -80)

    def test_shared_swift_trace_fixtures(self):
        fixtures = Path(__file__).resolve().parents[3] / "shared-fixtures/dictation/traces"
        for name in ("fresh-tail.json", "quiet-reuse.json"):
            with self.subTest(name=name):
                validate_trace(json.loads((fixtures / name).read_text(encoding="utf-8")))

    def test_wrong_header_fields_and_lengths(self):
        valid = (self.path / "audio.wav").read_bytes()
        changes = {
            "riff": (0, b"RIFX"), "riff size": (4, b"\xff\xff\xff\xff"),
            "wave": (8, b"MP3!"), "fmt": (12, b"JUNK"), "format size": (16, b"\x12"),
            "codec": (20, b"\x03"), "channels": (22, b"\x02"), "sample rate": (24, b"\x22"),
            "byte rate": (28, b"\x22"), "block alignment": (32, b"\x04"),
            "bit depth": (34, b"\x18"), "data chunk": (36, b"LIST"), "data size": (40, b"\x1f"),
        }
        for name, (offset, patch) in changes.items():
            with self.subTest(name=name), self.assertRaises(ValidationError):
                validate_wav(valid[:offset] + patch + valid[offset + len(patch):], SAMPLES)
        for invalid in (valid[:43], valid[:-1], valid + b"\x00\x00"):
            with self.assertRaises(ValidationError):
                validate_wav(invalid, SAMPLES)
        with self.assertRaisesRegex(ValidationError, "sample count"):
            validate_wav(valid, SAMPLES + 1)

    def test_all_schema_keys_are_required_including_nullable_keys(self):
        def objects(data):
            if isinstance(data, dict):
                yield data
                for child in data.values():
                    yield from objects(child)
            elif isinstance(data, list):
                for child in data:
                    yield from objects(child)

        data = trace()
        for node in list(objects(data)):
            for key in list(node):
                with self.subTest(key=key):
                    original = node.pop(key)
                    try:
                        with self.assertRaisesRegex(ValidationError, "missing required field"):
                            validate_trace(data)
                    finally:
                        node[key] = original

    def test_invalid_types_enums_and_references(self):
        mutations = (
            (("schema_version",), True), (("schema_version",), 2),
            (("capture_id",), "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF"),
            (("history_item_id",), ""), (("captured_at",), "2026-02-30T00:00:00Z"),
            (("captured_at",), "2026-12-28T22:00:00+01:00"), (("platform",), "linux"),
            (("audio", "channels"), True), (("audio", "sample_count"), 5.5),
            (("timing", "release_to_text_ms"), 6), (("timing", "heard_ms"), float("inf")),
            (("flagged",), 1), (("flag_note",), "😀" * 501),
            (("passes", 0, "id"), 1), (("passes", 0, "trigger"), "periodic"),
            (("passes", 0, "status"), "failed"), (("passes", 0, "status"), "stale"),
            (("passes", 0, "start_sample"), -1), (("passes", 0, "end_sample"), SAMPLES + 1),
            (("passes", 0, "end_sample"), 0), (("passes", 0, "cut_after_sample"), 15),
            (("passes", 0, "vocabulary_result"), "applied?"),
            (("passes", 0, "tokens", 0, "start_sample"), 30),
            (("passes", 0, "tokens", 0, "end_sample"), SAMPLES + 1),
            (("passes", 0, "vocabulary_id"), 8), (("segments", 0, "pass_id"), -1),
            (("segments", 0, "sentence_index"), 1), (("segments", 0, "selected_by"), "tail"),
            (("segments", 0, "model_decision"), []), (("segments", 0, "post_model"), "wrong"),
            (("reused_pass_id",), 99), (("post_rules",), "unselected text"),
            (("raw_asr",), "rolling hypotheses concatenated"),
        )
        for route, value in mutations:
            with self.subTest(route=route, value=value):
                data = trace()
                node = data
                for key in route[:-1]:
                    node = node[key]
                node[route[-1]] = value
                with self.assertRaises(ValidationError):
                    validate_trace(data)

    def test_extra_fields_ignored_and_exact_note_limit(self):
        data = trace(flagged=True)
        data["flag_note"] = "x" * 500
        data["extra"] = ["unknown"]
        data["passes"][0]["extra"] = {"ignored": True}
        data["segments"][0]["extra"] = False
        validate_trace(data)

    def test_overlapping_valid_selected_passes_require_null_raw_text(self):
        data = trace()
        first = data["passes"][0]
        first.update(trigger="timer", cut_after_sample=50, committed_count=1)
        second = dict(deepcopy(first), id=1, trigger="tail", start_sample=50,
                      cut_after_sample=None, committed_count=0, tokens=[])
        data["passes"].append(second)
        segment = data["segments"][0]
        data["segments"] = [dict(segment, selected_by="committed"),
                            dict(segment, selected_by="tail", pass_id=1)]
        for stage in ("post_vocab_seam", "post_rules", "post_model"):
            data[stage] = f"{data[stage]} {data[stage]}"
        data["raw_asr"] = None
        validate_trace(data)
        data["raw_asr"] = "Navi stage text. Navi stage text."
        with self.assertRaisesRegex(ValidationError, "nonoverlapping"):
            validate_trace(data)

    def test_failed_pass_kept_for_diagnosis(self):
        data = trace()
        data["passes"].append(dict(data["passes"][0], id=1, status="failed",
                                   raw_asr=None, post_vocab=None, post_vocab_seam=[], tokens=[]))
        validate_trace(data)

    def test_invalid_utf8_json_duplicate_fields_and_links(self):
        path = self.path / "trace.json"
        for payload in (b"\x80", b"{", b'{"schema_version":1,"schema_version":1}', b'{"x":NaN}'):
            path.write_bytes(payload)
            with self.assertRaises((UnicodeDecodeError, ValidationError)):
                load_bundle(self.path)
        path.unlink()
        external = self.path.parent / "external.json"
        external.write_text(json.dumps(trace()))
        path.symlink_to(external)
        with self.assertRaises(OSError):
            load_bundle(self.path)
        path.unlink()
        path.hardlink_to(external)
        with self.assertRaisesRegex(ValidationError, "without links"):
            load_bundle(self.path)
