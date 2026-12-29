"""Selectors, local validation, explicit remote consent, and exit status."""

from __future__ import annotations

import argparse
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import sys
from uuid import uuid4

from .adapters import PROVIDERS, FakeAdapter, GeminiAdapter, OpenAIAdapter
from .bundle import (
    AuditError, decode_json, load_bundle, read_bundle_files, require,
    shape, timestamp, uuid, validate_trace,
)
from .pipeline import AUDIO_FIELDS, DIAGNOSIS_FIELDS, POLISH_FIELDS, score, unscored
from .storage import destination, json_line, promote, publish, summary

NAVI = Path.home() / "Library/Application Support/Navi"
AUDIO_KEY = "NAVI_AUDIT_AUDIO_KEY"
TEXT_KEY = "NAVI_AUDIT_TEXT_KEY"
MODEL_ID = re.compile(r"[A-Za-z0-9][A-Za-z0-9._:-]{0,199}")


class Parser(argparse.ArgumentParser):
    def error(self, message):
        # argparse interpolates arbitrary arguments (which might include secrets).
        super().error("invalid or missing arguments. See --help.")


def parse(argv):
    if argv and argv[0] == "promote":
        parser = Parser(prog="dictation-audit promote", allow_abbrev=False,
                        description="Copy a human-reviewed trace to the private golden corpus.")
        parser.add_argument("--trace", type=Path, required=True)
        parser.add_argument("--review", type=Path, required=True)
        args = argv[1:]
    else:
        parser = Parser(prog="dictation-audit", allow_abbrev=False,
                        description="Validate dictation traces locally or run an explicit audit.")
        selectors = parser.add_mutually_exclusive_group(required=True)
        selectors.add_argument("--trace", type=Path, help="absolute path to a trace bundle")
        selectors.add_argument("--flagged", action="store_true")
        selectors.add_argument("--last", type=int, metavar="N", help="select the newest N traces")
        parser.add_argument("--adapter", choices=PROVIDERS, help="use one adapter for both passes")
        parser.add_argument("--audio-adapter", choices=PROVIDERS)
        parser.add_argument("--text-adapter", choices=PROVIDERS)
        parser.add_argument("--audio-model", help="explicit model ID for a remote audio adapter")
        parser.add_argument("--text-model", help="explicit model ID for a remote text adapter")
        parser.add_argument("--allow-upload", action="store_true", help="enable the interactive upload prompt")
        args = argv
    parser.add_argument("--traces-dir", type=Path, default=NAVI / "DictationTraces")
    parser.add_argument("--eval-dir", type=Path, default=NAVI / "DictationEval")
    return parser.parse_args(args)


@dataclass(frozen=True)
class Selection:
    path: Path
    capture_id: str
    captured_at: str | None
    flagged: bool | None
    error: str | None = None


def read_selection(path, *, validate_schema=False):
    trace, _ = read_bundle_files(path, with_audio=False)
    data = decode_json(trace.decode("utf-8"), "trace.json")
    if validate_schema:
        validate_trace(data)
    else:
        shape(data, {"capture_id": uuid, "captured_at": str, "flagged": bool}, "trace")
        timestamp(data["captured_at"])
    return Selection(path, data["capture_id"], data["captured_at"], data["flagged"])


def select(args):
    if args.trace is not None:
        require(args.trace.is_absolute(), "--trace", "expected an absolute bundle path")
        return [read_selection(args.trace)]
    if args.last is not None:
        require(args.last > 0, "--last", "expected a positive count")
    root = args.traces_dir.expanduser()
    if not root.exists() and not root.is_symlink():
        return []
    require(root.is_dir() and not root.is_symlink(), "traces directory", "expected a directory without links")
    entries = []
    invalid = []
    for path in sorted(root.iterdir()):
        if not uuid(path.name):
            continue
        try:
            entry = read_selection(path, validate_schema=True)
            require(entry.capture_id == path.name, "trace.capture_id", "does not match directory UUID")
        except (AuditError, OSError, UnicodeError) as exc:
            error = str(exc) if isinstance(exc, AuditError) else "trace.json could not be read"
            invalid.append(Selection(path, path.name, None, None, error))
        else:
            if not args.flagged or entry.flagged:
                entries.append(entry)
    entries.sort(key=lambda entry: (timestamp(entry.captured_at), entry.capture_id), reverse=True)
    return entries[:args.last] + invalid


