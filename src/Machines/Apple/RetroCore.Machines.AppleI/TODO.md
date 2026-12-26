# TODO — RetroCore.Machines.AppleI

```status
package: RetroCore.Machines.AppleI
phase: done
boots: yes (Woz monitor runs)
tests: passing, including Cli chip-browser integration
blocker: —
```

**Status:** Boots correctly. Chips visible to the Cli chip browser via canonical `SystemBus` chip-discovery. Architectural cleanup complete — `AppleIBus` violator retired in favour of `MachineBuilder`.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-18

---

## Completed (2026-05-18) — full migration to MachineBuilder

Replaced the custom `AppleIBus : ISystemBus` violator with the canonical `SystemBus` composed via `MachineBuilder`.

What changed:

- **Deleted** `src/AppleIBus.cs` (the violator — was implementing every standard chip-source method as a no-op).
- **Added** `src/AppleIPia.cs` — a new `IMemoryDevice` chip that claims the entire `$D000-$DFFF` page. It internally masks `addr & 3` and dispatches to either `AppleIKeyboard` or `AppleIDisplay`, faithfully replicating the silicon decode (the real 6820 PIA only saw address bits 0..1, so the four register addresses alias through the whole 4 KB page). Carries its own `[Chip]` metadata. Exposes a side-effect-free `PeekByte` so the Cli chip browser can inspect $D010 without dropping the pending keypress.
- **Rewrote** `src/AppleIMachine.cs` to compose its `SystemBus` through `MachineBuilder`:
  - `.Ram(0x0000, 0xBFFF, "Main_RAM_48KB")` — 48 KB fast-path RAM
  - `.Chip(pia, "Apple I PIA")` — installs `AppleIPia` as the memory-mapped device for $D000-$DFFF
  - `.Chip(keyboard, "Apple I Keyboard")` / `.Chip(display, "Apple I Display")` — registered for chip discovery only (not memory-mapped themselves, they live behind the PIA router)
  - `.ROM(0xE000, 0xFFFF, "AppleI_Embedded").LoadArray(EmbeddedAppleBasicRom.Rom)` — single 8 KB ROM blob (Integer BASIC + Krusader + WozMon + vectors all in one image). Later change: the ROM bytes are no longer in the source code; the region is named `AppleI_ROM` and is loaded from the required `system` ROM slot, a file the user puts in `<data folder>/Machines/AppleI/ROMs` as `apple1.rom`.
- Removed the `InstallPia(...)` callback wiring and the manual `RegisterDevice(_keyboard)` / `RegisterDevice(_display)` calls — `MachineBuilder.Chip()` handles both memory mapping (for the PIA) and chip-discovery registration (for all three chips).
- Added `AppleIKeyboard.PeekData()` so the PIA's non-mutating peek can return the latched ASCII without acknowledging the ready flag.
- Added a project reference to `RetroCore.SystemBus`.

Verification:

- `dotnet build` clean.
- AppleI test suite (NUnit discovery returns 0 here — no behavioural tests exist in this package yet) passes vacuously.
- `Cli.IntegrationTests` AppleI-specific filter (6 tests) all pass: chip discovery still surfaces "Apple I PIA" + "Apple I Keyboard" + "Apple I Display" with full `[Chip]` metadata.
- Full `Cli.IntegrationTests` suite: 86 / 87 pass; the single failure (`Tiki_video_info_default_returns_capabilities_table`) is unrelated to AppleI and was pre-existing under the in-flight Tiki display work.

---

## Hardware accuracy gaps (open)

Apple I hardware features the emulator either approximates or doesn't model
at all. Listed in declining priority — each is small, documented, and a good
"learn-the-hardware" starter task.

### 1. Front-panel buttons (DONE 2026-05-18 — wired)

Real Apple I had two physical buttons next to the keyboard connector that were
NOT part of the ASCII keyboard:

| Button       | Wired to        | Effect                                                        |
|--------------|-----------------|---------------------------------------------------------------|
| CLEAR SCREEN | Video TTL only  | Wipes framebuffer, homes cursor. CPU keeps running.           |
| RESET        | 6502 /RES pin   | Restarts CPU from reset vector ($FF00 = WozMon). Screen UNCHANGED — previous output stays visible until scrolled away or CLEAR SCREEN pressed. |

**PC key mapping** (in `AppleIMachine.KeyDown`):

