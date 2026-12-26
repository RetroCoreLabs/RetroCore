# Sun-family reference emulators

Single index of every reference emulator we have locally for cross-checking, validating, or porting Sun-2 / Sun-3 / Sun-4c / Sun-4m work. Maintained as a thin pointer — depth lives in the original sources.

Last refresh: **2026-05-17** (Sun4m Phase 3 commit `c4f0cb03f`).

Audience: anyone touching `Nuget/RetroCore.Machines.Sun{2,3,4c,4m}` or the underlying `Chips.Sun` / `CPU.SPARC` chips. New chip ports start here.

---

## QEMU — `E:\Dev\Emulators\qemu\`

**Best reference for Sun-4m.** Sun-4m has been a first-class QEMU target since ~2004 and reliably boots SunOS 4.x, Solaris 2.x, NetBSD, Linux. Modern, well-tested, well-documented C. **Does not implement Sun-4c at all** — don't waste time looking for it there.

| Topic | File | Used by |
|---|---|---|
| Machine wiring (9 sun4m variants) | `hw/sparc/sun4m.c` | Sun4m Phase 6 (boot bring-up) |
| SPARC v8 SRMMU 3-level walk | `target/sparc/mmu_helper.c::get_physical_address` | ✓ `Chips.Sun/src/Srmmu.cs` |
| SBus IOMMU | `hw/sparc/sun4m_iommu.c::sun4m_translate_iommu` | ✓ `Chips.Sun/src/Sun4mIommu.cs` |
| SLAVIO interrupt controller | `hw/intc/slavio_intctl.c` | Sun4m Phase 4 #1 — TODO |
| SLAVIO timer | `hw/timer/slavio_timer.c` | Sun4m Phase 4 #2 — TODO |
| SLAVIO misc / aux regs | `hw/misc/slavio_misc.c` | Sun4m Phase 4 #3 — TODO |
| TCX framebuffer | `hw/display/tcx.c` | Sun4m Phase 5 — TODO |
| SPARC32 DMA controller | `hw/sparc/sparc32_dma.c` | Sun4m Phase 6 (LANCE DMA wire-up) |
| ESP SCSI core | `hw/scsi/esp.c` | cross-check `SunESPBoard` if behaviour suspicious |
| AMD LANCE Ethernet | `hw/net/lance.c` | cross-check `SunLance` if behaviour suspicious |
| CS4231 audio | `hw/audio/cs4231.c` | optional, deferred |
| SPARC opcode dispatch | `target/sparc/translate.c` | cross-check `CPU.SPARC` instruction handlers |

Cross-pollination for other CPU packages: QEMU has clean references for every CPU family we're porting. Worth surveying `target/<cpu>/` when a new bug hits.

---

## TME 0.8 — `E:\Dev\Emulators\68k\SUN\tme-0.8\`

**Canonical reference for Sun-4c.** "The Machine Emulator" v0.8 — the only emulator that ever booted SunOS on a virtual Sun-4c. Sun-3 and Sun-2 support is also strong. C, GPL.

| Topic | File | Used by |
|---|---|---|
| sun4c MMU (segmap / pagemap) | `machine/sun4/sun44c-mmu.c::tme_sun44c_mmu_pte_lookup` | historical source of `Chips.Sun/src/Sun4cMMU.cs`; cross-check on PTE-walk questions |
| **sun4c control space (ASI 0x02)** | `machine/sun4/sun44c-control.c` | **directly relevant to Sun-4c M1.2** — PROM polls SCC via ASI 0x02 |
| sun4c cache flush ASIs | `machine/sun4/sun44c-cache.c` | the 0x0C..0x0F flush ASI semantics |
| sun4c memory-error registers | `machine/sun4/sun44c-memerr.c` | fault status / fault address regs |
| sun4c timer | `machine/sun4/sun4-timer.c` | cross-check `Chips.Sun/src/Sun4cCounterTimer.cs` |
| sun4 mainbus / address decode | `machine/sun4/sun4-mainbus.c` | machine-level address decode, helpful for Sun-4c bus install |
| sun4 floppy controller | `machine/sun4/sun4-fdc.c` | i82077 / 765-style FDC if floppy ever ports |
| Sun-2 / Sun-3 machine wiring | `machine/sun2/`, `machine/sun3/` | when those Sun ports advance |

