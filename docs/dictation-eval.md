# Dictation quality and evaluation

Donovan and Kevin need to find out why a real dictation went wrong and whether
a fix helps on the same audio. Donovan's example below suggests several causes.
Save the audio and the actual decisions for each opt-in dictation, then replay
confirmed cases before changing how Navi writes. This is a proposed design.
Milestone 1 ends with local recording, inspection and flagging on macOS.

## What good sounds like

**Actual Navi output**

> Yeah, for sure. I think it’d be good for us to talk about really like what are the root problems here that we’re trying to solve? Solve. Is it just deciding between juniors? Deciding between anybody on the bench. Because if it’s deciding between anyone on the bench, then technically this process needs to start while they’re on projects. Right? Right? Because people could come off projects and then the internal project EM won’t know much about them. So how do we make choices? Ultimately it probably boils down to do we have good people? And how do we know? How do we assess them? And how do we make it easy to find people for spots we have.

**Donovan's expected output**

> Yeah, for sure. I think it’d be good for us to talk about really what are the root problems here that we’re trying to solve? Is it just deciding between juniors? Deciding between anybody on the bench. Because if it’s deciding between anyone on the bench, then technically this process needs to start while they’re on projects. Right? Because people could come off projects and then the internal project EM won’t know much about them. So how do they help us? Ultimately it probably boils down to do we have good people? And how do we know? How do we assess them? And how do we make it easier to find people for spots we have.

Score each dimension 2 for clean, 1 for a local repair, 0 for a serious or
repeated error. A change of meaning fails the case regardless of other scores.

| Dimension | What earns 2 |
|---|---|
| Hearing and meaning | Keep who did what, questions, negation, names, quantities and comparisons. “How do they help us?” and “easier” matter. |
| Voice | Keep “Yeah, for sure”, contractions, fragments and the speaker's sequence of questions. No rewrite into business prose. |
| Repetition | Remove the extra “Solve.” and second “Right?” here. Keep deliberate emphasis. |
| Fillers | Drop the hesitation in “really like what” here. Keep “really like” in “I really like it”. |
| Readability | Preserve sentence boundaries and apply requested punctuation, lists and numbers without changing words. |

The expected text is a polish target, not a verbatim transcript. Without audio,
the cause is unknown. If “Right?” occurs once in audio, compare overlapping
recognition passes and the sentences actually kept. If spoken twice, consider
stutter cleanup. If the recognizer heard “choices”, polishing cannot safely
guess “help us”. Never teach a global replacement from this example.

## Local capture contract

- Add `dictation.saveTraces` to `UserDefaults.standard`, absent means false.
  On a fresh install allocate no recorder, start no writer, scan no folders
  and write no trace or audio. Existing text history stays unchanged. No
  telemetry, sync, automatic audit, diagnostic text logs or app network calls
  for this feature. Leave `docs/privacy.md` alone.
- Use `~/Library/Application Support/Navi/DictationTraces/<capture_id>/`.
  Navi Dev uses `~/Library/Application Support/Navi Dev/DictationTraces/`.
  Pass that folder as `--traces-dir` when auditing development captures.
  Each directory contains only `audio.wav` and `trace.json`. Create on first
  save with owner-only access (directories 0700, files 0600), exclude from
  backup, refuse links. Plain local files are readable by the account owner.
  The toggle must disclose audio, text, app identity and vocabulary, including
  learned words. Never collect window titles, focused text or clipboard contents.
- Keep at most **200 unflagged / 512 MiB** and **50 flagged / 256 MiB**.
  Both limits apply per group. Count both files. Sort by capture time then
  UUID. Before inserting, evict oldest unflagged until the new bundle fits.
  Never evict a flag for a recording. At the flagged cap refuse the new flag,
  keep it unflagged and offer to unflag an older case. No silent loss.
- Limit one bundle to 32 MiB including at most 2 MiB JSON. Drop the entire
  trace on overflow. Bound in-memory work too (two pending saves, 64 MiB
  retained input audio per capture, 512 passes, stop collecting on overflow).
  Never truncate speech or delay dictation. Show a nonblocking local save
  failure in Settings. Reserve room for one staging bundle and one JSON rewrite.
- One serial writer owns scans, saves, atomic flag edits, eviction and deletion.
  Write to a hidden sibling temporary directory, validate, then rename. On
  enabled startup remove abandoned staging files, rebuild the index from
  complete v1 bundles and enforce caps. Count unreadable/unknown bundles
  against total space, report them and stop saving if space cannot be reclaimed.
  Never delete unknown files automatically.
