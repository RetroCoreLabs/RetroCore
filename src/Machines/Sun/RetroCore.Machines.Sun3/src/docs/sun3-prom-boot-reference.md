# Sun-3/60 PROM Boot Reference

Reverse-engineered reference for the Sun-3/60 v3.0.1 boot PROM
(`sun3_60_v3.0.1.bin`, 64 KiB at PA `0x0FEF0000` and OBIO mirror at
`0x100000`). Useful when porting / debugging the Sun-3 machine, the
Sun-3 MMU, or the OBIO PROM mirror chip. Sister-package authors
(Sun-3x, Sun-4, Sun-4c) should read this first — most of the MMU
mechanics carry over.

If you're consuming the package, you do not need this file. It exists
for the maintainers and for future agent runs that hit the same boot
blockers we did.

## 1. Reset and PROM vectors

After power-on / RESET the MC68020 fetches the initial SSP and PC from
PROM offset 0. The Sun-3 PROM exposes a small vector table at the
start of the image:

| PROM offset | Vector slot          | Value (Sun-3/60 v3.0.1)               |
|-------------|----------------------|----------------------------------------|
| `0x0000`    | `pv_initsp`          | initial SSP                            |
| `0x0004`    | `pv_startmon`        | `0x0FEF018E` (`cold_boot_init`)        |
| `0x0008`    | `pv_diagberr`        | `0x0FEFBAA0` (`post_error_handler`)    |
| `0x000C`    | `pv_address_err`     | `0x0FEF01D6` (`exc_address_error`)     |

The MC68000-style 6-byte vector table at PA `0..0x3F` is therefore
the *PROM image bytes*, not RAM. The CPU reads them through the
boot-mode redirect (see §2).

## 2. Boot mode (`Enable.NOTBOOT` = 0)

On cold reset, the Sun-3 `Enable` register has `NOTBOOT = 0`. While
`NOTBOOT = 0`:

- All supervisor program fetches (FC = 6) bypass the MMU and read
  directly from the PROM image, mirrored through every page of the
  low VA space (`PROM_BASE | (VA & (PROM_SIZE - 1))`).
- All other accesses (data, user, control) go through the MMU
  normally.

This is what lets the CPU run PROM code from PC = `0xFEF0190+` before
any segmap entry exists.

POST writes `NOTBOOT = 1` near the end of `mmu_init_segments` (see §4).
From that point on, supervisor program fetches go through the MMU —
so a self-mapping PMEG entry must already be installed for the PROM
range, otherwise the very next instruction fetch faults.

In RetroCore, the boot-mode redirect lives in
`Sun3BootTranslator` (`src/Mmu/Sun3BootTranslator.cs`). It checks
`Enable.NOTBOOT` for every FC = 6 access and routes accordingly.

## 3. POST progression (diagnostic LEDs)

The PROM writes a single-byte LED code to FC = 3 region 7
(`0x70000000`) at each stage of POST. The diagnostic LED is visible
on the front panel of a real Sun-3 and also exposed via
`Sun3Machine.DiagLed`.

| LED  | Test                                            |
|------|--------------------------------------------------|
| 0xFF | SCC register read-back                          |
| 0xFE | PROM checksum                                   |
| 0xFC | Context register read-back                      |
| 0xFB | Segment map read-back                           |
| 0xFA | Segment map pattern test                        |
| 0xF9 | Page map pattern test                           |
| 0xF8 | RAM basic write/read                            |
| 0xF7 | RAM probe (bus error)                           |
| 0xF6 | Software interrupt level 1                      |
| 0xF5 | Clock interrupt level 5                         |
| 0xF4 | PTE invalid / protection bus error              |
| 0xF1 | Bus-error register validation                   |
| 0xF0 | Memory parity error test                        |
| 0x0D | Main init entry (`mmu_init_segments`)           |
| 0xF2 | Init continued (after MMU is fully set up)      |

Once LED 0xF2 is reached, control transfers to `cold_boot_init`
(`pv_startmon`) at `0x0FEF018E`.

## 4. `mmu_init_segments` — LED 0x0D

`0x0FEF56B0`. The single most fragile stage in the entire boot.
After every POST self-test passes, this routine:

1. **Identity-maps low RAM**. For each 8 KiB page in RAM, install a
   PTE with `pgframe = VA >> 13`, `pgtype = OBMEM`. The first PTE
   write is at PMEG 0 page 0 → PGMAP entry `0x10000000`, value
   `0xD0000000` (V | W | NC, pgframe = 0).

