# Performance

## Speed goal

Goal: every area of Navi is at least 2× faster than `main` at `ce7cc78`. Each number below is a median, measured on an Apple M5 Pro with macOS 27.0.1, release build, with the old and new code run one after the other on the same machine.

| Area | What is timed | Before | After | Faster |
|---|---|---:|---:|---:|
| Capture | PNG of a 3K area (`png-encode-area-3k`) | 24.2 ms | 4.1 ms | 5.9× |
| Capture | PNG of a full 5K screen (`png-encode-full-5k`) | 117 ms | 17.6 ms | 6.7× |
| Capture | Screen freeze source (`SCShareableContent`, warm) | 20 ms | 8 ms, or none with the fast path | 2.5× |
| Capture | Window shot wait before the capture | 150 ms | 0 ms when the app is still active | — |
| Capture | Selection overlay redraw per mouse move, 3K screen | 7–13 ms (full screen) | only changed rects; the dim and ring are GPU layers | — |
| Markup | Frame while drawing or moving a mark, 5K (`markup-drag-*`) | 10.9 ms | 0.45 ms | 24× |
| Markup | Save markup (`markup-store-save-3k`) | 51.4 ms | 8.2 ms | 6.3× |
| Markup | Open edit after capture (`editor-open-*`) | 34 ms | 19 ms, window on screen at about 10 ms | 1.8–3× |
| Background | Render, 3K (`background-render-3k`) | 62.7 ms | 12.0 ms | 5.2× |
| OCR | First Capture Text after a macOS update | 25–40 s | about 0.1 s (warmed in the background) | — |
| Scroll capture | Frames per second while scrolling | about 5.5 | about 11 | 2× |
| History | See Current numbers below | | | 2–40× |
| Clipboard | TIFF copy to history, total (`watcher-image-tiff-total`) | 29.3 ms | 5.5 ms | 5.3× |
| Recording | GIF, 75 frames | 550 ms | 130 ms | 4.2× |
| Recording | Trim export, 2.5 s | 19.5 ms | 4.5 ms | 4.3× |
| Dictation | Release to text | done in #21 | | |

Not at 2×: warm OCR (about 75 ms, all inside Vision), scroll frame registration (about 7.5 ms, Vision), audio mixdown of short clips (about 12 ms of fixed AVFoundation cost), and recording stop (about 8 ms, `finishWriting`).

### Dictation and files, December 2026

Apple M4 Pro, macOS 26.5.2, release build, `main` at `f31ae89` against the change. Dictation is one real-time run per clip of 48 kHz speech that ends on the last word, with other work running on the Mac.

| What is timed | Before | After | Less time |
|---|---:|---:|---:|
| End of speech to text, 2.4 s clip | 118 ms | 50 ms | 58% |
| End of speech to text, 10.5 s clip | 526 ms | 79 ms | 85% |
| End of speech to text, 30.4 s clip | 608 ms | 49 ms | 92% |
| End of speech to text, 65.5 s clip | 396 ms | 83 ms | 79% |
| CPU time of the whole latency bench | 37.2 s | 14.8 s | 60% |
| 400 MB recording to history (`InboxFileBench`) | 2300 ms, main thread | 2.4 ms | 99% |

- **Dictation** (`SampleReel`): the 48 kHz to 16 kHz conversion costs about 6 ms per second of audio. Every pass, every live-words read and the release converted from the start or the last 10 s. Now settled audio is converted once, and only the newest audio plus 0.25 s of context is converted again. It starts on a frame that lines up with a 16 kHz sample, so the result matches a full conversion (`reelMatchesFullConversion`).
- **Recordings** (`Inbox.add(fileAt:)`): the file is copied off the main thread (an instant clone on APFS) and hashed in the background, not read into memory, hashed and written on the main thread.
- **Clipboard copies** (`PasteboardFiles`): the full copy is encoded and written in the background. Paste, delete and quit wait for a write that is still running.
- **Markup Done and Background Apply**: the PNG is encoded off the main thread.

### Capture and markup benchmarks

```sh
cd Packages/NaviCapture
NAVI_BENCH=1 swift test -c release -Xswiftc -enable-testing --filter SpeedBench
NAVI_BENCH=1 swift test -c release -Xswiftc -enable-testing --filter UIPathBench
```

`NAVI_BENCH_IMAGE=<png>` uses a real screenshot instead of the synthetic one. `UIPathBench` opens real windows; its draw times are only real while the screen is unlocked.

`PNGEncoder` (NaviCore) writes PNGs in parallel: the image is split into row bands, each band is filtered and deflated (zlib level 3) on its own core, and the bands are joined with sync flushes into one zlib stream. It keeps the color profile, the DPI, and the exact pixels, and drops the alpha channel when every pixel is opaque. Images with more than 8 bits per channel use ImageIO.

### Idle cost

Goal: Navi uses no measurable CPU while nothing is on screen. Two things broke it, and both lasted until quit:

- A capture that ended while the window ring was still gliding left its 120 Hz timer running. Each such capture added one.
- The dictation pill's glow kept drawing at the display's frame rate after the pill faded out, from the first dictation on.

Rule: an animation stops with its window. A repeating `Timer` invalidates itself when its owner is gone, a `CADisplayLink` is invalidated when its window closes (it holds on to its view, and it stops firing once the window is hidden, so it cannot end itself), and a hidden panel with a `TimelineView` gives up its content view.

Same steps on the same Mac (10 captures cancelled mid-glide, then one dictation), then `top`:

| | Before | After |
|---|---:|---:|
| CPU after the captures | 3.0% | 0.0% |
| CPU after the dictation | 24.8% | 0.0% |

A copy that had run for five days had used 25 hours of CPU time. To check a running copy: `top -l 3 -s 3 -pid $(pgrep -x Navi) -stats cpu,idlew`, and `sample Navi 3` to see what is running.

