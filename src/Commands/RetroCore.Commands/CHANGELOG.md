# Changelog

## [Unreleased]

### Fixed
- A yes/no option takes its value: `--name false`, `--name true` and `--name=no`. Before 2026-12-29 the
  value was dropped and the option was on.
- A word that starts with `-` or `--` and is not one of the command's own options now reaches the
  command as an argument, as it was typed (`--name`, or `--name=value`). Before 2026-12-04 the
  dispatcher kept it as an option nobody asked for, let it take the next word as its value, and
  the binder threw both away: `machine.import --replace <file>` lost the word and the file.

### Added
- `CommandRegistry` with reflection-based module discovery and activation tracking.
- `CommandDispatcher` implementing `ICommandDispatcher`.
- `CommandTextParser` — lightweight tokenizer with quoted strings, comments, option forms.
- `CommandBinder` with default type converters (string, int, long, double, bool, enum, FileInfo, DirectoryInfo).
- `HelpIndex` + `HelpRenderer` (plain text).
- `CompletionEngine` + built-in completion providers (file, directory, enum).
- `GuardedHandler` cross-cutting wrapper (activation, thread marshalling, exception capture).