| PC key       | Effect                                                            |
|--------------|-------------------------------------------------------------------|
| `Home`       | CLEAR SCREEN (mnemonic: cursor goes home)                         |
| `End`        | RESET        (mnemonic: end the current program)                  |
| `Home`+`End` | Cold-boot feel (do both — or call public `Reset()` method)        |

Also exposed as `AppleIMachine.PressClearScreenButton()` and
`AppleIMachine.PressResetButton()` so host UIs (Avalonia toolbar, Cli
`machine.reset` etc.) can offer a button without simulating a keypress.
Implemented faithfully to silicon: CLEAR SCREEN does NOT reset the CPU; RESET
does NOT clear the screen. The `MachineBase.Reset()` is the cold-boot path
(clears everything including the keyboard latch).

### 2. DSP bit-7 "display busy" timing — currently always-ready (TODO)

`AppleIDisplay.Read($D012)` returns 0 unconditionally — bit 7 is documented
as "always ready" in `src/AppleIDisplay.cs:131`. On the real machine bit 7
was set while the video shift register was busy outputting the previous
character (~16ms per char at the 60 Hz character clock). WozMon's ECHO
subroutine spins on this:

```asm
ECHO    BIT DSP        ; bit 7 = display ready
        BMI ECHO       ; loop until ready
        STA DSP        ; write character
```

Because we always return 0, the BMI loop falls through immediately and the
6502 emits text at unlimited CPU speed instead of the authentic ~1000
chars/sec typewriter pace.

**Fix sketch**: on each write to $D012, set a busy counter (~1 ms worth of
6502 cycles, or a fraction of a frame). Decrement on every chip Tick or per
frame render. Return `0x80` when busy, `0x00` when ready. Either tie the
counter to wall-clock frames (coarse, simple) or to CPU instruction count
(accurate, requires a callback from the machine's Run loop). The wall-clock
approach is fine for visual fidelity.

**Why TODO not done now**: the fix changes guest-visible character output
rate, which is a behavioural change requiring a separate decision about
whether we want strict silicon fidelity or the current "instant output" feel.

### 3. ACI — Apple Cassette Interface card (1976 add-on, not modelled)

The ACI was a $75 plug-in card that lived at `$C000-$C0FF` (well within our
currently-empty `$C000-$CFFF` expansion region) and provided cassette tape
load/save for Integer BASIC programs.

Memory map:
- `$C000` — input level (bit 7 = audio in high)
- `$C001..$C0FF` — driver firmware (256 bytes of ROM)
- Output to tape via a different port (some sources cite `$C100`).

User flow on the real machine:
1. Type `E000R` at the WozMon `\` prompt to start Integer BASIC.
2. Type `C100R` (or run the driver) to invoke the ACI.
3. Push play on a tape recorder connected to the audio jacks.

**Implementation sketch**:
- New `AppleIACI : IMemoryDevice, IChip` in `src/AppleIACI.cs` claiming
  `$C000-$C0FF`. Holds the 256-byte firmware blob (public-domain — listings
  in Apple's original ACI manual).
- Cassette I/O hooks into `MachineMediaType.Tapes` (already declared in the
  `[MediaDirectory]` attribute on AppleIMachine; today it's an empty
  placeholder).
- File formats to support: `.wav` (raw audio at 4 kHz Manchester encoding)
  and `.aci` / `.cas` (decoded binary, faster). Cross-reference: the same
  pattern exists in the legacy AppleI emulator under
  `Emulated.Machines/Apple/AppleI/` if any cassette code survived the
  migration.
- Wire to the existing `StorageManager` infrastructure (see
  `src/docs/storage.md`) — `tape0` slot, mount via Cli
  `tape.mount <file>`.

**Effort**: low — small chip, well-documented, public-domain firmware.

### 4. Optional: model the no-character-set limitation honestly

The Apple I keyboard ROM only produced uppercase ASCII `$A0..$DF` (64
chars) — no lowercase, no punctuation past `_`. Our `AppleIKeyboard` already
folds lowercase to uppercase but happily forwards every shifted-symbol
(`@#$%^&*()`) — those weren't on the real ASCII-22 keyboard. Cosmetic; not
a correctness gap, just a documentation note for completeness.

---

## History

### Interim fix (2026-05-17)

Before the full migration, an interim fix made the chips visible to the Cli browser without changing the bus architecture: `AppleIKeyboard` gained `[Chip]` metadata, `AppleIBus` got a working `RegisterDevice(IChip)` backed by a list, and `AppleIMachine` registered both halves manually. That fix is now obsolete — the migration above does the right thing through the standard chip-discovery path.
