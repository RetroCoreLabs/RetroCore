# BBC Micro — Feature-Complete Port Plan

Companion to [`bbcmicro-machine-port-briefing.md`](./bbcmicro-machine-port-briefing.md).
This plan supersedes the briefing's "MODE 7 banner only" v1 scope with the
**full** scope the user requested: virtual keyboard, sound, cassette, floppy
(DFS + ADFS), ROM-loader integration, sideways-ROM "cartridges", and an
Econet-over-TCP option. MAME is the cross-check reference throughout.

**Plan date:** 2026-06-15
**Target machine:** Acorn BBC Micro **Model B** (Model A derivable; B+/Master = Wave 2)
**Regression gate:** MODE-7 framebuffer shows `BBC Computer 32K` + `>` prompt.

---

## 0. Re-scan result (2026-06-15) — corrected vs. the 2026-05-17 briefing

The briefing's chip-blocker table was partly stale. Verified against the
**current** NuGet tree:

### Already in NuGet — REUSE (no port)
| Chip | BBC role | Location | Notes |
|---|---|---|---|
| `CpuMOS6502` | CPU | `CPU.MOS6502/src/CpuMOS6502.cs` | ctor `(ISystemBus, CpuLevel6502=NMOS)`; `RaiseInterrupt/ClearInterrupt(IrqType)`; `CpuLevel6502.CMOS_65C02` exists for a future Master 128 |
| `MOS6522VIA` | system + user VIA | `Chips.MOS/src/VIA/MOS6522/` | events `OnInterruptChanged(bool)`, `OnPortAOutput/OnPortBOutput(byte,byte)`, `OnCa2Output/OnCb2Output`; inputs `SetPortAInput`, `SetCa1`, `SetCb1`, etc. Implements `IMemoryDevice`. |
| `MC6850ACIA` | cassette + RS-423 serial | `Chips.Motorola/src/ACIA/MC6850/` | **was wrongly flagged "legacy only" — it is ported.** |
| `WD17XXFDC` | floppy controller (DFS+ADFS) | `Chips.WesternDigital/src/Floppy/FD179X/` | `IIODevice` + `IStorageCallbackReceiver`; `OnIrqtRequest(InterruptType,bool)`; `ChipType` enum already includes `WD1772`; FloppyDriver + FloppyFormats present. **WD1770 is the same software family — add one enum variant.** |

### Genuinely missing — must build (one commit each, chips first)
| Chip | BBC role | Source to lift / reference | Home (DECIDED) |
|---|---|---|---|
| **MC6845 CRTC** | video timing (mandatory) | legacy `Emulated.HW\Motorola\Video\MC6845CRT\MC6845.cs` (747L) + `mc6845.c/.h` + `IBM_Fonts.cs` | `Chips.Motorola/src/Video/MC6845/` |
| **SAA5050** | MODE 7 teletext (mandatory) | green-field; MAME `src/devices/video/saa5050.cpp` | **new `Chips.Mullard/`** |
| **SN76489** | sound | green-field; MAME `src/devices/sound/sn76496.cpp` | **new `Chips.TexasInstruments/`** |
| **MC6854 ADLC** | Econet (optional) | green-field; MAME `src/devices/machine/mc6854.cpp` | **stub now** in `Chips.Motorola/`; full later |

> **MC6847 cannot stand in for MC6845.** The VDG's own header says it: the 6847
> is a self-contained pixel generator with an internal character ROM and a fixed
> register-less mode set; the 6845 is a programmable timing/address generator
> with no pixel output (BBC pixels come from the Video ULA + SAA5050). No shared
> register model — MC6845 is a fresh port.

> **8271 is NOT being ported.** DFS rides the existing WD17XX via the Acorn 1770
> interface (user decision). `Chips.Intel` holds only the 82586 Ethernet chip.

---

## 1. Decisions locked (2026-06-15)