### Learning words

`WordLearner.repeatedWords` reads the history off the main thread; only the dictionary lookups stay on it. Reading took 12 ms of the main thread for 114 short texts, and 3.7 s for 200 texts of 20,000 characters, 5 s after every change to the history.

### Screenshot flow

The app logs each step under category `Timing`:

```sh
log stream --level info --predicate 'subsystem == "com.donovanhiland.navi" AND category == "Timing"'
```

`select →` steps start at the shortcut; `shot →` steps start at mouse up.

Live numbers in the real app (M5 Pro, 3K screen, Debug build with `SWIFT_OPTIMIZATION_LEVEL=-O`, median of four warm runs; "first" is the first shot after launch):

| Step | Before | After |
|---|---|---|
| Shortcut to overlay and frozen screen ready | 131 ms (first 602 ms); the overlay showed the live screen first, then the frozen screen | 67 ms (first 165 ms), shown together |
| Mouse up to corner card on screen | 72 ms | 38 ms |
| Mouse up to edit-after-capture editor on screen | 74 ms (first 620 ms) | 45 ms (first 72 ms) |

With Hide Desktop Icons on, the shortcut took the slow path until November 2026: the overlay showed the live screen at once, the window ring faded in over 0.14 s, and the magnifier came last. Now it takes the fast path too (the filter also leaves out Finder but keeps its real windows). Recorded with `scripts/frame-probe.swift` at 120 fps, plus `Timing` medians of 20 presses 3 s apart:

| Hide Desktop Icons on | Before | After |
|---|---|---|
| Shortcut to the last part on screen (frames) | 152 ms warm, 418 ms first | 129–201 ms, everything in one frame |
| Shortcut to overlay on screen (`Timing`) | — | 81 ms (Debug), 75–84 ms (`-O`); first after launch 140–250 ms |

Of those 81 ms, about 70 ms is ScreenCaptureKit's capture; key to handler is 2–3 ms and session setup 6 ms. Optimizing the build does not change it. A standalone capture takes about 46 ms when called back to back and about 130 ms after 20 s idle. Warming it with an extra capture would flash the purple screen-capture dot in the menu bar, so Navi does not.

Plain Debug builds do not optimize `PNGEncoder`, so the card step is slower there than with ImageIO. Measure with `-O` or Release.

### Recording size and quality

Apple M4 Pro, macOS 26.5.2, December 2026. Each clip is a lossless 3024 × 1964 picture (code-5k is 5120 × 2880) of 6 to 10 s, sent through the real `RecordingSink`. "Before" is the encoder settings of `main` at `05d1b99` on the same frames. Every frame is scored.

| Clip | Size before | Size now | Smaller | VMAF mean | VMAF worst frame | Text (dB) | Color error (ΔE) |
|---|---:|---:|---:|---|---|---|---|
| Still page, moving cursor, 60 fps | 3.66 MB | 0.56 MB | 6.5× | 96.40 → 96.49 | 92.8 → 96.2 | 37.5 → 40.1 | 0.47 → 0.38 |
| Web page with animation, 30 fps | 6.26 MB | 0.86 MB | 7.3× | 97.33 → 97.37 | 91.7 → 96.1 | 39.3 → 42.8 | 0.40 → 0.35 |
| Colored terminal text, 30 fps | 4.14 MB | 0.80 MB | 5.1× | 95.40 → 96.32 | 92.4 → 95.6 | 29.3 → 30.8 | 2.42 → 2.09 |
| Window dragging, 60 fps | 24.26 MB | 14.47 MB | 1.7× | 97.91 → 97.95 | 90.4 → 95.7 | 33.6 → 35.9 | 1.10 → 0.94 |
| Fast code scrolling, 30 fps | 11.99 MB | 8.36 MB | 1.4× | 97.80 → 98.20 | 92.2 → 95.7 | 33.9 → 36.6 | 1.18 → 0.98 |
| Code scrolling at 5K, 30 fps | 9.74 MB | 6.47 MB | 1.5× | 78.87 → 98.42 | 74.7 → 96.2 | 27.9 → 36.2 | 2.00 → 0.99 |
| Full-screen nature footage, 30 fps | 13.11 MB | 13.00 MB | 1.0× | 91.38 → 93.24 | 82.9 → 91.9 | 36.9 → 37.4 | 1.97 → 2.00 |

The median over the six screen clips is 3.4×. Text is the RGB signal-to-noise ratio of a 1000 × 600 text crop.

- **VMAF does not reach 100 here.** A lossless 4:2:0 copy scores 97.95 on the terminal clip and 98.41 on the web clip, and a still picture scores 97.4 against itself.
- **Smaller is possible with other formats.** Five clips (no 5K), every frame scored, against "before". Hardware HEVC with a moving quantizer of 27 is 6.2× smaller at the median, with sharper text and better worst frames, but a lower VMAF mean on window dragging (95.96) and the web page (97.06). SVT-AV1 run on the finished file (preset 8, CRF 40, screen tools) is 15.9× smaller, with sharper text but a VMAF mean 0.5 to 2.5 lower. Navi uses H.264 because it plays everywhere: Macs before M3 and iPhones before 15 Pro have no AV1 decoder, and HEVC needs hardware or an extension on Windows.
- **What was tried and dropped.** Frame reordering: 23 to 43% larger. An offline second pass: 0 to 5% smaller. A key frame every 2 s: up to 3× larger on a still page.
- **The cost.** An exact seek takes up to about 0.6 s at 60 fps (it was under 0.11 s), because key frames are 10 s apart.
- **Real time.** A 10-minute 3024 × 1964 recording at 60 fps with sound kept all 36,000 frames. Picture and sound both end at 600.0 s. It used 9% of one core and 177 MB more memory, and the file closed in 76 ms after the stop.