@dataclass(frozen=True)
class Model:
    provider: str
    model_id: str
    key_name: str

    @property
    def remote(self):
        return self.provider != "fake"

    def adapter(self, credentials):
        if not self.remote:
            return FakeAdapter()
        adapters = {"openai": OpenAIAdapter, "gemini": GeminiAdapter}
        return adapters[self.provider](self.model_id, credentials[self.key_name])


def models(args):
    if args.adapter:
        require(not args.audio_adapter and not args.text_adapter, "adapters",
                "use --adapter or choose audio and text adapters separately")
    audio = args.audio_adapter or args.adapter
    text = args.text_adapter or args.adapter
    if not audio and not text:
        require(not (args.audio_model or args.text_model or args.allow_upload), "adapters",
                "explicit adapter choices are required for inference")
        return ()
    require(audio and text, "adapters", "choose both audio and text adapters")
    choices = []
    for provider, model_id, key in (
        (audio, args.audio_model, AUDIO_KEY), (text, args.text_model, TEXT_KEY),
    ):
        if provider == "fake":
            require(model_id is None, "model selection", "the fake adapter has a fixed model ID")
            model_id = FakeAdapter.model_id
        else:
            require(model_id is not None and MODEL_ID.fullmatch(model_id) is not None,
                    "model selection", "each remote adapter requires a valid explicit model ID")
            if provider == "gemini":
                require(":" not in model_id, "model selection", "invalid Gemini model ID")
        choices.append(Model(provider, model_id, key))
    if any(choice.remote for choice in choices):
        require(args.allow_upload, "upload", "--allow-upload is required for remote inference")
    else:
        require(not args.allow_upload, "upload", "--allow-upload requires a remote adapter")
    return tuple(choices)


def consent(choices, entries, credentials, redact):
    remote = [choice for choice in choices if choice.remote]
    if not remote or not entries:
        return
    require(sys.stdin.isatty(), "upload", "interactive confirmation requires terminal input")
    for choice in remote:
        require(credentials[choice.key_name], "upload", f"set {choice.key_name} before running")
    audio, text = choices
    print("Confirm this run's remote export:", file=sys.stderr)
    if audio.remote:
        print(redact(f"  Pass A: {audio.provider} / {audio.model_id}. Sends {AUDIO_FIELDS}."), file=sys.stderr)
    if text.remote:
        print(redact(f"  Pass B: {text.provider} / {text.model_id}. Sends {POLISH_FIELDS}, "
                     f"then {DIAGNOSIS_FIELDS}."), file=sys.stderr)
    print(redact("  Capture UUIDs: " + ", ".join(entry.capture_id for entry in entries)), file=sys.stderr)
    print("Type upload to confirm: ", end="", file=sys.stderr, flush=True)
    require(sys.stdin.readline().strip() == "upload", "upload", "confirmation declined")


