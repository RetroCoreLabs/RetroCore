# Changelog

## [Unreleased]

### Added
- `ConsoleCliHost` — REPL loop.
- `ConsoleLineReader` — tab completion + history using `System.Console.ReadKey`.
- `ConsoleHistoryBuffer` — fixed-size ring buffer for command history.
- `PlainConsoleOutputSink` — ANSI-free tables (aligned columns), trees (ASCII indent), progress lines.
- `ConsoleCommandPrompter` — numbered-list `ChooseAsync`, `ReadLine`-based `PromptAsync`, `y/n` confirm.
- `ITerminalCapabilities` + Windows/Unix detection.