```sh
Packages/NaviRecording/Bench/quality.sh          # all clips; STEP=10 for a quick look
cd Packages/NaviRecording && NAVI_ENDURANCE_SECONDS=600 swift test -c release -Xswiftc -enable-testing --filter EnduranceBench
```

Results are in `Packages/NaviRecording/Bench/results/`. The footage is not in the repo; pass your own with `VIDEO=`.

### Small file

Apple M4 Pro, December 2026. The card's Small file button, run on finished recordings and scored on every frame against lossless 3024 × 1964 clips. "Recording" is the file it starts from, made with the encoder of PR 87.

| Clip | Recording | Small file | Smaller | VMAF mean | VMAF worst frame | Text (dB) |
|---|---:|---:|---:|---|---|---|
| Fast code scrolling, 30 fps | 8.36 MB | 1.65 MB | 80% | 98.20 → 96.75 | 95.7 → 90.6 | 36.6 → 35.2 |
| Colored terminal text, 30 fps | 0.80 MB | 0.43 MB | 47% | 96.32 → 93.79 | 95.6 → 89.8 | 30.8 → 30.2 |
| Still page, moving cursor, 60 fps | 0.56 MB | 0.17 MB | 70% | 96.49 → 95.31 | 96.2 → 95.2 | 40.1 → 38.8 |
| Web page with animation, 30 fps | 0.86 MB | 0.18 MB | 79% | 97.37 → 95.31 | 96.1 → 94.5 | 42.8 → 41.3 |
| Window dragging, 60 fps | 14.47 MB | 1.55 MB | 89% | 97.95 → 94.21 | 95.7 → 91.3 | 35.9 → 34.8 |

The median is 79% smaller.

The first version used SVT-AV1 as it comes, at preset 8. The current one uses preset 9 with the changes in `scripts/svt-av1/`. Same clips, same Mac, two runs each in turn:

| | First version | Now |
|---|---:|---:|
| 2 min 4 s of scrolling, 2,268 frames | 20.4–21.7 s | 16.3–17.1 s |
| 10 s clips, 30 fps / 60 fps | 1.2–1.9 s / 2.2–4.2 s | 0.9–1.5 s / 1.5–3.1 s |
| Processor time, 2-minute clip | 162–173 s | 111–117 s |
| Peak memory, 2-minute clip | 1.78 GB | 1.02 GB |
| Memory Navi still holds afterwards | 470–630 MB | 24–58 MB |
| Peak memory, setting for Macs under 16 GB | 1.31 GB | 0.79 GB |
| Library in the repo | 9.7 MB | 4.0 MB |
| Installed app / download | 73.1 / 31.9 MB | 68.4 / 30.1 MB |
| Busy 60 fps app beside it, late frames (three runs) | 14–17% | 5–13% |

- **Quality given up.** The mean VMAF is 0.5 to 1.2 lower than the first version and the worst frame 0.6 to 2.1 lower. Text stays readable in the worst frame of the scrolling and terminal clips.
- **Memory** is the footprint Activity Monitor shows. The encoder holds pictures for motion search, so the peak depends on the picture size, not the length.
- **Macs under 16 GB** use a slower setting: 24 s for the 2-minute clip on this Mac, where the first version took 38 s.

Tried and left out: preset 10 and up (files 55 to 90% larger), hardware HEVC (1.2 to 2 times larger), two halves at once (11 s but 2.7 GB), smaller frame pools (100 to 180 MB less, 35% slower), a lower thread priority (three times slower on a busy Mac), link-time and profile-guided optimization (no faster).

### Recording benchmark

```sh
cd Packages/NaviRecording && NAVI_BENCH=1 swift test -c release -Xswiftc -enable-testing --filter SpeedBench
```

## History benchmark

`history-bench` times the History list (`⇧⌘V`) on synthetic histories of 200, 1,000 and 5,000 items. It never reads or writes your real history.

Run it from the package folder, in release. It needs the Xcode toolchain: `xcode-select -p` must point at `Xcode.app`, not Command Line Tools, or the SwiftUI macros do not build.

```sh
cd Packages/NaviClipboard && swift run -c release history-bench --save
```

| Option | Default | Meaning |
|---|---|---|
| `--sizes 200,1000,5000` | 200,1000,5000 | History sizes to seed and time |
| `--iterations N` | 20 | Timed runs per scenario at 1,000 items and up, after three discarded warm-up runs. Smaller sizes get more, see below |
| `--seed N` | 42 | Seed for the synthetic history. The same seed gives the same content |
| `--corpus ascii\|mixed` | ascii | Language of the seeded text. `mixed` seeds accented Latin (ã õ ç é ê á í ó ú à), Cyrillic, Japanese, Arabic, Hindi and emoji items, one script per item |
| `--json` | off | Print the report as JSON instead of a table |
| `--save` | off | Write `Bench/results/<date>-<commit>.json` (date to the second, commit = short HEAD when run) |

### Iteration rule

Small histories finish in microseconds, where timer noise and warm-up drift dominate, so they get more timed runs. Each size gets `--iterations × max(1, 1000 / size)` timed runs. At the default of 20, that is 100 runs at 200 items, 20 at 1,000 items and 20 at 5,000 items. Every scenario runs three untimed warm-up runs first.

### How the history is built

Each size gets a fresh temporary directory, deleted at the end. The bench writes `history.json` and `files/` in the format `Inbox` reads.

- 80% text items, 20 to 4,000 characters, words from a fixed vocabulary.
- 20% PNG images: two 2560×1600 and two 800×600 pictures, rendered once and reused.
- The inbox limit is size + 100, so no seeded item is evicted.

### Scenarios