2. **Maps the PROM via the OBIO 0x100000 mirror**. Before any other
   PMEG is touched, the code at `0x0FEF5810` installs a single PTE:
     ```
     mmu_write_pagemap(VA = 0x0FEFF350, PTE = 0xD4000080)
     ```
   This places PMEG 0xF7 page 0xF (VA `0x0FEFE000..0x0FEFFFFF`)
   pointing at OBIO PA `0x100000` (`pgframe = 0x80`, `pgtype = OBIO`).
   A second write at `0x0FEF5810` does the same for VA `0x0FEFD350` →
   PMEG 0xF7 page 0xE → PTE `0xD4000080`. **Both pages alias OBIO
   `0x100000`** — the PROM relies on the mirror being *VA-indexed*
   (see §6) to read different PROM bytes through the same physical
   page.

3. **Installs OBIO device mappings**. Calls `mmu_walk_pte_table(
   mmu_obio_mapping_table)` at `0x0FEF5824` — table at `0xFEFD350`.
   Entries map:
     ```
     VA 0x0FE00000 → OBIO 0x000000  (IDPROM)
     VA 0x0FE02000 → OBIO 0x020000  (MemErr)
     VA 0x0FE04000 → OBIO 0x040000  (EEPROM)
     VA 0x0FE06000 → OBIO 0x060000  (RTC)
     VA 0x0FE08000 → OBIO 0x080000
     ...
     ```
   Without these, the post-MMU monitor crashes the first time it
   reads an EEPROM byte (see §7, blocker #2).

4. **Moves VBR off zero**. The new VBR is `0x0FE60C00`, mapped via
   PMEG 0xFB page 0 PTE = `0xD0000BFF` (OBMEM, pgframe `0xBFF`) so
   the vector table lives at RAM PA `0x017FE000..0x017FECFF`.

5. **Sets `Enable.NOTBOOT = 1`** so subsequent supervisor program
   fetches use the MMU, not the boot-mode redirect.

6. **Writes LED 0xF2** and falls through to `cold_boot_init`.

If any of steps 1-5 is wrong, the CPU never sees LED 0xF2. The
typical failure mode is a cascade of double bus errors: vec 2 reads
uninitialised RAM (`0xFFFFFFFF`), PC jumps to `0xFFFFFFFF`, address
error fires, push frame, read vec 3, repeat — eventually the stack
descends into unmapped RAM and the simulator halts on the bus error.

## 5. The MMU helper family

All FC = 3 control-space register access happens through a small
fixed-shape helper family in PROM:

| PROM addr   | Name                            | Args                  | Notes                                                 |
|-------------|---------------------------------|-----------------------|-------------------------------------------------------|
| `0x0FEF09B4` | `mmu_read_pagemap`             | VA                    | returns 32-bit PTE                                    |
| `0x0FEF09DC` | `mmu_read_segmap`              | VA                    | returns 8-bit PMEG number                             |
| `0x0FEF0A06` | `mmu_write_pagemap`            | VA, PTE               | writes 32-bit PTE; soft-asserts on uninit PMEG (§5a)  |
| `0x0FEF0A5E` | `mmu_write_segmap`             | VA, PMEG              | writes 8-bit segmap byte                              |
| `0x0FEF0A8A` | `mmu_get_context`              | -                     | returns 3-bit context                                 |
| `0x0FEF0AAA` | `mmu_set_context`              | ctx                   | writes 3-bit context register                         |
| `0x0FEF0AFA` | `mmu_write_segmap_in_ctx`      | VA, ctx, PMEG         | saves+restores current context                        |

All FC = 3 accesses use `MOVES.B` / `MOVES.L` with SFC/DFC set to 3.

### 5a. The `mmu_write_pagemap` soft-assert (BRA-to-odd)

The PTE writer checks the destination PMEG's current segmap byte
before writing. If the segmap is still `0xFF` (the reset catch-all)
**and** the PTE being written is not the canonical "invalid" value
`0x20000000`, the code at `0x0FEF0A4A` does:

```
BRA -0x03      ; BRA to 0x0FEF0A49 (odd PC)
```

That triggers an address-error exception (vector 3). The exception
handler reads CPU state and either logs / retries the PTE write or
panics. RetroCore emulators MUST take the address-error exception on
the BRA instruction itself, not on the fetch of `0x0FEF0A49` — the
fault is the *destination PC bit 0 being set*, not the instruction
fetch.

## 6. The OBIO PROM mirror at PA `0x100000` — VA-indexed

This is the single subtlest part of the Sun-3 architecture and the
cause of multiple emulator-port bugs.

The PROM image is mapped into the OBIO bus at PA `0x100000..0x10FFFF`
(64 KiB window). The TME emulator notes (`tme-0.8/machine/sun3/sun3-mmu.c`
line 612-619):

> the virtual page frame is actually used to form the physical address

In other words: when the CPU reads OBIO `0x100000 + X`, the byte
returned is `PROM[VA & (PROM_SIZE - 1)]` — where `VA` is the
*pre-translation virtual address*, **not** `X` itself.

The PROM exploits this. `mmu_init_segments` step 2 (§4) installs a
single PMEG page that maps VA `0x0FEFC000..0x0FEFDFFF` to OBIO PA
`0x100000..0x101FFF`. The CPU then reads `mmu_obio_mapping_table` at
VA `0x0FEFD350`. The MMU translates to OBIO PA `0x101350`. A naive
PA-indexed mirror would return `PROM[0x1350]` — a random function
prologue. The correct VA-indexed mirror returns `PROM[0xD350]` — the
actual table data.

### Implementation note (RetroCore — also applies to Sun-2, Sun-3x)

`Sun3ObioPromMirror.ReadByte` consults `Sun3MMU.LastTranslatedVA`
(set by `Sun3MMU.Translate` on every regular CPU access). The
formula is verbatim port of legacy `MachineSun3Memory.cs:2635-2640`:

```
va         = mmu.LastTranslatedVA
promOffset = (va & (promSize - 1) & ~0x1FFF)   // page-aligned VA bits
           | (pa & 0x1FFF)                      // per-byte page offset from PA
           // (legacy uses va & 0x1FFF; pa & 0x1FFF is identical
           //  when MMU + bus dispatch use byte-by-byte translation,
           //  but pa & 0x1FFF is correct when the bus splits a 32-bit
           //  read into 4 consecutive ReadByte calls that share one
           //  translation — which is what RetroCore's SystemBus does.)
return prom[promOffset & (promSize - 1)]
```

This back-references `Sun3MMU` from the chip — an Abstractions-tier
layering inversion that's documented as a deferred concern in
`TODO.md` (Option B: plumb VA via a per-access `BusAccessContext`
side-channel). For now (one machine, one mirror) the per-machine
workaround is the right cost.

## 7. Boot-blocker history

| Date       | Blocker                                      | Root cause                                                                                                                                                                                                                | Fix                                                                                          |
|------------|----------------------------------------------|---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|----------------------------------------------------------------------------------------------|
| 2026-05-17 | Cold-boot bus error                          | `Sun3BootTranslator` did not latch BUSERR cause on MMU faults                                                                                                                                                            | commit `db7839bbc`                                                                           |
| 2026-05-17 | POST 0xF0 spin                               | Missing parity-injection wiring                                                                                                                                                                                          | commit `4f54adb91`                                                                           |
| 2026-05-17 | IPL 7 re-arm                                 | NMI re-entry loop on IACK                                                                                                                                                                                                | commit `bf2c32cfc`                                                                           |
| 2026-05-18 | LED 0x0D `mmu_init_segments` crash           | OBIO PROM mirror indexed PROM by PA instead of VA. `mmu_walk_pte_table` read garbage table entries and invalidated its own mapping mid-walk. **Crash**: bus error at `cmp.l D5, $8(A5)` inside `mmu_walk_pte_table`.    | commit `5e88ecdc1` — `Sun3ObioPromMirror` indexes by `Sun3MMU.LastTranslatedVA`             |
| 2026-05-18 | EEPROM probe bus error at `0x0FEF3DCA`       | OBIO PROM mirror returned same byte for all 4 bytes of a 32-bit read (translation happens once per access, but `SystemBus.ReadPhysical32` dispatches 4 `ReadByte` calls). `mmu_obio_mapping_table` walk read wrong entries — OBIO PTEs never got installed → first EEPROM access bus-errors. | per-byte: combine VA's page-aligned bits with PA's page-offset bits per byte                |
| 2026-05-18 | BWTWO 256 KiB clear loop double-fault        | `init_bwtwo_mono` clears 256 KiB at VA `0x0FE20000` (mapped to OBMEM PA `0xFF000000`). Our new `SunBwTwo` chip claims only the 128 KiB VRAM window; the second 128 KiB of the 2 MiB P4 board footprint was unmapped → bus error → double fault. Legacy emulator gave the chip the full 2 MiB region and absorbed out-of-VRAM accesses as `0xFF` reads / no-op writes. | install `Sun3BwTwoWindowAbsorb` stub covering the full 2 MiB at `0xFF000000` AFTER the real sub-devices |

## 8. Console routing (`eed_console` byte at EEPROM `0x0B0`)

The PROM reads one byte to pick the console output device:

| Value  | Constant            | Output → device                          | Input → device                       |
|--------|---------------------|------------------------------------------|--------------------------------------|
| `0x00` | `EED_CONS_BW`       | bwtwo framebuffer @ PA `0xFF000000`      | Keyboard (zs1 ch A) → ttya fallback  |
| `0x10` | `EED_CONS_TTYA`     | SCC zs0 channel A (RS-232 serial port)   | Same port (full-duplex serial)       |
| `0x12` | `EED_CONS_COLOR`    | Color framebuffer (cgfour / cgsix)       | Keyboard (zs1 ch A) → ttya fallback  |

`Sun3Machine.SelectConsoleDevice` picks the value at construction based
on the variant's display capability. Sun-3/60 ships with bwtwo, so the
default is `EED_CONS_BW`. Headless variants (no on-board display) get
`EED_CONS_TTYA` automatically.

**The "no keyboard" fallback only changes INPUT, not OUTPUT.** With
`eed_console = BW`, the PROM still draws every character on the
framebuffer even after the keyboard probe times out — it just starts
listening on ttya for keystrokes. The `Sun3_60_ConsoleOutputDuringBootTests`
regression test pins the resulting traffic numerically:

```
Enable register   : 0xA8
zs0 ttya TX bytes : 0         (correct -- output routes to framebuffer)
zs0 ttyb TX bytes : 0
zs1 kbd  TX bytes : 1         (single keyboard probe byte)
zs1 mouse TX bytes: 0
VRAM non-0xFF     : 131,020   (banner + memory-test pixels)
```

### Switching to a serial console

Run-time, via the Cli's `IConfigurableMachine` plumbing:

```text
cli> machine.start sun3 --args "--display=serial-a"
cli> console.show ttya
```

`Sun3Machine.ConfigureFromArgs` (the IConfigurableMachine entry point)
does three things in one shot:
1. Patches `eed_console` at EEPROM offset `0x01F` to
   `EED_CONS_TTYA` (`0x10`).
2. Recomputes the diagnostic-section XOR checksum (PROM POST
   validates `EE_CHK_DIAG` before trusting any diag-section value;
   skipping this leaves the EEPROM in an "invalid" state and the PROM
   ignores the byte).
3. Disables the bwtwo + monitor-sense `IMemoryDevice` surfaces by
   flipping their `IsEnabled` flag so the PROM's framebuffer probe
   reads `0xFF` (no display) and falls back to serial output instead
   of overriding `eed_console`. This is the post-construction
   equivalent of legacy `MachineSun3.SetCpuConfigValue("display",
   "serial")` which does `HasMonoDisplay = false` +
   `HasColorDisplay = false` at construction time.

Then `Reset()` cascades so the next instruction fetch re-reads the
patched EEPROM. Cold boot finishes with Enable = `0xA0` (NOTBOOT |
SDVMA, no VIDEO bit since bwtwo is off) instead of the usual `0xA8`.

## 9. Useful entry points for the next investigation

- `mmu_init_segments` (`0x0FEF56B0`) — LED 0x0D, the whole MMU init.
- `mmu_walk_pte_table` (`0x0FEF5874`) — walks the OBIO mapping table.
- `mmu_write_pagemap` (`0x0FEF0A06`) — installs one PTE; soft-asserts
  on uninit PMEG at `0x0FEF0A4A`.
- `cold_boot_init` (`0x0FEF018E`) — monitor entry (`pv_startmon`).
  Probes EEPROM at VA `0x0FE0401F` at PC `0x0FEF3DCA`.
- `mmu_obio_mapping_table` (`0x0FEFD350`) — the `{VA, PTE, count}`
  table that maps OBIO devices into the high-VA window.
- `scc_print_string_via_moves` (`0x0FEFBDE0`) — early-init / panic
  serial output; useful for following the PROM's print path.

The `MC68KCpu.ExceptionEntered` hook
(`src/CPU/RetroCore.CPU.MC68K/src/ExceptionTrace.cs`) is
the fastest way to find the first faulting PC after a state change.
Subscribe with a `VBR != 0` filter to skip POST and capture only
post-`mmu_init_segments` exceptions.

## 10. References

- TME (Tom's Emulator) — `~/Emulators/68k/SUN/tme-0.8/machine/sun3/sun3-mmu.c`
- MAME `src/mame/sun/sun3.cpp`
- http://cholla.mmto.org/sun/sun3-60/mmu_setup.html
- SunOS 4.1.3 `sys/sun3/include/eeprom.h` (EEPROM layout)
- Legacy emulator: `Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs` (the
  Sun-3 implementation that boots SunOS — primary reference for any
  Sun-3 quirk).
- Skill: `retrocore-cpu-mmu` (Option E plug-in architecture).