Notes:
- TME 0.8 is from the early 2000s. Code style is dated (lots of macros, hand-rolled type system). Easy to read once you accept the `tme_` prefix everywhere.
- No SPARC v8 / Sun-4m support — TME stops at Sun-4c.

---

## MAME — `E:\Dev\Emulators\mame\src\mame\sun\sun4.cpp`

**Shallow coverage** — 1884-line monolith covering both sun4c and sun4m, but only 8 mentions of `sun4m`/`srmmu`/`slavio`/`iommu` in the whole file. Use as a *secondary* cross-reference, not a primary source.

Strongest points:
- Sun-4c device dispatch ordering (which chip wins which address range)
- SPARC opcode test ROM if a unit-level CPU bug appears
- Bt458 RAMDAC behaviour (shared between sun4c / sun4m / DEC)

---

## In-tree legacy — `E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\Sun\Sun4\`

Our own pre-NuGet Sun-4 implementation. Status per the file headers:

- `MachineSun4.cs` — sun4c boots PROM POST, never reached `post_main_init`.
- `MachineSun4Memory.cs` — sun4c memory map (the address map we copied into the new packages).
- `MachineSun4Memory.Sun4m.cs` — sun4m stubs. **Did not boot**; all key chips (IOMMU / SLAVIO / SRMMU / TCX) are TODO comments. Not a useful sun4m reference.
- `SparcCpuAdapter.cs` — retired in Sun-4c Phase 0.

Use only as a memory-map reference for ports that don't deviate from the new NuGet implementation.

---

## How to use this map

When starting a new chip port:

1. Confirm which reference owns it (QEMU for sun4m, TME for sun4c).
2. Read the named function in the named file. Reference SHA-pin in your port's source comment.
3. Build the chip in `Chips.Sun` (Sun-vendor) or `Chips.<Vendor>` (third-party silicon).
4. Add golden-vector unit tests against the reference's formula — copy the QEMU/TME walk math verbatim into the test as `# expected = …`.
5. Wire into the machine via the existing dispatcher pattern (Sun-4c `Sun4cReadControlSpace` / Sun-4m `_cpu.State.AsiRead`).
6. Update the package's `TODO.md` status block in the **same commit** as the code; mirror to `src/PORT-STATUS.md`. See [feedback_todo_in_same_commit](../../../../.claude/projects/E--Dev-Repos-Ronny-RetroCore/memory/feedback_todo_in_same_commit.md).

When validating existing chip behaviour:

- Same reference, walk the function once, see if our output matches. If not, *don't* assume our code is wrong — sometimes the reference disagrees with the silicon (especially in TME). Read the surrounding comments and the original Sun documentation.

When in doubt:

- SPARC v7 / v8 silicon reference: SPARC Architecture Manual v8 (PDF available online).
- Sun hardware: SunOS 4.1.x source (`/sys/sun4c/`, `/sys/sun4m/`) is the most authoritative low-level documentation.
- Comparing two references that disagree: trust QEMU for sun4m, TME for sun4c. MAME is third place.

---

## Linked from

- `src/Machines/Sun/RetroCore.Machines.Sun4c/TODO.md`
- `src/Machines/Sun/RetroCore.Machines.Sun4m/TODO.md`
- `src/PORT-STATUS.md` (Sun family section)

Refresh this map when:

- A new reference emulator gets installed locally.
- A reference file's path changes inside an emulator's source tree.
- A chip's port lands and you want to record the cross-reference path used.
