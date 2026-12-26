# Operator panel lamps, switches and keys - can RetroCore show them? (feasibility, 2026-12-02)

**Status:** research only. No code was changed. Question from Ronny: can RetroCore show a live
operator panel (rows of lamps, toggle switches, keys) for a machine, like the IBM System/360 and
System/370 consoles (picture reference: static.righto.com/360/), and what common class or interface
would machines use to describe it and connect to it?

**Short answer: yes.** Everything it needs already exists in a smaller form somewhere in the tree
(listed in section 1). What does not exist is one shared "panel" description and one shared way for a
machine to publish lamp values and receive switch changes. Section 3 proposes that.

**Alignment with the operator-keys work:** another agent was asked (2026-12-02) to build a simple
shared operator-panel KEYS mechanism (an interface in Abstractions, commands in Cli.Hosts, a strip of
buttons in the window app). Its design note was NOT in `src/docs/architecture/` when this
document was written (checked by listing the folder for "panel", "operator" and "key"). This proposal
is written as the lamps-and-switches EXTENSION of that work: the key element below must be the same
thing as its key, not a second one. When its note appears, section 3.1 must be checked against it and
the names made to match. **Not verified - the other design is not yet readable.**

---

## 1. What exists today (read in the code, 2026-12-02)

| What | Where | What it does | Useful for a panel? |
|---|---|---|---|
| Device activity lamps | `RetroCore.Machines.Base/src/Activity/DeviceActivityHub.cs`, UI `RetroCore.Desktop/Controls/DeviceActivityLedBar.cs`, plan `device-activity-led-framework-plan.md` | Disk, floppy, serial lamps. Devices push events; the hub keeps one entry per lamp; the UI reads a copied snapshot on its status timer and fades "pulse" lamps. Has a lock-free pulse input (`DeviceActivityPulse`, one `Volatile.Write`) for callers that fire per block or per byte. | Yes - same split (definition + live value + UI snapshot). But it is one lamp per entry, with a lock, a string id, and on/fade only. Not built for 32 lamps changing every instruction. |
| Keyboard indicator lamps | `RetroCore.Abstractions/src/Input/KeyboardIndicator.cs`, `IVirtualKeyboardMachine.TryGetIndicatorState` | Caps-lock style lamps on the on-screen keyboard. The definition (id, label, position, on/off colours) is kept apart from the live value, which the UI asks for by id. | Yes - the "definition apart from live state" idea and the packed ARGB colours fit a panel exactly. |
| Display pipeline | `RetroCore.Hosting/src/FrameBufferExchange.cs`, `EmulationEngine.PublishOne` | Machine thread writes a frame into a private buffer, swaps it in with ONE `Interlocked.Exchange`; UI takes the newest with `TryConsume`. Three buffers, no locks, no blocking, once per engine tick. | Yes - the exact model for publishing a lamp snapshot. |
| Engine tick | `EmulationEngine.cs`: `DefaultTargetFps = 60`, a slice of `CpuClockSpeed / TargetFps` instructions per tick (clamped 1 000 to 2 000 000) | The machine runs one slice per tick, then the engine publishes frames. | The natural place to publish a lamp snapshot: once per tick, 60 times a second by default, outside the CPU loop. |
| Posting from the UI to the machine thread | `RetroCore.Machines.Base/src/Console/CharacterDeviceManager.cs` (`PostAttach` / `ApplyPosted`, a `ConcurrentQueue`), `RetroCore.Machines.S370/src/S370MachineBase.Operator.cs` (`PostProblem` / `ApplyPostedProblems`) | Any thread enqueues; the machine thread drains the queue at a safe point (start of `Run`). | Yes - the pattern for switch and key changes. |
| Engine exclusive run | `EmulationEngine` "runs an action exclusively with the emulation tick" (around line 639) | Runs an action between slices. | Alternative for rare actions; the queue is cheaper and does not wait. |
| ND-100 operator panel model (legacy) | `Emulated.HW/ND/CPU/ND100/ControlPanel.cs`, `OpCom.cs` | Lock key (LOCK/ON/STANDBY), STOP, LOAD, MCL, OPCOM, CONTINUE buttons as methods; panel display registers. Header comment: "The logic just partially implemented. Need a solution for [display] and button feedback". | Prior art for an ND-100 panel description; no UI exists for it. |
| Sun-3 / Sun-2 diagnostic LEDs | `Machines.Sun3/src/Mmu/Sun3DiagLedRegister.cs`, `Machines.Sun2/src/Mmu/Sun2DiagRegister.cs`, `Chips.Sun/src/Sun4cAuxIO.cs` | The 8-bit LED byte the PROM writes test numbers to. Readable through the chip browser only. | A first, simple "lamp row bound to a register" user. |
| S/370 machine | `RetroCore.Machines.S370/README.md` (line ~100), `TODO.md` line 17 | States plainly: no shared front-panel button mechanism exists in the hosts, so the S/370 uses commands only. | The machine that asked the question. |
| RetroTerm, other RCL repos | The sibling RetroCore Labs repositories were searched for lamp / front panel widgets | Only RetroSchematic (ND-Schematics) has LED drawing in its schematic simulator; nothing reusable as a panel widget. | No. |

