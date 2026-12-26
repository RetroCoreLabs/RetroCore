# RetroCore.Machines.Sun4m

Sun-4m family emulator covering SPARCstation 5 / 4 / 10 / 20 / LX /
Classic. Single `[Machine]` class covers all six variants via
constructor `configId`. Built on the canonical RetroCore NuGet stack
(SPARC v8 CPU, `SystemBus` + `MachineBuilder`, `StorageSlotRegistry`).

## Hardware

- **CPU:** SPARC v8 (single CPU; SS10/SS20 multi-CPU deferred).
- **MMU:** SRMMU (3-level page walk, 36-bit physical addresses).
- **Bus topology:** SBus + OBIO with IOMMU between DMA masters and RAM.
- **Console:** dual Z8530 SCC (keyboard/mouse SCC + serial console SCC).
- **Storage:** NCR 53C90 ESP SCSI on slot `scsi0`.
- **Network:** AMD Am7990 LANCE Ethernet (Sun-shaped wrapper).
- **Display:** cgthree colour framebuffer (TCX deferred).
- **NVRAM / clock:** Mostek MK48T08 with a CHRP + IDPROM + CHRP
  env-var layout.
- **Interrupt + timer:** SLAVIO IntCtl / Timer / Misc trio.
- **Firmware:** OpenBIOS for SPARC32 (loaded via `ElfReader`).

## Get started

```csharp
using RetroCore.Machines.Sun4m;

// Construct an SS5 with OpenBIOS pre-loaded from media/Roms/ss5.bin.
Sun4mMachine.FromRomDirectory("ss5", romsRoot, out string loadedPath);

// Mount a SunOS image at scsi0:0 via the standard storage workflow.
machine.Storage.Mount("scsi0", unit: 0, "HD0_SunOS-4-1-4.img");

// Run.
machine.Run();
```

## Boot status (2026-05-19)

OBP `0 >` Forth prompt reached on both serial and graphics paths.
Host keyboard input flows through `IInputMachine` → SCC0 channel A.
SunOS kernel boot blocks on ESP target-side command completion in
`Chips.Ncr` — see `TODO.md`.

See the [API reference](api/index.md) for the full surface area.

## References

- SunOS `sys/sun4m/` headers, the NCR89C105 SLAVIO data sheet and the TMS390S10 guide — the references for the chips, addresses and boot sequence.
- OpenBIOS for SPARC32 — `pc-bios/openbios-sparc32`.
- Sibling `RetroCore.Machines.Sun4c` — Sun-4c family.
- `RetroCore.Chips.Sun` — shared SBus / IOMMU / SLAVIO /
  framebuffer / NVRAM-layout code.