| Scenario | What it times |
|---|---|
| `load` | `Inbox(directory:limit:)`: reads and decodes `history.json`, then sorts |
| `add` | `Inbox.add(text:)` on a full inbox: what the main actor pays. The background save is handed off, not waited for. The added item is removed and flushed outside the timer |
| `save-flush` | `Inbox.add(text:)` plus `Inbox.flush()`: the total persistence cost, including the background encode and write |
| `add-large-mixed` | `Inbox.add(text:)` of a 2 MB Cyrillic, Japanese and emoji text on a full inbox: the main-actor cost, as in `add`. The save and its search key are built in the background, so they are not in this time |
| `add-mixed` | `Inbox.add(text:)` of a 14 KB text in six scripts on a full inbox: the main-actor cost, with the search key built inline |
| `search-common` | `Inbox.search("the")`, which matches most text items |
| `search-rare` | `Inbox.search("quartz")`, which matches about 7% of text items |
| `search-none` | `Inbox.search("zzqxv")`, which matches nothing |
| `search-accent-on-ascii` | `Inbox.search("ação")` on the ASCII corpus |
| `search-cold`, `search-warmup` | The first search on a fresh inbox, and the background key build; see How it works |
| `search-cold-huge` | The first search (`привет`) on a fresh inbox that also holds a 2 MB text with no key yet. That text must be left out and counted as deferred, not folded |
| `search-mixed-cyrillic`, `-japanese`, `-arabic`, `-hindi`, `-emoji`, `-accent`, `-none` | With `--corpus mixed`: a word in each script, `😀`, `acao` (finds `ação`), and `zzqxv` |
| `search-mixed-cold-cyrillic`, `-japanese`, `-arabic`, `-hindi`, `-emoji` | With `--corpus mixed`: the first search on a fresh inbox. The `deferred` column is how many items it left out |
| `results` | `ClipboardModel.results` after the query is cleared, then set to `the` (`привет` with `--corpus mixed`). Each run is a real search, plus model overhead |
| `results-repeat` | `ClipboardModel.results` read again with nothing changed, so it is answered from the memo. No search runs |

Each scenario reports the median, p95 and minimum in milliseconds. `matches` is the number of items the last run returned.

## Signposts

The History code emits `os_signpost` intervals under subsystem `com.donovanhiland.navi`, category `History`.

| Interval | Where | Covers |
|---|---|---|
| `PanelShow` | `ClipboardPanelController.show()` | From the call until the panel is ordered front. The panel is built earlier, by `prepare()` at launch |
| `Search` | `ClipboardModel.results` | Filtering the inbox, only when the query or the history changed |
| `RowImage` | `ClipboardModel.thumbnail(for:)` | A cache miss: decoding the row thumbnail off the main actor |
| `InboxSave` | `Inbox` (NaviCore) | Encoding and writing `history.json` |

Rows show a thumbnail of at most 400 pixels, decoded in the background (`ClipboardModel.thumbnail(for:)`). The preview card decodes its image off the main actor, at card size (`ClipboardModel.previewImage(for:)`).

### Recording a trace

Start the debug app first, then run this. It attaches to the process named `Navi` for 60 seconds. Open the History panel several times while it records.

```sh
xcrun xctrace record --template 'Time Profiler' --instrument 'os_signpost' --instrument 'Points of Interest' --attach Navi --time-limit 60s --output "$HOME/Desktop/navi-history.trace"
```

Open the `.trace` file in Instruments. In the `os_signpost` track, filter by subsystem `com.donovanhiland.navi`. The intervals above appear under category `History`.

## Current numbers

Goal: every main-thread scenario has a p95 under 16.6 ms (one 60 Hz frame) at 200, 1,000 and 5,000 items. **Met** on both corpora.

5,000 items, median in ms, on Apple M5 Pro, macOS 27.0.1, release build, seed 42. Before is `main` at `ce7cc78`; both runs used the same bench sources, one after the other.

| Scenario | ascii before | ascii after | mixed before | mixed after |
|---|---:|---:|---:|---:|
| `load` | 4.70 | 1.37 | 7.94 | 2.89 |
| `add` | 0.48 | 0.061 | 0.65 | 0.083 |
| `add-large-mixed` | 1.18 | 0.045 | 1.25 | 0.050 |
| `search-common` | 1.42 | 0.29 | | |
| `search-rare` | 4.49 | 0.14 | | |
| `search-none` | 4.20 | 0.14 | 8.74 | 0.21 |
| `search-mixed-*` | | | 6.6–8.7 | 0.21–0.27 |
| `search-cold` | 6.11 | 1.39 | 6.2 | 2.75 |
| `results` | 1.34 | 0.26 | 7.7 | 0.32 |
| `save-flush` (background) | 25.8 | 2.54 | 37.8 | 4.76 |
| `search-warmup` (background) | 10.0 | 2.41 | 159 | 38.6 |
| `watcher-text` | 0.59 | 0.10 | | |
| `paste-image` | 9.4 | 0.27 | | |
| `thumbnail-large` | 8.8 | 0.68 | | |
| `preview-large` | 7.9 | 2.4 | | |

`--only a,b` runs a subset of scenarios.

### Search keys for text that is not plain ASCII, December 2026

GitHub `macos-26` runner (Apple M1, virtual, 3 cores, macOS 26.7.3), release build, seed 42, mixed corpus. `main` at `b65b352` and the change ran in turns in one job, 8 runs each. Each cell is the median of the 8 run medians in ms, with the lowest and highest in brackets.

| Scenario | Items | Before | After | Less time |
|---|---:|---:|---:|---:|
| `search-warmup` | 200 | 6.27 [5.51–9.25] | 1.43 [1.26–1.78] | 77% |
| `search-warmup` | 1,000 | 27.3 [25.2–66.7] | 6.20 [4.60–6.69] | 77% |
| `search-warmup` | 5,000 | 145 [136–238] | 32.9 [29.2–38.3] | 77% |
| `add-mixed` (main thread) | 200 | 0.254 [0.25–0.28] | 0.085 [0.07–0.10] | 66% |
| `add-mixed` (main thread) | 5,000 | 0.371 [0.32–0.59] | 0.164 [0.15–0.18] | 56% |

