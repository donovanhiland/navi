# Navi

A macOS menu bar app for capture, with a Windows version being built (see
[Windows](#windows)). It combines four tools:

| Feature | Model app | Status |
|---|---|---|
| Clipboard history | Maccy | Done (v0.1) |
| Screenshot with markup | CleanShot X | Steps 1–4 built. Step 1 checked |
| Talk to type | Wispr Flow | Built, not checked |
| Screen recording | CleanShot X, then Screen Studio | Step 5 built, not checked. No Screen Studio editor |

The main idea: every capture (clip, screenshot, recording, GIF, dictated text,
OCR text) goes to one place. It shows first as a corner card, then in one shared
history list. `⇧⌘V` opens that list. The user can change it in Settings.

## Plan

`docs/capture-plan.html` is the source of truth for screenshots and recording.
It has three tabs:

1. **Prototype:** a clickable HTML mock of every capture flow. Match its layout
   and behavior in the real app.
2. **Feature map:** every CleanShot X feature (launch video and features page),
   what Navi builds, the macOS API, and the step.
3. **Plan:** steps 1 to 5, what "done" means for each one, permissions, and
   open questions.

Build order: clipboard (done) → screenshots (steps 1–4) → talk to type →
recording (step 5).

**Step 1 (capture core and corner card) is built and checked** (area, window,
fullscreen, Copy, Save, Show in Finder, drag, Close All, card shortcuts, Hide
Desktop Icons). Not checked yet: the `⌥⇧⌘N` menu and a second display.

**Steps 2–4 are built, not checked by Donovan yet:**
- Step 2, markup editor (`Annotate/`): every tool in the plan, color picker
  and screen color sampler, three line sizes, select/move/delete marks (after you draw,
  the tool goes back to the pointer with the new mark selected; a dashed outline
  shows it; drag a corner, an end, or anywhere on an edge to resize; the cursor
  shows what a drag does; the color and size pickers change the selected mark;
  the counter tool stays on for the next step; spotlight is a rounded box), `⌘Z`/`⇧⌘Z`/Delete through a local key monitor,
  toolbar tooltips (`Annotate/Tooltip.swift`: one dark bubble drawn in a top layer, so no
  button moves; the name and a small keycap; the first tip waits 0.45 s, then it glides
  between buttons),
  rotate, flip, resize, crop, undo/redo, drop an image in to combine, a small
  picture of the shot to drag into any app (top right, beside Cancel and Done), Done updates the card and the history item. Marks stay editable in
  `<id>.navi` (JSON + base PNG) beside the Inbox file.
- Step 3 (`Extras/`): pin to screen (move, scroll to resize, opacity, lock so
  clicks go through, unlock from the menu), Capture Text (OCR + QR, Vision;
  macOS builds the text model once per macOS build, about 40 s, so Navi runs
  one warm-up read in the background 20 s after launch when the build is new),
  self-timer, all-in-one bar on `⇧⌘5`, card quick actions (right-click).
- Step 4: scrolling capture (`Scroll/`, Vision registration, vertical and
  horizontal, Auto-scroll; a frame every 40 ms plus capture time, and only
  frames that moved a quarter frame or more are kept), background tool
  (`Background/`: gradients, solid, picture, padding, corners, shadow, aspect
  ratio, auto balance, presets; the soft fill and shadow are drawn at a quarter
  size and scaled up, and the preview renders at 1600 px at most).

**Talk to type and step 5 are built, not checked by Donovan yet:**
- Vocabulary (`Vocabulary.swift`, `WordLearner.swift`, `VocabularyStore.swift`,
  `VocabularyBooster.swift`, `VocabularyJudge.swift`, `SystemDictionary.swift`):
  one list of names and terms Parakeet should know, like Hex's Vocabulary. FluidAudio's
  CTC rescorer (a second, 110M model, about 100 MB, downloaded to
  `~/Library/Application Support/FluidAudio/Models` only once the list has a
  word) proposes swaps; Navi's `VocabularyJudge` decides. The rule: a wrong swap
  costs more than a missed one, because it types a word the user never said.
  - A learned word never replaces real words. It only fixes a word the macOS
    dictionary does not know ("superbase" to Supabase), or joins its own split
    spelling ("gym desk" to Gymdesk, but not "find my" to FindMy: a term with inner
    capitals never joins real words). The sound
    scores cannot decide this: in the bench, wrong swaps of real words score up
    to +3.3, right swaps of non-words down to -2.8.
  - An added word may replace real words, but only when its score is at least 1.5 higher.
  - Said the same as everyday words, so refused: a contraction ("she'll" to an added
    Shell), joins made only of small words ("on it" to Onit; for a learned word, any
    small word stops the join), and a joined spelling that is itself a plain dictionary
    word ("log in" to an added Login).
  - A swap never takes in a neighbor ("my Cloudflare", "non-Cloudflare"), and a plural stays a plural.
  - No swap reaches across a comma, a dash, a closing quote, or the end of a sentence.
  - When the text has nothing close to a list word, the CTC model does not run.
  Words come from two places: Settings, Vocabulary (type a word, Return), and
  "Learn Words from Clipboard" (on by default), which reads the text items in
  the history 5 s after it changes and keeps words in at least two items that
  the dictionary does not know in lower case or with a capital (so not Miami or
  Wednesday): names mid-sentence, inner capitals (PyTorch, macOS), and acronyms
  of 4 to 6 letters. Never learned: words with digits (access keys, license
  codes), longer words in capitals, one-letter typos of real words, code, links,
  paths, camelCase identifiers (also `onClick`, `isReady`), hyphenated real words
  (Twenty-Five), and a word written more often in lower case (webhooks). A bullet or a
  number does not hide the start of a sentence. When these rules change, raise
  `WordLearner.rulesVersion`: the next launch checks the saved learned words
  once and drops the ones that no longer pass. Parakeet gets at most 64
  terms (Hex's cap): added words first, then the most seen learned words.
  Up to 200 learned words are kept; a learned word that leaves the history
  stays. Removing a learned word (or an added one that is also in the history) means it
  is never learned again. The Windows app has the same list, learning rules, and guards
  (`windows/Navi.Core`: `Vocabulary`, `WordLearner`, `VocabularyCorrector`); change both, and
  `shared-fixtures/dictation/vocabulary.json`, which both test suites read. The list
  is `vocabulary.json` beside `history.json`, so updates keep it and Clear
  History does not touch it. The bench takes `--vocabulary a,b,c` (added),
  `--learned a,b,c`, and `--voices ",Daniel,Karen"`; its `confusable` cases
  must score the same with a list as without one, and `jargon` should rise.
- Apple's cleanup model may remove words and fix punctuation, but an answer with
  any word that was not said (`TextCleaner.unsaidWords`) is thrown away and the
  rules result is used.
- Formatting (`Packages/NaviDictation/Sources/NaviDictation/Formatting/`):
  rules only, no model, ported from Hex's iOS `HEXShared/Formatting` (English).
  It runs on the whole dictation after the per-sentence cleanup, in this order:
  spoken symbols and domains ("notes dot txt", "at sign", "name at example
  dot com" once "email" or "address" was said), numbers, lists, spoken
  punctuation, sentence polish, "the following" lists. Three Settings switches, all on by default:
  "Write Numbers as Digits" (`SpokenNumbers`: digits are the default:
  "2 options", "step 4", "between 5 and 7", money, percents, dates,
  "at 3:30", phone numbers, codes, "24/7". Words are the exception: "one"
  unless a label, unit, range, or sum shows it is a number ("one of them", "one
  idea", but "step 1", "1 or 2"), or the same sentence counts other things too
  ("1 apple and 2 pears", "1 email to Sam and 2 emails to Alex"), "those two", "a day or two", idioms ("cloud
  nine"), fractions, names ("Five Guys"), "a hundred percent", and anything with
  two readings ("four ninety nine"). Two numbers in a row keep the first as a
  word ("two 16 inch monitors"). Vocabulary words stay as said. The Windows app
  has the same rules in `windows/Navi.Core/SpokenNumbers.cs`; change both, and
  `shared-fixtures/dictation/numbers.json`, which both test suites read), "Format Spoken Lists" (`SpokenLists`:
  "first … second …", "number one …", "one, … two, …" become `1.` lines,
  "bullet …" said twice or more becomes `- ` lines, the text before gets a
  colon, "new line" and "new paragraph" break lines), and "Spoken Punctuation"
  (`SpokenPunctuation`: comma, period, question mark, quotes, parentheses, with
  guards for prose like "a period of time"). The bench takes `--no-format`.
  A list ends at the end of its last item's sentence, at "new line", or at "end
  list". "Next/new/first/last bullet" and "bullet one" also start items; "step one is
  done" does not. A greeting before a break keeps or gets its comma ("Dear team,").
  `SentencePolish` (with Spoken Punctuation) adds only marks it is sure of: a comma
  after openers ("However, the build"), after "Hey Sam", and in a series of words from
  the small lists in `Series` ("eggs, milk, and bread"); a question mark on clear
  questions; capitals; and one mark where Parakeet doubled it. `FollowingList` (with
  Format Spoken Lists) turns "the following things: a, b, and c" into bullets, and
  "the following steps" into numbers. No rule may drop or change a spoken word that is
  not a command; when unsure, the text stays. The live words stay plain words on one
  line, never a list, so the pill does not jump between layouts.
  The same rules are in C# (`windows/Navi.Core`), and both test suites read
  `shared-fixtures/dictation/formatting.json`: change both sides and add a case there.
- `Packages/NaviDictation`: hold fn to talk, double-tap fn to lock ("Tap fn
  to Start and Stop" in Settings, off by default: one tap locks, the next press
  types), a 240 pt pill with an audio-reactive dot glow and live text (the
  microphone's sound is split into 32 pitch bands with an FFT; dots rise from the
  bottom edge, low pitches in the middle, fast rise and slow fall; "Pill Look" in
  Settings picks Dot Matrix (default), Dot Matrix Accent, Embers (sparks drift up
  off loud sounds), or Embers Accent; Thinking shows a dot shimmer sweeping across;
  no lock icon. "Show Words While Talking",
  on by default: the pill opens at 56 pt with a words row on top ("Listening…"
  until words come, so nothing moves when they do) and the dots in the strip
  below; off, it stays 34 pt with dots only. The
  newest words stay in view and the oldest are cut with "…"; Parakeet reads the newest 10 s again every 0.3 s for it
  and shows only the words two reads in a row agree on, so a cut-off last word or a guessed ending never
  shows; Apple speech uses its partial results; only shown, the typed text still comes
  from the sentence passes and the final pass), on-device speech (Parakeet TDT v3 through FluidAudio, from Hex;
  `SpeechAnalyzer` or `SFSpeechRecognizer` until the Parakeet model is loaded.
  The model, about 0.5 GB, downloads on first start to
  `~/Library/Application Support/FluidAudio/Models`), cleanup with Foundation Models or rules, paste at the
  cursor, then the old clipboard comes back (marked as Navi's, so the
  history does not list the old copy again above the dictation). Each
  dictation is a `.dictation` item in the shared history. `⌥⇧V` (Hex's
  default, and a menu item; only while talk to type is on) pastes the last
  dictation again. Before the paste, Navi asks the front app what has focus
  (`PasteTarget`, Accessibility). When nothing is focused, or the focus is
  plainly not text (a web page, window, button, image), it skips ⌘V and shows
  a small "Couldn't paste" card where the pill was, with the first two lines
  of the text, Copy, and ✕ (`PasteFailedCard`). Copy puts the text on the
  clipboard and shows "Copied". The card closes after 10 s, 3 s after the
  mouse leaves it, on Esc, or on the next dictation; the text is in the
  history either way. Without the Accessibility permission the same card
  says "Needs Accessibility". An app that does not answer still gets the
  paste. Speed: the pill shows on the
  press. By default (like Wispr Flow) the mic is set up ahead of time but off,
  so there is no mic dot between dictations; a press only starts it. "Keep
  Microphone Ready" (Settings, off by default; Hex's "Keep ready") keeps the mic
  open with a 450 ms pre-roll, so a press records at once (macOS shows the mic
  dot). The mic is an input-only AUHAL unit on the default input, like Hex
  (cpal). Not `AVAudioEngine`: it joins the mic and the speakers in a hidden
  aggregate device, which changes music and cuts it out when it stops.
  Bluetooth headphones drop to call quality while their own mic is on, so when
  the default input and output are both Bluetooth, dictation listens with the
  Mac's built-in mic (`InputDevice.pick`; "Keep Headphone Sound Clear" in
  Settings, on by default). With the lid closed, or no built-in mic, it uses
  the headphones' mic. Any other input the user picked is used as is.
  After the release, recording runs on until
  200 ms of quiet (at least 40 ms, at most 600 ms), so the last word is kept and
  a user who already stopped talking waits only 40 ms. When there was sound in
  the 200 ms before the release (still talking), it needs 300 ms of quiet, so a
  short pause before the last word does not end it. Sound means louder than the
  room: the quietest 10 ms of the dictation plus 12 dB, with that floor held
  between −60 and −50 dB (`SoundGate`), not a fixed level, so soft speech
  counts. `TailComparisonTests` (`NAVI_TAIL_OUT=<file.json> swift test --filter
  TailComparison`) replays spoken sentences at three loudness levels and two mic
  delays through Parakeet to compare the rule with the old one. Speech and cleanup run
  while the user talks (`LiveDictation`): about once a second, and when the user
  goes quiet, Parakeet transcribes the audio after the last finished sentence. A
  sentence is finished when another one follows it with a real pause (found in
  the audio); it is cleaned in the background and later passes start after the
  pause. When nothing was said after the newest pass, the release reuses it, so
  the text is often ready at once. Cleanup is per sentence: rules, then Apple's
  model only for sentences that need it (`TextCleaner.needsModel`: corrections,
  lists, spoken punctuation, filler words rules keep, repeats, long sentences
  with no commas). Timings log under the `Dictation` category ("Release to
  text: … ms" with the engine and word count, "Live: …"). fn with another key (fn+⌫,
  fn+arrows) never dictates. Esc cancels at any point (holding, locked, or
  while the text is being made): nothing is typed, pasted, or added to the history.
  Esc while a newer dictation is listening cancels that one; the next Esc cancels texts still being made.
  A new press works while the last text is still being made (like Hex): each dictation has its own
  capture id, the old one keeps its release tail, and texts are typed in the order of the presses, at
  least 200 ms apart. The old clipboard comes back 600 ms after the paste, in the background. Navi's own
  ⌘V is marked, so the key listener does not take it for a key pressed during a hold. If the microphone
  stops mid-dictation and cannot restart (input change), nothing is typed and a message says so; a
  failed speech pass also shows a message. Audio over 15 s keeps a 2 to 6 word phrase repeated where
  FluidAudio's chunks meet only once (not after a comma or period, not one word, not numbers, not a
  phrase that is itself a repeat, not a run of three or more copies). The model cleanup is rejected when
  any of its words was never said.
  The first launch asks before it uses fn. When on and the Talk Key is fn,
  Navi borrows the fn key setting (`AppleFnUsageType` = 0, "Do Nothing", applied
  with `activateSettings -u`) while it runs and puts it back on quit, or when
  the Talk Key changes to another key.
  Talk Key (Settings, "Change…"; `DictationTrigger`, stored as
  `dictation.trigger`): fn (default), the right ⌘, ⌥ or ⌃ key on its own
  (read from the device bits in `flagsChanged`, so the left key keeps working
  for shortcuts), or any shortcut (a Carbon hot key with press and release,
  such as ⌃⌥Space, or an F key on its own). Hold, double-tap to lock, and
  "Tap … to Start and Stop" work the same for every key. The recorder
  (`TalkKeyRecorder`) takes a lone press and release of a modifier, a
  shortcut, or a pick from the list; it pauses Navi's hot keys and the Talk
  Key while it is open. A shortcut can not clash with Navi's other shortcuts
  or the History shortcut.
- Recording quality (`Packages/NaviRecording`, numbers in `docs/performance.md`):
  - `VideoEncoder` drives VideoToolbox directly and `RecordingSink` writes its frames as they are.
    There is no second pass, so a stop closes the file in about 20 ms.
  - H.264 up to 4096 × 2304 pixels (at most 4096 on a side), because it plays everywhere and beat hardware
    HEVC on screen content. Larger captures use HEVC at full size (`VideoSize`, up to 8192).
  - Each frame gets its own quantizer (`BaseFrameQP`, which needs the low-latency encoder):
    `QualityGovernor` uses 21 while things move (19 at 60 fps) and 18 for key frames and for one
    extra frame 0.1 s after the screen goes still. It gets coarser only when a recording
    would pass 85% of the old bit rate (`RecordingMath.videoBitRate`), as with full-screen video.
    A Mac without `BaseFrameQP` uses that bit rate as an average.
  - No frame reordering (it made screen recordings 23 to 43% larger). A key frame every 10 s. A longer
    gap saves more on still screens but makes seeking slower.
  - `ChromaConverter` (Metal) makes the 4:2:0 picture. It corrects brightness and color against what
    a player will show, so small colored text stays sharper than with the system conversion.
    It also finds frames that did not change (window recordings send them) and skips them.
  - Recordings are sRGB and tagged as such (BT.709 primaries and matrix, sRGB transfer). Untagged
    display colors made pure red play back as (236, 58, 40). Colors outside sRGB are clipped.
  - The last frame is held until the stop, so a still ending is not cut.
  - After a change here, run `Bench/quality.sh`. No clip may score below `Bench/results`.
- `Packages/NaviRecording`: record bar, `SCStream` → MP4 (H.264 or HEVC, AAC), mic and
  computer audio (mixed to one track), camera bubble, click and key overlays,
  hide icons (starts from the Hide Desktop Icons setting), mute notifications,
  red stop item in the menu bar, a dashed red frame just outside a recorded
  area while it records (`RecordingFrame`, left out of the video), GIF, trim.
  The app wires it to the capture overlay (`CaptureFeature.onRecordRequest`)
  and to video cards (`CaptureFeature.videoTools`, `showRecording`).

Not built: swipe to close a card, the Screen Studio-style
video editor.

- **Dictation traces** are off by default on macOS. When enabled, Navi keeps
  a rolling local record of audio and transcript stages, including vocabulary
  and source app identity. Flag a case from the Navi menu or History. Navi Dev
  has its own trace folder. [Trace and audit contract](docs/dictation-eval.md).
  To turn your own traces into suggested fixes, use the `review-dictations` skill
  (`.claude/skills/`, linked from `.agents/skills/`). Nothing dictated ever goes in this repo.

## Decisions

- **One app, one menu bar icon** on the Mac. This gives one set of macOS
  permissions (screen, mic, accessibility) and one shared history.
- **iPhone: talk to type only** (`iOS/`, shipped through TestFlight on team
  `77SAW76597` with `scripts/testflight.sh`). A
  Navi keyboard that is only a mic pad, reached with the globe key, so Apple's
  keyboard (and its predictions) stays the main keyboard. A keyboard cannot use
  the mic, so the Navi app records in the background (`UIBackgroundModes:
  audio`) while its mic session is warm (15 minutes after the last use). The
  keyboard and the app talk through an App Group file (`pad-state.json`) and
  Darwin notifications (`Packages/NaviPad`). The pad opens already listening,
  shows live words, types the cleaned text with `insertText`, then goes back
  to the previous keyboard. When the session is cold, the pad opens the app
  (`navi-ios://start`, responder-chain `openURL`); the user swipes back. The
  app reuses the Mac's speech and cleanup files (`TextCleanup`, `TextCleaner`,
  `Sentences`, `SpeechEngine`, `ParakeetEngine`, and what they use: `Vocabulary`, `VocabularyBooster`,
  `VocabularyJudge`, `SystemDictionary`, `WordLearner`, `SeamRepair`, `SampleReel`, `LiveText`,
  `DurationMilliseconds`, and `Formatting/`) straight from
  `Packages/NaviDictation`, so keep those free of AppKit (or behind `#if canImport(AppKit)`). A new file those use
  must be added to `iOS/project.yml` too, or the iPhone build breaks.
- **One Swift package per feature** under `Packages/`. Features talk only
  through `NaviCore`. A feature package never imports another feature package.
- **Stack:** Swift 6, SwiftUI, and AppKit. Not Electron. Not Tauri.
- **Rust:** not for v1. Later it may be a small library for one engine part,
  such as speech or GIF encoding (gifski).
- **No cloud**, with one exception: usage sharing (`docs/telemetry.md`). Captures,
  clips, and dictated text always stay local. Where CleanShot has a Cloud button,
  Navi shows "Show in Finder."
- **Usage sharing** (`docs/telemetry.md`, the protocol for both apps). `NaviCore`'s
  `Telemetry` counts events per local day in `telemetry.json` beside `history.json`:
  `launch`, and one event per `CaptureKind` added to the history (`Inbox.onAdd`; a
  copy that bumps an old item counts too). It sends the last 7 days 10 s after launch,
  then hourly while there are new counts, to the Cloudflare Worker in `telemetry/`
  (`Telemetry.endpoint`); the server keeps the larger count per day, so a resend is
  safe. The first launch asks (`UsagePrompt`: Share or Don't Share);
  Settings, About has "Share Usage". Turning it off deletes the install on the server.
  It measures features, not people: no name is asked for, sent, or stored, and
  `GET /v1/usage` returns only 30-day totals across all installs. ⌥ in the Navi menu
  turns Settings… into Usage…, or right-click the Settings sidebar, to see them. The
  server's root page (`telemetry/src/page.js`, `GET /v1/stats`) is the public stats page:
  totals, active people, daily charts, and high scores for everyone together. Do not add
  names or per-install rows.
- **Two kinds of UI:**
  - *Quick pickers* for fast actions, such as the Maccy-style clipboard menu at
    the mouse. Fast in, fast out.
  - *Home window* in the style of Wispr Flow's main app. It brings all captures
    together. It is not for quick paste. Not built yet.
- **Hide desktop icons and mute notifications** do not change the real screen.
  Navi leaves Finder's desktop windows and Notification Center's windows out of
  the ScreenCaptureKit filter.
- **Talk to type follows Hex** (`anomalyco/hex`, MIT, from the OpenCode
  team). Port Hex's features; do not design new dictation features from
  scratch. `docs/upstream-hex.md` has the feature map, what to port next, and
  the sync steps. Check each port with the dictation benchmark
  (`cd Packages/NaviDictation && swift run dictation-bench`).
- **Single window capture** uses `SCContentFilter(desktopIndependentWindow:)`,
  so nothing behind the window gets in. It leaves out the window shadow
  (`ignoreShadowsSingleWindow`): with the shadow on, ScreenCaptureKit shrinks
  the window about 10% to fit it into the window's size.

### Capture defaults

- Navi borrows `⇧⌘3` (fullscreen), `⇧⌘4` (area; Space for window), `⇧⌘5`
  (all-in-one bar), and `⌃⇧⌘3` / `⌃⇧⌘4` (the same shots, also copied to the
  clipboard) while it runs. `SystemScreenshotShortcuts` turns the macOS
  ones off at launch (IDs 28, 29, 30, 31, 184 in `com.apple.symbolichotkeys`, then
  `activateSettings -u`) and puts them back exactly as they were on quit. A
  backup from an older run keeps its entries; new IDs are added to it. SIGTERM quits the normal way, so
  `pkill` restores them too. No code runs when the app is deleted, so quitting
  is what gives the keys back. The first launch asks; Settings has a toggle ("Navi Screenshot Keys").
- Area mode (`⇧⌘4`, and the `⇧⌘5` bar in Screenshot or Record) spotlights the
  window under the cursor: the rest of the screen dims, the window gets a purple
  ring and glow, and a label shows its app and pixel size. The highlight glides
  between windows (`WindowHighlight`). A click (under 5 pt of movement) picks
  that window, the same as Space window mode; a drag selects an area, even
  inside a window. Capture Text and scrolling capture have no highlight.
  System windows (owners Dock, WindowManager, Window Server) are never picked:
  in Show Desktop the Dock covers the screen with a clear layer-0 window, and
  picking it gave an empty shot (`ScreenGrabber.pickableWindow`).
- In the `⇧⌘5` all-in-one bar, a dragged area stays on screen, like macOS,
  then press the bar's Capture (or Copy Text, Start Scrolling) button or
  Return. Picking Record hands the area to the record bar at once; in Record
  mode a drag goes straight to the record bar. The record bar's Record or GIF
  button is the only one that starts a recording. `⇧⌘4` still captures as
  soon as the drag ends.
- A held area (the `⇧⌘5` bar, and the area under the record bar) has the same
  frame as edit after capture (`FrameAdjuster`), drawn by `NaviCore`'s
  `SelectionFrame`: a half-white 1 pt border and rounded corner brackets 4 pt
  outside it. Within 24 pt of the edge the brackets grow, edge ticks fade in,
  and a move tab with the pixel size shows above the area (`FrameReveal`,
  0.18 s). Drag any edge or corner to resize (resize cursors), the tab or the
  inside to move, outside to start a new area. The record overlay dims 42%,
  like edit after capture; a picked window keeps a blue outline, and a drag
  outside it turns it into an area. The record bar fades out during a drag.
- The record bar sits where the `⇧⌘5` bar sits (bottom center, 90 pt up) and
  is drawn the same way: one 52 pt row on dark material, icon-over-label items
  (Mic, Options, Fullscreen), the pixel size fields, GIF, a red Record button,
  and cancel. Both bars are built from `NaviCore`'s `BarStyle` (`BarItem`,
  `BarActionButton`, `BarCancelButton`, `barChrome()`, `BarHostingView`) and
  `HoverTip`.
- Other hotkeys: `⌥⇧⌘4` scrolling capture, `⌥⇧⌘T` capture text, `⌥⇧⌘C` pick color (changeable), `⌥⇧⌘5` record
  (press again to stop), `⌥⇧V` paste last dictation.
- Pick Color (its own shortcut, `⌥⇧⌘C` by default, changed in Settings > Capture; the
  menu; or Color in the `⇧⌘5` bar) is ready to pick at once: the selection overlay
  with no dim and only the magnifier. A click (or Return) copies the pixel under the
  cursor as "Copy As" in Settings (`CaptureSettings.colorFormat`, default `#RRGGBB`;
  also plain hex, RGB, HSL, OKLCH; `Extras/ColorFormat.swift`), adds it to the history,
  plays the pick sound, and shows a "Copied" toast with a swatch. Sounds (`Extras/PickSound.swift`)
  are made in code, no audio files: Slurp (default), Sip, Gulp, Drip, or Off; picking one in
  Settings plays it. "Keep Picking" (off by default) leaves the tool up after each click
  until Esc. Arrows move the cursor one pixel (Shift: 10). The pixel comes from the frozen
  screen, so hover effects stay put. The toast sits above the overlay.
- Shots leave out Navi's overlays, cards, pins, and pills (window layer above 0)
  but keep Navi's normal windows, such as the markup editor.
- The selection overlay is a non-activating panel: it takes Esc, Space, and the
  mouse without activating Navi, so an open markup editor is not raised.
  Because Navi stays in the background, the overlay turns on the window
  server's `SetsCursorInBackground` (`BackgroundCursor`) while it is up, or
  macOS would keep the normal pointer instead of the crosshair.
- A shot never moves you to another Space. After a shot, Navi gives focus back
  only if it took focus, and only to an app with a window on the current Space
  (`FocusHandoff`): the app that was in front if it has one here, else the app
  of the top window here. macOS switches Spaces when it activates an app whose
  windows are all on another Space, which is often the case for the "front"
  app after a swipe between Spaces. Editor windows are ordered front before
  Navi activates, for the same reason.
- The area magnifier is a 76 pt rounded square, 9 pixels across, 20 pt from
  the cursor, with a hex color strip. Before a drag it sits right of and below
  the cursor. During a drag, resize, or move it sits on the side of the cursor
  away from the middle of the area, so it never covers the area in any drag
  direction. It glides to the other side
  at a display edge and goes back only with 40 pt to spare, so it never
  flips back and forth at the edge. Right-drag: up/down resizes it, left/right zooms. Both
  are kept (`capture.magnifierSize`, `capture.magnifierPixels`).
- The screen freeze starts before the selection overlay is built. When Navi
  has no normal window open, it captures each display with a filter that
  leaves out the whole Navi app (cached displays and app from launch). With
  Hide Desktop Icons on, the same filter also leaves out Finder but keeps its
  real windows (cached; refreshed when Finder becomes active and after each
  shot). If the window list then shows a Finder window the cache missed, the
  shot is taken again the slow way. Otherwise it fetches `SCShareableContent`
  first. The overlay waits for the frozen images, at most 0.1 s, so the dim,
  frozen screen, magnifier, and the first window ring show in one frame; the
  ring glides only after that. The frozen images are
  what gets cropped; a selection that ends first waits for them, off screen.
  The window list for the highlight is read off the main thread. Nothing else
  is built when a shot starts: the spare card panel and the editor window are
  made when Navi is idle (2.5 s after launch, 1 s after each shot).
  The dim and the window ring are GPU layers (`DimView`); the overlay view
  redraws only the rects that changed. On mouse up the shot is handed off
  first, then the overlay leaves the screen. PNG encoding (`PNGEncoder`) runs
  off the main thread; the card shows, then the clipboard copy is written.
  Step times log under `Timing` (`docs/performance.md`).
- Edit after capture uses an editor window built ahead of time
  (`InPlaceAnnotator.Stage`), activates Navi once the drag starts, and orders
  the editor in before the selection overlay leaves, so no frame shows the
  plain screen. While a mark is drawn or moved, the editor redraws only a
  patch around it (`AnnotationRenderer.patch`).
- Area selection is pixel exact: the pixels under both corners of the drag (the
  pixel the magnifier centers on) are in the shot, and the outline shows the
  exact crop. A corner snaps (6 pt) only to a window edge you can see near the
  cursor, never to the hidden edge of a window behind another one, and the
  magnifier shows the snapped point.
- Screen Recording is requested at launch through ScreenCaptureKit
  (`SCShareableContent`), which lists Navi in System Settings, switched off, so
  users only flip the switch.
- Cards stay on the display where the capture was taken.
- The history keeps a recording as MP4, with `<id>.preview.png` for its
  thumbnail; paste from history pastes the file. Background clears the
  `.navi` markup, so the next markup starts from the background image.
- Recording cards show the duration, an MP4 / GIF / Small file switch on hover, and Trim in
  the bottom-left corner (`⌘E` on hover). Pin, markup, OCR, and background are
  for images only.
- **Small file** (`NaviRecording`'s `SmallFileExporter`, `SmallFileJob`, `AV1Encoder`) makes an AV1
  copy of the recording for sharing, at its full size and frame rate, with the sound copied as it is.
  The original and the history item stay H.264, because Macs before M3 and iPhones before 15 Pro have no AV1 decoder. The card always says so
  ("May not play on older Macs and iPhones") while the mouse is on the button, while the file is made, and while it is
  selected; keep that warning. When it is ready, Navi reads one frame back to see if this Mac plays it, and says so when it
  does not (`SmallFileText.plays`; `VTIsHardwareDecodeSupported` said yes on a Mac with no decoder). The button shows the percent, and a second press or closing the card stops it.
  Copy, Save, and drag then use the small file, named `… small.mp4`. Trim makes it again. It is hidden on Intel.
  The encoder is SVT-AV1 (BSD), a prebuilt library in `Packages/NaviRecording/Vendor`, built from a pinned
  commit by `scripts/build-svt-av1.sh`; its license ships in the app. Settings: preset 9, CRF 41, screen tools on.
  Navi patches it (`scripts/svt-av1/`): upstream turns the screen tools off at preset 9, and its freed memory stayed
  with Navi after the file was done (`large-blocks.h`). The library leaves out 10-bit video and the Intel encoder (a stub).
  A change to the settings or the patch needs every frame scored, the worst one too, and the time, peak memory, and
  memory left from `SmallFileBench`.
- Save puts files in the macOS screenshot folder (`defaults read com.apple.screencapture location`),
  as `Navi 2026-11-06 at 16.10.12.png`, or on the Desktop when that folder is missing.
  Navi's `capture.saveFolder` key overrides both (`CaptureSettings.saveFolder`).
- Edit after capture (`CaptureSettings.editAfterCapture`, off by default; Settings
  toggle "Mark Up Before Copying"): after any screenshot with no timer (area,
  a clicked window, or fullscreen; from `⇧⌘3`, `⇧⌘4`, their `⌃` copies, or the
  `⇧⌘5` bar), the frozen screen stays dimmed and the
  shot becomes the markup canvas in place (`Annotate/InPlaceAnnotator.swift`),
  with the toolbar floating below it (above it near the bottom, inside it when
  it fills the screen). The toolbar holds only the markup tools, centered on
  the shot. Cancel, Stash, Save, and Copy are a small column of 22 × 20 pt
  icon buttons (`Annotate/InPlaceActions.swift`, Copy in the accent color),
  bottom-aligned just right of the shot; left of it when the right has no
  room, inside its top-right corner when neither side has room
  (`CaptureGeometry.actionsOrigin`). No window or title bar. A window shot sits on the
  window and its frame is locked; while it is taken, the dim overlay stays up. The window
  under the pointer is captured while you hover it (`WindowPrefetch`, after
  80 ms still), while its app is still frontmost so it looks active. A click on
  that window uses the image and activates Navi at once, so tool keys and Esc
  work right away; without a ready image, Navi captures after the click and
  activates when the editor shows.
  For area and fullscreen shots the frame can still be
  fixed (`Annotate/FrameAdjuster.swift`): soft corner brackets sit just
  outside it; near the frame they grow, ticks show on all four edges, and a
  move tab (move icon and pixel size) fades in above the frame, apart from the
  top edge (inside it at the top of the screen). Drag any edge or corner to
  resize, the tab to move; the shot is cut again from the frozen screen and the marks stay on
  their pixels (`ScreenPlacement`). One undo puts a whole drag back. A crop
  keeps the kept pixels in place; rotate, flip, or resize lock the frame. The
  dim outside is 0.42. One hover handler on the whole screen picks the pointer
  (`InPlaceAnnotateView.pointer`): arrow over the toolbar and the action column, open hand over the
  move tab, resize arrows on the frame edge, the tool's pointer inside the shot;
  the canvas does not set its own there. The toolbar uses the custom tooltips
  (`tooltipLayer`), since AppKit tool tips do not show while Navi is in the
  background, and `BackgroundCursor` stays on while the editor is up. The `⇧⌘5`
  bar shows its own tips (`HoverTip`, above the overlay) and the arrow
  pointer. Return or Copy copies the
  marked-up shot, adds it to the history with its marks, and shows "Copied";
  no corner card. Save (`⌘S`) writes it to the save folder and shows "Saved".
  Stash only keeps it in the history and shows "Stashed". Both add it to the
  history and do not copy. Esc or Cancel drops the shot, with no close animation (the
  selection overlay's Esc too). While typing text, Esc or `⌘Return`
  ends it and Return adds a line. While cropping, Return and Esc end that first. Every editor key (tool letters, `⌘Z`, Delete)
  works. The window editor and this one share `AnnotateToolbar`,
  `AnnotateCanvas`, and `AnnotateKeys`.
- Every screenshot goes to the clipboard as soon as it is taken, and again after
  markup Done (`CaptureSettings.copyToClipboard`, on by default; Settings
  toggle "Copy to Clipboard").
- Each capture is its own history item, even when its pixels match an older
  shot (`Inbox.add(fileData:…, deduplicate: false)`). Saved markup opens only
  while the history file is still that markup's flat image.
- Markup editor keys: V select, A arrow, R rectangle, F filled rectangle,
  O ellipse, L line, P pencil, H highlighter, T text, N counter, B blur,
  X pixelate, S spotlight, C crop. Text: picking the tool (T) opens nothing; a click
  opens a box there with the caret in it, ready to type; a click elsewhere moves an empty box; a click
  outside keeps the text and selects it; drag text with the text or select
  tool; click selected text to edit it; Esc or `⌘Return` ends typing, Return
  adds a line. The text box grows as you type and wraps
  at the image's right edge; on selected text, the left and right handles set a
  wrap width (`Annotation.textWidth`) and the corners scale the font. With the
  text tool or text selected, the toolbar shows S/M/L/XL text sizes instead of
  line sizes; size and color change the text you are typing. Typing happens in
  an `NSTextView` laid out in image pixels (`TextLayout`, TextKit 1), the same
  layout the renderer draws, so the text does not move when you finish.
- Finished text gets a soft halo whose color follows the pixels under it
  (`Annotate/TextContrast.swift`), so it stays readable on any screenshot. The
  backdrop is read in a 144 × 24 grid; each of 24 × 4 cells takes its worst 15% spot
  against the text color, so thin text, icons, and borders underneath count. Each
  cell picks white or near-black, then the cells are blurred together so the color
  shifts gradually along the text (dark-edged over a light area, light-edged over a
  dark one). The halo is a 4% outline feathered over 14% of the font size, at most
  75% opaque, and fades to nothing where the text already reads at 3:1 (large-text
  contrast). It is drawn when typing ends, not while the text box is open.
- Copy and Save close the card, like CleanShot X. ⌥ + Copy keeps it open. Show
  in Finder keeps it open.
- While the mouse is on a card: `⌘C` copy, `⌘S` save, `⌘W` close. They are
  Carbon hot keys that exist only during the hover, so other apps keep them.
  `⌘E` annotate, `⌘P` pin. CleanShot X works the same way (shortcuts only
  while the mouse is on the card). Card corners: Pin, Close, Annotate, Show in
  Finder.
- Card drag sends the file URL, so the drop keeps the `Navi … .png` name.
- Corner cards do not close on their own (`autoCloseSeconds` = 0). Close with ✕,
  or Close All Cards (menu, or right-click a card). Cards slide in with a small
  bounce. A fullscreen capture shows the shot and closes it, so macOS plays the
  same shrink as the area overlay. No shutter sound.
- No Restore Closed Card. A closed shot stays in `⇧⌘V` history. `⌘E` on an
  image in that list opens the markup editor (saved marks stay editable); Done
  updates the history item and its open card. `NaviClipboard` reaches capture
  only through `ClipboardFeature.onAnnotate`, wired in the app.
- The Navi menu holds actions only: All-in-One, a Capture submenu (Area,
  Window, Fullscreen, Scrolling, Text, Self-Timer), Record Screen, Paste Last
  Dictation (while talk to type is on), Open History, Close All Cards (only
  while a card is open), the pin items (only while a pin is open), Restart to
  Update (only while an update waits), Settings, and Quit. Every on/off setting
  lives in the Settings window (`Settings…`, `⌘,` in the menu; `App/Sources/SettingsWindow.swift` and `SettingsView.swift`).
  It is a normal macOS window with a sidebar like System Settings: Capture
  (screenshot keys, after a shot, save folder, hide desktop icons), Talk to
  Type (the talk key; its options show only while talk to type is on),
  Vocabulary, History (shortcut, clear), Permissions (an orange dot in the
  sidebar while one is off), and About (version, Check Now for updates).
  Opening it activates Navi; Navi stays a menu bar app with no Dock icon.
  ⌘W or the close button closes it, and it reopens where it was.
- `⌥⇧⌘N` opens the Navi menu at the mouse. The menu shows `⇧⌘3`, `⇧⌘4`, and `⇧⌘5` beside
  their items only while Navi owns those keys. The same menu shows from the
  menu bar icon. It is an AppKit `NSStatusItem` menu, built in `NaviMenu`.
- Clipboard history keeps every type of each copy in `<id>.pasteboard` (binary
  plist, up to 32 MB) and pastes them all back, exactly as copied. The list
  item is a file item when the copy has file URLs (Finder), an image when it has
  an image and only plain text, and text otherwise. Markup Done deletes the
  saved copy, so the new image pastes.
- Navi marks its own pasteboard writes with `NaviPasteboard.ownType`, so the
  clipboard watcher does not add a capture twice.

## UX to copy

- **Maccy (clipboard):** keyboard only. Hotkey, type to filter, Return to paste,
  `⌘1`–`⌘9`, `⌥P` pin, `⌥⌫` delete, `⌥⌘⌫` clear, a preview card beside the
  selected row. Line breaks show as `⏎`. Navi adds scope chips under the
  search field (All, Text, Images, Dictation); Tab and ⇧Tab move between them,
  and each open starts at All. Images include screenshots and recordings.
- **CleanShot X (capture):** crosshair with magnifier and pixel size, snap to
  windows, freeze screen. Corner card: on hover it blurs and shows round Copy and
  Save buttons. Corners: Pin (top left), Close (top right), Annotate or Trim
  (bottom left), Show in Finder (bottom right). Drag the card into any app.
  Markup: arrow, box, filled box, ellipse, line, pencil, highlighter, text,
  counter, blur, pixelate, spotlight, crop. Record bar: mic, options, exact
  width × height, fullscreen, then Record GIF or Record Video.
- **Wispr Flow (talk to type):** hold fn to talk, release to type at the
  cursor. Double-tap fn locks hands-free. A small pill at the bottom of the
  screen with a waveform. A cleanup pass removes filler words and adds
  punctuation. On-device Apple speech first, then a small model for cleanup.

Reference code to read, but **do not copy** (license): `sw33tLie/macshot`
(GPL-3.0) and `lzhgus/Capso` (BSL 1.1). Code you **may copy**, with its MIT
notice kept: `anomalyco/hex`. Ideas to borrow: Shottr's pixel ruler,
Xnapper's backgrounds, and macshot's auto-redact.

## Layout

| Path | Holds |
|---|---|
| `project.yml` | XcodeGen spec. The `.xcodeproj` is generated and gitignored |
| `App/Sources/NaviApp.swift` | Global hot keys, app wiring |
| `App/Sources/AppUpdates.swift` | Sparkle, and when a waiting update may restart Navi |
| `App/Sources/NaviMenu.swift` | Menu bar icon and the Navi menu (`⌥⇧⌘N` opens it at the mouse) |
| `App/Sources/SettingsWindow.swift`, `SettingsView.swift`, `VocabularySettingsView.swift` | Settings window: sidebar pages for capture, talk to type, vocabulary, history, permissions, about |
| `Packages/NaviCore` | `Inbox` (shared history store), `CaptureItem`, `HotKey` (Carbon global hotkeys), shared overlay pieces (`SelectionGeometry`, `SelectionFrame`, `BarStyle`, `HoverTip`, `BackgroundCursor`) |
| `Packages/NaviClipboard` | Pasteboard watcher, Maccy-style panel, paste |
| `Packages/NaviRecording` | Screen recording engine, record bar, camera bubble, overlays, GIF, trim |
| `Packages/NaviDictation` | Talk to type: Talk Key (fn by default), speech, cleanup, pill, paste |
| `Packages/NaviCapture` | Selection overlay and all-in-one bar, ScreenCaptureKit capture, corner cards, `Annotate/`, `Extras/` (pin, OCR, toast), `Scroll/`, `Background/` |
| `windows/` | The Windows app: `Navi.slnx`, `Navi.Core`, `App`, `tests/`, `bench/` |
| `shared-fixtures/` | Files both apps' tests read, such as history files each app wrote |
| `docs/windows-plan.html` | Windows prototype, feature map, keys, plan, decisions |
| `docs/capture-plan.html` | Prototype, feature map, and plan |
| `docs/upstream-hex.md` | Hex as the upstream for talk to type: feature map, sync steps |
| `Packages/NaviDictation/Bench` | Dictation benchmark cases and saved results |
| `tools/dictation-audit/` | Standalone Python 3 trace validator and auditor. Validation is local by default |
| `Packages/NaviPad` | iPhone keyboard and app link: pad state, App Group store, Darwin signals, cleanup diff |
| `iOS/project.yml` | XcodeGen spec for the iPhone app (`NaviPhone`) and the keyboard (`NaviKeyboard`) |
| `Packages/NaviRecording/Bench` | Recording quality benchmark: `quality.sh`, `quality-score.py`, saved results |
| `docs/performance.md` | Speed goal and numbers for every area; capture, recording, and history benchmarks |
| `Packages/NaviClipboard/Bench` | Saved `history-bench` results |
| `telemetry/` | Usage sharing server: Cloudflare Worker and D1 schema (`docs/telemetry.md`) |

`Inbox` keeps items in `~/Library/Application Support/Navi/` (`history.json`
plus `files/`). Items sort by pinned, then by `lastUsedAt`. The newest 200
unpinned items stay, and separately the newest 200 unpinned dictations
(`dictationLimit`), so dictation does not push out clips and captures. Saves run on a background queue (`HistoryWriter`); call
`Inbox.flush()` before the process exits (`applicationWillTerminate` does).
Search ignores case, accents and character width (`SearchCache`; `TextFolder` is a fast
`String.folding` that must give the same bytes, checked by `TextFolderTests`).
New fields on `CaptureItem` must decode from old history
files (use `decodeIfPresent` in `init(from:)`).

## Commands

```sh
xcodegen generate                       # after you change project.yml or add files
~/.local/bin/heavy -- xcodebuild -project Navi.xcodeproj -scheme Navi \
  -configuration Debug -derivedDataPath build.noindex -quiet build
cd Packages/NaviCore && swift test      # unit tests, run directly
cd Packages/NaviCapture && swift test   # capture, markup, stitch, background tests
NAVI_SNAPSHOTS=/tmp/navi-snaps swift test --filter EditorSnapshot  # in NaviCapture: draws the markup editor to PNGs (760/1000/1400 wide, dark and light) and edit after capture (1440 × 900; NAVI_BACKDROP=<png> for a real screen behind it) to check their look
NAVI_TOOLTIP_FRAMES=/tmp/navi-tips swift test --filter TooltipDemo  # in NaviCapture: records the toolbar tooltips as 30 fps PNG frames, for a video
NAVI_TEXT_FRAMES=/tmp/navi-text swift test --filter TextDemo  # in NaviCapture: records the text tool (type, wrap, size, color, side and corner handles) as 30 fps PNG frames
cd Packages/NaviRecording && swift test # recording math, encoder, color, GIF, audio mixdown
Packages/NaviRecording/Bench/quality.sh [clips...]  # recording size and quality against lossless clips (needs ffmpeg with libvmaf, and uv)
cd Packages/NaviDictation && swift test # cleanup rules, fn gestures, Talk Key, fn setting, scoring
cd Packages/NaviDictation && swift run dictation-bench [--audio [--speech apple,parakeet]] [--category long] [--failures] [--save]
NAVI_LIVE_OUT=/tmp/live.json swift test --filter LivePreviewReplay  # in NaviDictation: plays spoken audio in real time through LiveDictation and checks the live words
cd Packages/NaviDictation && swift run -c release dictation-bench --latency [--failures]  # release-to-text time for 3 s to 60 s dictations, live and not
cd Packages/NaviPad && swift test       # iPhone pad state, store, cleanup diff
cd iOS && xcodegen generate && xcodebuild -project NaviPhone.xcodeproj -scheme NaviPhone \
  -destination 'generic/platform=iOS Simulator' -derivedDataPath build.noindex build  # iPhone app; a device build needs DEVELOPMENT_TEAM
cd Packages/NaviClipboard && swift run -c release history-bench [--sizes 200,1000,5000] [--corpus ascii|mixed] [--save]  # History list benchmark
NAVI_HISTORY_SNAPSHOTS=/tmp/navi-history swift test --filter HistorySnapshot  # in NaviClipboard: draws the ⇧⌘V panel to PNGs (each scope, and the order after a dictation)
swift scripts/comments.swift [--fix]  # fails on any comment in Swift code; --fix removes them
scripts/build-svt-av1.sh  # rebuilds the AV1 encoder library behind Small file (needs uv)
cd Packages/NaviRecording && NAVI_SMALL_FILES=<a.mp4,b.mp4> swift test -c release -Xswiftc -enable-testing --filter SmallFileBench  # size and time of small files, written beside the originals
scripts/tests/run.sh    # release script tests (plan, notes HTML, Sparkle signature checker, PR title)
scripts/pr-title-check.sh "fix(capture): …"  # checks a PR title the way CI does
MODE=dry-run VERSION=9.9.9 BUILD=1 NOTES=x SKIP_TESTS=1 scripts/ci-release.sh  # release without Apple keys; nothing published
cd telemetry && npm test                # usage server tests (Node 24, node:sqlite stands in for D1)
cd telemetry && npx wrangler deploy     # deploy the usage server (Cloudflare login needed)
cd windows && dotnet test Navi.slnx     # Windows build: Core tests, run on this Mac (.NET 10 SDK in ~/.dotnet)
windows/scripts/history-bench.ps1 [-Baseline origin/main] [-Sizes 200]  # on Windows: history store benchmark, old code against new (docs/performance.md)
cd windows && dotnet run -c Release --project bench/History.Bench -- [--sizes 200,1000,5000] [--snapshots <folder>]  # on Windows: Win+V search, picker, and thumbnail times on synthetic history, on a hidden desktop
cd windows && dotnet build App/App.csproj  # builds the WPF app on the Mac; it runs only on Windows
windows/scripts/dev.ps1 [fresh|stop]    # on Windows: build and run Navi Dev
scripts/dev.sh          # build and run Navi Dev in place of Navi (fresh: wipe it first; stop: back to Navi)
swiftc -O -swift-version 5 scripts/frame-probe.swift -o /tmp/frame-probe && /tmp/frame-probe --runs 3  # records the screen at 120 fps, presses ⇧⌘4, saves every changed frame as /tmp/navi-frames/runN/<ms since key>.png (needs an unlocked screen and a non-sandboxed shell)
```

Releases live on GitHub (`donovanhiland/navi` is public) and are built on
GitHub Actions (`.github/workflows/release.yml`). It runs every night at 10:00
UTC and goes to everyone (no separate nightly channel). A Linux `plan` job runs
`scripts/release-plan.sh`: when `main` has no commits since the last `v*` tag it
stops, before a Mac starts or a key loads; otherwise it picks the next patch
version, the build number (the commit count of `main`, so it only grows), and the
notes (commit subjects since the last tag). The `release` job on `macos-26` runs
`scripts/ci-release.sh` on that exact commit: test every package, archive with
`MARKETING_VERSION` and `CURRENT_PROJECT_VERSION` set on the command line, sign
with a "Developer ID Application" certificate, notarize (`notarytool`, App Store
Connect API key), staple, check the app, sign the update with the Sparkle key
(EdDSA; public half is `SPARKLE_PUBLIC_KEY` in `project.yml`, which fills `SUPublicEDKey`), write `appcast.xml`,
and make the release with the tag on the built commit. Nothing is committed, so
the versions in `project.yml` are only for local builds. A failed step stops it
before anything is published. To release now, push to `main` and run
`scripts/release.sh [<version> ["<notes>"]]` (or Actions → Release → Run
workflow). Secrets (`DEVELOPER_ID_P12`, `DEVELOPER_ID_P12_PASSWORD`,
`ASC_KEY_P8`, `ASC_KEY_ID`, `ASC_ISSUER_ID`, `SPARKLE_PRIVATE_KEY`) are set once
with `scripts/release-secrets.sh`. CI does not use Xcode cloud signing: cloud
signing for Developer ID does not work with an API key. Actions in workflows are
pinned to full commit SHAs.

`scripts/ci-release.sh` has three modes (`MODE`): `publish` (default),
`rehearse` (real keys and notarization, nothing published; the workflow's
"rehearse" box, to check the secrets), and `dry-run` (no Apple keys: ad hoc
signature, no notarization, a throwaway Sparkle key unless one is given,
nothing published). Every mode checks the app (bundle ID, version, build,
`SUFeedURL`, `SUPublicEDKey`, mic and camera entitlements, hardened runtime,
signature; signed modes add Developer ID team, stapled ticket, Gatekeeper)
and checks the feed with `scripts/sparkle-check.swift`, which verifies the
Ed25519 signature with CryptoKit the way Navi does. `publish` also downloads
the published feed and zip and checks them again. Sparkle's `generate_appcast`
leaves the signature out when the key does not match the app's key; the checks
stop on that.

Pull requests: `.github/workflows/ci.yml` runs on each PR and push to `main`:
every package's tests, an unsigned Debug build, a release dry run, and the
release script tests (`scripts/tests/run.sh`: release plan, notes HTML, and the
signature checker against Sparkle's `sign_update`; `shellcheck`). `Check` sums
them up and is the one status to require. On a PR that touches only `windows/`,
`telemetry/`, `docs/`, or the root Markdown files, the Mac job is skipped and
`Check` still passes; `scripts/ci-needs-mac.sh` holds the list, and any path not on it runs
the Mac job. All Mac checks share one job, so a run waits for one Mac, and each check runs
even when an earlier one failed. Pushes to `main` always run everything. `CONTRIBUTING.md` and
`.github/pull_request_template.md` say what a PR needs (one problem, Problem /
Change / Verification, screenshots for UI).

### Merge when green

Agents work on a branch, open a PR, and squash-merge it themselves once `Check` and
`PR title` pass on its newest commit. Never push to `main`. A merge does not publish by
itself, but the next nightly release sends it to everyone, so merge only what is ready.

- Ask Donovan before you merge a change to:
  - `.github/`, the release, signing, and update scripts and keys, or entitlements;
  - what decides if a check passes: `scripts/ci-*.sh`, `scripts/comments.swift`,
    `scripts/pr-title-check.sh`, `scripts/tests/`, lint and SDK settings;
  - sign-in or access, the usage server's database (`telemetry/schema.sql`), or how saved
    history is stored or deleted;
  - this section.
- UI changes still need Donovan's check first (see Rules). New features and changed defaults
  still need a yes first (`CONTRIBUTING.md`).
- Never delete, skip, or loosen a test or a check to get green, and never merge past a red or
  missing check, even when GitHub lets you.
- "The job was not acquired by Runner" means GitHub had no Mac free and the job never ran. Rerun
  the failed jobs (`gh run rerun <run-id> --failed`). It is not a pass.
- If `main` goes red after your merge, find the cause and open a fix PR.

### Commits and PR titles

The repo allows only squash merges. The PR title becomes the one commit on
`main` and one line in the release notes, with ` (#<number>)` added. The PR
body becomes the commit body.

- PR title: `type(scope): what changed`, in plain words a user understands.
  Example: `fix(capture): area shots keep the last pixel row`.
- Types: `feat`, `fix`, `perf`, `refactor`, `docs`, `test`, `ci`, `build`,
  `chore`, `revert`. Scope is optional: lowercase letters, digits, dashes,
  such as `capture`, `history`, `dictation`, `recording`, `release`.
- Describe the result, not the work: "area shots keep the last pixel row", not
  "update CaptureGeometry".
- 100 characters or fewer, no period at the end. `!` after the scope marks a
  change that breaks something.
- The `PR title` workflow (`.github/workflows/pr-title.yml`) runs
  `scripts/pr-title-check.sh` when a PR opens or its title changes. Run the
  script before you open a PR.
- Commits inside a PR are squashed, so their messages are not checked. Use the
  same format for them anyway.
- `chore(release):` lines are left out of the release notes.

Share
`https://github.com/donovanhiland/navi/releases/latest/download/Navi.zip`.
Navi checks `…/releases/latest/download/appcast.xml` daily and from Settings, About,
"Check Now". Debug builds never update themselves.

**Installing a waiting update** (`App/Sources/AppUpdates.swift`; the rules are
`NaviCore`'s `UpdateRestart`). Sparkle installs a silent update only when the app quits,
so Navi takes over the install (`willInstallUpdateOnQuit` returns true):
- When Navi is idle, it restarts by itself: automatic updates are on, no key or mouse for
  5 minutes, and nothing is busy, on two checks in a row a minute apart with no sleep
  between them. Unknown counts as busy.
- Busy (`AppDelegate.updateHolds`): recording, dictation, an open editor, trim, or trace
  note, a capture, a save, a question or a missing permission Navi asks for at launch, any
  open Navi window, a card, a pin, or a speech model loading. A new feature that can lose
  work or show something must be added there.
- "Restart to Update" shows in the menu, and in About in place of Check Now (Sparkle
  checks nothing while an update waits). It ignores idle time, cards, pins, and windows,
  but is dimmed with the reason while work would be lost (`UpdateHold.losesWork`).
- Sparkle's installer sends the quit, so `applicationWillTerminate` runs as usual.
  `applicationShouldTerminate` checks once more and refuses that quit if Navi became busy.
  That holds for an install from Sparkle's own window too. It never refuses the user's own Quit,
  a log out, or a shutdown. After a refused quit Sparkle still means to reopen Navi, so the next
  Quit installs the update and opens Navi once more. Sparkle has no public call to change that.

The app icon is drawn by `scripts/make-icon.swift` into
`App/Assets.xcassets/AppIcon.appiconset`. The iPhone icon is the same drawing,
full bleed and with no alpha (iOS rounds the corners):
`swift scripts/make-icon.swift iOS/App/Assets.xcassets/AppIcon.appiconset/AppIcon.png 1024 ios`.

To build a shareable copy without releasing it, run `scripts/share.sh`. It archives Release,
then Xcode signs it with Developer ID, notarizes it with the Apple account
signed in to Xcode, and staples it. Output: `dist/Navi.zip`. Not
TestFlight or the App Store: both need the app sandbox, which blocks the system
shortcut and paste features.

The iPhone app goes to TestFlight with `scripts/testflight.sh [build-number]`.
It archives `NaviPhone` (with the keyboard) for team `77SAW76597`, lets Xcode
register the IDs and the App Group and make the profiles
(`-allowProvisioningUpdates`), and uploads it with the Apple account signed in
to Xcode. That account needs the Admin or App Manager role, and App Store
Connect needs an app for `com.donovanhiland.navi.ios`. The build number
defaults to the time (`yyyyMMddHHmm`); the version is `MARKETING_VERSION` in
`iOS/project.yml`.
`iOS/AppStore/testflight.md` holds the TestFlight text (description, what to
test, review notes, privacy answers); `docs/privacy.md` is the privacy policy.

Debug iPhone builds launched with `-NaviDemo YES` play a scripted dictation
(`DemoScript`) through the real keyboard and app link, with no speech model
needed: the mic session turns on at launch and the pad shows live words, the
cleanup, and the typed text. Release builds leave it out (`#if DEBUG`). The App
Store screenshots (1320 × 2868) and app preview (886 × 1920) in
`iOS/AppStore/` come from Simulator captures of that mode
(`scripts/appstore-media.sh <captures-folder>`; the script lists the files).

Test locally with `scripts/dev.sh`. It quits Navi, builds, and runs Navi Dev
(they share shortcuts, so one runs at a time). `scripts/dev.sh fresh` wipes
Navi Dev's permissions, settings, and history first, to test first-run setup.
`scripts/dev.sh stop` quits Navi Dev and reopens Navi. Builds go to
`build.noindex/` so Spotlight lists only the installed Navi. Navi Dev keeps its
history in `~/Library/Application Support/Navi Dev`.

Debug builds are a separate app, **Navi Dev** (`com.donovanhiland.navi.dev`),
signed with the Apple Development certificate, team `77SAW76597`. Release
builds are **Navi** (`com.donovanhiland.navi`), signed with Developer ID by
Xcode's cloud signing during export (no Developer ID private key on this Mac).
macOS ties permissions to the signature, so the two apps get separate
permissions. Donovan's own copy is the release in `/Applications`. `App/Navi.entitlements` (generated from `project.yml`) holds the
microphone and camera entitlements that the hardened runtime needs. Keep a stable signature so macOS keeps the Accessibility and
Screen Recording permissions between builds.

Windows ships in the same GitHub release, with the same version. `release.yml` builds
it on `windows-latest` (`windows/scripts/package.ps1`: self-contained x64 and ARM64,
Velopack), installs, updates, and uninstalls it (`install-test.ps1`), and after the Mac release is out
`scripts/windows-publish.sh` adds the installers, update packages, and feeds. A Windows failure never stops the Mac
release; rerun the failed jobs to add Windows later. The app checks GitHub daily
(`windows/App/Updater.cs`). Windows builds are not code signed yet, and the release
notes call them a preview until the capture features work.

## Windows

A second native app with the same features, look, and behavior, under `windows/`.
`docs/windows-plan.html` is the source of truth: a clickable Windows prototype, the
feature map (Mac way and Windows way for every feature), the key map, steps W0 to W7,
and decisions D1 to D10. All ten recommendations were approved on 2026-11-16.

Status: **W0 in progress; W1, W2, and W5 built; W3, W4, and W6 partly built.**
`Navi.Core` (history, settings, key map, key plan, selection math, magnifier placement,
history filter, PNG encoder, file names, markup geometry, scroll stitcher, backdrop
layout, dictation text, menu model) is built and tested. All of the below was checked
on a Windows 11 PC with 4K and portrait 150% displays:

- **Capture (W2):** `Win+Shift+S` freezes every display and dims it. The window under
  the cursor is spotlit with a purple ring and an app name and size pill that glides
  between windows; a click takes that window with nothing on top of it (`WindowShot`,
  `PrintWindow` with full content, frozen-screen fallback), a drag takes an area,
  Space switches to window mode, Esc or right click cancels. The magnifier follows the
  cursor (`MagnifierPlacement`). `PrtSc` takes the display under the mouse. Shots copy
  to the clipboard (CF_DIB first, PNG added when encoded), save a `screenshot` item,
  and show a corner card (`CornerCards`: Copy, Save, Pin, Annotate, Show in Explorer,
  Close, Ctrl+C/S/P/E/W while hovered, drag out, right-click menu with Copy Text and
  Background). Cards, pins, pickers, bars, the pill, and toasts are
  `WDA_EXCLUDEFROMCAPTURE`, so they never show in a shot. Hide Desktop Icons hides the
  real icons for the grab (D8). Pickers take focus back if another app grabs it in
  their first 400 ms, and give it back to the previous window on Esc.
- **All-in-one (`Ctrl+PrtSc`):** the Mac bar with Area, Window, Fullscreen, Scrolling,
  Text, Color, Record, Timer, and Cancel (`AllInOneBar`).
- **Extras and scrolling (W4, part):** pin to screen (`PinBoard`), Capture Text on
  `Ctrl+Alt+Shift+T` with Windows OCR (D7, `TextRecognizer`), self-timer
  (`Countdown`), Pick Color on `Ctrl+Alt+Shift+C`, toasts (`Toast`), scrolling capture
  on `Ctrl+Alt+Shift+4` (`ScrollCapture`, `ScrollStitcher`), and the background tool
  (`BackdropEditor`: the Mac gradients, padding, corners, shadow, aspect, auto
  balance). Not built: QR codes, background pictures and presets.
- **Markup (W3, part):** `MarkupEditor` has every Mac tool and letter, the eight
  colors, three sizes, select, move, delete, restyle, undo and redo; Done updates the
  history item and the card. Not built: resize handles, rotate, flip, resize, combine,
  `.navi` files, and editing in place.
- **History (W1):** `ClipboardWatcher` keeps text and images (skips Navi's own
  `Navi.Own` copies and password manager items). `Win+V` opens `HistoryPicker` at the
  mouse with the Maccy keys, scope chips, and a preview; Enter pastes into the window
  that was in front. `Inbox` changes its list on the UI thread and hands a snapshot to
  `HistoryWriter`, like the Mac: `history.json`, new image files, hashes, and deletes run
  in the background, in order, and a newer snapshot replaces one that has not started.
  `Inbox.Flush()` waits for all of it; `NaviApp` calls it on quit, session end, and
  process exit, so any new exit path must too. `FilePath` waits for that file's write. A
  new item's hash is empty until the writer fills it in. An image that cannot be written
  leaves the list after `AddFile` has returned.
  The picker is one window, built when Navi is idle, kept filled off screen, and moved to the
  mouse on `Win+V`. It binds the rows in view first (`HistoryRow`, reused) and the rest in
  small batches; only the rows that changed are redrawn. While open it also checks every
  100 ms which window is in front, because Windows does not always say when focus leaves.
  `HistorySearch` ignores case and
  accents, and character width and curly quotes too: plain ASCII text is searched as it is,
  other text through a folded copy that lives as long as the text (`SearchFold`). When a
  character or the Windows language is outside what `SearchFold` covers (Japanese, Korean,
  Turkish, Nordic, and a few more), the slower culture comparison decides, so nothing it
  finds is missed; `HistorySearchTests` checks that. `HistoryThumbnails` keeps at most
  48 MB of thumbnails in memory and a small copy of each large picture in
  `<id>.preview.png`, valid only while its file time equals the picture's. A copied bitmap
  is encoded off the UI thread; `Win+V` waits for it (`ClipboardWatcher.Settle`).
- **Talk to type (W5):** hold Right Alt (Right Ctrl in Settings) through the keyboard
  hook; the mic is read with WASAPI (`AudioCapture`), Parakeet TDT 0.6B v3 int8 runs
  on the CPU through sherpa-onnx (`SpeechModel`, `Transcriber`; the model downloads
  once, 650 MB, to `%LOCALAPPDATA%\Navi\Models` on the first key press, and leaves
  memory after 15 idle minutes), `DictationText` cleans the text, `DictationFormatter`
  formats it with the Mac's rules (Write Numbers as Digits, Format Spoken Lists, and Spoken Punctuation in
  Settings; digits also show in the live words), and `Dictation` pastes it as plain text with Windows line breaks. In a
  terminal window or a one-line text box (`PasteLines`) the lines are joined into one
  ("Groceries: Eggs, Milk"), so a line break never runs a command or cuts the text;
  the history keeps the lines. `Dictation` also puts the old clipboard back (`ClipboardSnapshot`). Tap to lock, Esc
  cancels, silence is skipped. Not built: live words, sentence passes while talking,
  model cleanup, a microphone kept ready, the AltGr check, and Paste Last Dictation.
  Settings leaves out Better Cleanup and Keep Microphone Ready until they work.
- **Vocabulary (W5):** the Mac's list, file format, Settings page, and learning rules
  (`VocabularyStore`, `VocabularyPage`; `WordWatcher` reads the history 5 s after it
  changes, off the UI thread, only while Talk to Type is on). `VocabularyCorrector` fixes the
  text right after Parakeet and before cleanup and formatting, and the list goes to
  `DictationFormatter` as `ProtectedTerms`, so "Level Three" keeps its word. It has no sound scores, so it is
  stricter than the Mac: a dictionary word is never replaced, not even for an added word; a
  non-word must sound the same (`SoundKey`), with one vowel off allowed from 7 letters and two
  from 9; two list words that fit equally mean no swap; names the dictionary knows only get
  their capital. The dictionary is the Windows spell checker (`WindowsWordList`, `ISpellChecker`:
  offline, nothing to ship or download). Only words near a list word are looked up, so it adds
  about 1 ms to 200 words, and it loads on the key press. With no dictionary for the user's languages, only
  exact spellings are fixed. sherpa-onnx hotwords were tried and left out: they need beam search
  and turned "the cloud flare" into Cloudflare.
- **Recording (W6, part):** `Ctrl+Alt+Shift+5` picks an area, shows the record bar
  (Mic, Fullscreen, size, Record), and records H.264 MP4 at 30 fps with the cursor and
  AAC sound (computer audio and the mic, mixed) through Media Foundation
  (`ScreenRecorder`, `MediaWriter`). The tray icon turns into a stop button. No camera,
  click and key overlays, GIF, or trim yet.

Speed: the screen is read with DXGI desktop duplication (`DesktopDuplication`, GDI
`BitBlt` fallback, closed after 10 idle minutes), the keyboard hook has its own
thread, PNGs encode in parallel row bands, the area picker redraws only what changed,
and everything after the grab runs off the UI thread. Each step logs to `timing.log`
in the data folder (`Timing`). Numbers are in `docs/performance.md`.

Not built yet: the rest of W3, W4, and W6 listed above, and changing shortcuts in
Settings. The app targets `net10.0-windows10.0.22621.0` for the WinRT OCR API.

- **Stack (D1):** C# on .NET 10 with WPF, UI written in code (no XAML), Win32 through
  `LibraryImport` for now. Windows 11 22H2 and later, x64 and ARM64 (D9).
- **Same files as the Mac:** `Navi.Core` reads and writes the Mac `history.json` format
  (dates are seconds since 2001-01-01, IDs are uppercase UUIDs, missing optional fields
  are left out). `shared-fixtures/history/` holds a file in the Mac format and the same
  items as the Windows app writes them. Both test suites read both files
  (`SharedFixtureTests` on the Mac, `HistoryFormatTests` on Windows), so a format change
  on either side must keep both passing. A new `CaptureKind` must be added on both
  sides. History lives in `%APPDATA%\Navi` (`Navi Dev` for Debug builds), with
  `settings.json` beside it.
- **Look (D4):** every Navi surface copies the Mac one (sizes, colors, radii, timings,
  words). Navi's windows get Windows title bars. The font is Segoe UI Variable.
  Shared values are in `windows/App/NaviTheme.cs`.
- **Menu:** the tray icon opens the Navi menu, in the Mac order (`NaviMenuModel`,
  tested against it), above the tray. Settings pops up in the same place. Items not
  built yet on Windows show dimmed.
- **Usage sharing:** the protocol in `docs/telemetry.md`, like the Mac. `TelemetryLog`
  (`Navi.Core`) counts events per local day in `telemetry.json` beside `settings.json`
  (`launch` at start, and one per item the `Inbox` adds or bumps, through
  `Inbox.Added` and `TelemetryEvents.For`), keeps 60 days, and builds the report (the
  last 7 days with counts, none older than 30). `App/Telemetry.cs` sends it 10 s after
  launch, then at most once an hour while something new was counted, only while Share
  Usage is on and the first-launch question (`UsagePrompt`) was answered; closing that
  question without an answer asks again next launch. Turning it off posts
  `/v1/forget`. Settings, About has Share Usage. A right-click on Settings… in
  the tray menu opens the Navi Usage window (`UsageWindow`, `GET /v1/usage`). The
  server address is `Telemetry.Endpoint`.
- **Keys (D3):** Shortcut Style in Settings. Windows keys by default: `Win+Shift+S`
  area (Space for window), `PrtSc` fullscreen, `Ctrl+PrtSc` all-in-one, `Win+V`
  history. Mac-style: `Ctrl+Shift+3/4/5`. Both: `Ctrl+Alt+Shift+4/T/5` for scrolling,
  text, record, and `Ctrl+Alt+Shift+N` for the menu at the mouse. The table is
  `KeyMap` in `Navi.Core`. `HotKeyPlan` picks the keys to take: only built actions,
  and the system screenshot keys (`PrtSc`, `Ctrl+PrtSc`, `Win+Shift+S`) only while
  "Use PrtSc and Win+Shift+S" is on. Those go through a low-level keyboard hook
  (`KeyboardHook`), because Explorer owns `Win+Shift+S` and `RegisterHotKey` fails
  for it; the hook swallows the key before Explorer and Snipping Tool see it. Windows
  removes the hook when Navi quits or crashes, so the keys go back with no watchdog
  and no registry change. Any shortcut with Win (such as `Win+V`) also goes through the
  hook, since Explorer owns those. Other keys use `RegisterHotKey` (`HotKeys`). The hook
  runs on its own thread, so a busy UI thread can never make Windows drop it.
- **Talk to type (D2):** hold Right Alt (Right Ctrl on AltGr layouts), with a menu
  mask key so the Alt menu never opens. Cleanup uses rules, plus an optional
  download of a small local model (D5).
- **Gaps:** notifications in recordings need a spike first (D6); hide desktop icons
  hides the real icons for about 150 ms (D8); OCR starts with `Windows.Media.Ocr` (D7).
- **Testing (D10):** `Navi.Core` and future `*.Logic` projects target plain `net10.0`
  and run on this Mac. The UI needs a Windows 11 ARM VM in Parallels (not installed
  yet) reached over SSH. CI: `.github/workflows/windows.yml` on `windows-latest`.
- **Screenshots and video without a VM:** `.github/workflows/windows-media.yml` builds
  Release on `windows-latest` and runs `windows/scripts/capture-media.ps1`. The script
  drives the real app with real key presses and clicks (rows found through UI
  Automation), saves PNGs, and records the screen with ffmpeg. The run's
  `windows-media` artifact holds them. Run it from the Actions tab, or push to a
  `media/**` branch.

## Rules

- No comments in Swift code. CI runs `swift scripts/comments.swift` and fails on any
  comment. Allowed: `// swift-tools-version` in `Package.swift`, and a license header at
  the top of a file (it must say Copyright and License).
- `@MainActor` on UI and state types. Swift 6 strict concurrency must build
  with no warnings.
- Put pure logic in packages with unit tests (Swift Testing). Test `NaviCore`
  changes with `swift test`.
- After a UI change, build, run, and ask Donovan to check it. Your terminal
  cannot take screenshots of the real screen.
- Skip pasteboard items marked private by password managers (nspasteboard.org
  types).
- Update this file when a decision changes. Write the current state, not the
  history.

## Brain

The project note is `~/Developer/personal/personal-assistant/projects/navi.md`.
It keeps a short summary and status. Put details here, in the repo.
