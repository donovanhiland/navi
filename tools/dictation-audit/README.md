# Dictation auditor

Navi's dictation evaluation plan calls for a standalone tool to check saved
audio and trace files, diagnose errors, and keep human-reviewed clips for
replay. This tool runs on macOS and Linux with Python 3.10 or newer and uses
only the standard library.

## Validate or score a selection

Run from this directory.

```sh
./dictation-audit --trace /absolute/path/to/bundle
./dictation-audit --flagged
./dictation-audit --last 20
./dictation-audit --last 20 --adapter fake
```

The first three commands print a JSON selection manifest and run offline.
The fake adapter also exercises scoring and reporting with synthetic answers.
For an ordinary comparison sample drawn at random, select the bundles
externally and audit them with `--trace`. Report summaries show flagged and
unflagged cases separately.

The default traces directory is
`~/Library/Application Support/Navi/DictationTraces`. Use `--traces-dir` to
read another directory. The default evaluation directory is
`~/Library/Application Support/Navi/DictationEval`. Use `--eval-dir` for a
different private location. Inference writes `Reports/<run_id>/report.jsonl`
and `summary.md` under the evaluation directory. If a selected bundle or
model response fails validation, the audit records that case as unscored and
returns a nonzero exit status.

## Remote review

Supply credentials in the process environment as `NAVI_AUDIT_AUDIO_KEY`
and `NAVI_AUDIT_TEXT_KEY`. Pick an audio-capable model that accepts WAV and
can return a text response, and a text model that can return a JSON object.
Use `--adapter openai` or `--adapter gemini` for both passes, or select them
individually.

```sh
./dictation-audit --trace /absolute/path/to/bundle \
  --audio-adapter openai --audio-model '<audio-model-id>' \
  --text-adapter gemini --text-model '<text-model-id>' \
  --allow-upload
```

The terminal prompt lists providers, models, exported fields and capture
UUIDs for this run. Type `upload` to confirm. Pass A takes the WAV and locale
and produces a verbatim reference with uncertain spans in milliseconds.
The first Pass B call produces the polished reference from the verbatim
reference and the rubric. A second, independent call receives the frozen
reference and the stage evidence and returns scores and findings.

The OpenAI adapter uses [Chat Completions audio input](https://developers.openai.com/api/docs/guides/audio-chat-completions)
and the Gemini adapter uses [GenerateContent](https://ai.google.dev/api/generate-content).

## Promote a clip for replay

Listen to the audio, correct both references, resolve each uncertain span and
confirm permission to retain the clip. Fill in a local review document.

```json
{
  "capture_id": "00000000-0000-0000-0000-000000000001",
  "audio_sha256": "<lowercase SHA-256 of the complete audio.wav>",
  "verbatim_ref": "That's, um, three options.",
  "ideal_polished": "That's three options.",
  "listened": true,
  "retention_consent": true,
  "uncertain_spans_resolved": true,
  "tags": ["ordinary"],
  "reference_revision": 1,
  "reviewer": "<reviewer name>",
  "split": "held-out"
}
```

Copy `capture_id` and `audio_sha256` from the audit report or compute the digest
from the original WAV with `shasum -a 256 /absolute/path/to/bundle/audio.wav`.
Use `development` for tuning cases and `held-out` for cases reserved for
comparison.

```sh
./dictation-audit promote --trace /absolute/path/to/bundle --review reviewed.json
```

Promotion publishes the original files and `review.json` together under
`Golden/<capture_id>/`. A byte-identical retry succeeds. A conflicting copy
is refused. Promoted clips survive rolling trace deletion.

## Tests

```sh
python3 -B -m unittest discover -s tests -v
```

The tests generate synthetic clips and stub provider requests. They require
no credentials or network access.