The first search after launch stops at its time budget, so it takes as long as before but leaves out fewer items: in three sampled runs of `search-mixed-cold-cyrillic` at 200 items, 153 to 169 were left out before and 29 to 60 after. The next search finds everything once the keys are built, now after about 1.4 ms, not 6 ms. ASCII searches do not change (24 runs each). The runner is noisy: scenarios this change does not touch moved by up to 24% between the two sides.

Looked at and left alone:

- **Saving**: at 200 items a save takes about 1 ms on a background thread, most of it creating and renaming the file. In a separate probe, writing 400 items' worth of bytes took 0.99 ms the way Navi does it, and 0.51 ms as an APFS clone with only the new item appended. Appending would put items on disk out of display order, for half a millisecond nobody waits for.
- **Loading**: 0.3 ms (ASCII) to 1.1 ms (mixed) at 200 items, once at launch.
- **ASCII search**: 0.03 ms at 200 items.
- **`preview-large`**: about 2 ms of PNG decoding off the main thread, after a deliberate 150 ms wait.

## Baseline

Recorded on:

- Machine: Apple M4 Pro, macOS 27.2 (26B123)
- Toolchain: Xcode's Swift and SDK (macOS 27.2), release build
- Settings: seed 42, 20 timed runs per scenario at 1,000 and 5,000 items, 100 at 200 items, 3 warm-up runs
- Commit: `3356977`, the commit the code was built on before this change

The two runs were made one after the other, at 21:20:24 and 21:20:36 on 2026-11-10. Both are in `Packages/NaviClipboard/Bench/results/`: `2026-11-10T21.20.24-3356977.json` and `2026-11-10T21.20.36-3356977.json`.

### 200 items (history.json 380 KB)

| Scenario | Median, run 1 (ms) | Median, run 2 (ms) | Spread | p95, run 2 (ms) | Matches |
|---|---:|---:|---:|---:|---:|
| load | 0.702 | 0.687 | -2.2% | 0.794 | - |
| add | 1.821 | 1.814 | -0.4% | 2.424 | - |
| search-common | 0.320 | 0.323 | +0.9% | 0.362 | 155 |
| search-rare | 1.402 | 1.401 | -0.0% | 1.636 | 14 |
| search-none | 1.450 | 1.444 | -0.4% | 1.539 | 0 |
| results | 0.322 | 0.323 | +0.5% | 0.373 | 155 |
| thumbnail-open | 0.135 | 0.131 | -3.0% | 0.163 | - |
| thumbnail-draw | 1.691 | 1.682 | -0.5% | 1.923 | - |

### 1000 items (history.json 1825 KB)

| Scenario | Median, run 1 (ms) | Median, run 2 (ms) | Spread | p95, run 2 (ms) | Matches |
|---|---:|---:|---:|---:|---:|
| load | 3.483 | 3.494 | +0.3% | 3.812 | - |
| add | 7.679 | 7.868 | +2.5% | 10.244 | - |
| search-common | 1.749 | 1.675 | -4.2% | 3.037 | 746 |
| search-rare | 6.743 | 6.692 | -0.8% | 8.020 | 64 |
| search-none | 7.020 | 6.997 | -0.3% | 7.195 | 0 |
| results | 1.729 | 1.668 | -3.5% | 1.839 | 746 |
| thumbnail-open | 0.143 | 0.134 | -5.9% | 0.285 | - |
| thumbnail-draw | 11.018 | 8.956 | -18.7% | 9.089 | - |

### 5000 items (history.json 8918 KB)

| Scenario | Median, run 1 (ms) | Median, run 2 (ms) | Spread | p95, run 2 (ms) | Matches |
|---|---:|---:|---:|---:|---:|
| load | 17.333 | 17.315 | -0.1% | 18.434 | - |
| add | 36.203 | 35.937 | -0.7% | 37.624 | - |
| search-common | 8.662 | 8.683 | +0.3% | 9.067 | 3704 |
| search-rare | 33.261 | 33.277 | +0.0% | 33.600 | 280 |
| search-none | 34.439 | 34.271 | -0.5% | 34.624 | 0 |
| results | 8.635 | 8.427 | -2.4% | 8.809 | 3704 |
| thumbnail-open | 0.133 | 0.144 | +8.5% | 0.254 | - |
| thumbnail-draw | 1.699 | 1.711 | +0.7% | 2.076 | - |

### Run-to-run variance

Spread is run 2 against run 1, on the median. The target is within 15% for every scenario at every size.

- 200 items: every scenario is within 3%. Met, with the iteration rule above.
- 5,000 items: every scenario is within 9%. Met.
- 1,000 items: every scenario but one is within 6%. `thumbnail-draw` moved 18.7% (11.0 ms to 9.0 ms), which misses the target. Two more runs at 1,000 items, not saved, gave 9.76 ms and 9.76 ms, so run 1 looks like an outlier: its p95 was 28.9 ms against 9.1 ms in run 2. The cause is not established. Compare `thumbnail-draw` changes with a fresh pair of runs before trusting a difference under 20%.

No scenario has a median under 0.1 ms, so none is below timer resolution.

## How it works

