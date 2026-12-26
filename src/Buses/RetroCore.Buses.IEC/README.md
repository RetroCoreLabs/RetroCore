# RetroCore.Buses.IEC

Commodore IEC serial-bus emulation for the RetroCore ecosystem.

Provides the signal-level **wired-OR bus** (ATN / CLK / DATA / SRQ / RESET), the
abstract **IEC peripheral base** with the LISTEN / TALK / OPEN / CLOSE command
FSM, and the **host-adapter contract** a machine (C64 / C128 / VIC-20) wires to
its CIA.

The bus is modelled at the electrical signal level — every device contributes a
pulled-low set of lines and the bus is the wired-OR of all contributions — so a
true LLE 1541 drive (its own 6502 + VIAs + GCR) can later drop in beside the HLE
peripherals in `RetroCore.Devices.IEC` with no machine changes.

This is the same split the SCSI stack uses (`Buses.SCSI` + `Devices.SCSI`).
