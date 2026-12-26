# Plan — Tiki-100 serial ports + reusable network transports (telnet server/client, WiFi modem)

**Status:** STAGE 2a IMPLEMENTED + tested (Tiki-100 two serial ports + serial LEDs from the console
layer; char-manager retired). Stage 2b (Hayes modem in registry + `console.attach` in the RetroCore
UI) and 2c (WiFi-modem AT extensions, DCD/carrier) pending. Builds on the existing console/serial
framework and the Stage-1 device-activity LED work.
**Headline:** the reusable network modules **already exist** — do **not** create new packages or
re-port the Tiki C `serial_net.c` / legacy ND-100 `IModem`. The work is (1) expose the Tiki-100's
existing serial chips as console ports, (2) feed serial LEDs from the console layer, (3) fill two
small wiring gaps (Hayes modem in the transport registry; `console.attach` in the RetroCore UI).

---

## 1. What already exists (verified)

**A 4-layer console/serial stack** (`src\Core\RetroCore.Abstractions\src\docs\console-architecture.md`):

- **L2 port:** `IMachineConsole` / `ISerialPort` (`Abstractions.Machines.Console`); concrete
  `MachineConsole` (`Machines.Base\src\Console\MachineConsole.cs`): chip TX → `EmitByteToHost(b)`
  raises `OnByteOutput`; host RX → `TryWriteByte(b)` queued, chip pulls via `TryDequeueInput`.
  `HistoryBufferedConsole` decorator for late-attach replay.
- **Machine surface:** `IConsoleHost` (`PrimaryConsole` + `IReadOnlyList<IMachineConsole> Consoles`).
  Already implemented by CpmZ80, M68000, Sun3, CPM80.
