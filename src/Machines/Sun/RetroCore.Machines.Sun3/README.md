# RetroCore.Machines.Sun3

Sun-3 family workstation emulator — Sun-3/50, 3/60, 3/75, 3/110, 3/140,
3/160 and 3/260 on the canonical NuGet `SystemBus` + `MachineBuilder`
stack.

A single [`Sun3Machine`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun3/src/Sun3Machine.cs) class covers all seven
within-family variants via a constructor `configId`. Default = Sun-3/60
(the variant the legacy emulator boots SunOS on).

**Network** (telnet, ftp, the internet, the real network): [NETWORK.md](../NETWORK.md).

## Variants

| configId | CPU   | Clock     | RAM   | IDPROM | Notes                                          |
|----------|-------|-----------|-------|--------|------------------------------------------------|
| `50`     | 68020 | 15 MHz    | 8 MB  | 0x12   | Desktop, no VME                                |
| `60`     | 68020 | 16.67 MHz | 24 MB | 0x17   | Desktop, no VME — **default**, boots SunOS    |
| `75`     | 68020 | 16.67 MHz | 16 MB | 0x11   | Desktop + VME                                  |
| `110`    | 68020 | 16.67 MHz | 16 MB | 0x14   | Desktop + VME                                  |
| `140`    | 68020 | 16.67 MHz | 16 MB | 0x11   | Carrera deskside                               |
| `160`    | 68020 | 16.67 MHz | 16 MB | 0x11   | Carrera deskside                               |
| `260`    | 68020 | 25 MHz    | 16 MB | 0x13   | VME rackmount                                  |

Sun-3x (3/80 Hydra, 3/460 Pegasus) is a different architecture —
MC68030 + integrated PMMU + 32-bit VA + PROM at 0xFEFE0000. It is
**permanently out of scope** for this package and lands in
`RetroCore.Machines.Sun3x` in a follow-up session.
Constructing `new Sun3Machine("3x80")` throws `ArgumentException`.

## Quickstart

```text
cli> machine.start sun3                                       # default: bwtwo console, matrix keyboard
cli> machine.start sun3 --args "--display=serial-a"           # serial console on ttya
cli> machine.start sun3 --args "--keyboard=typewriter"        # Nordic / German / Dvorak / … keyboard
cli> machine.start sun3 --args "--display=serial-a --keyboard=typewriter"
```

Boot SunOS 4.1.1 from the test-fixtures HDD image. The CLI host resolves
relative paths against its **own working directory** (e.g. the retrocore-cli
runner directory), not against this package — so use an **absolute path**.
Two equivalent ways:

**A. Mount inline at start, via `machine.start --args "..."`:**

```text
cli> machine.start sun3 --args "--hdd=0=$RETROCORE_REPO\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img"
```

Storage flags **must** live inside the quoted `--args` string —
`machine.start` itself only knows `--args`; a bare `--hdd=...` on the
command line is silently dropped. Legacy form is `--hdd=UNIT=path`
(unit `0` is the SCSI boot disk).

**B. Attach paused, mount, then run** (cleaner — no quoting):

```text
cli> machine.create sun3
cli> machine.mount hdd $RETROCORE_REPO\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img 0
cli> machine.slots                                                  # verify
cli> machine.run                                                    # boot
```

`machine.create` keeps the CPU paused until you call `machine.run`, so the
mount lands before the PROM tries to read the disk. (Requires the host to
register `IMachineRunControl` — retrocore-cli does; headless / no-gate runners
will warn "this host doesn't expose a run-control gate" and the CPU
may still tick before the mount.)

The image is **gitignored** (1 GiB) — restore it from the read-only `/org/`
master before each manual boot test (the SCSI write path can corrupt the
working copy).

Once running:

```text
display.status      # confirm IGraphicsMachine is on (yes for default; no for --display=serial-a)
display.show        # framebuffer to SDL window
console.list        # show ttya / ttyb ports
console.show ttya   # attach VT100 renderer to the serial console
chip.list           # 19 chips (CPU, MMU, SCC×2, RTC, MemErr, IntReg, LANCE, SCSI, BWTWO, FC=3 registers)
chip.info BWTWO     # bit-decoded register browser
```

Hold **`F11` + tap `A`** to send Sun **Stop-A** — drops SunOS into the
PROM "ok>" prompt. (Host `F12` is reserved by retrocore-cli.)