**Nothing found** (searched names: FrontPanel, OperatorPanel, Lamp, Led, Indicator, panel lamp) for:
a panel layout format, a lamp-row control, a toggle-switch control, or a "brightness" lamp anywhere in
NuGet or legacy code. A search that finds nothing is evidence about the search words; it is backed here
by the S/370 README saying the same after its own check.

---

## 2. Can we do it, and at what cost to the CPU?

### 2.1 How often the UI needs a value

- The engine already ticks at 60 Hz (`DefaultTargetFps = 60`). A panel refreshed at the tick rate is
  30-60 Hz, which is what a real lamp looks like to the eye. No new timer on the machine side.
- The window app's status timer runs at 120 ms (`MainWindow.axaml.cs`, `_statusTimer`), about 8 Hz.
  That is enough for the activity lamps but too slow for a panel blur; a panel needs the render tick
  (the same one that consumes frames), not the status timer.

### 2.2 Three ways to get a value out, from cheapest to most faithful

**A. Sample once per tick (zero cost inside the CPU loop).** At the end of each slice the machine
copies the registers the panel shows (PSW, instruction address, the address/data the panel selector
points at, wait/run/system state) into a small struct and publishes it. Cost: one struct copy per
tick, 60 per second - nothing measurable. Downside: a lamp shows the value at the END of the slice,
not the blur of everything in between. A busy-looping program shows a frozen pattern, not a glow.

**B. Sample N times per slice (small, tunable cost).** The machine's run loop already counts
instructions to the slice budget. Every K instructions (for example every 1 024) it ORs/adds the panel
values into a running "on count" per bit. At publish time brightness = count / samples. Cost per
sample is a few register reads and adds per lamp row; per instruction it is one compare on a counter
that the loop already decrements. With K = 1 024 and a 32-bit row that is roughly 32 adds per 1 024
instructions. **Not measured** - this must be measured with the existing perf harness
(`perf/perf-history.jsonl` per CPU package) before it is accepted, against the S/370 and one fast CPU.

**C. Every instruction (true duty cycle).** Exact "fraction of time the bit was on", but it adds work
to every instruction. Rejected for the default; could be a debug setting.

Recommendation: **B, with K set per machine, and a setting to switch it off (falls back to A).** The
brightness is then the fraction of SAMPLES where the bit was on, which for K much smaller than a slice
is a good stand-in for the fraction of time. That is a display effect only; it does not change what the
emulated machine does, so it is not a "shortcut island" in the RULE #0c sense - the CPU still runs its
real algorithm, and the panel is read-only.

### 2.3 How the snapshot gets to the UI

Copy `FrameBufferExchange`: a triple buffer of a fixed-size `PanelSnapshot` (an array of
`ushort` brightness values, one per lamp, 0..65535, plus a sequence number), written by the machine
thread, swapped in with one `Interlocked.Exchange`, taken by the UI with `TryConsume`. No locks, no
allocation after start, the machine never waits for the UI. The engine publishes it in the same place
it calls `PublishOne` for frames.

### 2.4 Switches and keys from the UI to the machine

Same pattern as `CharacterDeviceManager.PostAttach` / `S370MachineBase.PostProblem`: the UI (or a
command, or MCP) enqueues `PanelInput { ElementId, Value }` on a `ConcurrentQueue`; the machine drains
it at the start of `Run`. A toggle's position is part of machine state (a guest program can read the
data switches), so the machine owns it; the UI only shows what the machine reports back in the next
snapshot. That way the cli, MCP and the window always agree.

**Verdict: yes, doable**, with zero cost (option A) or a small, measurable cost (option B) on the CPU
path. Unverified items: the option B cost (not measured) and the exact publish point in
`EmulationEngine` for machines that run without the engine (retrocore-cli).

---

## 3. Proposed common interface

Names below are placeholders until matched with the operator-keys design (see top). Package: the
definitions in `RetroCore.Abstractions` (like `KeyboardIndicator`), the snapshot
exchange in `Hosting`, the drawn control in the window app.

### 3.1 Panel description (static, built once per machine)

```
OperatorPanelLayout
  Name, Width, Height (panel units), background colour
  Sections[]            - a labelled box ("SYSTEM CONTROL", "STORAGE DATA", ...)
  Elements[]            - each has Id, Label, X, Y, and one of these kinds:

  Lamp            one lamp bound to one bit of a value source; on/off colours (packed ARGB)
  LampRow         N lamps bound to N bits of one value source, MSB first, optional group gaps
                  (S/360 shows bytes with parity lamps; a gap every 8 bits)
  Toggle          a two- or three-position switch; reports a value; may also light a lamp
  ToggleRow       N toggles that together form one value (the data/address switches)
  Rotary          a rotary selector with named positions (S/370 "address compare" / display select)
  Key             a momentary push button (START, STOP, LOAD, RESET) - SAME AS the operator-keys
                  work's key; this proposal does not add a second key type
  KeyWithLamp     a key with a lamp inside it (S/360 LOAD lamp, ND-100 lamp buttons)
  Label / Plate   fixed text
```

