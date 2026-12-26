# Prompt: Port Sun CGSix (GX/Lego) Framebuffer to RetroCore

## Task

Port the Sun CGSix accelerated 8-bit color framebuffer to the RetroCore C# emulator framework. The CGSix is used on Sun-3x/80 and all Sun-4/SPARCstation machines. This is NOT a trivial framebuffer — it has hardware 2D acceleration (FBC rasterop engine + TEC transform engine). However, for initial boot and SunView/X11, only the dumb framebuffer mode is needed.

## CRITICAL RULES

1. **NEVER change existing unit tests** — if a test fails after your code change, YOUR CODE is wrong
2. **NEVER assume** — verify every register offset, bit definition, and behavior against the reference sources
3. **Add comprehensive comments** referencing source files and line numbers for every register and constant
4. **Create a comprehensive markdown document** (`DOCS/Sun_CGSix_Reference.md`) documenting the hardware before writing any code
5. **Follow RetroCore C# coding standards**: NO LINQ, NO foreach, NO dynamic, NO closures on hot paths. Use `for` loops, `Span<T>`, `ArrayPool<T>`. See `DOCS/CSharp_Coding_Standards.md`
6. **Use Logger.Log, never Console.WriteLine**
7. **Always verify the code compiles before reporting success**
8. **Add unit tests for every addressable register and memory region**

## Reference Sources (in order of authority)

### 1. SunOS Source Code (AUTHORITATIVE for register behavior)
```
D:\Data\Torrent2\titor-special_torrent\UNIX-Source-Code\SUN\sunos-414-source\solaris_112\sys\sundev\cgsix.c      — driver (probe, attach, ioctl, mmap, interrupt)
D:\Data\Torrent2\titor-special_torrent\UNIX-Source-Code\SUN\sunos-414-source\solaris_112\sys\sundev\cg6reg.h     — register definitions
D:\Data\Torrent2\titor-special_torrent\UNIX-Source-Code\SUN\sunos-414-source\solaris_112\sys\sundev\p4reg.h      — P4 bus register (P4_ID_FASTCOLOR = 0x60)
D:\Data\Torrent2\titor-special_torrent\UNIX-Source-Code\SUN\sunos-414-source\solaris_112\sys\sundev\cg4reg.h     — CG4 reference (overlay/enable plane model shared with CG6)
D:\Data\Torrent2\titor-special_torrent\UNIX-Source-Code\SUN\sunos-414-source\solaris_112\sys\pixrect\cg6var.h    — pixrect integration
D:\Data\Torrent2\titor-special_torrent\UNIX-Source-Code\SUN\sunos-414-source\solaris_112\sys\sun\fbio.h          — framebuffer ioctl definitions (FBIOGTYPE, FBIOGATTR)
```

### 2. TME Emulator (AUTHORITATIVE for emulation approach)
```
E:\Dev\Emulators\68k\SUN\tme-0.8\machine\sun\sun-cgsix.c    — CGSix emulation
E:\Dev\Emulators\68k\SUN\tme-0.8\machine\sun\sun-fb.c       — shared framebuffer code (P4 register, Bt458 RAMDAC)
E:\Dev\Emulators\68k\SUN\tme-0.8\machine\sun\sun-fb.h       — framebuffer structures and constants
```

### 3. Existing RetroCore Code (AUTHORITATIVE for patterns)
```
E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Sun\Display\SunCgFour.cs     — CG4 Type B (similar RAMDAC, overlay/enable/color model)
E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Sun\Display\SunBwTwo.cs      — bwtwo mono (P4 register pattern, video enable)
E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Sun\Display\SunCgTwoBoard.cs — CG2 color (different architecture)
E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\DisplayChips\DisplayChipBase.cs — base class for all displays
```

## What the CGSix IS

The CGSix (Sun part number 501-1672, also called GX or Lego) is:
- 8-bit indexed color framebuffer, 1152x900 (or 1024x1024, 1280x1024)
- Brooktree Bt458 RAMDAC (same as CG4 Type B) — 256 entry colormap + 4 overlay entries
- P4 type ID: `P4_ID_FASTCOLOR = 0x60` (from p4reg.h)
- FBC (Frame Buffer Controller): hardware 2D rasterop engine (line, fill, blit)
- TEC (Transform Engine Chip): coordinate transforms
- THC (Timing/Hardware Cursor): hardware cursor, video timing, sync
- FHC (FBC Hardware Configuration): ID register, revision info
- VRAM: 1MB (8-bit) + overlay/enable planes

## Address Map

Read `cg6reg.h` carefully. The CGSix has these regions (offsets from device base):

For **P4 bus** (Sun-3x/80): base is determined by P4 connector.
For **SBus** (SPARCstation): base is SBus slot address.

