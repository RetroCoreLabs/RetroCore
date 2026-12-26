# RetroCore.Transports.Tcp — TODO

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Hosting\RetroCore.Transports.Tcp\TODO.md`

## Phase 1 — DONE (Wave 1 scaffolding)

- [x] Package scaffold, csproj + Directory.Build.props inheritance.
- [x] `NullTransport` — concrete, working, three unit tests.
- [x] `StdInOutTransport` — concrete, working, background reader thread,
      injectable `TextReader` / `TextWriter`.
- [x] `TcpListenTransport` — skeleton with locked public ctor signature.
- [x] `TcpConnectTransport` — skeleton with locked public ctor signature.
- [x] `TelnetIacFilter.Filter(ReadOnlySpan<byte>, Span<byte>) → int` — stub.

## Phase 2 — DONE (Wave 3 TCP transports)

- [x] `TelnetIacFilter` — rewritten as stateful instance class. Handles
      `IAC IAC`, `IAC WILL/WONT/DO/DONT <opt>`, `IAC SB ... IAC SE`,
      and `IAC <single-byte cmd>`. State preserved across `Filter`
      calls so split-buffer sequences parse correctly. `Reset()` for
      socket reconnect.
- [x] `TcpListenTransport.Attach` — binds `TcpListener` on `LocalPort`,
      accept thread + per-connection reader thread, subscribes
      `OnByteOutput` for outbound, filters inbound through
      `TelnetIacFilter`, returns to `Opening` on client disconnect.
- [x] `TcpConnectTransport.Attach` — worker thread connects with
      exponential backoff (1s, 2s, 4s, 8s, 16s, 30s cap). On success
      backoff resets. Reader thread shape mirrors the listen transport.
      `Detach` interrupts in-flight backoff via `ManualResetEventSlim`.
- [x] Tests: 8 `TelnetIacFilter` table cases, 5 `TcpListenTransport`
      loopback tests (round-trip both directions, disconnect →
      Opening, ctor arg validation), 3 `TcpConnectTransport` tests
      (round-trip, Failed-state on refused connect + interruptible
      backoff, ctor arg validation). 19 / 19 green.

### Future polish (not blocking Wave 4)

- [ ] RFC 1143 Q-method response on `IAC WILL/DO`: currently we consume
      the negotiation silently. Real telnet clients will keep sending
      offers; a proper Q-method response (WONT/DONT for unknown
      options) keeps the negotiation table small.
- [ ] Synthetic-clock test for the backoff progression (`1/2/4/8/16/30/30/…`)
      — current test only confirms the `Failed` state is reached.

## Phase 3 — TLS / SSH / WS (post-Wave 3)

- [ ] `TcpTlsConnectTransport` — wraps `SslStream`. Useful for piping
      to remote BBSes that require TLS.
- [ ] Investigate WebSocket variant for browser-side rendering of
      console output.

## References

- TIKI-100 listen / connect modes: `~/repos/tiki100/src/devices/serial/serial_net.c`
  (search `SERMODE_LISTEN`, `SERMODE_CONNECT`).
- TIKI-100 driver header: `~/repos/tiki100/src/devices/serial/serial_net.h`.
- ND-100 HDLC modem worker thread + reconnect backoff:
  `~/repos/nd100x/src/devices/hdlc/modem.c` / `modem.h`.
- Architecture: `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\docs\console-architecture.md`.
- Interfaces:
  `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\Machines\Console\IConsoleTransport.cs`,
  `IMachineConsole.cs`, `ConsoleDelegates.cs`.
