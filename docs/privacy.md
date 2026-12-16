# Navi privacy policy

Navi does not sell any data. Navi for iPhone collects nothing. Navi for Mac
and Windows can share usage counts, as described below, and only that.

- **Speech.** When you talk to type, Navi records your voice only while you
  dictate. The audio is turned into text on your device (Parakeet through
  FluidAudio, or Apple's on-device speech recognition) and is not kept after
  the text is made.
- **Text.** Cleanup runs on your device (Apple Foundation Models or Navi's own
  rules). On the Mac, dictated text and captures go to a history file on your
  Mac. On iPhone, the latest text is held in a file shared only between the
  Navi app and the Navi keyboard on that iPhone.
- **Keyboard Full Access.** The Navi keyboard needs Full Access only to reach
  the Navi app through that shared file. It does not read what you type with
  other keyboards and does not use the network.
- **Network.** Navi downloads the speech model once (from Hugging Face) and,
  on the Mac, checks GitHub for updates. Neither request includes your audio,
  text, or any account information.
- **Usage sharing (Mac and Windows).** On first launch Navi asks whether to
  share usage, with an optional name. If you say yes, it sends, at most once
  an hour, how many times a day you used each feature (copies, screenshots,
  recordings, dictations, launches), your Navi and system version, a random
  install ID, and the name you gave. Never what you copy, capture, or say,
  and no file or app names. Everyone with Navi can see the names and counts.
  Turn it off in Settings, About, and Navi deletes your data from the server.
  Details: [telemetry.md](telemetry.md).
- **No accounts, ads, or tracking.**

Questions: open an issue at https://github.com/donovanhiland/navi/issues.