def run_audit(args, credentials, check_secrets, redact):
    choices = models(args)
    check_secrets([choice.model_id for choice in choices])
    entries = select(args)
    manifest = []
    for entry in entries:
        row = {
            "capture_id": entry.capture_id, "captured_at": entry.captured_at,
            "flagged": entry.flagged, "path": str(entry.path), "status": "valid",
        }
        if entry.error is not None:
            manifest.append(dict(row, status="invalid", error=entry.error))
            continue
        try:
            bundle = load_bundle(entry.path)
            require(all(row[key] == bundle.trace[key] for key in ("capture_id", "captured_at", "flagged")),
                    "bundle", "trace changed during selection")
            if choices:
                # Remember the validated snapshot without retaining all audio in memory.
                row["trace_sha256"] = hashlib.sha256(bundle.trace_bytes).hexdigest()
                row["audio_sha256"] = hashlib.sha256(bundle.wav).hexdigest()
        except AuditError as exc:
            row.update(status="invalid", error=str(exc))
        except (OSError, UnicodeError):
            row.update(status="invalid", error="bundle could not be read as v1")
        manifest.append(row)

    print(redact(json_line({"selection": manifest})), end="", flush=True)
    if not choices or not entries:
        return int(any(row["status"] == "invalid" for row in manifest))
    eligible = [entry for entry, row in zip(entries, manifest) if row["status"] == "valid"]
    consent(choices, eligible, credentials, redact)
    reports = destination(args.eval_dir.expanduser(), "Reports", args.traces_dir.expanduser(),
                          [entry.path for entry in entries if entry.error is None])
    mock = any(not choice.remote for choice in choices)
    audio, text = (choice.adapter(credentials) for choice in choices) if eligible else choices
    results = []
    for entry, row in zip(entries, manifest):
        result = unscored(entry.capture_id, entry.flagged, audio, text, mock)
        if row["status"] == "invalid":
            result["error"] = row["error"]
        else:
            try:
                bundle = load_bundle(entry.path)
                require(hashlib.sha256(bundle.trace_bytes).hexdigest() == row["trace_sha256"]
                        and hashlib.sha256(bundle.wav).hexdigest() == row["audio_sha256"],
                        "bundle", "changed after validation")
                score(bundle, audio, text, result, check_secrets)
            except AuditError as exc:
                result["error"] = str(exc)
            except (OSError, UnicodeError):
                result["error"] = "could not read the bundle or model output"
        results.append(result)
    run_id = str(uuid4())
    report = publish(reports, run_id, {
        "report.jsonl": "".join(redact(json_line(row)) for row in results).encode("utf-8"),
        "summary.md": redact(summary(results)).encode("utf-8"),
    })
    print(redact(f"Report: {report}"))
    return int(any(result["status"] == "unscored" for result in results))


def main(argv=None):
    args = parse(sys.argv[1:] if argv is None else argv)
    credentials = {name: os.environ.get(name, "") for name in (AUDIO_KEY, TEXT_KEY)}
    secrets = sorted({value for value in credentials.values() if value}, key=len, reverse=True)

    def redact(text):
        for secret in secrets:
            text = text.replace(secret, "[redacted]")
            text = text.replace(json.dumps(secret)[1:-1], "[redacted]")
        return text

    def check_secrets(value):
        if type(value) is str:
            require(not any(secret in value for secret in secrets), "input", "contains a credential")
        elif type(value) is dict:
            for key, item in value.items():
                check_secrets(key)
                check_secrets(item)
        elif type(value) is list:
            for item in value:
                check_secrets(item)
        return value

    try:
        if hasattr(args, "review"):
            require(args.trace.is_absolute(), "--trace", "expected an absolute bundle path")
            bundle = load_bundle(args.trace)
            golden = destination(args.eval_dir.expanduser(), "Golden", args.traces_dir.expanduser(), [args.trace])
            target = promote(bundle, args.review, golden, check_secrets)
            print(redact(f"Promoted: {target}"))
            return 0
        return run_audit(args, credentials, check_secrets, redact)
    except AuditError as exc:
        print(redact(f"dictation-audit: {exc}"), file=sys.stderr)
        return 1
    except (OSError, UnicodeError, RuntimeError):
        print("dictation-audit: could not read input or write evaluation output", file=sys.stderr)
        return 1
    except KeyboardInterrupt:
        print("\ndictation-audit: cancelled", file=sys.stderr)
        return 130
