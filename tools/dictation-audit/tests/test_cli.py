from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
import json
from pathlib import Path
import shutil
import stat
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from audit import cli
from audit.adapters import FakeAdapter, GeminiAdapter, OpenAIAdapter
from audit.pipeline import SCORES
from fixtures import review_for, trace, write_bundle

COMMAND = Path(__file__).resolve().parents[1] / "dictation-audit"
AUDIO_SECRET = 'synthetic-audio-key-"é"'
TEXT_SECRET = "synthetic-text-key"
REMOTE = ("--audio-adapter", "openai", "--audio-model", "audio-model",
          "--text-adapter", "gemini", "--text-model", "text-model")


class Terminal(StringIO):
    def isatty(self):
        return True


class CLITests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.root = root
        self.traces = root / "traces"
        self.eval = root / "eval"
        self.bundle = write_bundle(self.traces, trace(1, True))
        self.env = {cli.AUDIO_KEY: AUDIO_SECRET, cli.TEXT_KEY: TEXT_SECRET}
        self.defaults = ("--traces-dir", str(self.traces), "--eval-dir", str(self.eval))

    def command(self, *args):
        return subprocess.run(
            [str(COMMAND), *map(str, args), *self.defaults],
            capture_output=True, text=True, input="upload\n",
        )

    def invoke(self, *args, stdin=None):
        out, err = StringIO(), StringIO()
        with (redirect_stdout(out), redirect_stderr(err),
              patch("sys.stdin", stdin if stdin is not None else StringIO()),
              patch.dict("os.environ", self.env)):
            code = cli.main([*map(str, args), *self.defaults])
        return code, out.getvalue(), err.getvalue()

    def results(self):
        report, = (self.eval / "Reports").glob("*/report.jsonl")
        return report.parent, [json.loads(line) for line in report.read_text().splitlines()]

    def test_default_is_local_manifest_only(self):
        code, out, err = self.invoke("--trace", self.bundle)
        self.assertEqual((code, err), (0, ""))
        row, = json.loads(out)["selection"]
        self.assertEqual((row["capture_id"], row["status"]), (self.bundle.name, "valid"))
        self.assertFalse(self.eval.exists())
        self.assertEqual(set(path.name for path in self.bundle.iterdir()), {"audio.wav", "trace.json"})

    def test_flagged_and_last_order_by_utc_time_then_uuid(self):
        second = write_bundle(self.traces, trace(2, False))
        third = write_bundle(self.traces, trace(3, True, "2026-12-28T22:00:00.000000001+00:00"))
        fourth = write_bundle(self.traces, trace(4, False, "2026-12-28T22:00:00.000000000Z"))
        (self.traces / ".pending-capture").mkdir()
        for args, expected in (
            (("--flagged",), [third.name, self.bundle.name]),
            (("--last", "3"), [third.name, fourth.name, second.name]),
        ):
            result = self.command(*args)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual([row["capture_id"] for row in json.loads(result.stdout)["selection"]], expected)

    def test_selectors_are_exclusive_and_count_positive(self):
        for args in ((), ("--last", "0"), ("--trace", "relative"),
                     ("--trace", self.bundle, "--flagged"), ("--flagged", "--last", "2")):
            with self.subTest(args=args):
                self.assertNotEqual(self.command(*args).returncode, 0)

    def test_remote_requires_selection_upload_flag_and_interactive_confirmation(self):
        for args, stdin, expected in (
            (("--allow-upload",), Terminal("upload\n"), "explicit adapter"),
            (REMOTE, Terminal("upload\n"), "--allow-upload"),
            ((*REMOTE, "--allow-upload"), StringIO("upload\n"), "terminal input"),
            ((*REMOTE, "--allow-upload"), Terminal("no\n"), "confirmation declined"),
            ((*REMOTE, "--allow-upload"), Terminal(""), "confirmation declined"),
        ):
            with self.subTest(args=args):
                with patch("audit.cli.OpenAIAdapter", side_effect=AssertionError("adapter constructed")):
                    code, _, err = self.invoke("--flagged", *args, stdin=stdin)
                self.assertEqual(code, 1)
                self.assertIn(expected, err)
                self.assertFalse(self.eval.exists())

    def test_fake_reports_are_private_and_groups_are_separate(self):
        write_bundle(self.traces, trace(2))
        result = self.command("--last", "2", "--adapter", "fake")
        self.assertEqual(result.returncode, 0, result.stderr)
        run, rows = self.results()
        self.assertTrue(all(row["mock"] and row["status"] == "scored" for row in rows))
        for directory in (self.eval, run.parent, run):
            self.assertEqual(stat.S_IMODE(directory.stat().st_mode), 0o700)
        for file in run.iterdir():
            self.assertEqual(stat.S_IMODE(file.stat().st_mode), 0o600)
        summary = (run / "summary.md").read_text()
        self.assertIn("Flagged\n\n1 selected, 1 scored", summary)
        self.assertIn("Unflagged\n\n1 selected, 1 scored", summary)
        self.assertIn("Scores are synthetic", summary)

    def test_invalid_bundle_partially_fails_run(self):
        invalid = write_bundle(self.traces, trace(2))
        (invalid / "audio.wav").unlink()
        code, out, _ = self.invoke("--last", "2", "--adapter", "fake")
        self.assertEqual(code, 1)
        self.assertEqual([row["status"] for row in json.loads(out.splitlines()[0])["selection"]],
                         ["invalid", "valid"])
        _, rows = self.results()
        self.assertEqual([row["status"] for row in rows], ["unscored", "scored"])
        self.assertIsNone(rows[0]["scores"])

    def test_bulk_selectors_keep_healthy_traces_when_trace_json_is_unreadable(self):
        invalid = [write_bundle(self.traces, trace(i, True)) for i in range(2, 8)]
        malformed, missing, linked, bad_encoding, evicted, bad_schema = [
            path / "trace.json" for path in invalid
        ]
        malformed.write_text("{")
        missing.unlink()
        linked.unlink()
        linked.symlink_to(self.bundle / "trace.json")
        bad_encoding.write_bytes(b"\x80")
        bad_schema.write_text(json.dumps(dict(trace(7, True), schema_version=2)))
        other = write_bundle(self.traces, trace(8))
        paths = sorted(self.traces.iterdir())
        shutil.rmtree(evicted.parent)

        for args, healthy in ((("--last", "1"), other), (("--flagged",), self.bundle)):
            with self.subTest(args=args):
                with patch.object(Path, "iterdir", return_value=iter(paths)):
                    code, out, err = self.invoke(*args)
                self.assertEqual((code, err), (1, ""))
                rows = json.loads(out)["selection"]
                expected = {healthy.name: "valid", **{path.name: "invalid" for path in invalid}}
                self.assertEqual({row["capture_id"]: row["status"] for row in rows}, expected)
                self.assertEqual(list((self.eval / "Reports").glob("*")), [])

                with patch.object(Path, "iterdir", return_value=iter(paths)):
                    code, out, err = self.invoke(*args, "--adapter", "fake")
                self.assertEqual((code, err), (1, ""))
                self.assertEqual(json.loads(out.splitlines()[0])["selection"][0]["capture_id"], healthy.name)
                run, rows = self.results()
                self.assertEqual({row["capture_id"]: row["status"] for row in rows},
                                 {healthy.name: "scored", **{path.name: "unscored" for path in invalid}})
                for row in rows[1:]:
                    self.assertIsNone(row["flagged"])
                    self.assertTrue(row["error"])
                self.assertIn("6 unscored", (run / "summary.md").read_text())
                shutil.rmtree(run)

    def test_malformed_provider_json_yields_unscored_report(self):
        valid = '{"verbatim_ref":"Words.","uncertain_spans":[]}'
        for response in ("{bad", None, "[]", '{"verbatim_ref":12,"uncertain_spans":[]}',
                         '{"verbatim_ref":null,"uncertain_spans":[]}', '{"uncertain_spans":[]}',
                         f'```json\n```\n{valid}\n```\n```', f'Intro\n```json\n{valid}\n```'):
            with self.subTest(response=response):
                with patch.object(FakeAdapter, "transcribe", return_value=response):
                    code, _, err = self.invoke("--flagged", "--adapter", "fake")
                self.assertEqual((code, err), (1, ""))
                run, (row,) = self.results()
                self.assertEqual(row["status"], "unscored")
                self.assertIsNone(row["scores"])
                shutil.rmtree(run)

    def test_fenced_silent_reference_can_score_hallucinated_output(self):
        for fence in ("```json", "```"):
            with self.subTest(fence=fence):
                reference = f'{fence}\n{{"verbatim_ref":"","uncertain_spans":[]}}\n```'
                diagnosis = json.dumps({"scores": dict.fromkeys(SCORES, 0), "meaning_drift": True,
                                        "review_status": "needs_review", "findings": []})
                with (patch.object(FakeAdapter, "transcribe", return_value=reference),
                      patch.object(FakeAdapter, "polish", return_value='{"ideal_polished":""}') as polish,
                      patch.object(FakeAdapter, "diagnose", return_value=diagnosis) as diagnose):
                    code, _, err = self.invoke("--flagged", "--adapter", "fake")
                self.assertEqual((code, err), (0, ""))
                polish.assert_called_once_with("")
                verbatim, spans, ideal, evidence = diagnose.call_args.args
                self.assertEqual((verbatim, spans, ideal), ("", [], ""))
                self.assertEqual(evidence["final_output"], "Navi output.")
                run, (row,) = self.results()
                self.assertEqual((row["verbatim_ref"], row["ideal_polished"]), ("", ""))
                self.assertEqual(row["status"], "scored")
                self.assertTrue(row["meaning_drift"])
                self.assertNotIn("passed", row)
                shutil.rmtree(run)

    def test_empty_verbatim_still_requires_a_polished_string(self):
        reference = '{"verbatim_ref":"","uncertain_spans":[]}'
        for polished in ("{}", '{"ideal_polished":null}', '{"ideal_polished":0}'):
            with self.subTest(polished=polished):
                with (patch.object(FakeAdapter, "transcribe", return_value=reference),
                      patch.object(FakeAdapter, "polish", return_value=polished)):
                    code, _, err = self.invoke("--trace", self.bundle, "--adapter", "fake")
                self.assertEqual((code, err), (1, ""))
                run, (row,) = self.results()
                self.assertEqual(row["verbatim_ref"], "")
                self.assertEqual(row["status"], "unscored")
                self.assertIn("polish response.ideal_polished", row["error"])
                shutil.rmtree(run)

    def test_malformed_diagnosis_preserves_frozen_references_without_scores(self):
        scores = {name: 2 for name in SCORES}
        valid = {"scores": scores, "meaning_drift": False,
                 "review_status": "ready_for_review", "findings": []}
        for response in (dict(valid, scores=dict(scores, voice=True)),
                         dict(valid, scores=dict(scores, fillers=3)),
                         dict(valid, meaning_drift="false"),
                         dict(valid, review_status="human_reviewed"),
                         dict(valid, findings=[{"category": "unknown"}])):
            with self.subTest(response=response):
                with patch.object(FakeAdapter, "diagnose", return_value=json.dumps(response)):
                    code, _, _ = self.invoke("--trace", self.bundle, "--adapter", "fake")
                self.assertEqual(code, 1)
                run, (row,) = self.results()
                self.assertIsNone(row["scores"])
                self.assertEqual(row["ideal_polished"], "This is synthetic audit output.")
                shutil.rmtree(run)

    def test_changes_after_consent_are_not_uploaded(self):
        audio = self.bundle / "audio.wav"

        class ChangingTerminal(Terminal):
            def readline(self):
                wav = bytearray(audio.read_bytes())
                wav[-1] ^= 1
                audio.write_bytes(wav)
                return "upload\n"

        with patch.object(OpenAIAdapter, "post", side_effect=AssertionError("changed audio uploaded")):
            code, _, _ = self.invoke("--flagged", *REMOTE, "--allow-upload", stdin=ChangingTerminal())
        self.assertEqual(code, 1)
        _, (row,) = self.results()
        self.assertEqual(row["status"], "unscored")
        self.assertIn("changed after validation", row["error"])

    def test_provider_wire_payloads_and_reference_freeze(self):
        calls = []
        wav = (self.bundle / "audio.wav").read_bytes()
        private_fields = ("PRIVATE APP", "private.app", "PRIVATE BOOST", "PRIVATE TERM",
                          "PRIVATE FLAG", "PRIVATE REJECTED CANDIDATE", "source_app",
                          "vocabulary_id", "flag_note", "protected_terms")
        finding = {
            "stage": "raw_asr", "category": "mishearing", "pass_id": 0,
            "evidence": {"before": "Reference", "after": "Navi"}, "confidence": .9,
            "suggested_regression_test": "Check the initial phrase.",
        }

        def audio_post(adapter, url, headers, body):
            import base64
            self.assertEqual(url, "https://api.openai.com/v1/chat/completions")
            self.assertEqual(headers["Authorization"], f"Bearer {AUDIO_SECRET}")
            self.assertFalse(body["store"])
            self.assertIn("Return only a JSON object, with no Markdown fences or other text.",
                          body["messages"][0]["content"])
            text, audio = body["messages"][1]["content"]
            self.assertEqual(json.loads(text["text"]), {"locale": "en-US"})
            self.assertEqual(base64.b64decode(audio["input_audio"]["data"]), wav)
            self.assertNotIn("Navi stage text", json.dumps(body))
            calls.append("audio")
            return {"choices": [{"finish_reason": "stop", "message": {"content": json.dumps({
                "verbatim_ref": "Reference, um, spoken words.",
                "uncertain_spans": [{"start_ms": 1, "end_ms": 3, "text": "spoken"}],
            })}}]}

        def text_post(adapter, url, headers, body):
            self.assertEqual(url, "https://generativelanguage.googleapis.com/v1beta/models/text-model:generateContent")
            self.assertEqual(headers["x-goog-api-key"], TEXT_SECRET)
            user_data = json.loads(body["contents"][0]["parts"][0]["text"])
            self.assertEqual(user_data["verbatim_ref"], "Reference, um, spoken words.")
            for field in (*private_fields, self.bundle.name):
                self.assertNotIn(field, json.dumps(body))
            if calls == ["audio"]:
                self.assertEqual(set(user_data), {"verbatim_ref"})
                calls.append("polish")
                content = {"ideal_polished": "Reference spoken words."}
            else:
                self.assertEqual(calls, ["audio", "polish"])
                self.assertEqual(user_data["ideal_polished"], "Reference spoken words.")
                evidence = user_data["trace_evidence"]
                self.assertEqual(evidence["raw_asr"], "Navi stage text.")
                self.assertEqual(evidence["passes"][0]["end_sample"], 160)
                calls.append("diagnose")
                content = {
                    "scores": {key: 2 for key in SCORES}, "meaning_drift": True,
                    "review_status": "ready_for_review", "findings": [finding],
                    "ideal_polished": "Attempted rewrite",
                }
            return {"candidates": [{"finishReason": "STOP", "content": {
                "parts": [{"text": json.dumps(content)}],
            }}]}

        with (patch.object(OpenAIAdapter, "post", audio_post),
              patch.object(GeminiAdapter, "post", text_post)):
            code, out, err = self.invoke("--flagged", *REMOTE, "--allow-upload", stdin=Terminal("upload\n"))
        self.assertEqual(code, 0)
        self.assertEqual(calls, ["audio", "polish", "diagnose"])
        for phrase in ("openai", "gemini", "audio-model", "text-model", "audio.wav", self.bundle.name,
                       "vocabulary correction results"):
            self.assertIn(phrase, err)
        run, (row,) = self.results()
        self.assertEqual(row["ideal_polished"], "Reference spoken words.")
        self.assertEqual(row["review_status"], "needs_review")
        self.assertNotIn("passed", row)
        self.assertEqual(row["findings"], [finding])
        self.assert_safe(out, err, run)

    def assert_safe(self, out, err, run):
        whole = out + err + "".join(path.read_text() for path in run.iterdir())
        for key in self.env.values():
            self.assertNotIn(key, whole)
            self.assertNotIn(json.dumps(key)[1:-1], whole)

    def test_returned_credentials_are_rejected_before_report_and_other_adapter(self):
        response = json.dumps({"verbatim_ref": AUDIO_SECRET + TEXT_SECRET, "uncertain_spans": []})
        with (patch.object(OpenAIAdapter, "transcribe", return_value=response),
              patch.object(GeminiAdapter, "polish", side_effect=AssertionError("second adapter called"))):
            code, out, err = self.invoke("--flagged", *REMOTE, "--allow-upload", stdin=Terminal("upload\n"))
        self.assertEqual(code, 1)
        run, (row,) = self.results()
        self.assertEqual(row["status"], "unscored")
        self.assertIsNone(row["verbatim_ref"])
        self.assert_safe(out, err, run)

    def test_key_like_cli_argument_does_not_echo(self):
        result = self.command("--flagged", "--api-key", AUDIO_SECRET)
        self.assertNotEqual(result.returncode, 0)
        self.assertNotIn(AUDIO_SECRET, result.stderr)

    def test_overriding_eval_to_rolling_bundle_is_refused(self):
        result = subprocess.run([str(COMMAND), "--trace", str(self.bundle),
                                 "--adapter", "fake", "--eval-dir", str(self.bundle)],
                                capture_output=True, text=True)
        self.assertEqual(result.returncode, 1)
        self.assertFalse((self.bundle / "Reports").exists())

    def test_promotion_is_private_independent_and_idempotent(self):
        review = self.root / "reviewed.json"
        contents = review_for(self.bundle)
        review.write_text(json.dumps(contents))
        for _ in range(2):
            result = self.command("promote", "--trace", self.bundle, "--review", review)
            self.assertEqual(result.returncode, 0, result.stderr)
        copy = self.eval / "Golden" / self.bundle.name
        self.assertEqual(set(path.name for path in copy.iterdir()), {"trace.json", "audio.wav", "review.json"})
        for name in ("trace.json", "audio.wav"):
            self.assertEqual((copy / name).read_bytes(), (self.bundle / name).read_bytes())
        self.assertEqual(stat.S_IMODE(copy.stat().st_mode), 0o700)
        self.assertTrue(all(stat.S_IMODE(path.stat().st_mode) == 0o600 for path in copy.iterdir()))
        original = (copy / "review.json").read_bytes()
        review.write_text(json.dumps(dict(contents, reference_revision=2)))
        conflict = self.command("promote", "--trace", self.bundle, "--review", review)
        self.assertEqual(conflict.returncode, 1)
        self.assertIn("conflicting copy", conflict.stderr)
        shutil.rmtree(self.bundle)
        self.assertEqual((copy / "review.json").read_bytes(), original)
        self.assertTrue((copy / "audio.wav").is_file())

    def test_invalid_promotion_never_publishes(self):
        reviewed = self.root / "reviewed.json"
        valid = review_for(self.bundle)
        for field, value in (
            ("capture_id", trace(99)["capture_id"]), ("audio_sha256", "0" * 64),
            ("listened", False), ("retention_consent", False), ("uncertain_spans_resolved", False),
            ("split", "all"), ("reference_revision", 0), ("ideal_polished", ""), ("reviewer", ""),
        ):
            with self.subTest(field=field):
                reviewed.write_text(json.dumps(dict(valid, **{field: value})))
                result = self.command("promote", "--trace", self.bundle, "--review", reviewed)
                self.assertNotEqual(result.returncode, 0)
                self.assertEqual(list((self.eval / "Golden").iterdir()), [])

    def test_silent_promotion_requires_both_strings_and_accepts_empty_references(self):
        reviewed = self.root / "reviewed.json"
        silent = dict(review_for(self.bundle), verbatim_ref="", ideal_polished="")
        for key in ("verbatim_ref", "ideal_polished"):
            missing = silent.copy()
            del missing[key]
            for invalid in (missing, dict(silent, **{key: None}), dict(silent, **{key: 0})):
                with self.subTest(key=key, review=invalid):
                    reviewed.write_text(json.dumps(invalid))
                    code, _, err = self.invoke("promote", "--trace", self.bundle, "--review", reviewed)
                    self.assertEqual(code, 1)
                    self.assertIn(f"review.{key}", err)
        reviewed.write_text(json.dumps(silent))
        code, _, err = self.invoke("promote", "--trace", self.bundle, "--review", reviewed)
        self.assertEqual((code, err), (0, ""))
        copy = self.eval / "Golden" / self.bundle.name / "review.json"
        self.assertEqual(json.loads(copy.read_text()), silent)

    def test_interrupted_promotion_leaves_no_published_or_staging_directory(self):
        reviewed = self.root / "reviewed.json"
        reviewed.write_text(json.dumps(review_for(self.bundle)))
        with patch("audit.storage.os.fsync", side_effect=OSError("synthetic write failure")):
            code, _, _ = self.invoke("promote", "--trace", self.bundle, "--review", reviewed)
        self.assertEqual(code, 1)
        self.assertEqual(list((self.eval / "Golden").iterdir()), [])