- **Saving** (`HistoryWriter`): `Inbox` hands each snapshot to a serial background queue. A newer snapshot replaces one that has not started writing. Files of removed items are deleted after the snapshot that drops them is written. `Inbox.flush()` waits for the queue; the app calls it on quit.
- **Loading** (`CaptureItem.decodeHistory`): a `history.json` over 512 KB is cut at item boundaries and the pieces decode in parallel. If a piece fails, the whole file decodes on one thread. The format on disk is unchanged.
- **Memoized results** (`ClipboardModel.results`): the last search is kept until the query, the items or the search keys change. A repeated read is a comparison, not a search.
- **Warm thumbnails** (`ClipboardModel.keepThumbnailsWarm()`): the first 40 rows decode their thumbnails at launch and again whenever the history changes. A row and the prewarm share one decode of the same image.
- **Card image** (`ClipboardModel.previewImage(for:)`): the preview card decodes at most 960 pixels on its long side, off the main actor. It waits 150 ms first, so holding an arrow key decodes nothing. The cache holds this card-size copy, not the full image.
- **Panel at launch** (`ClipboardPanelController.prepare()`): the panel and its list view are built and sized at launch, so the first open does not build them.
- **Search** (`SearchCache`): each item has a key, the bytes of its text and source app after `String.folding` with case, accents and width ignored (`acao` finds `ação`). `TextFolder` does this without calling Foundation for each text: it asks `String.folding` once per character, remembers the answer in a table, and copies from it. Texts where the result depends on neighboring characters (stacked marks that get reordered, Hangul jamo, halfwidth voiced kana, rare planes) still go to `String.folding`, so the keys are the same bytes. `TextFolderTests` compares the two on every character up to U+1FFFF and on random text; `NAVI_FOLD_ROUNDS=1500000` runs more. A search folds the query the same way and looks for it with `memmem`.
  - A new item up to 16 KB gets its key when added; a bigger one in the background. After launch a background task builds the keys of the loaded items, 500 at a time.
  - Until the keys exist, a search builds missing ones up to 16 KB itself for at most `Inbox.searchBudget` (6 ms). Items still without a key are left out of that search and counted in `Inbox.deferredSearchItems`. Each installed batch changes `Inbox.searchKeysVersion`, so the list refreshes by itself as keys land.

## Windows

Every capture step logs to `%APPDATA%\Navi Dev\timing.log` (`Timing` in
`windows/App`), counted from the key press in the keyboard hook. Medians of real
presses on a Windows 11 PC (2160×3840 display at 150%), Debug build
with `-p:Optimize=true`, December 2026. "Before" is the first Windows capture build
(`3e2ae95`).

| Step | Before | After | Faster |
|---|---:|---:|---:|
| `Win+Shift+S` to frozen picker on screen | 497 ms | 40–58 ms | 88–92% |
| Picker redraw per mouse move | 311 ms | 2–4 ms | 99% |
| Mouse up to clipboard (area) | about 800 ms | 10–25 ms | 97–99% |
| Mouse up to corner card (area) | none | 11–30 ms | |
| `PrtSc` to clipboard (full 4K display) | 835–1087 ms | 75–100 ms | 91% |
| Screen grab (full 4K display) | 94 ms GDI | 8–19 ms desktop duplication | 80–90% |
| PNG, full 4K screenshot | about 300 ms GDI+ | 44 ms synthetic, 80 ms real | 73–85% |
| `Win+V` to history picker | 2.1 s | 80–110 ms (310 ms first) | 95% |

How: the screen comes from DXGI desktop duplication (GPU copy, rotated displays
turned upright), the picker draws a pre-dimmed copy with `BitBlt` and redraws only
the strips that change, the magnifier draws from a 9×9 patch, `PngEncoder` (Navi.Core)
deflates row bands on every core at zlib level 3 like the Mac `PNGEncoder`, the
clipboard is written through Win32, and the corner card and history thumbnails are
ready before they are needed. The old build also lost the keyboard hook after three
quick `PrtSc` presses (a blocked UI thread makes Windows drop a low-level hook); the
hook now has its own thread.

`NAVI_BENCH=1` runs the PNG benchmark in the test project:
`windows/tests/Navi.Core.Tests/bin/Release/net10.0/Navi.Core.Tests.exe -method "*Bench_4k"`.

### History store on Windows

What a history change costs, `main` at `b65b352` against the change, December 2026. Ryzen 7
H 255, Windows 11, two alternating runs per size. **Other programs kept the CPU at 100%
the whole time**, so medians that wait for the disk swing by several times. Each cell is the
median in ms, before → after, then the time saved in the medians (bold) and in the fastest
runs. A minus sign means slower. Goal: 80%.

What the caller (the UI thread) waits for. Every median meets the goal. The fastest runs miss
it once: copying a known image again at 200 items, because the image has to be hashed.

| Scenario | 200 items | 1,000 items | 5,000 items |
|---|---:|---:|---:|
| add text | 23.3 → 0.07 (**99%**; 99%) | 77.9 → 0.10 (**99%**; 99%) | 77.4 → 0.35 (**99%**; 99%) |
| add 2 MB text | 53.7 → 2.1 (**96%**; 89%) | 55.1 → 2.1 (**96%**; 89%) | 129 → 2.2 (**98%**; 97%) |
| add when full | 6.2 → 0.04 (**99%**; 99%) | 25.4 → 0.08 (**99%**; 99%) | 88.9 → 0.31 (**99%**; 99%) |
| bump | 9.5 → 0.06 (**99%**; 98%) | 35.7 → 0.09 (**99%**; 99%) | 75.3 → 0.29 (**99%**; 99%) |
| touch | 23.2 → 0.03 (**99%**; 99%) | 58.6 → 0.04 (**99%**; 99%) | 69.5 → 0.12 (**99%**; 99%) |
| pin | 17.0 → 0.03 (**99%**; 99%) | 36.2 → 0.06 (**99%**; 99%) | 59.5 → 0.22 (**99%**; 99%) |
| remove | 4.9 → 0.07 (**98%**; 98%) | 34.3 → 0.21 (**99%**; 99%) | 102 → 0.41 (**99%**; 99%) |
| add image (1.5 MB) | 7.9 → 0.06 (**99%**; 99%) | 21.1 → 0.17 (**99%**; 99%) | 98.2 → 0.36 (**99%**; 99%) |
| add screenshot (1.5 MB) | 152 → 0.04 (**99%**; 99%) | 23.7 → 0.04 (**99%**; 99%) | 162 → 0.06 (**99%**; 99%) |
| bump image (1.5 MB) | 14.7 → 0.81 (**94%**; 76%) | 29.3 → 0.77 (**97%**; 94%) | 123 → 1.0 (**99%**; 99%) |