### 3.2 Value sources

Each lamp or lamp row names a source by a small integer index the machine assigns
(`PanelSource { Index, BitWidth, Name }`), never a string looked up at run time. The machine fills
source values; the panel maps bits to lamps. A Rotary may change WHICH register a LampRow source
reads (the S/360 storage/register display) - that choice is made by the machine, from the rotary
value it received through the input queue.

### 3.3 Machine-side interface

```
IOperatorPanelMachine
  OperatorPanelLayout Layout { get; }            // built once
  void SamplePanel(ref PanelAccumulator acc);    // machine thread; option B, every K instructions
  void PublishPanel(PanelSnapshotWriter w);      // machine thread; once per tick
  void PostPanelInput(int elementIndex, int value); // any thread; queued
  // drained by the machine at the start of Run, like ApplyPostedProblems
```

### 3.4 Snapshot

`PanelSnapshot`: `ushort[] Brightness` (one per lamp), `int[] SwitchValue` (one per toggle/rotary),
`long Sequence`. Fixed size from the layout, allocated once, triple-buffered.

---

## 4. Drawing it in the window app

- One drawn Avalonia control (`OperatorPanelControl`), rendered from `OperatorPanelLayout` the way
  `VirtualKeyboardControl` draws from a keyboard layout. Lamps drawn as circles whose colour is
  blended between off and on colour by brightness. Lamp colours are hardware colours and must NOT
  follow the theme (the retrocore-avalonia-ui skill lists LEDs among the colours that stay fixed).
- Refreshed on the render tick (the one that consumes frames), not the 120 ms status timer.
- Clicking a key / toggle / rotary calls the same named command as the cli and MCP (house UI style
  guide, `repo-standards/standards/UI-STYLE-GUIDE.md` section 13: every UI action is a named command
  the MCP server can call).
- Layout data per machine: a description built in C# by the machine package (like
  `KeyboardIndicator`), or a JSON file shipped with the machine. See decision 2.
- A photo-real panel (a scanned picture with lamps placed on it) is possible with the same layout
  data plus a background image; not proposed for the first version.

## 5. retrocore-cli and MCP

retrocore-cli has no window, so the panel is text and commands (shared code in `Cli.Hosts`, so both
hosts get them - house rule "retrocore-cli parity"):

- `panel.show` - prints the panel as text: each lamp row as a bit string grouped in bytes, with
  brightness shown as `#` (on > 2/3), `+` (between), `.` (off); toggles and rotaries with their
  position.
- `panel.watch [ms]` - reprints it in place every N ms until a key is pressed.
- `panel.press <key>`, `panel.set <toggle|row|rotary> <value>` - post input.
- MCP: the same commands, plus `panel.read` returning JSON (each element id, kind, value,
  brightness) so a test or an agent can read lamps exactly.

## 6. How to test it

- Unit tests per machine: put known values in the registers, call SamplePanel/PublishPanel, read the
  snapshot, assert the lamp bits. Brightness: run a tiny guest loop that sets a bit half the time,
  assert brightness near the expected fraction from the sample counts (exact count, not a tolerance:
  the sample points are fixed, so the count is exact and can be asserted exactly).
- Input: post a toggle value from another thread, run one slice, assert the machine register / guest-
  readable switch value changed and the snapshot reports it.
- Speed: a perf run with the panel off, option A, and option B, recorded in the CPU's
  `perf-history.jsonl`, before option B is turned on by default.
- UI: a headless Avalonia test that the control builds from a layout and that a click calls the
  command (not a pixel test; the skill explains why render tests miss display bugs).

## 7. Open decisions for Ronny

1. **How lamps get their brightness.** (a, recommended) The machine looks at the panel registers
   every so many instructions (for example every 1 024) and the lamp glows by how often the bit was
   on - looks like a real panel, small CPU cost that must be measured first. (b) Look once per screen
   refresh only - no CPU cost, but lamps show a frozen value, not a glow. (c) Every instruction -
   exact, but slows every instruction.
2. **Where the panel layout lives.** (a, recommended) In C# inside the machine package, like the
   on-screen keyboard layouts - checked by the compiler, no files to lose. (b) A JSON file per machine
   - editable without a build, but a typo shows up only at run time.
3. **Which panel first.** (a, recommended) IBM S/370 (the machine that asked; one shows the PSW,
   address and data lamps). (b) ND-100 (the legacy panel model already exists, but in the old code).
   (c) Sun-3 diagnostic LEDs (one 8-lamp row - smallest possible first step to prove the plumbing).
4. **Drawn or photo panel.** (a, recommended) A clean drawn panel from the layout data. (b) A
   picture of the real panel with lamps placed on it - looks like the real thing, needs a picture we
   are allowed to ship.
5. **Order with the operator-keys work.** (a, recommended) Wait for the keys mechanism to land, then
   add lamps and switches onto it. (b) Build both together now - risks two key types.
