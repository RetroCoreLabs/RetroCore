# Modem transport — session handoff

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Hosting\RetroCore.Transports.Modem\HANDOFF.md`

Last touched: 2026-05-19

## Where things stand

Wave 4 (Hayes modem transport) is **shipped**. Build clean,
26/26 NUnit tests green, committed at `32263f907`.

Console subsystem progress across the broader rollout:

| Wave | Scope | Status | Commit |
|------|-------|--------|--------|
| 1 | Console abstractions + Null/StdInOut transports | Done | (earlier) |
| 2 | Cli `console.*` commands, paste, TX history | Done | various |
| 3 | TCP transports (`TcpListenTransport`, `TcpConnectTransport`, `TelnetIacFilter`) | Done | `d146ebffc` |
| 3.5 | retrocore-cli `console.attach`/`detach`/`transports` CLI | Done | `72f9d1d93` |
| 4 | Hayes modem transport | Done | `32263f907` |

## What Wave 4 delivers

- `HayesAtParser.ParseLine(ReadOnlySpan<byte>) → AtCommand` — full
  grammar from `modem_process_cmd()` in
  `~/repos/tiki100/src/devices/serial/serial_net.c`.
- `HayesModemTransport` — full IConsoleTransport with CommandMode +
  DataMode + ATD dial-out via `TcpConnectTransport` + `+++` escape +
  20 ms RX-drain timer.
- Synthesised `CarrierBridge` inner `IMachineConsole` that the inner
  transport attaches to — this is the trick that lets the modem own
  both directions of a Layer-3-on-Layer-3 wrapping without leaking
  abstractions.
- Tests prove the full round-trip: typed `ATDT127.0.0.1:<port>` reaches
  a real `TcpListener`, the test observes `CONNECT`, then sends bytes
  in both directions.

Full file inventory of Wave 4 commit `32263f907`:

```
src/Hosting/RetroCore.Transports.Modem/TODO.md                          (Phase 2 marked done)
src/Hosting/RetroCore.Transports.Modem/src/HayesAtParser.cs             (parser implementation)
src/Hosting/RetroCore.Transports.Modem/src/HayesModemTransport.cs       (transport implementation)
src/Hosting/RetroCore.Transports.Modem/tests/FakeMachineConsole.cs      (new test helper)
src/Hosting/RetroCore.Transports.Modem/tests/HayesAtParserTests.cs      (19 real tests)
src/Hosting/RetroCore.Transports.Modem/tests/HayesModemTransportTests.cs (7 end-to-end tests)
```

## What's deferred (do NOT pick up without re-reading the design)

### 1. AT+SERVER server-mode + ATA RING flow

**Status:** parser accepts the commands; transport returns `ERROR` for
`AT+SERVER=…` and `NO CARRIER` for `ATA`.

**Why it's hard:** server-mode answer needs an accept-one-at-a-time
semantic that `IConsoleTransport` doesn't yet model. `TcpListenTransport`
currently auto-accepts the next connection and bridges it; for a Hayes
modem we need:

1. The listen socket is bound, but no client is auto-accepted.
2. On inbound connect attempt the modem emits `RING` repeatedly on the
   machine port.
3. `ATA` from the guest triggers `Accept()` on the listener, transitions
   to `DataMode`, emits `CONNECT`.
4. If the guest does nothing, the inbound TCP attempt is held / dropped
   per Hayes spec.

**What to design first:**

- Extend `IConsoleTransport` (or add `IPendingAcceptTransport` interface)
  with a `bool HasPendingAccept` + `void AcceptPending()` pair.
- Decide whether the modem owns the `TcpListenTransport` lifecycle on
  `AT+SERVER=on`, or whether it's a separately-attached inner that the
  modem just commands.
- Reference: how the Tiki-100 reference handles `SERMODE_LISTEN`'s
  RING/ANSWER timing. See `~/repos/tiki100/src/devices/serial/serial_net.c`
  around the `modem_state_ringing` block.

### 2. Phonebook (AT&Z, ATDS)

Stored host:port entries, dialled with `ATDS0..ATDS9`. Mostly a
configuration / persistence question — Hayes commands are trivial.

### 3. DTR / DCD propagation via ISerialPort

Currently the modem talks to `IMachineConsole`, which doesn't surface
modem-control signals. If/when chips are upgraded to `ISerialPort`,
the modem should:

- Drop carrier when DTR drops (AT&D2 default).
- Raise DCD when in `DataMode`, drop on `NO CARRIER`.
- Honour RTS / CTS for flow control on slow serial lines.

## Things I deliberately kept simple (might want to revisit)

- **`+++` post-guard is not enforced.** Standard Hayes requires 1 s of
  inactivity *after* the third `+` before transitioning. We transition
  on the third `+` immediately. If a guest BBS terminal program emits
  `+++ATH` in rapid sequence and expects the `+++` to be quoted (because
  no post-guard), we'd misbehave. So far no observed guest does this.
- **TelnetIacFilter is the byte-stream filter in the TCP transport, not
  in the modem.** `AT+TELNET=1` just sets a flag that the next
  `TcpConnectTransport` constructor reads. Already-connected inners
  do not retroactively switch filtering. This matches the Tiki-100
  reference.
- **`AT+IP?` always returns `127.0.0.1`.** Not actually querying the
  host's NICs. Most guests don't care; if you want real IP discovery,
  hook `NetworkInterface.GetAllNetworkInterfaces()` in
  `DispatchExtension("IP?", _)`.
- **No alias / shortcut for the most common dial.** Guest must type
  the full `ATDT<host>:<port>` every time. Phonebook (deferred) fixes
  this.
- **No `ATSn=…` register grammar.** S-registers are accepted by the
  parser (would parse as `S` + parameter `"n=…"`) but not dispatched.
  Real modems use S0 for auto-answer-after-N-rings, S2 for the escape
  character, etc.

## How to verify nothing rotted next week

```powershell
# From repo root
dotnet build "E:\Dev\Repos\Ronny\RetroCore\src\Hosting\RetroCore.Transports.Modem\src\RetroCore.Transports.Modem.csproj" -c Release --nologo
dotnet test  "E:\Dev\Repos\Ronny\RetroCore\src\Hosting\RetroCore.Transports.Modem\tests\RetroCore.Transports.Modem.Tests.csproj" -c Release --nologo
```

Expected: `Passed!  - Failed: 0, Passed: 26`.

If you hit a `NETSDK1060: Error reading assets file ... OutOfMemoryException`,
that's a stale-restore issue — clear `src/obj`, `src/bin`, `tests/obj`,
`tests/bin` for the package and retry. Happened once during this
session; root cause unclear (parallel restore from another agent?).

## How to drive it from a real machine

End-to-end smoke once a machine with a serial UART is decorated:

```
machine.start <id>
console.list
console.attach <port> tcp:connect:bbs.example:23
```

That uses raw TCP. To put a Hayes modem in front, the retrocore-cli
runner needs a new `console.attach <port> hayes:<inner-spec>` grammar.
Not yet wired in `ConsoleTransportRegistry.cs`. **One-line addition** in
`BuildTransport` to recognise the `hayes:…` prefix and wrap the parsed
inner with `HayesModemTransport`. Pencil this in as the very first
task next week — it's what makes Wave 4 actually reachable from the
CLI overlay.

## Open files / state at end of session

- Working tree has unrelated dirt: MacIIci DOCS, perf-history.jsonl
  updates, Intelx86 sstest scratch — none of it Wave 4. Was already
  there when the session started.
- Task list 19–22 all marked completed.

## References

- Wave 4 commit: `32263f907`.
- Sister doc: `src/Hosting/RetroCore.Transports.Modem/TODO.md`
  (deferred items in detail).
- Package README: `src/Hosting/RetroCore.Transports.Modem/src/docs/README.md`.
- Console architecture:
  `src/Core/RetroCore.Abstractions/src/docs/console-architecture.md`.
- Tiki-100 reference: `~/repos/tiki100/src/devices/serial/serial_net.c`
  (`modem_process_cmd`, `SERMODE_MODEM`, `SERMODE_LISTEN`).
