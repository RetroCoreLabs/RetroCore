# RetroCore.CPU.PIC16C5x

A cycle-faithful **PIC16C5x-family** 12-bit microcontroller CPU core for the
RetroCoreLabs Emulation (RetroCore) ecosystem.

The PIC16C5x is General Instrument / Microchip's 12-bit-core PIC family: a Harvard
machine with a separate word-wide program ROM and a small 8-bit data register file,
12-bit instruction words, ~33 instructions, a W (working) accumulator, memory-mapped
special-function registers (`INDF`, `TMR0`, `PCL`, `STATUS`, `FSR`, `PORTA`, `PORTB`),
a 2-level hardware return stack, a TMR0 timer with a shared prescaler, a watchdog
timer, and `TRIS`/`OPTION` direction/option registers.

This core's first job is **low-level emulation (LLE)** of the Apple **342S0440-B**
ADB transceiver — a **GI PIC1654S** running a 1 KB mask-ROM firmware — so the Mac II
family (II / IIx / IIcx / IIci / SE30) can execute the real transceiver firmware
instead of a hand-written behavioural guess. The package is ADB-agnostic: it exposes
the I/O ports as hooks and knows nothing about ADB, VIA, or `newaction`.

## Variants

One model-parameterized core (`Pic16C5xVariant`) covers the whole family. They differ
only in program-ROM width, data-RAM width, port count, the I/O model (GI wired-AND vs
CMOS tri-state), the system-instruction decode path, and the clock divider:

| Variant   | Program ROM | Data RAM | Ports     | Family | Clock ÷ |
|-----------|-------------|----------|-----------|--------|---------|
| PIC16C54  | 512 × 12    | 25 B     | A,B       | CMOS   | 4       |
| PIC16C55  | 512 × 12    | 24 B     | A,B,C     | CMOS   | 4       |
| PIC16C56  | 1024 × 12   | 25 B     | A,B       | CMOS   | 4       |
| PIC16C57  | 2048 × 12   | 72 B     | A,B,C     | CMOS   | 4       |
| PIC16C58  | 2048 × 12   | 73 B     | A,B       | CMOS   | 4       |
| PIC1650   | 512 × 12    | 23 B     | A,B,C,D   | GI     | 4       |
| **PIC1654S** | **512 × 12** | **25 B** | **A,B** | **GI** | **8** |
| PIC1655   | 512 × 12    | 24 B     | A,B,C     | GI     | 4       |

## Faithfulness notes

- **PIC1654S clock divider is ÷8, not ÷4.** The PIC1654S overrides the
  usual ÷4 to ÷8 (3.6864 MHz oscillator → 460.8 kHz instruction rate). `ExecuteOne()`
  returns **instruction cycles** (1, or 2 for CALL/GOTO/RETLW, +1 for a taken skip or
  a `PCL` write); multiply by `ClockDivider` for oscillator clocks.
- **On the GI parts (PIC1650/1654S/1655) the system instructions `OPTION`, `SLEEP`,
  `CLRWDT`, `TRIS` decode as `NOP`.** They only exist on the CMOS PIC16C54-58, which
  consult the secondary `0x00x` opcode sub-table.
- **GI STATUS** reads its upper 5 bits (`PA`/`TO`/`PD`) as 1; writing STATUS forces
  them to 1. The CMOS parts preserve `TO`/`PD` and allow the rest to be written.
- The reset vector is the **top** of program memory (`programMask`), not address 0.

## Layering

`RetroCore.CPU.PIC16C5x` sits on `CPU.Base`: it derives from `CpuBase`,
owns typed `Pic16C5xRegisters` / `Pic16C5xInstructionset` / `Pic16C5xDisassembler`
fields (no casts, no generics, no `CpuContext`), supports an attachable debugger,
tracer, and the machine-adaptive perf harness, and reads a `[CpuDescription]`.

Program memory is an **internal word-addressed store** (`LoadProgram(...)`); the data
register file (incl. side-effecting SFRs) is internal to the CPU. The `ISystemBus`
passed to the constructor satisfies `CpuBase` but is not used for instruction fetch.

## I/O port hooks (ADB-agnostic)

```csharp
cpu.OnPortRead  = port => externalPinLevels;          // port is Pic16C5xPort.PortA / PortB / ...
cpu.OnPortWrite += (port, value, trisMask) => { ... }; // trisMask: 1 bits = input (high-Z)
cpu.OnTrisChange += (port, trisMask) => { ... };
```

When firmware reads a port the core calls `OnPortRead` to sample external pin levels;
when it writes, it drives `OnPortWrite` with the latch value and direction mask. With
no read hook attached, reads return the output latch (read-back).

## References

- **PIC16C5X Data Sheet** — Microchip document **DS30453E**:
  <https://ww1.microchip.com/downloads/en/DeviceDoc/30453E.pdf>
  This is the family datasheet for the CMOS parts (PIC16C54/55/56/57/58 and the
  `CR` ROM variants): instruction set, register-file map, `STATUS`/`OPTION`/`TRIS`
  bit definitions, TMR0 + prescaler, watchdog, and reset behaviour — all of which
  this core implements. The GI **PIC1650 / PIC1654S / PIC1655** are the earlier
  bipolar/NMOS members of the same 12-bit core; they share the instruction set but
  differ in the I/O model (wired-AND ports, no functional `TRIS`/`OPTION`), as noted
  under *Faithfulness notes* above.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.PIC16C5x
```

## Usage

```csharp
using RetroCore.CPU.PIC16C5x;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.CPU.PIC16C5x/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.CPU.PIC16C5x/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.CPU.PIC16C5x/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
