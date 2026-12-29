# Controller input: game pads, the keyboard joystick and the machines' controller ports

Built 2026-11-18 (steps 1 and 2 of 3, and the virtual pads). What is left is item 15 of
`Nuget/TODO.md`.

This is how a joystick, paddle or other controller reaches an emulated machine, in both
programs (the RetroCore window program and `retrocore-cli`). It follows the same plan as the
printer ports: the machine only says which ports it has and reads them; the rest is shared code.

## The parts, from the host to the machine

```
game pad --SDL3--> SdlGamepadReader --> GamepadInbox --+
                                                       +--> ControllerRouter --> ControllerPort --> machine
keyboard ----> host key routing --> ControllerKeyDown/Up +        (mapping)        (state, handler)
```

| Part | Package | What it does |
|---|---|---|
| `GamepadState`, `GamepadButtons` | Emulation.Abstractions (`Controllers`) | One pad as the host sees it: the buttons and six axes, with ONE sign rule (below). |
| `GamepadInbox` | Emulation.Abstractions | The pads plugged in now. Any thread writes, any thread reads (a lock). A new pad takes the lowest free number, so pad 1 is the first one plugged in; a pad is known by SDL's instance id, so unplugging and plugging again does not mix pads up. |
| `SdlGamepadReader` | RetroCore.Hosting.Gamepads | Starts SDL3's gamepad part only (no window), opens every pad, sees pads come and go, and writes each pad's state into the inbox when `Poll` is called. |
| `GamepadPollThread` | RetroCore.Hosting.Gamepads | Calls `Poll` every 8 ms on its own thread. Used by the window program. |
| `ControllerPortInfo` | Emulation.Abstractions | What a port is: id, name, kind (switches, analog stick, paddle), how many fire buttons, which directions, the analog range, the machine's own default mapping if it has one, and the ids the port had before (`FormerIds`). Settings saved under a former id still reach the port: `ControllerPortList.Find` falls back to former ids, and `ControllerPortList.WithCurrentIds` turns a whole saved list into the new ids (it tells an old list from a new one when an old id is another port's id now), so the list is written back with the new ids. |
| `ControllerPort` | Emulation.Abstractions | One port of a running machine: its settings, and the state it sees. `Set` calls the machine's handler when the state changed (and once at the first `Set`, so a centred stick reaches the machine). |
| `ControllerPortList`, `IControllerPortMachine` | Emulation.Abstractions | The ports a machine has now, collected on demand, so a card can add ports (the PC/AT game port card); `Changed()` says the list changed. Also the machine's keyboard joystick switch. |
| `ControllerPortSettings` | Emulation.Abstractions | Where a port's input comes from, the `.ini` line `machine.controller.setup`, its help text, parse, merge, apply. |
| `ControllerMapper` | Emulation.Abstractions | Pure functions: a pad state or the held keys, plus the settings, give the port state. |
| `KeyboardJoystickKeys` | Emulation.Abstractions | The key sets: numeric keypad, arrows with right Ctrl, W A S D with Space, or keys picked one by one. |
| `ControllerRouter` | Emulation.Abstractions | Owned by the program. Once per frame on the machine thread it maps every pad and the held keyboard joystick keys onto every port. `ClaimsKey` says, on any thread, whether a key belongs to the keyboard joystick now. |
| `ControllerSettingsKeeper` | Emulation.Abstractions | Gives a machine its saved settings when it starts, and to a port that comes later. |
| `MachineBase.AddControllerPort` | Machines.Base | How a machine declares a port and its handler. The old `JoystickPressed` / `JoystickReleased` / `JoystickAxis` events are gone. |

## Virtual pads: driving a port from a command (and so from MCP)

A virtual pad is a pad that only commands move. It goes into the SAME `GamepadInbox` the SDL
reader writes, so the router, the mapping and the machine cannot tell it from a real pad; there
is no second path. It takes the lowest free pad number, like a real pad, and a port uses it with
`source=padN`. A command can only move a virtual pad, never a real one.

| Part | Package | What it does |
|---|---|---|
| `GamepadInbox.ConnectVirtual` / `DisconnectVirtual` / `PublishVirtual` / `IsVirtual` | Emulation.Abstractions | The inbox keeps virtual pads apart from real ones by a flag on the slot, so an SDL instance id and a virtual id can never be mixed up. |
| `VirtualGamepads` | Emulation.Abstractions | The pads the commands made: plug, unplug, press, release, stick, trigger, state. Every change is written into the inbox at once. A trigger counts as pressed from half way (`GamepadState.TriggerPressed`, 16384), the same rule the SDL mapping uses. |
| `ControllerCommandModule` | Cli.BuiltInCommands | The `controller.*` commands below. Both programs give it their `VirtualGamepads` through `ExtraServices`. |
| `IScreenTextMachine` | Machines.Base | A machine that can read its screen back as text, from its display memory. The C64 and C128 (VIC-II text screen, `Vic2Base.ReadTextScreen`) and the ZX Spectrum (each cell matched against the ROM font) have it. |