## Capability interfaces — what each surface does

`Sun3Machine` implements five capability interfaces that the Cli /
retrocore-cli host queries to light up its surfaces:

| Capability             | Surface                                              | Cli verb                                                            |
|------------------------|------------------------------------------------------|---------------------------------------------------------------------|
| `IGraphicsMachine`     | bwtwo monochrome framebuffer at PA `0xFF000000`      | `display.show`, `display.status`                                    |
| `IConsoleHost`         | Two SCC serial ports: `ttya` (zs0 chA), `ttyb` (chB) | `console.list`, `console.show ttya`, `console.show ttyb`            |
| `IInputMachine`        | Host keyboard → Sun Type-2/5 scancodes → zs1 chA. Two modes (see below): **matrix** via `KeyDown`/`KeyUp`, **typewriter** via `TextInput(char)`. | (auto) SDL key + text events forwarded by the host pump             |
| `IConfigurableMachine` | `--display=<mode>` + `--keyboard=<mode>` at attach time | `machine.start sun3 --args "--display=serial-a --keyboard=typewriter"` |

(There's no `IAudioMachine` — Sun-3/60 has no on-board sound chip.)

### Keyboard input

`Sun3Machine` honours both halves of `IInputMachine`:

- **`KeyDown(HostKey)` / `KeyUp(HostKey)`** — translates the host key
  through [`SunKeyboardMapper`](https://github.com/RetroCoreLabs/RetroCore.Chips.Sun/blob/master/src/SunKeyboardMapper.cs)
  into a Sun Type-2/5 scancode (bit 7 set for key-up) and queues it on
  the **keyboard SCC (zs1) channel A** receive FIFO. The PROM's
  keyboard ISR pops bytes the way it would from real silicon. Driven
  by physical key position (the matrix path).
- **`TextInput(char)`** — only active in `--keyboard=typewriter` mode
  (see below). The character the host OS produced after applying the
  user's keyboard layout is mapped via
  `SunKeyboardMapper.MapCharToSun(char, out bool needsShift)` into the
  Sun scancode + optional Shift wrap, then queued on the same SCC
  channel. Unicode outside the Sun ANSI repertoire (`æøå`, em-dashes,
  fancy quotes) is silently dropped.

retrocore-cli's SDL key-event handler forwards every key event to
`IInputMachine.KeyDown` / `KeyUp` automatically, and SDL TextInput
events to `IInputMachine.TextInput` — no extra Cli verb needed.
Typing at the bwtwo framebuffer prompt "just works" once SunOS has
loaded the keyboard driver.

#### Two keyboard translation modes

Sun-3 supports two host-keyboard translation modes, switchable with
`--args "--keyboard=<mode>"`:

| Mode               | Aliases                   | What gets translated                                                       | Best for                                                              |
|--------------------|---------------------------|----------------------------------------------------------------------------|-----------------------------------------------------------------------|
| **matrix** (default) | `positional`, `raw`       | Physical key **position** — `HostKey.A` → Sun "A" regardless of host layout. Driven by `KeyDown` / `KeyUp`. | Chord input (Stop-A, Ctrl-letter), games / OS that read raw scancodes, US-layout users. |
| **typewriter**     | `symbolic`, `text`        | The **character** the host OS produced (after layout) — Nordic Shift+7 → Sun "/". Driven by `TextInput(char)` with a synthesised Shift wrap as needed; printable-key `KeyDown` / `KeyUp` are suppressed so input isn't doubled. | Non-US layouts (Nordic, German, Dvorak, AZERTY, …) where you want what you typed on your physical keyboard to reach the Sun verbatim. |

```text
cli> machine.start sun3 --args "--display=serial-a --keyboard=typewriter"
```

Navigation and control keys (arrows, function keys, Stop / L1,
Escape, Tab, Return, modifiers) always pass through `KeyDown` /
`KeyUp` regardless of mode — only printable letter / digit /
punctuation keys change route.

#### Keyboard map (host → Sun Type-2/5, matrix mode)

All mapped host keys produce the matching Sun scancode on the keyboard
SCC (zs1) channel A; key-up events OR `0x80` into the scancode (Sun
make/break convention). Unmapped host keys are silently dropped — they
never reach the PROM.

**Alphanumerics**

| Host keys      | Sun keys                                  |
|----------------|-------------------------------------------|
| `A`..`Z`       | Standard QWERTY layout (Sun Type-5 ANSI). |
| `0`..`9`       | Number-row digits.                        |

**Control + whitespace**

| Host key      | Sun key                  |
|---------------|--------------------------|
| `Return`      | Return / Enter (main).   |
| `Escape`      | Esc.                     |
| `Backspace`   | Backspace.               |
| `Tab`         | Tab.                     |
| `Space`       | Space.                   |
| `Delete`      | Delete (Sun "Del").      |

**Punctuation** (US ANSI layout)

| Host key   | Glyph | Notes                                           |
|------------|-------|-------------------------------------------------|
| `OemMinus` | `-`   | Number-row minus.                               |
| `OemPlus`  | `=`   | Maps to Sun "=" (legacy alias).                 |
| `Oem4`     | `[`   |                                                 |
| `Oem6`     | `]`   |                                                 |
| `Oem5`     | `\\`  |                                                 |
| `Oem1`     | `;`   |                                                 |
| `Oem7`     | `'`   |                                                 |
| `Oem3`     | `` ` ``   | Backtick / grave.                           |
| `OemComma` | `,`   |                                                 |
| `OemPeriod`| `.`   |                                                 |
| `Oem2`     | `/`   | On US ANSI, the key right of `.`. On Nordic / German / etc. layouts the physical `Oem2` key is something else — use **typewriter mode** (`--keyboard=typewriter`) if you want `Shift+7` (or whatever your layout uses) to actually produce Sun `/`. |

**Modifiers**

| Host key                  | Sun key                                            |
|---------------------------|----------------------------------------------------|
| `LeftCtrl` / `RightCtrl`  | Control (Sun has one Control; both host keys collapse). |
| `LeftShift`               | Left Shift.                                        |
| `RightShift`              | Right Shift.                                       |

Alt / Meta / Super / Compose / AltGraph / Caps Lock are **not yet
mapped** — Sun-3/60 SunOS boot doesn't need them. Future work tracked
in `SunKeyboardMapper.cs`.

**Arrow keys (Sun Type-2/3 "R-series")**

| Host key | Sun key       |
|----------|---------------|
| `Up`     | R8 / Up       |
| `Down`   | R14 / Down    |
| `Left`   | R10 / Left    |
| `Right`  | R12 / Right   |

**Function keys** (Sun L-strip — left-of-keyboard column on Type-5)

| Host key   | Sun key      |
|------------|--------------|
| `F1`       | `L2` (Again / Props) |
| `F2`       | `L3`         |
| `F3`       | `L4`         |
| `F4`       | `L5` (Front) |
| `F5`       | `L6` (Copy)  |
| `F6`       | `L7` (Open)  |
| `F7`       | `L8` (Paste) |
| `F8`       | `L9` (Find)  |
| `F9`       | `L10` (Cut)  |
| `F10`      | _(unmapped)_ |
| **`F11`**  | **`L1` (Stop)** — see L1-A note below. |
| `F12`      | _(reserved by retrocore-cli, see below)_ |

**Keypad**

| Host key            | Sun key       |
|---------------------|---------------|
| `Subtract`          | KP `-`        |
| `NumPadEnter`       | KP Enter      |
| `NumPadEquals`      | KP `=`        |
| `NumPadBackspace`   | KP Backspace  |

The other keypad keys (0-9 / `+` / `*` / `/` / `.`) are not yet mapped.

#### L1-A "Stop-A" abort

Hold **`F11`** and tap **`A`** to drop SunOS (or the PROM monitor's
auto-boot loop) into the PROM "ok>" prompt. This is the canonical Sun
abort sequence, equivalent to pressing the **L1+A** keys on a real Sun
Type-5 keyboard.

The `F11 = L1` choice is deliberate: `F12` is consumed by retrocore-cli
for its command-overlay toggle and can never reach the guest, and
`F11` fits the "next function key = next L-strip key" pattern that
already covers `F1..F10 → L2..L10`. The mapping lives in
`SunKeyboardMapper.cs` (`HostKey.F11 → scancode 1`);
`SunKeyboardMapper.IsAbortKey(HostKey)` returns `true` iff the key is
`F11`.

#### Host keys reserved by retrocore-cli

These keys never reach the Sun-3 (the Cli runner intercepts them):

| Host key | Cli action                              |
|----------|-----------------------------------------|
| `F12`    | Toggle the command-overlay window.      |

(The full Cli reserved-key list lives in
`RetroCore.UI.TextOverlay`; the entry above is the only one that
collides with a Sun scancode the user is likely to want.)

## Console output routing — framebuffer vs serial

The Sun-3 PROM reads the **`eed_console`** byte (EEPROM offset `0x01F`) at
boot to decide where to send banner / memory-test / monitor-prompt output.
Three legal values:

| `eed_console` | Constant            | Output destination                                | Input source                             |
|---------------|---------------------|---------------------------------------------------|------------------------------------------|
| `0x00`        | `EED_CONS_BW`       | bwtwo mono framebuffer (`0xFF000000`)             | Keyboard (zs1) → fallback ttya on miss   |
| `0x10`        | `EED_CONS_TTYA`     | SCC zs0 channel A (RS-232 serial port A)          | Same port (full-duplex)                  |
| `0x12`        | `EED_CONS_COLOR`    | Color framebuffer (cgfour / cgsix) when present   | Keyboard (zs1) → fallback ttya on miss   |

**The default for Sun-3/60 is `EED_CONS_BW`** because the variant ships
with the on-board bwtwo. `Sun3Machine.SelectConsoleDevice` picks the
value at construction time based on the variant's display capability;
headless variants (no on-board display) get `EED_CONS_TTYA` automatically.

### "I see boot text in the SDL window but `console.show` is blank"

That's correct behaviour. With `eed_console = EED_CONS_BW`:

- The PROM draws every character on the bwtwo at PA `0xFF000000` —
  that's what `display.show` renders in the SDL2 window.
- The SCC serial chip emits **zero bytes** during boot (the
  `Sun3_60_ConsoleOutputDuringBootTests` regression test pins this
  numerically — 0 bytes on ttya / ttyb, ~131 KB of pixels on VRAM).
- When the keyboard probe times out the PROM prints "No keyboard
  found — using rs232 port as input" *on the framebuffer*, and starts
  polling ttya for **INPUT** only. Output stays on the framebuffer.
- `console.show` in the Cli attaches a VT100 renderer to ttya — there's
  nothing to render because nothing is being transmitted.

### Getting boot output on the serial console

Pass `--display=serial-a` (or `serial` / `none` / `ttya`) at attach:

```text
cli> machine.start sun3 --args "--display=serial-a"
cli> console.show ttya
```

The PROM then prints the full banner / memory test / monitor prompt on
ttya — the framebuffer stays dark, `console.show ttya` lights up:

```text
No Keyboard Found: Using RS232 Port A as input!
Selftest Completed.

 Sun Workstation, Model Sun-3/60C/G.
 ROM Rev 3.0.1, 24MB memory installed, Serial #0.
 Ethernet address 8:0:20:1:2:...
```

Under the hood `IConfigurableMachine.ConfigureFromArgs` patches the
EEPROM `eed_console` byte to `0x10 (EED_CONS_TTYA)`, recomputes the
diagnostic-section XOR checksum the PROM POST validates, **disables
the bwtwo + monitor-sense devices** so the PROM's display probe
returns "no display present", and calls `Reset()` so the next boot
re-reads the EEPROM. The cold-boot Enable register lands on `0xA0`
(NOTBOOT | SDVMA — no VIDEO because bwtwo is off) instead of the
usual `0xA8`. Regression-locked by
[`tests/Sun3_60_ConsoleOutputDuringBootTests.SerialConsoleMode_OutputAppearsOnTtya`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun3/tests/Sun3_60_ConsoleOutputDuringBootTests.cs)
which asserts 450+ bytes flow through ttya during cold boot.

## Cli `--args` reference

All runtime configuration goes through `IConfigurableMachine.ConfigureFromArgs`
at `machine.start` time:

```text
cli> machine.start sun3 --args "--display=<mode> --keyboard=<mode>"
```

### `--display=<mode>`

| Argument           | `eed_console` | Result                                                      |
|--------------------|---------------|-------------------------------------------------------------|
| `bw` / `bwtwo`     | `0x00`        | bwtwo framebuffer (default for Sun-3/60)                    |
| `color` / `cgfour` | `0x12`        | Color framebuffer (color-capable variants only)             |
| `serial-a` / `ttya` / `serial` / `none` | `0x10` | SCC zs0 channel A, bwtwo disabled                |

### `--keyboard=<mode>`

| Argument                              | Mode         | Purpose                                                                                                |
|---------------------------------------|--------------|--------------------------------------------------------------------------------------------------------|
| `matrix` / `positional` / `raw`       | matrix (default) | Physical key position → Sun scancode. Best for chord input (Stop-A, Ctrl-letter) and US-layout users. |
| `typewriter` / `symbolic` / `text`    | typewriter   | Character after host OS layout → Sun scancode + Shift wrap. Required for Nordic / German / AZERTY / Dvorak / … users who want what they typed to reach the Sun verbatim. |

Unknown values throw `ArgumentException` with the legal set listed —
the Cli surfaces this as an attach error. See the
"Two keyboard translation modes" section above for the detailed
behaviour.

## Boot PROM

Every Sun-3 model boots the same PROM file, `sun3_60_v3.0.1.bin` (the Sun-3/60 PROM, version
3.0.1). **It is not in the package or the repository.** The user puts a file they own in
`<data folder>/Machines/Sun3/ROMs`; the machine finds it through its one required ROM slot,
`prom`, which checks the size and MD5 below. With the file missing or wrong the PROM is empty,
the slot is reported in the machine's ROM report, and the host shows which file to put where
instead of a running machine. The tests read the same file through the ROM lookup, and fail
with a text that names the file and the folders searched when it is not installed.

- Size 65,536 bytes, MD5 `28597f8a7f59b44395a398e152203505`, SHA-1
  `6e48414ce2139282e69f57612b20f7d5c475e74c`.
- Licence: not known (Sun's copyright).

No code reads any other Sun-3 PROM (3/50, 3/80, 3/110, 3/160, 3/260, 3/E) today. The ID PROM is not a file:
`Sun3IdpromChip` builds it in code.

## Regression gate

Sun-3/60 must reach the PROM `print_banner` checkpoint
(`0x0FEF0C58`) within 200 M instructions — that's the legacy
emulator's current parity point. The boot test is in place
(`Sun3_60BootTests.Sun3_60_Boot_ReachesPostBannerEntry`) but
`[Ignore]`'d until the host bundles the v3.0.1 PROM bytes and the
FC=3 boot-mode redirect chip wrappers land in `Chips.Sun`. Matches
the Sun-4c `Sun4cSS2BootTests` precedent.

## Performance baseline

Tight NOP loop running from RAM at PA 0x1000 (MMU bypassed pending the
boot-mode redirect work): hard floor is `> 1 M instr/sec` on every
commit — see [`tests/Sun3MachinePerfTests.cs`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun3/tests/Sun3MachinePerfTests.cs)
and the machine-local history in
[`perf/perf-history.jsonl`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun3/perf/perf-history.jsonl).

## Handoff

For continuation work (SunOS / NetBSD installation media boot, the next
milestone past PROM cold boot), read
[`DOCS/HANDOFF.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun3/DOCS/HANDOFF.md). It names every relevant chip,
test, ROM offset, and known unknown — a cold-start agent can pick up
without re-reading the boot history.

## Reference

- **PROM boot internals (reverse-engineered)**:
  [`src/docs/sun3-prom-boot-reference.md`](src/docs/sun3-prom-boot-reference.md)
  — required reading before touching `mmu_init_segments`, the OBIO PROM
  mirror, or the FC=3 helper family. Covers POST LED progression, MMU
  init steps, the VA-indexed mirror contract, and the boot-blocker
  history (which fixes landed in which commit, and why).
- Architectural briefing: `src/docs/architecture/sun3-machine-port-briefing.md` (monorepo-internal; not carried into the standalone repo)
- Legacy source of truth: `Emulated.Machines/Sun/Sun3/MachineSun3.cs` + `MachineSun3Memory.cs`
- MC68K CPU NuGet: `RetroCore.CPU.MC68K`
- Sun-3 MMU + Sun-vendor chips: `RetroCore.Chips.Sun`
- Intersil ICM7170 TOD: `RetroCore.Chips.Intersil`
- Zilog Z8530 SCC: `RetroCore.Chips.Zilog`
- Z8530 → IMachineConsole adapter (`ttya` / `ttyb` wrapping): `RetroCore.Adapters.Console.Zilog`

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Sun3
```

## Usage

```csharp
using RetroCore.Machines.Sun3;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.Sun3/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.Sun3/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.Sun3/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Sun3\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Sun3\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
