# Changelog — RetroCore.Logging.Nats

## Unreleased — the package

- `NatsLogSink`: the logger's Nats destination, on NATS.Net 2.6.11. Lines are queued and sent from
  a background thread; a full queue drops the oldest line, and every dropped line is counted.
  Replaces the legacy logger, which waited on the network for every line.
- `LogOutputs.Apply`: one call that sets console, trace, file and NATS together, used by
  `log.dest`, the desktop app's start flags and settings, and its log window.
