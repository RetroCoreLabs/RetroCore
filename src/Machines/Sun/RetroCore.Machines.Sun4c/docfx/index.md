# RetroCore.Machines.Sun4c

Sun-4c family emulator covering SPARCstation 1 / 1+ / 2 / IPC / IPX /
ELC / SLC. Single `[Machine]` class covers all seven variants via
constructor `configId`. Built on the canonical RetroCore NuGet stack
(SPARC v7 CPU, `SystemBus` + `MachineBuilder`, `StorageSlotRegistry`).

## Hardware

- **CPU:** SPARC v7.
- **MMU:** Sun4cMMU — 3-level page-mapped MMU (context table + segment
  map + page map). Distinct from Sun-4m's SRMMU.
- **Bus topology:** Sun-4c on-board I/O directly on the CPU bus (no
  SBus IOMMU on the early sun4c models).
- **Interrupt + timer:** Sun4c interrupt register + counter/timer.
- **Storage:** NCR 53C90 ESP SCSI on slot `scsi0`.
- **Network:** AMD Am7990 LANCE Ethernet.
- **Display:** bwtwo monochrome and CG4 colour framebuffers.
- **NVRAM / clock:** Mostek MK48T02 with IDPROM at the canonical
  Sun-4c offset.
- **Firmware:** Sun-4c OpenPROM loaded via the package's PROM loader.

## Get started

```csharp
using RetroCore.Machines.Sun4c;

// Construct an SS2 with the matching OpenPROM image.
var machine = new Sun4cMachine(configId: "ss2");

// Mount a SunOS image at scsi0:0 via the standard storage workflow.
machine.Storage.Mount("scsi0", unit: 0, "HD0_SunOS-4-1-3.img");

// Run.
machine.Run();
```