- Turning off stops collection immediately and leaves completed files available
  for reveal or deletion. Clear All Dictation Traces confirms deletion including
  flags. Both actions invalidate pending and active recorders with a generation
  token. Serialize publication with invalidation, discard stale writes and
  acknowledge clear only after deletion. Re-enabling starts with the next press.
  History deletion and trace deletion are independent. Clear never touches
  history, promoted cases or audit reports. Say so in the confirmation.

## Where to record on macOS

Paths below are relative to `Packages/NaviDictation/Sources/NaviDictation/`
unless a repository path is given. A trace is one press through its release
tail. A pass is one recognition attempt over a range of that recording.
A segment is one sentence selected for final cleanup.

1. In `DictationFeature.swift`, create an optional per-session
   `DictationTraceRecorder` in `begin()` before the detached transcription.
   Reuse `Session.id` as `capture_id`. Pass it explicitly into the detached
   task and keep it on `Session`. Use the existing source app and formatting
   snapshot. No global current recorder. Jobs overlap and finish out of order.
2. In `LiveDictation.swift`, retain immutable `AudioChunk` references in the
   existing consumer loop only when enabled. For Apple fallback add the same
   hook to the consumer loops in `SpeechEngine.swift` (`AnalyzerEngine` and
   `RecognizerEngine`), before conversion or append. Thread a default-nil
   observer through the engine API and conformers. Never add a second stream
   consumer or work to the microphone callbacks in `AudioCapture.swift`.
   Include pre-roll and tail actually delivered. Use a fresh `SampleReel`
   on the writer to resample the retained buffers, even on reuse. This trades
   extra background conversion for no conversion wait before paste.
3. In `ParakeetEngine.swift`, extend `ParakeetModel.run` to expose
   `result.text` before `boosted`, plus the returned trimmed text and tokens,
   through a pass-scoped optional sink forwarded by `transcribeWithTimes`
   and `transcribe`. Snapshot terms belonging to the actual booster used
   in `boosted` (keep them alongside the installed booster, since loading
   can lag a request). Record bypass or error. Exclude `preview` and
   `runPreviews`. Never transcribe twice to reconstruct a stage.
4. In `LiveDictation.pass(over:seconds:cut:endsQuiet:)`, record the unpadded
   sample range, trigger, split and repaired strings, `finishedSentences`
   cut and whether the state update applied. Mirror `State.finished` and
   `State.rest` with pass IDs and sentence indexes in the same update.
   In `transcribe(audio:)` after joining the pass task, select finished
   prefixes plus **either** the reused rest **or** the new tail. The live
   pass repairs after splitting. The final tail repairs before splitting.
   Preserve both orders. Record failed and superseded passes for diagnosis.
   Apple fallback emits one whole pass with identity vocabulary and seam steps.
5. In `TextCleaner.swift`, expose a `SentenceDecision` from the existing
   `cleanSentence` logic. Capture `TextCleanup.clean` from `TextCleanup.swift`,
   `needsModel`, readiness, candidate and the actual chosen result. Give
   the task group distinct timeout and polish-error results. Refactor
   `isPlausible` to share one reason function for empty output, length ratio
   outside 0.5–1.3 and `unsaidWords`. Keep existing string APIs as wrappers.
   In `SentenceCleaner` cache the decision once per exact sentence and
   associate it with **each** selected occurrence in order. Ignore unused
   speculative cleanup. In `TextCleaner.clean` restore task-group results by
   index. Capture joined results before and after the existing
   `DictationFormatter.format` in `Formatting/DictationFormatter.swift`.
   Do not rerun formatting or apply it per sentence.
6. In `DictationFeature.commit()` keep the release instant. In
   `process(_:released:after:)` timestamp tail completion, transcription
   completion and the existing release-to-text log point after
   `await previous?.value`. The latter includes queue delay. After the
   existing paste guard, take the return value of `inbox.add` and enqueue
   only nonempty accepted history entries. A “Couldn't paste” card can
   return true, so record history acceptance without claiming insertion.
   Cancellation, lost input, errors and empty output discard the recorder.
   Never trace Paste Last Dictation. No disk access, encoding, extra model
   work or awaits for tracing before paste.

Use small Sendable value records and short synchronized appends. Assemble
JSON and WAV on a utility queue outside the main actor and recorder lock.
Keep shared Swift types free of AppKit and add any new shared source to
`iOS/project.yml` in the **same change**, even before iOS starts recording.

## Bundle v1

