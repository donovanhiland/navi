# Shared fixtures

Files that both the Mac app (`Packages/`) and the Windows app (`windows/`) read in their tests.
When one app changes a file format, both test suites must still pass on these files.

- `history/history.json`: a history file in the format the Mac `Inbox` writes (dates are seconds
  since 2001-01-01 UTC, IDs are uppercase UUIDs, missing optional fields are left out). The last
  item has no `lastUsedAt` or `copyCount`, like files from before copy counts.
- `dictation/formatting.json`: what dictation formatting writes for what was heard, with numbers
  left as words. `format` and `keep` run the whole formatter (`keep` must not change); `lists`,
  `listsKeep`, `punctuation`, and `punctuationKeep` run one step. `oneLine` is the text Windows
  pastes into terminals and one-line fields.
- `dictation/numbers.json`: what was said and what talk to type writes. `numbers` is number
  formatting on its own (`SpokenNumbers`, with optional vocabulary `terms` that keep their words);
  `withLists` is the whole formatter, so digits and spoken lists stay together.
- `dictation/vocabulary.json`: vocabulary rules both apps follow. `unknown` lists the words the
  dictionary does not know; every other word counts as known. `swaps` says what a heard phrase
  becomes (`typed`), or `null` when it must stay. `neighbors` are phrases whose other word must
  survive. `learning` says which words two or more copied texts teach.
- `dictation/vocabulary-list.json`: `vocabulary.json` as the Mac writes it.
  `vocabulary-list-windows.json` is the same list as the Windows app writes it.