Loading, and the total until the change is on disk (most of that now runs in the background):

| Scenario | 200 items | 1,000 items | 5,000 items |
|---|---:|---:|---:|
| load, new process | 199 → 45.8 (**77%**; 79%) | 360 → 78.4 (**78%**; 80%) | 410 → 72.2 (**82%**; 83%) |
| load | 3.5 → 3.1 (**12%**; 18%) | 17.9 → 10.1 (**43%**; 74%) | 139 → 45.9 (**67%**; 78%) |
| first save after load | 81.8 → 13.6 (**83%**; 49%) | 78.9 → 80.9 (**-3%**; 17%) | 73.7 → 72.3 (**2%**; 12%) |
| 10 adds in a row, total | 86.1 → 17.2 (**80%**; 96%) | 275 → 8.0 (**97%**; 96%) | 1510 → 27.7 (**98%**; 98%) |
| add text, total | 23.3 → 11.7 (**50%**; 75%) | 77.9 → 6.3 (**92%**; 72%) | 77.4 → 16.4 (**79%**; 75%) |
| add 2 MB text, total | 53.7 → 75.0 (**-40%**; 32%) | 55.1 → 16.6 (**70%**; 39%) | 129 → 34.3 (**73%**; 76%) |
| add when full, total | 6.2 → 5.9 (**4%**; 39%) | 25.4 → 22.2 (**12%**; 71%) | 88.9 → 117 (**-32%**; 51%) |
| bump, total | 9.5 → 3.9 (**59%**; 28%) | 35.7 → 7.7 (**78%**; 84%) | 75.3 → 62.1 (**18%**; 62%) |
| touch, total | 23.2 → 2.9 (**88%**; 27%) | 58.6 → 6.5 (**89%**; 63%) | 69.5 → 84.8 (**-22%**; 68%) |
| pin, total | 17.0 → 3.7 (**78%**; 39%) | 36.2 → 5.5 (**85%**; 53%) | 59.5 → 52.7 (**11%**; 72%) |
| remove, total | 4.9 → 3.2 (**35%**; 14%) | 34.3 → 9.2 (**73%**; 58%) | 102 → 45.0 (**56%**; 74%) |
| add image (1.5 MB), total | 7.9 → 30.9 (**-291%**; 11%) | 21.1 → 52.7 (**-150%**; 57%) | 98.2 → 258 (**-163%**; 73%) |
| add screenshot (1.5 MB), total | 152 → 35.7 (**76%**; 22%) | 23.7 → 31.4 (**-32%**; 41%) | 162 → 126 (**22%**; 84%) |
| bump image (1.5 MB), total | 14.7 → 13.8 (**6%**; 17%) | 29.3 → 4.5 (**84%**; 71%) | 123 → 89.6 (**27%**; 84%) |

Most totals for one change, and warm loads, miss 80%:

- **One change, total.** Creating and renaming a file costs 1 to 2 ms here however little is
  written, and the fastest save at 200 items took about 2 ms before. The file stays one JSON
  list that is replaced in one step, so that floor stays. Changes in a row share a save.
- **First save after launch.** Every item is encoded once; later saves encode only what
  changed.
- **Warm load.** At 200 items it is mostly opening the file. The app loads once, in a new
  process.
- **Slower medians.** `add image, total` was slower in the median at every size, so it was
  checked again: five alternating pairs of 50 images at 200 items, and the median was lower
  every time (by 3% to 53%). The other slower medians were not run again; their fastest runs
  are quicker than before.

How: `Inbox` keeps a sorted array and moves one item in it. `HistoryWriter` saves
snapshots in the background, in order, and skips ones that a newer snapshot replaced.
`HistoryEncoder` keeps the bytes of items that did not change, which costs about the size of
`history.json` in memory. `HistoryReader` parses without reflection, in parallel from
1 MB; a file it does not accept goes to the old JSON reader, which decides. Image files are
written and hashed in the background, and a copied image is hashed first only when a kept
image may have the same size.

```powershell
windows/scripts/history-bench.ps1 -Sizes 200    # builds main and this checkout, runs them in turn
```

`-NoBuild` runs the last builds again, `-Rounds 1` is quicker, `-Baseline <ref>` picks the old
code. One size and one round takes about a minute on a busy PC, plus the build. It uses
made-up items in a temp folder, never your history.

### History list on Windows

What `Win+V` costs: opening, filtering, and pictures. `main` at `b65b352` against the change,
December 2026. Medians in ms, before → after, then the time saved. Bold meets the goal of
80%; a minus sign means slower. The list shows at most 60 items at every size. Both sides ran
without the history store change above.

On a GitHub `windows-latest` runner (4 cores, no GPU, nothing else running), three rounds,
old and new in turn:

| Scenario | 200 items | 1,000 items | 5,000 items |
|---|---:|---:|---:|
| open the picker | 89.3 → 35.5 (60%) | 85.4 → 43.3 (49%) | 81.9 → 40.1 (51%) |
| type a key, new rows laid out | 91.5 → 0.96 (**98%**) | 100 → 1.01 (**98%**) | 118 → 1.40 (**98%**) |
| type a key, window idle again | 93.4 → 1.53 (**98%**) | 106 → 1.68 (**98%**) | 120 → 2.03 (**98%**) |
| arrow key, row highlighted | 83.0 → 2.01 (**97%**) | 83.6 → 1.91 (**97%**) | 82.7 → 1.89 (**97%**) |
| arrow key, window idle again | 84.4 → 12.1 (**85%**) | 85.0 → 12.2 (**85%**) | 84.0 → 11.9 (**85%**) |
| change scope | 55.5 → 13.0 (76%) | 72.6 → 14.0 (**80%**) | 66.9 → 14.8 (77%) |
| pictures in view, first time ever | 362 → 121 (66%) | 536 → 119 (77%) | 598 → 117 (**80%**) |
| pictures in view, after a restart | 357 → 41.0 (**88%**) | 593 → 40.6 (**93%**) | 603 → 40.4 (**93%**) |
| all listed pictures, first time ever | 362 → 457 (-26%) | 588 → 655 (-11%) | 598 → 652 (-9%) |
| all listed pictures, after a restart | 357 → 145 (59%) | 593 → 164 (72%) | 603 → 159 (73%) |