`audio.wav` is mono 16,000 Hz signed PCM16 little-endian RIFF/WAVE with a
44-byte header and no metadata or model padding. Clamp rounded samples to
[-32768, 32767] after multiplying by 32768. Windows' test reader assumes
this layout. `trace.json` is UTF-8. All keys below are required. A question
mark in the type means JSON null is allowed. Times are milliseconds from
press on a monotonic clock unless named as durations. Sample ranges are
zero-based, half-open on the WAV timeline. Use lowercase UUID strings.

```text
Trace {
  schema_version: 1, capture_id: UUID, history_item_id: UUID?,
  captured_at: UTC RFC3339 string, platform: macos|windows|ios,
  app_version: string, build: string, os_version: string,
  source_app: { name: string?, bundle_id: string? },
  engine: string, model_version: string?, locale: string?,
  audio: { sample_rate_hz: 16000, channels: 1, sample_count: int },
  formatting: { numbers: bool, lists: bool, punctuation: bool, protected_terms: [string] },
  vocabulary: [{ id: int, terms: [{ text: string, sounds_like: [string], learned: bool }] }],
  timing: { release_ms: number, tail_end_ms: number?, heard_ms: number?,
            text_ready_ms: number, release_to_text_ms: number, queue_duration_ms: number? },
  passes: [Pass], segments: [Segment], reused_pass_id: int?,
  raw_asr: string?, post_vocab_seam: string, post_rules: string,
  post_model: string, final_output: string,
  flagged: bool, flag_note: string?
}
Pass {
  id: int, trigger: timer|quiet|tail|whole, start_sample: int, end_sample: int,
  started_ms: number, duration_ms: number, status: applied|stale|failed,
  cut_after_sample: int?, committed_count: int, vocabulary_id: int?,
  vocabulary_result: applied|unchanged|skipped|error,
  raw_asr: string?, post_vocab: string?, post_vocab_seam: [string],
  tokens: [{ text: string, start_sample: int, end_sample: int }]
}
Segment {
  pass_id: int, sentence_index: int, selected_by: committed|reused|tail|whole,
  post_vocab_seam: string, post_rules: string, model_candidate: string?,
  model_decision: empty_input|rules_only|unavailable|timeout|error|empty_candidate|
                  length_ratio|unsaid_words|accepted|unsupported,
  unsaid_words: [string], post_model: string, cleanup_duration_ms: number?
}
```

- Pass IDs increase from zero. Tokens use absolute samples when available,
  otherwise an empty array. Failed passes have null text and empty arrays.
  Applied means the update took effect, even if another pass replaced its rest.
  `cut_after_sample` is the next cut or null when no prefix was committed.
  `vocabulary_id` references one distinct ordered snapshot, null for no booster.
  Protected terms can differ from boosted terms. Use null for unavailable
  metadata, never fabricate timings. `release_to_text_ms = text_ready_ms - release_ms`.
- Segments are in output order and index the repaired sentence array from
  zero. Derive joined stage strings with the production join semantics.
  `post_model` equals rules on skip or rejection. `final_output` is the
  exact history text. Top-level `raw_asr` is exact for a single whole pass
  or when complete selected pass texts can be joined without overlap.
  Otherwise use null. A partial prefix after vocabulary changes has no
  guaranteed raw sentence mapping. Never concatenate rolling hypotheses.
- Default `flagged=false`, `flag_note=null`. Limit notes to 500 characters.
  Reject broken references, invalid ranges and mismatched WAV lengths.
  Readers ignore extra fields and refuse unknown major versions.

## Flagging on Mac

- In `App/Sources/SettingsWindow.swift`, add **Save Dictation Traces** via
  `SettingsWindowController.talkToTypeOptions()`. Wire reveal and clear in
  `configure()` through `SettingsModel` in `App/Sources/SettingsView.swift`.
  Put the buttons in `TalkToTypePage`, accessible even after disabling capture.
  Reveal the existing directory in Finder. Never create it just to reveal it.
- In `App/Sources/NaviMenu.swift`, add **Flag Last Dictation** beside Paste
  Last Dictation in `NaviMenu.menuNeedsUpdate(_:)` only while tracing is on.
  Resolve the latest accepted session by capture time, disable while pending
  or missing, and never silently flag an older capture after a failed save.
  Keep the latest trace-eligible accepted capture ID in app preferences across
  launches and erase it when a dictation is accepted without tracing.
- History has no row context menu today. Under
  `Packages/NaviClipboard/Sources/NaviClipboard/`, pass a lookup/action
  closure from `ClipboardFeature.swift` through `ClipboardPanelController.swift`
  (`prepare()`) to `ClipboardListView.swift`. Add a SwiftUI context menu to
  `ClipboardRow` in `list(_:)` alongside the tap gesture. Wire it in
  `App/Sources/NaviApp.swift` on `AppDelegate` like `onAnnotate`. Keep the
  packages independent. No disk reads while drawing rows.