1. **DFS controller = existing WD17XX + Acorn 1770 interface.** Add a `WD1770`
   variant to `ChipType` (step-rate/timing differences expressed as config, not a
   new class). Model the **Acorn 1770 board**: FDC registers at `$FE84-$FE87` and
   the Acorn **drive-control latch** at `$FE80` (drive select, side, density,
   /INTRQ→NMI enable). DFS = FM single-density (10 × 256-byte sectors, `.ssd`/`.dsd`);
   ADFS = MFM double-density (`.adf`/`.adl`). Use a genuine **Acorn 1770 DFS 2.x**
   ROM (2.10+), NOT the 8271-era `BBC_DFS_0_9/1_2`. Honest label: "Model B + Acorn
   1770 upgrade." Documented caveat: disks that program the 8271 directly, and some
   protected/custom-loader disks, will not work. Implement the **Acorn** register
   layout only (not Solidisk/Watford).
2. **SAA5050 → new `Chips.Mullard` package.**
3. **SN76489 → new `Chips.TexasInstruments` package.**
4. **ROMs → disk-loaded via `RomManager` + `[MachineRom]`** (no copyrighted bytes
   committed). User drops OS 1.20 / BASIC II / 1770-DFS / ADFS / sideways ROMs into
   the machine's `ROMs/` folder. Resolution by filename + size + MD5.
5. **Econet → interface + ADLC stub now; full AUN-over-TCP later.** Define the
   bridge contract and a no-op MC6854 so the Sheila wiring exists; implement the
   protocol in a later phase.

---

## 2. Memory map & bus composition (Model B)

```
$0000-$7FFF  32 KB main RAM (fast-path)
$8000-$BFFF  Sideways ROM window (one of 16 banks; SidewaysRomBank IMemoryDevice)
$C000-$FBFF  OS ROM low  (sliced from 16 KB OS image, offset 0x0000, len 0x3C00)
$FC00-$FCFF  FRED  (1 MHz bus external) — empty stub
$FD00-$FDFF  JIM   (1 MHz paged RAM)   — empty stub
$FE00-$FEFF  SHEILA (Sheila dispatcher IMemoryDevice; see §3)
$FF00-$FFFF  OS ROM high (sliced from OS image, offset 0x3F00, len 0x0100 — vectors)
```

`ROMBuilder.LoadArray` has **no offset parameter** — slice the 16 KB OS image in
C# into two `byte[]` (`AsSpan(0,0x3C00).ToArray()` and `AsSpan(0x3F00,0x100).ToArray()`;
no LINQ) and feed two `.ROM(...).LoadArray(...)` regions.

```csharp
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.MOS6502)
    .Memory()
        .Ram(0x0000, 0x7FFF, "Main RAM")                 // fast-path
        .Chip(_sidewaysRom, "SidewaysROM")               // $8000-$BFFF, banked
        .ROM(0xC000, 0xFBFF, "OS_ROM_Low").LoadArray(osLow)
        .Chip(_sheila, "SHEILA")                          // $FE00-$FEFF dispatcher
        .ROM(0xFF00, 0xFFFF, "OS_ROM_High").LoadArray(osHigh)
    .Build();
_cpu = new CpuMOS6502(bus, CpuLevel6502.NMOS);
```

`$FC00-$FDFF` is left unmapped for v1 (reads return open-bus default). Add stub
`IMemoryDevice`s only if the OS stalls there.

---

## 3. SHEILA dispatcher (`$FE00-$FEFF`) — Path C

One `IMemoryDevice` covering `$FE00-$FEFF`, dispatching by `(addr & 0xF0)` to the
constituent chips. Confirmed against MAME `acorn/bbcb.cpp`:

