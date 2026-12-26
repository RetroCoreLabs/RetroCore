# RetroCore.Chips.Ncr

Emulation of the **NCR 53C90 ESP** SCSI host adapter — the "Enhanced
SCSI Processor" chip used by Sun workstations (sun4c / sun4m), early
Macs, NeXT cubes, and a long list of late-80s / early-90s Unix boxes.
The package also carries the legacy NCR 5380 core kept around for
machines that predate the 53C90.

## Scope

This package emulates the **host-side** of the SCSI bus only:

- 53C90 / ESP register file, command FIFO, DMA engine, and interrupt /
  status reporting.
- 53C90 state machine for the initiator side (selection,
  command-out, data-in / data-out, status-in, message-in).
- Legacy 5380 PIO/pseudo-DMA core for older machines (Mac Plus, etc.).

The **target-side** of the bus — CDB decoding, LUN dispatch, phase
sequencing for individual SCSI devices (disk, tape, CD-ROM) — lives
in the partner package
[`RetroCore.Buses.SCSI`](https://github.com/RetroCoreLabs/RetroCore.Buses.SCSI).
Machine packages wire the two together: ESP register accesses come
in here, CDBs go out to `Buses.SCSI`, and phase-completion events
come back to drive the 53C90 interrupt line.

## Boot status (2026-05-19)

The 53C90 register / FIFO / DMA surfaces are functional enough that
Sun-4c boots SunOS off ESP-attached disks. **S1 — target-side command
completion** is the active boot-blocking work item for Sun-4m: a
small set of CDBs return data but never raise the "command complete"
phase transition that OpenBIOS / kernel drivers wait on. See
[`TODO.md`](https://github.com/RetroCoreLabs/RetroCore.Chips.Ncr/blob/master/TODO.md)
for the current investigation notes.

## Get started

```csharp
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

// Construct the ESP. Wire its register window into the machine bus
// and route its interrupt line into the machine's interrupt controller
// (e.g. SLAVIO IntCtl on Sun-4m).
var esp = new NCR53C90(...);

bus.Install(window: espRegisterWindow, esp);
intctl.AttachLine(line: SbusIrq3, source: esp);
```

See the [API reference](api/index.md) for the full surface area.

## References

- NCR 53C90 / 53C90A / 53C94 data sheet (NCR / AT&T 1990).
- QEMU `hw/scsi/esp.c` — canonical reference for the chip's
  command engine, DMA path, and interrupt behaviour.
- NetBSD `sys/dev/ic/ncr53c9x.c` — driver-side perspective.
- Linux `drivers/scsi/esp_scsi.c` — modern driver reference.
- Partner package `RetroCore.Buses.SCSI` for the
  target-side CDB / phase machine.
