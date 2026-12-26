# RetroCore.Logging.Nats

Sends RetroCore emulator log lines to a [NATS](https://nats.io) server, so another program (a log
viewer, a test harness, a second machine) can watch the log live by subscribing to a topic.

- **`NatsLogSink`**: the receiver for the logger's Nats destination. Each line is put in a
  fixed-size queue and published from a background thread, so a slow or missing server never
  slows the emulated machine. When the queue is full the oldest line is dropped; lines that
  cannot be published are dropped too. Every dropped line is counted (`Dropped`), next to `Sent`,
  `IsConnected` and `LastError`. While the server cannot be reached it tries again every two
  seconds.
- **`LogOutputs.Apply`**: sets where the log goes (console, trace, file, NATS in any mix) and
  starts or stops the NATS sender to match. The console command `log.dest`, the desktop app's
  start flags and settings, and its Log Messages window all use it.

Defaults are the legacy logger's: server `nats://localhost:4222`, topic `LOG`, and each message is
`level; [time] message`.

## Using it

In the desktop app (`retrocore.exe`):

```
retrocore --log-to console,nats --nats-server nats://localhost:4222 --nats-subject LOG
```

or tick **NATS** in View > Log Messages. The keys `log-to`, `log-file`, `nats-server` and
`nats-subject` in `%AppData%\RetroCore\preferences.txt` keep the choice.

In the console of any host: `log.dest console,nats`, `log.nats --server nats://box:4222 --subject
EMU`, and `log.nats` alone to see lines sent and dropped.

To watch the lines, subscribe with any NATS client, for example `nats sub LOG`.

## Tests

`dotnet test` runs the queue tests with a stand-in server. `ARealServerReceivesTheLine` starts the
`nats-server` program on a free port and is run by name, because it needs that program on the
path.
