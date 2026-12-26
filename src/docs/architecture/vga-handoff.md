# IBM VGA + PC/AT video — HANDOFF (2026-06-27)

Full path: `src\docs\architecture\vga-handoff.md`
Companion: `src\docs\architecture\vga-port.md` (design notes).

Read this first if you are picking up the VGA / PC-AT-video work.

---

## TL;DR

- **Phase 1 (VGA) is DONE and proven for text.** A complete clean-room register-level VGA
  (`IbmVgaCard`) replaces the old MDA/CGA card on both `pcat286` and `pcat386`. It renders
  the real Award BIOS POST screen on the running machine. 55 chip unit tests + a machine
  regression are green; everything builds 0-warning under `TreatWarningsAsErrors`.
- **Graphics modes (13h / 12h / 10h) are implemented + unit-tested but NOT yet exercised by
  real software on the running machine** (needs an OS / program to INT-10h set a graphics
  mode; gated on the machine booting — see "Blockers").
- **Phase 2 (SVGA / VESA VBE 1.2 banked) is NOT started** — that's the next big chunk
  (Windows 3.11 target).

---

## What exists (Phase 1)

Code: `src\Chips\RetroCore.Chips.Ibm\src\Video\Vga\`
- `VgaEnums.cs` — ports, CRTC/SEQ/GC/ATC register indices, Misc/Status bit flags, all with
  `[Description]` / `[ChipRegisterBits]` metadata.
- `IbmVgaCard.cs` — register files, DAC (256×18-bit + cached ARGB), capabilities, synthetic
  retrace timing, Reset, config recompute. `[Chip]` + four `[ChipRegisterMap]` banks. Has a
  `cgaCompatiblePowerUp` ctor flag (see below).
- `IbmVgaCard.Io.cs` — `IIODevice` over ports `0x3B0`-`0x3DF` (sparse; routed by IsMappedPort),
  peek-safe reads.
- `IbmVgaCard.Memory.cs` — `IMemoryDevice` over `0xA0000`-`0xBFFFF`: the planar 256 KB engine,
  write modes 0-3 + read modes 0-1 + chain-4/odd-even/planar addressing, latches, set/reset,
  bit mask. Verified against MAME + dosbox-x (clean-room, MIT).
- `IbmVgaCard.Render.cs` — RenderFrame dispatch: text 03h (char=plane0, attr=plane1, glyph=
  plane2; font map A/B by attr bit3; cursor; blink; mono underline; 9th-dot), packed 256 (13h),
  planar 16-colour (10h/12h) through the attribute palette + colour-select + DAC.

Tests:
- `src\Chips\RetroCore.Chips.Ibm\tests\IbmVgaCardTests.cs` — 26 VGA tests (register
  I/O, all write/read modes, chain-4, odd/even, DAC, PEL mask, retrace toggling, text/13h/planar
  rendering, CGA-compat power-up, the column-clamp regression).
- `src\Machines\IbmPc\RetroCore.Machines.PCAT\tests\PcAtVgaDiagnosticTests.cs` — one real
  regression (`Vga_renders_bios_post_text_to_framebuffer`) + several `[Explicit]` diagnostics
  used during bring-up (throughput, render-after-boot, boot-attempt trace, boot-read identify,
  diskette-param-table, vgabios-init). Keep the `[Explicit]` ones — they are the investigation
  harness.

## How it's wired into the machine

`src\Machines\IbmPc\RetroCore.Machines.PCAT\src\PcAtMachineBase.cs`:
- `Compose()` creates `new IbmVgaCard("VGA", cgaCompatiblePowerUp: true)` and, after `.Build()`,
  attaches it BOTH as an `IIODevice` (`bus.AttachIODevice`) and an `IMemoryDevice`
  (`bus.AttachMemoryDevice`). The old plain `0xA0000-0xBFFFF` RAM region and the CGA read
  callback are GONE — the VGA owns that aperture.
- `VideoClockHz = 3_146_000` (VGA char clock). MUST stay BELOW the CPU clock or the scheduler
  ticks the card every CPU cycle (huge slowdown — this bit us).
- `WireVideo()` is now a no-op (the card owns its memory; `_video.OnVsync` is available if a
  future vertical-retrace IRQ is wanted).

### CGA-compatible power-up (important)
The 286 system BIOS is NOT a VGA BIOS — it writes char/attr straight to B8000 and never programs
the VGA-specific registers, and real VGA has NO glyph ROM in the scan path (the font is data the
BIOS loads into plane 2). So `cgaCompatiblePowerUp:true` makes `Reset()`:
- pre-program map-mask / odd-even / B8000 aperture / 8-dot / 8-line CGA geometry, AND
- **pre-load the CP437 8x8 font (`IbmFonts.Cga8x8Font`) into plane 2** (32-byte stride),
  mimicking the CGA card's font ROM.
A real VGA BIOS (386 path) just reprograms the registers + reloads its own font.

## Gotchas already fixed (do not regress)

1. **Framebuffer sizing is LAZY** (only in `RenderFrame`, never in `RecomputeConfig`). A BIOS that
   spams a video port would otherwise reallocate a ~12 MB buffer millions of times → host OOM.
2. **`VideoClockHz` < CPU clock** (see above).
3. **200-line modes report `YFactor = 2`** (CGA line-doubling) for 4:3 aspect.
4. **Displayed columns clamp to the row stride** (`GetActiveColumns`): a 6845-era BIOS programs
   Horizontal-Display-End as a COUNT (e.g. 0x50 = 80), not the VGA END-INDEX; without the clamp
   the extra column reads the next row's first char and the screen shifts by one column.

## BIOS situation (PC/AT 286) — RESOLVED for now

- The 286's BIOS candidate list (`PcAt286Machine.cs` `[MachineRom("bios", Files=...)]`) was
  changed to **exclude the SysVue / FOSCO ROMs (`atbios.rom`, `openat.rom`)** and to prefer
  standard AT BIOSes, **Award 286 first** (`sweep_award286.rom`), then IBM 5170, then AMI.
- WHY: SysVue is a special diagnostic / PCMCIA-boot BIOS. It fully POSTs but then drops to its
  own `SysVue)` monitor instead of booting a disk (its boot-sector read is malformed — it issues
  READ DATA with N=0/EOT=0, so only 128 bytes load and the 0xAA55 signature never appears). It
  also cannot take a VGA option ROM. It is NOT a general-purpose AT BIOS.
- Result: the 286 now boots the **Award 286 Modular BIOS** by default and the VGA renders its
  POST screen.
- The user can still run SysVue explicitly via a `roms.override.json` "bios" entry → `atbios.rom`.

## Blockers (NOT VGA bugs — do not chase as VGA)

- **286 does not boot an OS.** Award POSTs through device tests + protected mode + extended
  memory, then stops at the CPU processor-exception test = the pending **286 protected-mode CPU
  work**. AMI derails at protected-mode entry; IBM 5170 stalls at the POST 0x11 refresh-rate
  timing test (needs cycle-accurate CPU). So booting DOS/Windows on the 286 is gated on the CPU.
- **386/486 path** loads the real LGPL VGA BIOS (true VGA). The old "rombios32 self-relocation
  derail" was a CPU fetch-width bug, fixed 2026-09-06; the Bochs rombios now runs on `pcat486`
  (it needs `CPUID`) and boots PC-DOS with the VGA BIOS doing INT 10h.
- **286 VGA *detection* not achievable today** — SysVue breaks with a C0000 ROM, and the standard
  BIOSes that do the C0000 video-BIOS handoff derail at protected mode. The card therefore runs
  CGA-compatible on the 286 (BIOS sees it as CGA).
- **Floppy**: boots fine on the PC/XT (pcxt, different BIOS). The earlier AT "128-byte
  truncation" was purely SysVue's malformed N=0 read — moot now that SysVue is not the default.
  Our FDC `128<<N` matches MAME + dosbox-x (DTL ignored — confirmed correct, NOT a bug).

## THE PLAN (continue here)

1. **(Recommended next, small) Validate VGA graphics modes end-to-end through the real BIOS.**
   Best on the **386** (it loads the real LGPL VGA BIOS): a test that INT-10h sets mode 13h / 12h
   and writes pixels, asserting the framebuffer renders. Closes Phase 1 with real-software proof
   (today only text is proven end-to-end; graphics modes are unit-tested only).
2. **(Phase 2, big) SVGA / VESA VBE 1.2 banked** — for Windows 3.11. APPROACH = HLE the VESA
   INT 10h functions (AX=4F00 controller info, 4F01 mode info, 4F02 set mode, 4F03 get mode,
   4F05 window/bank control), back with a larger linear VRAM, expose the active 64 KB bank
   through the 0xA0000 aperture. Modes: 640×480×256, 800×600×256, 1024×768×256.
3. **(Later, uncommitted)** linear framebuffer, 15/16/24-bit colour, Cirrus/S3.

## Validate before reporting done

- `dotnet test src\Chips\RetroCore.Chips.Ibm\tests` (expect 55 green).
- `dotnet test src\Machines\IbmPc\RetroCore.Machines.PCAT\tests --filter PcAtMachineSmokeTests|PcAtHardwareTests|Vga_renders_bios_post_text_to_framebuffer` (fast gates).
- `dotnet format` on touched files; `pwsh src\eng\scripts\sync-port-status.ps1`.
- Reference for any VGA behaviour: MAME `src/devices/video/pc_vga.cpp`, dosbox-x
  `src/hardware/vga_*.cpp` (E:\Dev\Emulators\x86\dosbox-x). Clean-room only — cite, never copy.