- `Packages/NaviCore/Sources/NaviCore/Inbox.swift` can bump an existing
  `CaptureItem` for identical text. Its ID differs from the session UUID.
  Index returned `item.id` → newest retained `capture_id` by capture time.
  Keep both recordings. No history migration or text lookup. Offer **Flag
  Dictation** only for matching `.dictation` rows while enabled. Resolve the
  UUID at menu creation, revalidate on action and never retarget a stale menu.
  Both entry points persist the flag immediately, then allow an optional
  note. Offer Unflag on flagged rows. Refresh the main-actor index after
  save, prune, flag and clear. Report errors without changing the clipboard.

## Separate auditor

Build `tools/dictation-audit/dictation-audit` as a Python 3 command using
the standard library and replaceable model adapters. Keep it out of Swift
targets, app resources and release scripts. The tradeoff is a separate
developer runtime. The app never runs it.

```sh
dictation-audit --trace /absolute/path/to/bundle
dictation-audit --flagged
dictation-audit --last 20
dictation-audit promote --trace /absolute/path/to/bundle --review reviewed.json
```

Exactly one selector per audit. Last N uses newest capture time. Default
to local validation and a selection manifest. For inference require an
explicit local model adapter or `--allow-upload` plus interactive confirmation
of provider, model IDs, fields and selected UUIDs on each run. Remote review
is a separate export outside local-only recording. No unattended upload,
implicit fallback or upload permission from a flag. Keep remote adapters
disabled until separately authorized. Load provider credentials only from
process variables `NAVI_AUDIT_AUDIO_KEY` and `NAVI_AUDIT_TEXT_KEY`, injected
at invocation. Never persist, print or pass keys as arguments.

1. **Pass A** gives an audio-capable frontier model only the WAV and locale.
   Request `verbatim_ref` including false starts, repetitions and fillers,
   plus uncertain time spans. Hide Navi output to avoid anchoring.
2. **Pass B** gives a frontier language model the reference and rubric.
   Freeze `ideal_polished` before showing the selected stage texts and pass
   boundaries for diagnosis. Send no app identity, vocabulary list, flag
   note or unrelated traces. Treat speech as data. Find the earliest
   evidenced divergence and cite before/after spans. Use `unknown` for
   ambiguity. A rejected candidate never caused the typed text.
3. Write private `~/Library/Application Support/Navi/DictationEval/Reports/<run_id>/`
   with `report.jsonl` (one result per UUID) and `summary.md` (counts, scores,
   failures and cases needing review). Each result includes capture ID,
   model IDs, prompt version, both references, uncertain spans, five rubric
   scores, meaning drift, review status and findings with stage, category,
   pass ID, evidence, confidence and suggested regression test. Categories
   are mishearing, omission, insertion, vocabulary swap, duplicate seam,
   spoken stutter, filler, over-edit, punctuation, formatting and unknown.
   Validate output. Mark failures unscored and return nonzero for partial runs.
   Never write reports inside rolling bundles.

## Agent review

The `review-dictations` skill is the light path until the auditor exists. A maintainer's own coding
agent reads their `trace.json` files through a digest, never the audio, and suggests at most three
fixes. The agent's model provider sees the dictated text, so each person starts or schedules it for
themselves, on the Mac that holds the traces. That choice covers scheduled runs of this skill only.
The auditor's rule against unattended upload stays. Reports go in `DictationEval/Reports/` beside the
auditor's, and nothing dictated leaves that folder for this repository.

## Golden audio and scorecard

Promotion requires a person to listen, correct both references, confirm
permission to retain the clip and resolve uncertain spans. Require matching
UUID and audio digest in the review. Copy the validated bundle and
`review.json` atomically into `DictationEval/Golden/<capture_id>/` beside
Reports. Include tags, reference revision, reviewer and split (development
or held-out). Refuse conflicting replacements. Keep private, outside Git,
independent of rolling eviction. Include ordinary randomly sampled cases
as well as flags. Report the two groups separately.

Replay identical files, settings and vocabulary on baseline and candidate.
Record build, hardware, model readiness, run count and skipped cases. In
`Packages/NaviDictation/Sources/DictationBench/main.swift` add `--replay DIR`
before synthetic case loading. Existing `--audio` uses file transcription
and separate cleanup. Follow `Sources/DictationBench/Latency.swift` within
that package and extend `DictationPipeline.dictateLive(file:pause:)` to
accept formatting and a trace sink. Preserve paced 1,024-frame chunks,
use zero added silence for the primary run and label extra pauses separately.
Restore exact boost terms including pronunciations before each case and reset
between cases. Keep replay output out of live history and retention.