| Range | Chip | v1 status |
|---|---|---|
| `$FE00-$FE07` | MC6845 CRTC (A0 = reg-select vs data) | **build** |
| `$FE08-$FE0F` | MC6850 ACIA (cassette/serial) | reuse (wire for cassette) |
| `$FE10-$FE17` | Serial ULA | **stub** (accept writes; cassette motor/relay bits matter) |
| `$FE18-$FE1F` | INTOFF / station-id (B+ Econet) | stub |
| `$FE20-$FE2F` | Video ULA (palette + pixel rate) | **stub** (accept writes; needed for non-MODE-7 later) |
| `$FE30-$FE3F` | ROMSEL | forward low 4 bits → `SidewaysRomBank.SetActiveBank` |
| `$FE40-$FE5F` | System VIA | reuse `MOS6522VIA` #1 |
| `$FE60-$FE7F` | User VIA | reuse `MOS6522VIA` #2 |
| `$FE80-$FE9F` | Acorn 1770 FDC + drive latch | WD17XX (latch $FE80, regs $FE84-87) |
| `$FEA0-$FEBF` | MC6854 ADLC (Econet) | **stub** |
| `$FEC0-$FEDF` | uPD7002 ADC (joysticks) | defer/stub |
| `$FEE0-$FEFF` | Tube | defer permanently |

`PeekByte` on Sheila must be side-effect-free (debug reads) — forward to each
sub-chip's `PeekByte`/`PeekPort`.

---

## 4. IRQ / NMI wiring

The 6502 IRQ line is **wire-OR / level-sensitive**, so multiple sources must be
merged — `RaiseInterrupt`/`ClearInterrupt` per source would let one source clear
another's assertion. Add a tiny `IrqMerger` (bitmask of active sources) on the
machine; raise the CPU IRQ when the mask is non-zero, clear when zero.

- **IRQ sources:** System VIA (vsync via CA1, Timer1, keyboard), User VIA, MC6850 ACIA.
- **NMI source:** Acorn 1770 FDC `/INTRQ` (gated by the drive-control-latch NMI-enable bit).

```csharp
_systemVia.OnInterruptChanged += a => _irq.Set(IrqSrc.SystemVia, a);
_userVia.OnInterruptChanged   += a => _irq.Set(IrqSrc.UserVia,  a);
_acia.OnInterruptChanged      += a => _irq.Set(IrqSrc.Acia,     a);   // verify ACIA event name
_fdc.OnIrqtRequest += (it, v) => { if (it == InterruptType.Interrupt && _fdcNmiEnabled) _cpu.RaiseOrClearNmi(v); };
```

(Verify the MC6850 ACIA's interrupt-output event name during wiring; if it lacks
one, add a declared delegate — no `event Action`.)

---

## 5. Subsystem plans (the user's six requirements)

### 5.1 Virtual keyboard
- BBC keyboard = scanned matrix (10 columns × 8 rows) behind the **System VIA**.
  PB0-PB2 of the VIA's addressable latch select a column; the selected key's row
  appears on PA7; CA2 is the "any key pressed" auto-scan interrupt.
- Implement `BbcKeyboardMatrix : MatrixKeyboardBase`. BBC has real SHIFT/CTRL in
  the matrix → `PhysicalShiftReachesMatrix = true`. `PopulateMatrix()` maps
  `HostKey`→(col,row) from the Model B layout.
- Machine implements `IInputMachine` + `IMatrixKeyboardMachine` + `IVirtualKeyboardMachine`
  (mirror Dragon32Machine): `KeyDown/KeyUp/QueueChar` delegate to the matrix.
- Wire: `_systemVia.OnPortBOutput` → decode addressable latch → set column;
  System VIA PA read callback → `matrix.ReadKeyboardRow()`; key-press → `SetCa2Input`.

### 5.2 Sound (SN76489)
- New `Chips.TexasInstruments` package; `SN76489 : ChipBase, IChip, ISoundChip`
  (3 square tone channels + 1 noise, 4-bit attenuators). Reference MAME
  `sn76496.cpp` for the noise LFSR taps and clock divider.
