"""Private report publication and golden promotion."""

from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import tempfile

from .bundle import AuditError, MAX_JSON, decode_json, read_file, require, shape, strings, uuid
from .pipeline import SCORES, nonblank, polished_reference, reference_text


def json_line(value):
    return json.dumps(value, ensure_ascii=True, allow_nan=False) + "\n"


def private_directory(path):
    path.mkdir(mode=0o700, parents=True, exist_ok=True)
    info = path.lstat()
    require(stat.S_ISDIR(info.st_mode) and info.st_uid == os.getuid(),
            "evaluation directory", "expected an owner-controlled directory without links")
    require(info.st_mode & 0o077 == 0, "evaluation directory", "expected owner-only permissions")


def destination(eval_root, name, traces_dir, bundles):
    path = eval_root / name
    resolved = path.resolve()
    ancestors = (*resolved.parents, resolved)
    rolling = (traces_dir.resolve(), *(bundle.resolve() for bundle in bundles))
    require(not any(folder in ancestors for folder in rolling), "evaluation directory",
            "choose a directory outside rolling traces")
    require(not any((folder / "trace.json").exists() and (folder / "audio.wav").exists()
                    for folder in ancestors), "evaluation directory",
            "choose a directory outside capture bundles")
    if name == "Golden":
        require(not any((folder / ".git").exists() for folder in ancestors),
                "golden directory", "choose a directory outside Git")
    if not eval_root.exists():
        private_directory(eval_root)
    require(not eval_root.is_symlink(), "evaluation directory", "symbolic links are refused")
    private_directory(path)
    return path


def publish(parent, name, files, *, allow_identical=False):
    """Make every file visible in one rename, after all writes succeed."""
    target = parent / name
    with tempfile.TemporaryDirectory(prefix=".pending-", dir=parent) as temporary:
        stage = Path(temporary) / "bundle"
        stage.mkdir(mode=0o700)
        for filename, data in files.items():
            fd = os.open(stage / filename, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
            with os.fdopen(fd, "wb") as output:
                output.write(data)
                output.flush()
                os.fsync(output.fileno())
        if not os.path.lexists(target):
            try:
                stage.rename(target)
                return target
            except OSError:
                if not os.path.lexists(target):
                    raise
        if allow_identical and identical(target, files):
            return target
        raise AuditError("destination already contains a conflicting copy")


def identical(target, files):
    try:
        fd = os.open(target, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            return (set(os.listdir(fd)) == set(files)
                    and all(read_file(name, len(data), fd) == data for name, data in files.items()))
        finally:
            os.close(fd)
    except (OSError, AuditError):
        return False


def promote(bundle, review_path, golden, check_secrets):
    review_bytes = read_file(review_path, MAX_JSON)
    review = decode_json(review_bytes.decode("utf-8"), "review.json")
    shape(review, {
        "capture_id": uuid, "audio_sha256": str, "verbatim_ref": reference_text,
        "listened": bool, "retention_consent": bool,
        "uncertain_spans_resolved": bool, "tags": strings, "reference_revision": int,
        "reviewer": nonblank, "split": lambda item: item in ("development", "held-out"),
    }, "review")
    polished_reference(review, review["verbatim_ref"], "review")
    require(review["capture_id"] == bundle.trace["capture_id"], "review.capture_id", "does not match capture")
    require(re.fullmatch(r"[a-f0-9]{64}", review["audio_sha256"]) is not None and
            review["audio_sha256"] == hashlib.sha256(bundle.wav).hexdigest(),
            "review.audio_sha256", "does not match audio.wav")
    require(review["listened"], "review.listened", "human listening and corrected references are required")
    require(review["retention_consent"], "review.retention_consent", "human retention permission is required")
    require(review["uncertain_spans_resolved"], "review.uncertain_spans_resolved", "resolve uncertain spans first")
    require(review["reference_revision"] > 0, "review.reference_revision", "expected a positive revision")
    check_secrets(review)
    check_secrets(bundle.trace)
    return publish(golden, review["capture_id"], {
        "trace.json": bundle.trace_bytes, "audio.wav": bundle.wav, "review.json": review_bytes,
    }, allow_identical=True)


def summary(results):
    scored = [row for row in results if row["status"] == "scored"]
    unscored = len(results) - len(scored)
    lines = ["# Dictation audit", ""]
    if any(row["mock"] for row in results):
        lines += ["Dry run with a fake adapter. Scores are synthetic.", ""]
    lines += [
        f"{len(results)} selected, {len(scored)} scored, {unscored} unscored.",
        f"{sum(row['meaning_drift'] for row in scored)} cases with possible meaning drift.", "",
        "## Scores by selection group", "",
    ]
    for flag, title in ((True, "Flagged"), (False, "Unflagged")):
        group = [row for row in results if row["flagged"] is flag]
        scores = [row for row in group if row["status"] == "scored"]
        lines += [f"### {title}", "", f"{len(group)} selected, {len(scores)} scored."]
        if scores:
            lines.extend(f"- {name.replace('_', ' ').capitalize()} "
                         f"{sum(row['scores'][name] for row in scores) / len(scores):.2f}/2"
                         for name in SCORES)
        lines.append("")
    lines += ["## Failure clusters", ""]
    for flag, title in ((True, "Flagged"), (False, "Unflagged")):
        categories = Counter((finding["stage"], finding["category"])
                             for row in scored if row["flagged"] is flag
                             for finding in row["findings"])
        failures = sum(row["status"] == "unscored" for row in results if row["flagged"] is flag)
        lines += [f"### {title}", "", f"{failures} unscored."]
        lines.extend(f"- {stage} / {category} ({count})"
                     for (stage, category), count in sorted(categories.items()))
        lines.append("")
    lines += ["## Cases needing review", ""]
    for row in results:
        if row["review_status"] == "needs_review":
            group = {True: "flagged", False: "unflagged", None: "flag unknown"}[row["flagged"]]
            lines.append(f"- {row['capture_id']} ({group}, {row['status']})")
    return "\n".join(lines) + "\n"