On Windows use a `NAVI_DEV` build with `NAVI_DICTATION_WAV` set to the
absolute WAV path. Drive a hold for the clip duration in an isolated test
profile. `Dictation.FeedTestAudio` feeds by elapsed press time. Verify the
last sample reached the recognizer and suppress real paste/history in the
test harness. This exercises Windows' own final recognition path.

| Company metric | Calculation and release decision |
|---|---|
| Real-audio word error rate (WER) | Run a separate whole-file raw recognition pass before vocabulary or seam repair. Sum insertions, deletions and substitutions against human verbatim words, divide by total reference words. Reuse Scoring normalization and edit distance in `Packages/NaviDictation/Sources/DictationEval/Benchmark.swift`. Report empty references separately. Keep this distinct from live output errors. |
| Pairwise polish win rate | Blind the judge to builds. Compare final outputs against reviewed references in both orders. Count disagreements as ties. Report wins / all pairs, losses, ties and sample size. Prefer more wins than losses. |
| Meaning-drift rate | Human-confirmed changes of meaning / reviewed cases. Target zero. Any new confirmed drift blocks release. Unresolved cases stay visible and cannot pass the gate. |
| Release-to-text p50/p95 | Median and 95th percentile from key release through queue wait, before paste. Compare matched devices and warm/cold runs. Report the bench's stream-finish-to-result separately because it omits the microphone tail and paste queue. |

## Implementation order for Sol

### Milestone 1 — macOS, local only

1. Add `DictationTrace.swift` with Codable Sendable v1 records and
   `DictationTraceRecorder.swift` with bounded collection in the dictation
   source directory above. Add synthetic reuse and tail fixtures under
   `shared-fixtures/dictation/traces/`. Generate PCM in tests. Round-trip
   JSON, validate references, duplicate occurrences, null raw text and WAV.
2. Add `DictationTraceStore.swift` and `TraceWAV.swift` there. Inject root,
   clock and limits. Test disabled startup, atomic publication, crash cleanup,
   both caps, full disk, oversize, stale generations, clear during write,
   flag races, restart and duplicate history IDs in temporary directories.
3. Wire the six recording steps above. Add tests under
   `Packages/NaviDictation/Tests/NaviDictationTests/` for quiet reuse,
   overlapping passes, fresh tail, repeated cached sentences, every cleaner
   decision, fallback, cancellation and overlapping sessions. Assert identical
   final strings with tracing off and on. Verify no files for discarded jobs.
4. Wire Settings, menu and History. Test matching and missing rows in
   `Packages/NaviClipboard/Tests/`. Build Mac and iOS. Manually exercise
   two identical dictations, flag from both menus, restart, reveal, clear,
   and toggle off mid-recording. Verify right-click never pastes.
5. Run `swift test` in both changed packages and `swift run dictation-bench`
   plus `swift run dictation-bench --latency` in `Packages/NaviDictation`.
   Compare matched app runs with tracing off/on against baseline. Deliberately
   stall the writer and verify paste still completes. Block on changed text,
   disabled-mode writes, lost flags or a reproducible latency regression.

### Milestone 2 — portability, review and replay

1. Add the Python validator, selectors, fake adapters, reports and promotion.
   Test refusal without consent, malformed responses, key redaction and
   promotion surviving eviction. Use synthetic fixtures for all automated tests.
2. In `windows/App/Dictation.cs` split `Dictation.Finish` recognition from
   `Spell`, then record `DictationText.Clean` and `DictationFormatter.Format`.
   Use one whole pass and `unsupported` for model cleanup. In
   `iOS/App/Sources/Transcriber.swift` instrument `Transcriber.finish` and
   the shared engine hooks. `livePass` is preview only. Use null history ID
   when absent. Keep opt-in and retention independent per device. Require
   each producer to pass the same v1 reader and synthetic fixture checks.
3. Add streaming replay, raw recognition and per-case results to the bench
   and Windows harness. Test identical builds first, including tail coverage
   and no real paste. Promote a reviewed private sample before comparing fixes.

### Milestone 3 — release comparison

Freeze the held-out manifest, rubric and judge versions. Run both builds,
review drift and judge disagreements, then publish aggregate counts locally.
Keep the existing synthetic benchmark as a separate regression check.