- Data path: System VIA **PA** carries the 8-bit value; addressable-latch **bit 0**
  is the sound-chip `/WE` strobe. On the latch write that asserts /WE, latch PA into
  the PSG.
- Machine implements `IAudioMachine`; create `SoundMixer(44100, 512)`,
  `mixer.AddChip(_psg)`, expose `Mixer`. The SDL/Avalonia host pulls via `Render`.
- Acceptance: writes accepted without throwing; a tone register produces non-silent
  `Render` output.

### 5.3 Cassette player
- BBC cassette uses the **MC6850 ACIA** (already ported) clocked by the **Serial ULA**;
  motor relay + RS-423/cassette select are Serial-ULA / addressable-latch bits.
- Build `BbcCassette` (mirror `DragonCassette`): parse **UEF** (the BBC tape format —
  gzipped chunk container; chunk `&0100` implicit data, `&0104` defined tape format,
  `&0110` carrier tone, `&0112` integer gap). Feed decoded bytes/tones to the ACIA
  Rx at the selected baud (1200). Read-only first; record later.
- New `MachineMediaType.Tapes` storage slot (`.uef`, also `.csw`/`.cas` later) via
  `Storage.RegisterSlot` (Dragon's `"tape"` slot is the template).
- Motor control: addressable-latch / Serial-ULA motor bit → `cassette.StartMotor/StopMotor`.

### 5.4 Floppy — DFS + ADFS (Acorn 1770)
- Extend `WD17XXFDC.ChipType` with `WD1770` (step rates r0=6 r1=12 r2=2 r3=3 ms per
  the 1770 datasheet; MFM-capable; internal data separator). Keep WD1772 distinct.
- New `BbcAcorn1770Interface : ChipBase, IMemoryDevice` wrapping the FDC:
  - `$FE80` Acorn **drive-control latch** (write): bit0-1 drive select, bit2 side,
    bit3 density (SD/DD), bit4 /INTRQ→NMI enable, bit5 master reset (per Acorn 1770
    schematic — verify exact bit assignment against BeebEm `disc1770.cpp`).
  - `$FE84-$FE87` → WD17XX status/cmd, track, sector, data registers.
  - `OnIrqtRequest(Interrupt)` → machine NMI (when latch NMI-enable set).
- Storage slots: `dfs:0..3` (`.ssd` 200K SS / `.dsd` 400K DS) and `adfs:0..3`
  (`.adf`/`.adl`). Mount handlers sniff geometry and call the FDC's insert method
  (`IStorageCallbackReceiver` + `AddController` block callbacks — Dragon's
  `DragonDosFloppyController` is the worked example).
- Disk image notes: DFS SSD = raw 256-byte-sector image, catalogue in sectors 0-1.
  ADFS = MFM, different catalogue. The FloppyDriver already handles sector geometry;
  add format recognizers under `FloppyFormats/` (Acorn SSD/DSD/ADF) mirroring
  `DragonJVC/DragonVDK`.

### 5.5 ROM loader + sideways-ROM "cartridges"
- `[MachineRom]` slots on `BBCMicroMachine`, resolved by `RomManager.Resolve` from
  the `[MediaDirectory(Firmware,"ROMs",…)]` folder:
  - `os` (required, 16 KB) — OS 1.20
  - `basic` (required, 16 KB) — BASIC II → loaded into sideways slot 15 (highest priority language)
  - `dfs` (optional, 16 KB) — Acorn 1770 DFS 2.x → sideways slot 14
  - `adfs` (optional, 16 KB) → sideways slot 13
  - `sideways0..12` (optional, 16 KB each) — user ROMs
- `SidewaysRomBank : IMemoryDevice` ($8000-$BFFF): `byte[16][]` banks +
  `int _activeBank`; `ReadByte` returns `0xFF` for empty sockets; `WriteByte`
  dropped (ROM). `SetActiveBank(value & 0x0F)` driven by ROMSEL $FE30.
- **Cartridge = sideways ROM image.** Implement `ICartridgeMachine`:
  `InsertCartridgeFromFile(.rom)` loads a 16 KB image into the lowest free sideways
  slot (or a user-chosen slot) and triggers reset. `CartridgeFileExtensions = ".rom"`.
  `[CartridgeSupport(SupportsHotSwap=false, RequiresReset=true, FileExtensions=".rom")]`.
- Sideways **RAM** (writable banks) deferred — add `bool[16] _isRam` later if requested.

### 5.6 Econet over TCP (interface + stub now)
- `MC6854ADLC : ChipBase, IMemoryDevice` **stub** at `$FEA0-$FEBF`: accept register
  writes, return idle status, never raise IRQ. Lets the OS/Econet ROM init without
  stalling.
- Define `IEconetBridge` (declared delegates, no EventArgs): `SendFrame(ReadOnlySpan<byte>)`,
  `FrameReceived` callback, `Station`/`Network` config. The ADLC stub talks to this
  bridge; a null bridge = isolated machine.
- **AUN-over-TCP design** (implement later): AUN tunnels Econet over IP — each station
  maps to host:port (classic AUN uses UDP 32768; we use a TCP variant). Packet types:
  broadcast / immediate / unicast-data / ack, with 4-byte AUN headers
  (type, port, ctrl, pad) + sequence numbers. The bridge translates ADLC HDLC frames
  ↔ AUN packets and routes by station→endpoint map. MAME models only the electrical
  Econet bus (wired-AND CLK/DATA), so the protocol layer is entirely ours.
- Full Econet is its own milestone after DFS/ADFS + sound are solid.

---

## 6. Phased commit cadence

### Phase A — chips first (each its own commit; verify no existing tests regress)
- **A1. MC6845 CRTC** → `Chips.Motorola/src/Video/MC6845/`. Lift legacy verbatim
  (comments + citations intact), strip any TDV2200 host-specific bits. Tests:
  register round-trip, frame callback, cursor advance, display-start propagation.
- **A2. `Chips.TexasInstruments` + SN76489.** New package (SourceLink via shared
  props), `ISoundChip`. Tests: tone register → non-silent render; noise LFSR.
- **A3. `Chips.Mullard` + SAA5050.** New package. MODE-7 char/control-code decode,
  graphics blocks, double-height, framebuffer for known input. Char ROM from MAME.
- **A4. WD17XX `WD1770` variant** (+ step-rate config). Tests: variant selects MFM,
  1770 step rates; existing Dragon/Tiki FDC tests stay green.
- **A5. MC6850 ACIA interrupt-output surface** (only if missing) — add declared
  delegate; regression-test existing consumers.

### Phase B — machine package
- **B1.** `Machines.BBCMicro` scaffolding (csproj, sln, props, README) — empty builds.
- **B2.** `BBCMicroMachineConfig` + `BBCMicroMachineVariant` (A/B; B+/Master placeholders).
- **B3.** `SidewaysRomBank` + tests (ROMSEL bank switch).
- **B4.** `Sheila` dispatcher + tests (sub-page dispatch, Peek side-effect-free).
- **B5.** `[MachineRom]` slots + `RomManager` wiring + `IExpansionHost`/IRQ merger.
- **B6.** `BBCMicroMachine` `[Machine]` class: CPU + CRTC + 2×VIA + SAA5050 + SN76489
  + ACIA + Sheila + sideways ROM. Variant smoke + B+/Master rejection tests.
- **B7.** Keyboard (`BbcKeyboardMatrix` + `IInputMachine`/`IMatrixKeyboardMachine`).
- **B8.** Sound wiring (`IAudioMachine` + mixer) + acceptance test.
- **B9.** **Banner regression gate** — boot OS 1.20 + BASIC II, scan MODE-7
  `$7C00-$7FFF` for `BBC Computer 32K` + `>`. (Verify exact spacing against a real
  ROM dump before pinning.) **This is the milestone.**
- **B10.** Cassette (`BbcCassette` + UEF + tape slot).
- **B11.** Floppy (`BbcAcorn1770Interface` + DFS/ADFS slots) — boot a DFS disc to `*CAT`.
- **B12.** Cartridge/sideways-ROM insert (`ICartridgeMachine`).
- **B13.** Econet ADLC stub + `IEconetBridge`.
- **B14.** Per-machine perf gate (`perf/perf-history.jsonl`; floor = ½ measured boot-loop MIPS).
- **B15.** README + CHANGELOG; run `pwsh src\eng\scripts\sync-port-status.ps1` and
  update the TODO `status` fence + `PORT-STATUS.md`.

### Phase C — later
Model A polish; authentic 8271 DFS (if wanted); Video ULA + MODE 0-6 bitmap;
full Econet/AUN-over-TCP; sideways RAM; B+ shadow RAM; Master 128 (65C02 + ACCCON
+ ADFS + CMOS RTC).

---

## 7. MAME / reference cross-checks (validate, don't copy — RetroCore is MIT clean-room)
- SHEILA map + ROM banking: `E:\Dev\Emulators\mame\src\mame\acorn\bbcb.cpp`.
- SAA5050 control codes + char ROM: `…\src\devices\video\saa5050.cpp` (+`.h`).
- SN76489 noise/divider: `…\src\devices\sound\sn76496.cpp`.
- WD1770 vs WD1772 timing: `…\src\devices\machine\wd_fdc.cpp`; Acorn board:
  BeebEm `disc1770.cpp`.
- MC6845: `…\src\devices\video\mc6845.cpp` (cross-check the legacy lift).
- MC6854 / Econet bus: `…\src\devices\machine\mc6854.cpp`, `…\src\devices\bus\econet\`.
- Memory map: `8bs.com/mag/32/bbcmemmap{1,2}.txt`; SHEILA chapter
  `tobylobster.github.io/mos/mos/S-s3.html`.

## 8. Open items to verify during implementation
1. Exact OS 1.20 sign-on bytes (`BBC Computer 32K` spacing) from a real ROM dump.
2. MC6850 ACIA interrupt-output event name (add declared delegate if absent).
3. Acorn 1770 drive-control-latch bit assignment ($FE80) — confirm against BeebEm.
4. Whether MODE-7 boot needs minimal Video ULA register acceptance (stub first).
5. MODE-7 framebuffer base stability during init — sample at multiple timestamps.
6. UEF chunk subset the OS tape loader actually needs (carrier/gap/data).
7. Keyboard auto-scan (CA2) vs. explicit column scan path the OS uses at boot.

---

## 9. BBC family successors — variant roadmap (post-v1)

The `BBCMicroMachineVariant` enum already carries first-class placeholders for the
whole family; all three successors reject at construction (`IsSupportedInV1 = false`)
until their wiring lands. They build **on** the Model B core (same SHEILA, CRTC,
SAA5050, VIAs, SN76489, ACIA, sideways ROM) and add memory-paging hardware. The
shared new primitive is a **paging/sideways-RAM layer**, so implement that once and
reuse it across all three.

### Config ids
`a` → Model A, `b` → Model B, `b+`/`b+64` → B+ 64K, `b+128` → B+ 128K,
`master`/`master128` → Master 128.

### D1 — Model B+ 64K (1985)
- Same NMOS 6502 @ 2 MHz, OS 1.20 (B+ variant), BASIC II.
- **64 KB RAM** = 32 KB main + an extra 32 KB used as:
  - **shadow screen ("LYNNE")** — a second 20 KB screen buffer that pages into
    `$3000-$7FFF` so the display no longer steals user-program RAM. Selected by a
    paging bit (the B+ repurposes the ROMSEL-area control; confirm the exact
    register/bit against BeebEm `BeebMem.cpp`).
  - **"ANDY"** — 12 KB of private RAM paged into `$8000-$AFFF` (a special sideways
    bank) for filing-system workspace.
- **Reuse:** Model B core verbatim; add a `BbcShadowRam` paging device that overlays
  `$3000-$7FFF` (main vs shadow) and an ANDY RAM bank in the sideways window. The
  SAA5050/CRTC read path must follow the *displayed* bank (main or shadow).
- **Effort:** small–medium. No CPU change.

### D2 — Model B+ 128K (1985)
- B+ 64K **plus 64 KB of sideways RAM** = 4 writable 16 KB sideways banks (the
  classic B+ 128K maps RAM into sideways slots 0, 1, 12, 13).
- **Reuse:** D1 + promote `SidewaysRomBank` to `SidewaysRomRamBank` with a
  `bool[16] _isRam` flag and a writable `_banks[i]` path (the deferred "Sideways RAM"
  item from §"Sideways RAM (v1 OUT)"). Writes to a RAM bank land in that bank;
  writes to a ROM bank are still dropped.
- **Effort:** small once D1 exists.

### D3 — Master 128 (1986) — the big one (separate effort)
- **65C02** CPU — use `CpuLevel6502.CMOS_65C02` (already in the MOS6502 package; the
  `MachineBuilder` path just passes the level). BRA/STZ/PHX/etc. come for free.
- **128 KB RAM** in banked regions, **MOS 3.20** (16 KB OS + the integral ROM image
  set: BASIC IV, ADFS, DFS, VIEW, ViewSheet, Edit, Terminal across the 8 ROM banks).
- **ACCCON register at `$FE34`** — the master paging control. Bits select:
  - `IRR` (IRQ on VSYNC), `TST` (test ROM at `$FC00`), `IFJ` (1 MHz bus JIM at FRED),
    `ITU`, `Y` (HAZEL — 8 KB filing-system RAM paged into `$C000-$DFFF`),
    `X` (ANDY — 4 KB RAM `$8000-$8FFF`), `E`/`D` (shadow-screen + CPU/CRTC bank
    select for LYNNE). Model ACCCON as an `IMemoryDevice` register + a banking
    re-evaluation (like the C64 PLA / MMU `OnConfigurationChanged` pattern —
    see `project_c128_*` MMU memory for the established approach).
- **ROMSEL at `$FE30`** + sideways banks 0-15 (mix of ROM and RAM; banks 4-7 RAM).
- **CMOS RAM + RTC** — battery-backed 50-byte config clock (a 146818-style part,
  accessed via the system VIA). Reuse the existing `IBatteryBackedMemory` NVRAM
  persistence framework (`project_nvram_persistence_framework`) — same pattern as
  the Mac PRAM.
- **Cartridge slots** — two ROM cartridge edge connectors → map onto sideways slots
  via the existing `ICartridgeMachine`.
- **Reuse:** Model B core + D1 shadow + D2 sideways-RAM + the NVRAM framework + the
  C128/MMU banking-re-eval idiom. **New work:** ACCCON device, HAZEL/ANDY/LYNNE
  paging, MOS 3.20 + integral ROM slots, CMOS/RTC.
- **Effort:** large. Treat as its own briefing once Model B is fully shipped (DFS +
  ADFS + Econet). It is NOT a cheap follow-up.

### Shared infrastructure to build once
1. `SidewaysRomRamBank` (writable banks) — needed by D2 and D3.
2. A `BbcPagingControl` abstraction (shadow screen + ANDY/HAZEL overlays) driven by
   a control register (B+ paging bit / Master ACCCON) — D1, D3.
3. A "displayed bank" hook so the SAA5050/Video-ULA read path follows shadow vs main.

### Recommended order
Ship Model B fully first (banner → DFS → ADFS → cassette → sound → Econet), then
**D1 → D2** (cheap, shared paging), then **D3 Master 128** as a separate briefed
effort (new CPU level + ACCCON + integral ROM set + CMOS/RTC).