Key regions (from cg6reg.h — READ THE ACTUAL FILE for exact values):
- ROM (if present)
- DAC (Bt458 RAMDAC) — same register layout as CG4 Type B
- FBC registers — rasterop engine control/status
- TEC registers — transform engine
- FHC register — hardware config/ID
- THC registers — timing, video enable, cursor
- Video RAM (8-bit color)
- Overlay/Enable planes (if present)

## Implementation Strategy

### Phase 1: Documentation (FIRST — before any code)
Create `DOCS/Sun_CGSix_Reference.md` with:
- Complete register map with offsets, sizes, and bit definitions from cg6reg.h
- Address map for Sun-3x (P4 bus) and Sun-4 (SBus) variants
- Bt458 RAMDAC register layout (shared with CG4)
- FBC register descriptions (what each does)
- THC register descriptions (video timing, cursor)
- FHC register (ID, revision)
- SunOS driver probe/attach sequence from cgsix.c
- Interrupt handling (vertical retrace)

### Phase 2: Dumb Framebuffer (minimum for boot)
Implement `SunCgSix.cs` in `Emulated.HW\Sun\Display\`:
- Bt458 RAMDAC (reuse pattern from SunCgFour.cs)
- P4 register with type ID 0x60
- FHC register (return valid ID/revision so driver probe succeeds)
- THC registers (video enable, basic timing — enough for driver attach)
- VRAM read/write (8-bit indexed, 1152x900)
- GetDisplayBuffer() rendering via colormap lookup
- Clock/VSYNC for SDL frame updates

### Phase 3: SunOS Driver Compatibility
Make the SunOS cgsix driver probe and attach successfully:
- Study `cgsixprobe()` in cgsix.c — what does it peek/poke?
- Study `cgsixattach()` — what registers does it read?
- FBC must return valid status (not busy/error)
- THC must report valid video timing
- Colormap init must work (Bt458 writes)

### Phase 4: FBC Rasterop Engine (for SunView/X11)
Only if needed for SunView performance:
- FBC register interface (font cache, blit, fill, line)
- Can start with software fallback (FBC accepts commands but does nothing, CPU renders)

### Phase 5: Machine Integration
- Wire into MachineSun3Memory.cs for Sun-3x/80 (P4 bus at 0x50xxx addresses)
- Wire into Sun-4 machine (SBus) when that machine is implemented
- Add to INI scripts with MENUVAR display option
- Unit tests for all probe addresses

## Unit Tests Required

Create `Emulated.Tests\SunCgSixTests.cs`:
1. **Register read/write tests**: FHC returns valid ID, THC video enable works, FBC status
2. **Bt458 RAMDAC tests**: colormap write/read, overlay colormap, address auto-increment
3. **P4 register tests**: type ID = 0x60, video enable bit, resolution code
4. **VRAM tests**: write pixel, read back, bounds checking
5. **Display buffer tests**: colormap lookup renders correct ARGB pixels
6. **Address range tests**: IsMappedAddress for all valid regions, bus error for gaps
7. **Probe simulation**: simulate cgsixprobe() sequence from SunOS driver

## Files to Create
- `Emulated.HW\Sun\Display\SunCgSix.cs` — the implementation
- `Emulated.Tests\SunCgSixTests.cs` — comprehensive unit tests
- `DOCS\Sun_CGSix_Reference.md` — hardware documentation

## Files to Modify
- `Emulated.Machines\Sun\Sun3\MachineSun3Memory.cs` — add CG6 as display option for Sun-3x
- `Emulated.Machines\Sun\Sun3\MachineSun3Memory.Sun3x.cs` — Sun-3x physical addresses
- `Emulated.Machines\Sun\Sun3\Sun3MachineConfig.cs` — add CG6 display config
- `RetroCore\INI\Sun3Script.ini` — add CG6 to MENUVAR display options (for Sun-3x entries)

## Key Pitfalls to Avoid

1. **The FBC is NOT needed for initial boot** — the PROM and kernel use dumb framebuffer mode. Don't implement FBC until basic display works.
2. **Sun-3x addresses differ from SBus addresses** — always check `#ifdef sun3x` vs `#ifdef sun4` in the SunOS source.
3. **The Bt458 RAMDAC is the SAME as CG4 Type B** — reuse the pattern from SunCgFour.cs, don't reinvent it.
4. **The SunOS driver's probe function determines if the card exists** — if probe fails, the kernel ignores the device. Study `cgsixprobe()` carefully.
5. **P4 type 0x60 is a BASE type** — resolution codes are added: 0x61=1152x900, 0x62=1024x1024, etc. (see p4reg.h P4_ID_RESCODES).
6. **Video enable may be in THC, not P4 register** — check which register the SunOS driver uses for video on/off.
7. **Don't break existing displays** — bwtwo and CG4 must continue to work after adding CG6.