On a Ryzen 7 H 255 PC, one round, old and new in turn. **Other programs kept the CPU at 70 to
100%**, so read these as a direction:

| Scenario | 200 items | 1,000 items | 5,000 items |
|---|---:|---:|---:|
| open the picker | 486 → 8.4 (**98%**) | 502 → 8.1 (**98%**) | 2364 → 7.6 (**99%**) |
| type a key, new rows laid out | 122 → 2.73 (**97%**) | 118 → 8.4 (**92%**) | 317 → 2.34 (**99%**) |
| type a key, window idle again | 127 → 4.0 (**96%**) | 124 → 9.7 (**92%**) | 344 → 3.9 (**98%**) |
| arrow key, row highlighted | 132 → 2.52 (**98%**) | 116 → 3.2 (**97%**) | 196 → 2.65 (**98%**) |
| arrow key, window idle again | 135 → 12.0 (**91%**) | 121 → 16.9 (**86%**) | 198 → 12.2 (**93%**) |
| change scope | 138 → 19.8 (**85%**) | 121 → 37.4 (68%) | 203 → 14.9 (**92%**) |
| pictures in view, first time ever | 395 → 80.9 (79%) | 597 → 80.5 (**86%**) | 869 → 52.7 (**93%**) |
| pictures in view, after a restart | 282 → 32.6 (**88%**) | 671 → 78.7 (**88%**) | 708 → 37.2 (**94%**) |
| all listed pictures, first time ever | 395 → 205 (48%) | 597 → 243 (59%) | 869 → 239 (72%) |
| all listed pictures, after a restart | 282 → 95.6 (66%) | 671 → 348 (48%) | 708 → 130 (**81%**) |

Search alone, on the runner, over a mix of plain, accented, and non-Latin text (plain ASCII
text gives the same picture):

| Scenario | 200 items | 1,000 items | 5,000 items |
|---|---:|---:|---:|
| filter, common word | 1.12 → 0.0073 (**99%**) | 5.1 → 0.0074 (**99%**) | 26.3 → 0.0074 (**99%**) |
| filter, rare word | 8.6 → 0.058 (**99%**) | 44.4 → 0.32 (**99%**) | 227 → 0.36 (**99%**) |
| filter, no match | 9.1 → 0.061 (**99%**) | 47.2 → 0.34 (**99%**) | 238 → 2.21 (**99%**) |
| filter, word with an accent | 1.70 → 0.0086 (**99%**) | 8.4 → 0.0088 (**99%**) | 43.1 → 0.0086 (**99%**) |
| filter, phrase | 7.7 → 0.055 (**99%**) | 39.7 → 0.078 (**99%**) | 195 → 0.074 (**99%**) |
| `Inbox.Search`, common word | 1.14 → 0.022 (**98%**) | 5.2 → 0.16 (**96%**) | 26.5 → 0.83 (**96%**) |
| `Inbox.Search`, no match | 9.2 → 0.061 (**99%**) | 47.9 → 0.34 (**99%**) | 241 → 2.37 (**99%**) |
| first search, nothing prepared | 9.1 → 1.23 (**86%**) | 47.2 → 8.9 (**81%**) | 239 → 48.8 (79%) |
| no query | 0.0038 → 0.0012 (68%) | 0.016 → 0.0023 (**85%**) | 0.072 → 0.0012 (**98%**) |
| Images scope, no query | 0.0023 → 0.0029 (-26%) | 0.0091 → 0.0043 (52%) | 0.044 → 0.0042 (**90%**) |

What misses 80%:

- **Opening, on the runner.** The window is already built and filled; what is left is drawing
  it. The runner has no GPU, which is the likely reason it takes 35 to 43 ms there and about
  8 ms on the PC.
- **All listed pictures.** This counts rows below the fold too. The old list
  showed nothing until every picture was decoded; the new one shows the rows in view first
  and fills in the rest a few at a time, so the last one can land later on a small machine.
- **Pictures in view, first time ever.** The full picture has to be decoded once. After that
  the small copy is used.
- **Change scope, at some sizes.** Up to nine new rows are laid out and drawn.
- **No query.** Filters by scope alone take a few microseconds either way.
- **First search with nothing prepared** at 5,000 items. Navi prepares the search text when it
  is idle after launch, so this is only for a search in the first moments.

How: `HistoryPicker` is one window that is built when Navi is idle and parked off screen;
`Win+V` moves it. Rows are reused (`HistoryRow`), the ones in view first. `HistorySearch` keeps a
folded copy of text that is not plain ASCII and compares characters, instead of asking the
culture rules for every item; it stops at the 60th match. `HistoryThumbnails` holds at most
48 MB and saves a small copy of each large picture as `<id>.preview.png`. Search in
Japanese, Korean, Turkish, Arabic, Nordic, and a few other Windows languages still uses the old
comparison where the fast one finds nothing, so it finds the same items but is not faster.

```powershell
cd windows; dotnet run -c Release --project bench/History.Bench -- --sizes 200
```

It uses made-up items in a temp folder, on a hidden desktop, never your history. To compare
with `b65b352`, copy `bench/History.Bench` into a checkout of it, change `PickerDriver` to the
old picker's constructor (one new window per open), and run the two in turn.
