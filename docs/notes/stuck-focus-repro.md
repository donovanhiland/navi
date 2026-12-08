# Stuck keyboard focus: repro candidates

Symptom: typing stays in one app (Slack) no matter which window is clicked; quitting Navi fixes it.
Ruled out by hand: screenshot markup, then ⌘Tab away (typing followed fine).
Logger: ~/Developer/sandbox/navi-focus-logger, writes ~/Library/Logs/navi-focus.log. A `MISMATCH` line means the frontmost app and the app getting keys differ.

From four read-only code audits (capture, history/paste, dictation, recording). None confirmed.

1. Markup Done race. Slack front, ⇧⌘4, drag, then press Return and click a Chrome window at the same moment. Repeat ~10x. Path: CaptureFeature editInPlace completion activates the remembered app after Done.
2. Record bar. Slack front, ⌥⇧⌘5, pick an area; with the bar up, click another app's window and type; then cancel the bar and click around. Path: RecordBar BarPanel is a key nonactivating panel; close only orderOuts.
3. Navi menu → history. Slack front, ⌥⇧⌘N (calls NSApp.activate), Open History, pick a row, then click Chrome and type. Also: ⇧⌘V then dismiss by clicking another app's window.
4. Settings / shortcut recorders. Open Settings or Change Talk Key / History shortcut, then click another app before pressing a key.
5. Esc on a window shot. Slack front, ⇧⌘4, Space, click a window (or Esc) and immediately click Chrome. Path: previousApp.activate() at CaptureFeature :293/:326 with no check the user moved on.
6. Dictation cancel. Hold fn in Slack, speak, release, then Esc and click another app within ~0.5 s. Weak.
