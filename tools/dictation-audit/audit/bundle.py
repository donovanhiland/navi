"""Read and validate the exact on-disk trace format."""

from dataclasses import dataclass
from datetime import datetime
from itertools import groupby
import json
import math
import os
from pathlib import Path
import re
import stat
import struct


class AuditError(ValueError):
    """An error safe to report without including input values."""


class ValidationError(AuditError):
    pass


MAX_JSON = 2 * 1024 * 1024
MAX_BUNDLE = 32 * 1024 * 1024
UUID = re.compile(r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")
UTC_RFC3339 = re.compile(
    r"([0-9]{4}-[0-9]{2}-[0-9]{2})[Tt]([0-9]{2}:[0-9]{2}:[0-9]{2})"
    r"(?:\.([0-9]+))?(?:[Zz]|\+00:00)"
)
WAV = struct.Struct("<4sI4s4sIHHIIHH4sI")
DECISIONS = frozenset("""
    empty_input rules_only unavailable timeout error empty_candidate
    length_ratio unsaid_words accepted unsupported
""".split())


def require(condition, location, detail):
    if not condition:
        raise ValidationError(f"{location}: {detail}")


def number(value):
    return type(value) is int or (type(value) is float and math.isfinite(value))


def shape(value, fields, location):
    """Require named fields and check exact types (bool is distinct from int)."""
    require(type(value) is dict, location, "expected an object")
    for field, check in fields.items():
        path = f"{location}.{field}"
        require(field in value, path, "missing required field")
        item = value[field]
        if isinstance(check, type):
            valid = type(item) is check
        elif isinstance(check, tuple):
            valid = type(item) in check
        else:
            valid = check(item)
        require(valid, path, "invalid value")


def strings(value):
    return type(value) is list and all(type(item) is str for item in value)


def uuid(value):
    return type(value) is str and UUID.fullmatch(value) is not None


def timestamp(value):
    match = UTC_RFC3339.fullmatch(value) if type(value) is str else None
    require(match is not None, "trace.captured_at", "expected a UTC RFC3339 timestamp")
    date, time, fraction = match.groups()
    try:
        instant = datetime.fromisoformat(f"{date}T{time}")
    except ValueError:
        raise ValidationError("trace.captured_at: invalid date or time") from None
    # Compare whole seconds, then decimal digits without losing sub-microsecond precision.
    return instant, (fraction or "").rstrip("0")


def decode_json(data, label, *, allow_fence=False):
    def pairs(items):
        result = {}
        for key, value in items:
            require(key not in result, label, "duplicate JSON key")
            result[key] = value
        return result

    def invalid_constant(_):
        raise ValidationError(f"{label}: invalid JSON number")

    try:
        if allow_fence and isinstance(data, str):
            fence = re.fullmatch(r"```(?:json)?[ \t]*\r?\n(.*)\r?\n```",
                                 data.strip(), flags=re.DOTALL | re.IGNORECASE)
            if fence:
                data = fence[1]
        return json.loads(data, object_pairs_hook=pairs, parse_constant=invalid_constant)
    except (TypeError, ValueError, RecursionError) as error:
        if isinstance(error, ValidationError):
            raise
        raise ValidationError(f"{label}: invalid JSON") from None


def read_file(path, limit, directory_fd=None):
    flags = os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK
    with os.fdopen(os.open(path, flags, dir_fd=directory_fd), "rb") as source:
        info = os.fstat(source.fileno())
        require(stat.S_ISREG(info.st_mode) and info.st_nlink == 1, "input", "expected a regular file without links")
        require(info.st_size <= limit, "input", "file exceeds size limit")
        data = source.read(limit + 1)
        require(len(data) <= limit, "input", "file exceeds size limit")
        return data


def read_bundle_files(path, *, with_audio):
    fd = os.open(path, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    try:
        trace = read_file("trace.json", MAX_JSON, fd)
        if not with_audio:
            return trace, None
        files = set(os.listdir(fd))
        require(files == {"trace.json", "audio.wav"}, "bundle", "expected only trace.json and audio.wav")
        return trace, read_file("audio.wav", MAX_BUNDLE - len(trace), fd)
    finally:
        os.close(fd)


def validate_wav(wav, sample_count):
    require(len(wav) >= WAV.size, "audio.wav", "missing canonical 44-byte WAV header")
    fields = WAV.unpack_from(wav)
    data_bytes = len(wav) - WAV.size
    expected = (b"RIFF", len(wav) - 8, b"WAVE", b"fmt ", 16, 1, 1,
                16000, 32000, 2, 16, b"data", data_bytes)
    require(fields == expected, "audio.wav", "expected canonical mono 16 kHz PCM16 RIFF/WAVE")
    require(data_bytes == sample_count * 2, "audio.wav", "sample count does not match trace")


NULL_INT = (int, type(None))
NULL_STR = (str, type(None))


def validate_trace(trace):
    shape(trace, {"schema_version": int}, "trace")
    require(trace["schema_version"] == 1, "trace.schema_version", "unsupported major version")
    shape(trace, {
        "capture_id": uuid, "history_item_id": lambda item: item is None or uuid(item),
        "captured_at": str, "platform": lambda item: item in ("macos", "windows", "ios"),
        "app_version": str, "build": str, "os_version": str, "source_app": dict,
        "engine": str, "model_version": NULL_STR, "locale": NULL_STR, "audio": dict,
        "formatting": dict, "vocabulary": list, "timing": dict, "passes": list,
        "segments": list, "reused_pass_id": NULL_INT, "raw_asr": NULL_STR,
        "post_vocab_seam": str, "post_rules": str, "post_model": str,
        "final_output": str, "flagged": bool, "flag_note": NULL_STR,
    }, "trace")
    timestamp(trace["captured_at"])
    shape(trace["source_app"], {"name": NULL_STR, "bundle_id": NULL_STR}, "source_app")
    audio = trace["audio"]
    shape(audio, {"sample_rate_hz": int, "channels": int, "sample_count": int}, "audio")
    require(audio["sample_rate_hz"] == 16000 and audio["channels"] == 1
            and audio["sample_count"] > 0, "audio", "invalid audio metadata")
    shape(trace["formatting"], {
        "numbers": bool, "lists": bool, "punctuation": bool, "protected_terms": strings,
    }, "formatting")
    optional_number = lambda value: value is None or number(value)
    timing = trace["timing"]
    shape(timing, {
        "release_ms": number, "tail_end_ms": optional_number, "heard_ms": optional_number,
        "text_ready_ms": number, "release_to_text_ms": number, "queue_duration_ms": optional_number,
    }, "timing")
    require(all(timing[key] is None or 0 <= timing[key] <= 1e308 for key in (
        "release_ms", "tail_end_ms", "heard_ms", "text_ready_ms",
        "release_to_text_ms", "queue_duration_ms",
    )), "timing", "invalid elapsed time")
    elapsed = timing["text_ready_ms"] - timing["release_ms"]
    require(elapsed >= 0 and abs(elapsed - timing["release_to_text_ms"]) < 0.001,
            "timing.release_to_text_ms", "must equal text_ready_ms minus release_ms")
    note = trace["flag_note"]
    require(note is None or len(note) <= 500, "trace.flag_note", "exceeds 500 characters")

    snapshots = set()
    for index, snapshot in enumerate(trace["vocabulary"]):
        loc = f"vocabulary[{index}]"
        shape(snapshot, {"id": int, "terms": list}, loc)
        require(snapshot["id"] >= 0 and snapshot["id"] not in snapshots, loc, "invalid or duplicate vocabulary ID")
        snapshots.add(snapshot["id"])
        for term_index, term in enumerate(snapshot["terms"]):
            shape(term, {"text": str, "sounds_like": strings, "learned": bool},
                  f"{loc}.terms[{term_index}]")

    passes = trace["passes"]
    require(0 < len(passes) <= 512, "passes", "expected 1 to 512 passes")
    for index, entry in enumerate(passes):
        validate_pass(entry, index, audio["sample_count"], snapshots)
    reused_id = trace["reused_pass_id"]
    require(reused_id is None or (0 <= reused_id < len(passes)
                                 and passes[reused_id]["status"] == "applied"
                                 and passes[reused_id]["trigger"] in ("timer", "quiet")),
            "trace.reused_pass_id", "expected an applied pass reference")

    require(trace["segments"] and trace["final_output"], "trace", "expected selected segments and history text")
    for index, segment in enumerate(trace["segments"]):
        loc = f"segments[{index}]"
        shape(segment, {
            "pass_id": int, "sentence_index": int,
            "selected_by": lambda item: item in ("committed", "reused", "tail", "whole"),
            "post_vocab_seam": str, "post_rules": str, "model_candidate": NULL_STR,
            "model_decision": lambda item: type(item) is str and item in DECISIONS,
            "unsaid_words": strings, "post_model": str, "cleanup_duration_ms": optional_number,
        }, loc)
        pass_id = segment["pass_id"]
        sentence_index = segment["sentence_index"]
        require(0 <= pass_id < len(passes), loc, "unknown pass ID")
        entry = passes[pass_id]
        require(entry["status"] == "applied", loc, "selected pass did not apply")
        sentences = entry["post_vocab_seam"]
        require(0 <= sentence_index < len(sentences), loc, "unknown sentence index")
        require(segment["post_vocab_seam"] == sentences[sentence_index], loc, "sentence text differs from pass")
        selected_by = segment["selected_by"]
        if selected_by == "reused":
            require(pass_id == reused_id and sentence_index >= entry["committed_count"],
                    loc, "invalid reused sentence reference")
        elif selected_by == "committed":
            require(sentence_index < entry["committed_count"], loc, "sentence was not committed")
        else:
            require(entry["trigger"] == selected_by, loc, "selection and pass triggers differ")
        if segment["model_decision"] != "accepted":
            require(segment["post_model"] == segment["post_rules"], loc, "rejected or skipped model changed rules text")
        duration = segment["cleanup_duration_ms"]
        require(duration is None or duration >= 0, loc, "invalid cleanup duration")


    for stage in ("post_vocab_seam", "post_rules", "post_model"):
        require(trace[stage] == join_sentences(segment[stage] for segment in trace["segments"]),
                f"trace.{stage}", "does not match joined selected sentences")
    require(trace["raw_asr"] == selected_raw(passes, trace["segments"]),
            "trace.raw_asr", "does not match complete, nonoverlapping selected passes")


def join_sentences(sentences):
    parts = []
    for sentence in filter(None, sentences):
        if parts and not parts[-1].endswith("\n"):
            parts.append(" ")
        parts.append(sentence)
    return "".join(parts)


def selected_raw(passes, segments):
    end_sample = 0
    raw = []
    for pass_id, group in groupby(segments, key=lambda segment: segment["pass_id"]):
        entry = passes[pass_id]
        indexes = [segment["sentence_index"] for segment in group]
        if (entry["raw_asr"] is None or entry["start_sample"] < end_sample
                or indexes != list(range(len(entry["post_vocab_seam"])))):
            return None
        raw.append(entry["raw_asr"])
        end_sample = entry["end_sample"]
    return raw[0] if len(raw) == 1 else join_sentences(raw)


def validate_pass(entry, index, sample_count, snapshots):
    loc = f"passes[{index}]"
    shape(entry, {
        "id": int, "trigger": lambda item: item in ("timer", "quiet", "tail", "whole"),
        "start_sample": int, "end_sample": int, "started_ms": number, "duration_ms": number,
        "status": lambda item: item in ("applied", "stale", "failed"),
        "cut_after_sample": NULL_INT, "committed_count": int, "vocabulary_id": NULL_INT,
        "vocabulary_result": lambda item: item in ("applied", "unchanged", "skipped", "error"),
        "raw_asr": NULL_STR, "post_vocab": NULL_STR, "post_vocab_seam": strings, "tokens": list,
    }, loc)
    require(entry["id"] == index, loc, "pass IDs must increase from zero")
    start, end = entry["start_sample"], entry["end_sample"]
    require(0 <= start < end <= sample_count, loc, "sample range is outside audio")
    require(entry["started_ms"] >= 0 and entry["duration_ms"] >= 0, loc, "invalid pass timing")
    require(entry["vocabulary_id"] is None or entry["vocabulary_id"] in snapshots,
            loc, "unknown vocabulary ID")
    count = entry["committed_count"]
    cut = entry["cut_after_sample"]
    require(0 <= count <= len(entry["post_vocab_seam"]), loc, "invalid committed count")
    require((cut is None and count == 0) or (cut is not None and count > 0 and start < cut < end),
            loc, "invalid cut boundary")
    if entry["status"] == "failed":
        require(entry["raw_asr"] is None and entry["post_vocab"] is None
                and not entry["post_vocab_seam"] and not entry["tokens"],
                loc, "failed passes must have null text and empty arrays")
    for token_index, token in enumerate(entry["tokens"]):
        token_loc = f"{loc}.tokens[{token_index}]"
        shape(token, {"text": str, "start_sample": int, "end_sample": int}, token_loc)
        require(start <= token["start_sample"] <= token["end_sample"] <= end,
                token_loc, "sample range is outside pass")


@dataclass(frozen=True)
class Bundle:
    trace: dict
    trace_bytes: bytes
    wav: bytes


def load_bundle(path: Path):
    trace_bytes, wav = read_bundle_files(path, with_audio=True)
    trace = decode_json(trace_bytes.decode("utf-8"), "trace.json")
    validate_trace(trace)
    validate_wav(wav, trace["audio"]["sample_count"])
    return Bundle(trace, trace_bytes, wav)
