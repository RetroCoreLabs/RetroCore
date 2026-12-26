# Serial and network ports: a configuration window

Proposal, 2026-09-05. Written to be argued with: the open decisions are at the end, each with a
recommendation.

## The problem

Putting a machine's serial port on a real COM port or a TCP endpoint needs one of two things
today, and neither scales.

**Type a spec string.** `console.attach serial0 serial:COM11:115200:7E1` works and is the honest
underlying mechanism, but it is CLI-only and the grammar has to be known by heart.

**Or the machine grows its own options.** The TDV-2215 now declares six `[MachineOption]`s of its
own for one serial port: `com`, `baud`, `format`, `host` and `port`. Every one of them is
generic. The Tiki-100 has two serial ports and would need twelve to match. Sun-3, Sun-4m, CP/M 80,
Machine68000 and every future terminal port would each copy the same set. That is the sprawl worth
stopping now, while only one machine has paid for it.

## What already exists and should be reused

| Piece | What it gives us |
|---|---|
| `[SerialPort]` on the machine class | The declared ports: name, kind, nominal baud, label |
| `IConsoleHost.Consoles` / `CharacterDeviceManager.Devices` | The live ports, including ones added at runtime such as a cassette |
| `ConsoleTransportRegistry.BuildTransport` / `TryParseSpec` | The one grammar and the one validator, already used by `console.attach` |
| `CharacterDeviceManager.Attach` / `Detach` / `AttachedTransports` | The live binding, and now `OnTransportAttached` / `OnTransportDetached` |
| `IConsoleTransport.State` and `OnStateChanged` | Idle, Opening, Open, Closed, Failed, with a reason |
| `console.stats` counters | TX emitted, RX accepted, RX rejected, per port |
| `MachineConfigWindow`, `RomConfigWindow`, `IecDevicesWindow` | The window shape, palette and card layout to copy |
| `MachineConfig.Options` in `config.json` | Per-machine persistence that already round-trips |

The window should be a face on these, not a second mechanism beside them. Anything it can do must
be expressible as a spec string, so the CLI and the window stay one thing.

## The proposal

A **Serial Ports** window, opened from `Machine ▸ Serial Ports…`, gated on the machine having any
console ports, sitting alongside Storage, IEC Devices, ROMs and Configure. It lists the ports the
machine declares and lets each be bound to a transport.

One card per port, following `RomConfigWindow`'s slot cards:

```
┌─ serial0 — Host line, SIO channel A ──────────────── ● Open ─┐
│                                                              │
│  Connect to  [ Serial port      ▾ ]                          │
│                                                              │
│  Device      [ COM11            ▾ ]   Speed  [ 115200  ▾ ]   │
│  Data bits   [ 7 ▾ ]  Parity [ Even ▾ ]  Stop bits [ 1 ▾ ]   │
│  Flow        [ None             ▾ ]                          │
│                                                              │
│  console.attach serial0 serial:COM11:115200:7E1              │
│  RX 11013 accepted, 0 rejected · TX 74 · line errors 0       │
│                                                              │
│  [ Apply ]  [ Disconnect ]                                   │
└──────────────────────────────────────────────────────────────┘
```

The **Connect to** dropdown chooses the transport, and only that transport's fields are shown:

- **Nothing** — the port is left for `console.attach`.
- **Serial port** — Device, Speed, Data bits, Parity, Stop bits, Flow control.
- **TCP client** — Host, Port, and a Raw switch for binary streams (no telnet IAC filtering).
- **TCP server** — Port, Raw.
- **File** — path, and whether the file feeds the machine or captures its output.
- **Modem** — a Hayes modem the guest dials with AT commands. No fields.
- **Null** — sink. **Stdio** — the host console. Both mostly for tests; worth having, not worth
  explaining in the window.

Three details that matter more than the layout:

**The spec line is shown, not hidden.** Every card prints the exact `console.attach` command its
settings produce. It is the same string the window feeds to the same builder, so the window teaches
the CLI instead of competing with it, and a person can paste it into a script.

**Validation is the CLI's.** `TryParseSpec` decides, and its error text is what the card shows. One
validator, one wording.

**Ports can hold more than one transport.** `CharacterDeviceManager` allows it deliberately, so a
VT100 renderer and a TCP relay can share a stream. The card lists what is attached rather than
assuming a single binding, and Disconnect names which one it drops.

## Persistence

A new `Ports` section in the machine's `config.json`, beside the existing `Options`:

```json
"Ports": {
  "serial0": {
    "Type": "serial",
    "Device": "COM11",
    "Baud": 115200,
    "DataBits": 7,
    "Parity": "Even",
    "StopBits": "One",
    "Flow": "None",
    "AutoAttach": true
  },
  "serial1": { "Type": "tcp-server", "Port": 2323, "Raw": false, "AutoAttach": false }
}
```

Structured fields rather than one spec string, so the window can render the right editor without
re-parsing, and so a field added later does not break an old file. The spec string is derived from
the fields, never stored as the truth.

`AutoAttach` decides whether the binding is applied when the machine starts. That is what the
TDV's `com` option does today, and it is the behaviour people expect from a saved setting.

## What this means for the TDV-2215's own options

Its `com`, `baud`, `format`, `host` and `port` options become redundant: the window and the `Ports`
section do the same job for every machine. They should keep working as CLI shorthand, because
`machine.start tdv2215 --args "--com=COM11"` is a good way to launch, but they stop being the
mechanism and become an alias that writes the same `Ports` entry.

Flow control driven by the machine's own DTR is not an option anywhere. Whether a terminal uses
DTR as a handshake is decided inside that terminal, by the firmware running on its emulated CPU
reading its own setup memory. RetroCore reads the pin and feeds the machine or does not; there is
nothing for a person to configure on this side, and a setting here would only be a second place
for the same answer to live.

## Flow control needs a grammar change

The window offers flow control because the TDV needs it, and the spec grammar has nowhere to put
it: `serial:PORT[:BAUD[:FORMAT]]` stops at the format. It would become

```
serial:COM11:115200:7E1:rtscts
```

with `none` (the default and what every existing spec means), `rtscts`, `xonxoff`, and `dtr`.
`SerialPortTransport` opens with `Handshake.None` today and would take the value through. Old
specs keep meaning exactly what they mean now.

## Work, roughly in order

1. `PortBinding` model plus `MachineConfig.Ports`, and the derivation to and from a spec string.
2. Grammar and transport support for the flow-control field.
3. `SerialPortsWindow`, built like `RomConfigWindow`, plus the menu item and its `HasSerialPorts` gate.
4. Auto-attach on machine start, and the TDV's options rewritten as aliases onto the new section.
5. Tests: the round trip from binding to spec and back, `TryParseSpec` over every generated string,
   auto-attach on start, and the config file surviving a save and load.

## Open decisions

**Where it lives.** A separate window matches ROMs, IEC Devices and Storage, and keeps the machine
config window about the machine rather than its cables. A tab inside `MachineConfigWindow` is less
code and one fewer menu item. *Recommendation: a separate window.*

**How much to show.** Live state and counters make the window the place to answer "why is nothing
arriving", which is exactly the question that took a day this week. They need a timer to poll.
*Recommendation: show them, poll at 2 Hz while the window is open.*

**How far to take the transport list.** Serial, TCP client and TCP server cover what is being
asked for. File, Modem, Null and Stdio already exist and cost a few lines each.
*Recommendation: include them all; hiding working transports invites a second window later.*

**What happens to the TDV's options.** Aliases keep every existing command and config file working.
Removing them is cleaner but breaks a launch line that is in use today.
*Recommendation: keep them as aliases.*