- **L1.5 adapter:** `Adapters.Console.Zilog\Z8530ChannelConsole.cs` — canonical chip-channel→`ISerialPort`
  bridge (subscribes the chip's per-channel TX event → `OnByteOutput`; `TryWriteByte` → chip RX FIFO).
- **L3 transports (the modules requested — already real, not stubs):**
  - `Transports.Tcp`: **`TcpListenTransport`** (TCP telnet **server**), **`TcpConnectTransport`** (telnet
    **client**, backoff reconnect), **`TelnetIacFilter`** (IAC negotiation), `StdInOutTransport`, `NullTransport`.
  - `Transports.Modem`: **`HayesModemTransport`** (the **"WiFi modem"** — Hayes AT over an inner
    transport), `HayesAtParser`, `ModemState`.
- **Selection:** `RetroCore.Cli\ConsoleTransportRegistry.cs` parses `tcp:listen:<port>[:raw]`,
  `tcp:connect:<host>:<port>[:raw]`, `null`, `stdio` for `console.attach`.

**The Tiki-100 chips already exist and are bus-wired** (`Machines.Tiki100\src\Tiki100Machine.cs`):
`_sio = new Z80SIO2(0x04, "Z80-SIO")` (ports 0x04–0x07, 2 channels) and `_ctc = new Z80CTC(0x18)`,
both `AttachIODevice`d. `Z80SIO2` surface: TX event `OnTransmitData(byte index, byte value)`
(index 0=A, 1=B); RX inject `SetRXByte(CHANNEL c, byte data)`. There is **no** `Z80SIO2` console
adapter yet (only Z8530 has one), and `Tiki100Machine` does **not** implement `IConsoleHost`.

---

## 2. Placement decision (the "where")

**Option A — reuse the existing framework (CHOSEN).** Telnet server/client + Hayes modem stay in
`Transports.Tcp` / `Transports.Modem` behind `IConsoleTransport`. Tiki-100 exposes its DART/SIO
channels as `ISerialPort`s; transports attach for free. WiFi-modem-specific AT extensions
(Zimodem/WiFi232 style) go **inside** `Transports.Modem` (extend `HayesAtParser`), not a new package.
- Rejected: new `Transports.WifiModem`/`Net.*` packages (duplicate the transport abstraction);
  folding transport byte-routing into `MachineCharacterDeviceManager` (conflates activity with transport).

---

## 3. Work items

### W1 — `Z80Sio2ChannelConsole` adapter  (`Adapters.Console.Zilog`, NEW file)
Mirror `Z8530ChannelConsole`. One instance per SIO channel:
- Ctor takes `(Z80SIO2 sio, bool channelA, string portName, ConsoleKind.Serial, baud?, encoding?)`.
- Subscribe `sio.OnTransmitData`; in the handler, if `index` matches this channel → `OnByteOutput?.Invoke(value)`.
- `TryWriteByte(b)` → `sio.SetRXByte(channelA ? CHANNEL.A : CHANNEL.B, b)` (returns true; SIO RX FIFO
  back-pressure TBD — `SetRXByte` is void, so treat as always-accepted for now and note the limitation).
- `TryWriteBytes` loops `TryWriteByte`.
- `Dispose` unsubscribes.
- Implement `ISerialPort` (modem-control signals): minimally back them with the SIO's DTR/RTS/DCD if
  exposed; otherwise stub `GetSignal`/`SetSignal` and document (the telnet transports don't require them;
  the Hayes modem uses DCD for carrier — wire DCD if `Z80SIO2` exposes it, else note as follow-up).

### W2 — Tiki-100 exposes two console ports  (`Tiki100Machine.cs`)
- Add `IConsoleHost` to the class declaration.
- Create two adapters: `serial0` = channel A, `serial1` = channel B (labels "COM1"/"COM2"); optionally
  wrap each in `HistoryBufferedConsole` for late-attach replay.
- Expose `PrimaryConsole => serial0` and `Consoles => { serial0, serial1 }`.
- The SIO is already bus-wired, so the guest TX/RX register I/O already flows; the adapter just taps
  `OnTransmitData` / `SetRXByte`. No I/O-port changes needed.
- **Baud (optional, later):** the CTC channels 0/1 generate the bit clock (ports 0x18/0x19). For host
  transports baud is cosmetic; surface it on the port's `BaudRate` if easy, else leave null.

### W3 — Serial LEDs from the console layer (reconcile Stage-1 work)
The console port is the real TX/RX choke point, so feed the `DeviceActivityHub` from `IConsoleHost`
ports instead of the separate `MachineCharacterDeviceManager`:
- **Abstraction:** add `event ConsoleByteInput? OnByteInput;` to `IMachineConsole`, raised by
  `MachineConsole.TryWriteByte`/`TryWriteBytes` (symmetric with `OnByteOutput`). This is the no-poll RX hook.
- **MachineBase.InitializeActivity:** if the machine is `IConsoleHost`, for each console port register two
  hub indicators `"<portName>:tx"` (SerialTransmit) and `"<portName>:rx"` (SerialReceive), `group = portName`;
  subscribe `port.OnByteOutput += () => DeviceActivity.Pulse(port:tx)` and
  `port.OnByteInput += () => DeviceActivity.Pulse(port:rx)`. (Coalesced per byte — fine for an LED.)
- **Retire `MachineCharacterDeviceManager`** (added in Stage 1, **no consumers yet** — safe to remove):
  it is superseded by `IConsoleHost` for serial. Remove `MachineBase.CharacterDevices`, its ctor
  subscription, and the `InitializeActivity` character-port branch; delete the
  `src\Character\MachineCharacterDeviceManager.cs` file. (Confirm no other refs first.) The
  `DeviceActivityHub`, the block-manager hooks, and the Apple II lamp from Stage 1 are unaffected.
- Result: the grouped LED bar shows `… | ▲COM1 ▼COM1 | ▲COM2 ▼COM2` for the Tiki-100, flashing on real
  serial traffic — driven by the one serial abstraction (`IMachineConsole`).

### W4 — Fill the two transport-wiring gaps
1. **Hayes modem in the registry:** `ConsoleTransportRegistry.Create` does not offer `HayesModemTransport`.
   Add a spec, e.g. `modem` / `modem:tcp:connect:host:port` (Hayes AT wrapping an inner transport, default
   inner = a dial-on-ATDT TCP connect). Update the error string + help.
2. **`console.attach` in the RetroCore UI:** the registry + `console.*` commands currently live in
   `RetroCore.Cli` (host-specific), so the Avalonia RetroCore app may not expose them. Verify; if so,
   move the `ConsoleTransportRegistry` + `console.attach/detach/list` command module into a **shared CLI
   module** (e.g. `Cli.BuiltInCommands`) so both the SDL host and the RetroCore console panel get
   `console.attach <port> tcp:listen:2323 | tcp:connect:host:port | modem`. (Confirms the user can drive
   telnet/modem from the main UI, not just SDL.)

---

## 4. Staging
- **Stage 2a:** W1 + W2 + W3 — Tiki-100 gets two real console ports with serial LEDs; verify with a
  loopback / `tcp:listen` attach + a terminal. (Proves per-port grouping end-to-end.)
- **Stage 2b:** W4 — Hayes modem spec + shared `console.*` so the main UI can attach telnet/modem; then a
  manual BBS/telnet smoke test (`ATDT host:port` via the WiFi modem, or `tcp:connect` to a telnet host).
- **Stage 2c (optional):** WiFi-modem AT extensions in `Transports.Modem`; `ISerialPort` DCD/carrier wiring
  so the modem's CONNECT/NO CARRIER drives the guest's DCD.

## 5. Definition of done (Stage 2a)
- [ ] `Z80Sio2ChannelConsole` adapter (+ unit test: chip TX → `OnByteOutput`; `TryWriteByte` → `SetRXByte`).
- [ ] `Tiki100Machine : IConsoleHost` exposing serial0/serial1; build + existing Tiki tests green.
- [ ] `IMachineConsole.OnByteInput` + `MachineConsole` raises it; serial LEDs fed from `IConsoleHost`;
      `MachineCharacterDeviceManager` removed (no refs) — hub/AppleII tests still green.
- [ ] Manual: boot Tiki-100, `console.attach serial0 tcp:listen:2323`, connect a telnet client, see bytes
      both ways and the COM1 TX/RX LEDs flash.
- [ ] `Machines.*` changed ⇒ `pwsh src\eng\scripts\sync-port-status.ps1`.

## 6. Reference sources (analysed, for behaviour parity — NOT to copy)
- Tiki C `E:\Dev\Emulators\Z80\ronny-tiki100\src\devices\serial\serial_net.c`: 3 modes (LISTEN=server,
  CONNECT=client, MODEM=Hayes AT) + telnet IAC stripping + `+++` escape — already realised by
  `Transports.Tcp` + `Transports.Modem`.
- Legacy ND-100 `Emulated.HW\Common\Telnet\*` + `IModem` + `ConnectionManager` — the prior art the
  current `IConsoleTransport` framework supersedes.