The commands (each is a console command, so MCP's `cli_run` runs it and `cli_commands` lists it):

```
controller.pads                                   every pad, real and virtual, and what it holds now
controller.virtual.plug [NAME]                    a new virtual pad; says its number (pad1, pad2, ...)
controller.virtual.unplug PAD|all
controller.virtual.press PAD BUTTONS              buttons joined with +: a b x y lb rb lt rt back start
                                                  guide ls rs up down left right (d-pad), or face
controller.virtual.release PAD [BUTTONS|all]
controller.virtual.stick PAD left|right X Y       -32768..32767, or min, centre, max; Y negative is up
controller.virtual.trigger PAD left|right VALUE   0..32767
controller.virtual.state [PAD]
machine.controller.ports                          the machine's ports, their settings and what each sees now
machine.controller.setup PORT SETTINGS            as in Settings below
machine.controller.keyboard on|off
machine.screen.text                               the screen as text, for machines that can read it
```

Through MCP the same lines go in the `cli_run` tool's `command` argument, for example
`{"name":"cli_run","arguments":{"command":"controller.virtual.press pad1 up+a"}}`.

The end-to-end tests in `RetroCore.Desktop.Tests/ControllerMcpEndToEndTests.cs` drive
it the way MCP does: every step is a `tools/call` message to the host's MCP server, with no
window. `Mcp_ListsAndRunsTheControllerCommands` runs in every test run (under a second). The
machine tests are `[Explicit]` (10 to 30 seconds each): the C64 and C128 (both control ports),
the ZX Spectrum 128 with the Kempston interface and with the Interface 2 (both sticks). Each
boots, types a short BASIC program that prints what the port reads, moves virtual pads with
commands and reads the printed numbers with `machine.screen.text`. Run them by full name.

## The sign rule

One rule everywhere, so no host and no machine turns an axis round:

- X: negative is left, positive is right.
- Y: negative is up, positive is down (as SDL3 gives it).
- Axes run from -32768 to 32767 and triggers from 0 to 32767; full scale is the end of the range.

An analog machine turns an axis into its own number through ONE shared conversion,
`AnalogInput` (Emulation.Abstractions/Controllers): `Ohms` for a potentiometer in ohms,
`Microvolts` for a stick voltage, `Digitise` for an analog-to-digital converter's count, and
`TimerNanoseconds` for the time a 558 timer runs (the shared `Ne558QuadTimer` in Chips.Base uses
it). No machine keeps its own scaling code. Which end of a real stick is which is a fact about the
machine; where a manual does not say, that is a row in `Nuget/BUGS.md`.

## Mapping a pad onto a port

- The directions come from the left stick, the d-pad, or both (`directions=both|stick|dpad`).
  With both, a d-pad press wins on its axis, for the switches and for the position.
- A stick closes a switch past the dead zone (8000 of 32767, our own choice). Inside it the
  position still goes through to an analog port.
- A d-pad press, or a keyboard joystick direction key, gives the axis its end position, so a
  digital controller also moves an analog stick.
- Each fire button is a set of pad buttons (`fire1=face`, `fire2=a+rb`). Only as many fire
  buttons as the port has are used. A trigger counts as pressed from half way (our choice).

Defaults, when nothing is saved: port N (counted from 0 in the machine's list) takes pad N+1,
directions both, fire 1 any face button, fire 2 the right shoulder, fire 3 the left shoulder,
then right trigger, left trigger, right stick click, left stick click, Start; the keyboard keys
are the numeric keypad for the first port, the arrows for the second, W A S D for the third. A
machine can give a port its own default: the C64 and C128 give pad 1 and the numeric keypad to
control port 2, because most games read port 2.

## The keyboard joystick

A port whose source is the keyboard reads its key set, but only while the machine's keyboard
joystick switch is on. Then those keys drive the joystick ONLY: they do not reach the machine's
keyboard, also not as typed text. A key that went down as a joystick key comes up as one, even
if the switch went off in between.

The switch: the toolbar button and the status bar text in the window program, the host key
Ctrl+Alt+J in both programs (never sent to the machine), and the `.ini` line
`machine.controller.keyboard on|off`.

## Threads

- The machine runs on ONE thread. `ControllerRouter.Update`, `Attach`, `Detach` and the
  keeper run there.
- The window program: the pad thread writes only the inbox. The UI thread is the only writer
  of the engine's input queue; a claimed key goes into it as `ControllerKeyDown` /
  `ControllerKeyUp`, and the engine hands those to the router on the machine thread.
- `retrocore-cli` has one thread: its SDL3 loop calls `SdlGamepadReader.Poll` and
  `ControllerRouter.Update` once per frame, before the machine runs.
- `retrocore-cli` uses SDL3 for its window, sound and keyboard too; the window program uses it for
  game pads only.

## Settings

The `.ini` lines (each is also a console command):

```
machine.controller.setup control2 source=pad1 directions=both fire1=face keys=numpad
machine.controller.setup control1 source=keyboard keys=arrows
machine.controller.setup joystickA source=pad1 fire2=rb
machine.controller.keyboard on
```

A port a card brings exists only after the card is fitted, so its line goes after the card's.

In the window program the same settings are the Controllers section of the machine
configuration window and the body of the Joysticks window (one panel, `ControllerPortsPanel`,
which reads its dropdowns back through the same `.ini` parser). They are saved per machine as
`Controllers` and `KeyboardJoystick`. The pad choices the old Joysticks window saved
(`Input.Joysticks`) are still read when nothing new is saved: old port P is the port whose
default pad is P+1, and it gets the old pad (`LegacyJoystickSettings`).

## The machines

| Machine | Ports | Source of the facts |
|---|---|---|
| C64, C128 | `control1` (CIA #1 port B, $DC01), `control2` (port A, $DC00); five switches, active low | C64 Programmer's Reference Guide p.328, p.343-344; C128 Programmer's Reference Guide p.390-391, p.552 (a conflict in the C128 guide is a BUGS.md row). Code: `Chips.MOS/src/CIA/MOS6526/CommodoreControlPorts.cs` |
| Atari ST | `joystick0` (mouse socket), `joystick1`; pad 1 and the keypad go to `joystick1`, the stick the IKBD reports after a reset | Atari ikbd protocol document, 26 February 1985 (sections 8 and 9: port 0 shared with the mouse, the fire buttons as the mouse buttons, all joystick modes); socket pins from Atari ST Internals 2.1.1 and the Concise Atari ST 68K Programmer's Reference Guide p.1.16. The direction bit order is in no Atari document found: BUGS.md row. Code: `Chips.Atari/src/IKBD/IKBDController.cs` |
| ZX Spectrum | one of three interfaces, chosen by the `joystick` setting: `kempston` (port 31), `sinclair1` + `sinclair2` (ZX Interface 2, keys 6-0 and 1-5), `cursor` (keys 5-8, 0); the +2/+3 sockets are the Interface 2 | Kempston Joystick Interface instructions; ZX Interface 2 manual; Protek Switchable Joystick Interface manual; +3 manual chapters 8 and 10 (a label mix-up in chapter 8 is explained in `ZXSpectrumConfig.HasJoystickSockets`). The keyboard interfaces close matrix contacts like keys. BUGS.md rows for the Kempston address decode and the Protek top-row keys. Code: `Machines.ZXSpectrum/src/Joystick/ZXSpectrumJoystick.cs` |
| BBC Micro (A, B, B+, Master) | `joystick1`, `joystick2` (until 2026-11-18 `joystick0`, `joystick1`; saved settings with the old names load onto the same stick and are written with the new ones); each axis a voltage, 0 to 1.8 V, on a uPD7002 channel; one fire button each on system VIA PB4 / PB5 | Advanced User Guide chapter 26 and p.418; Master Reference Manual F.4, F.6 (the converter at SHEILA &18, 8 ms 8-bit conversions). BUGS.md row "BBC Micro analogue port". Code: `Machines.BBCMicro/src/Upd7002Adc.cs` |
| Apple II | `gameport`: PDL0 / PDL1 as one stick, 0 to 150K, three buttons; the NE558 counted in CPU cycles | Apple IIe Technical Reference Manual pp.39-42, 190-191. BUGS.md row "Apple II paddles". Code: `Machines.AppleII/src/AppleIISoftSwitches.cs`, `Chips.Base/src/Ne558QuadTimer.cs` |
| Dragon 32, Dragon 64, CoCo 1, 2, 3 | `left`, `right`; each axis a voltage, 0 to 5 V, compared with the 6-bit DAC on $FF00 bit 7; one button per stick (two on the CoCo 3) | Dragon BASIC manual p.86; 1981 Color Computer Technical Reference; CoCo 3 service manual. BUGS.md row "CoCo and Dragon joysticks". Code: `Chips.Motorola/src/Input/AnalogJoystick.cs` |
| PC/AT | `joystickA`, `joystickB`, two buttons each, while an IBM game control adapter or a Sound Blaster with JP1 on is fitted; one game port (`PcGamePort`) used by both cards | IBM Technical Reference Options and Adapters Vol. 2, Game Control Adapter pp.1-7; Sound Blaster 1.5 user manual. BUGS.md rows 125 and 190. Code: `Buses.Isa/src/GamePort/PcGamePort.cs` |

Behaviour that changed in step 2: on the Atari ST the fire button of joystick 1 is the right mouse button until the program sends a joystick command, as the IKBD document says, and a pad no longer drives joystick 0 while port 0 is read as a mouse; on the ZX Spectrum the Interface 2 has its second joystick, and the cursor interface is new.

Behaviour that changed when the machines moved over: the ZX Spectrum and the Apple II now take
only pad 1 by default (before, every pad drove them); the C64 and C128 keep a held stick across
a reset; a d-pad press wins over the stick on its axis; a centred stick is delivered once.

## Not verified

No pad was plugged in while this was built. See the BUGS.md row "Game pads, nothing tested
with a real pad".
