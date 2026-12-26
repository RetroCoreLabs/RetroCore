# RetroCore.Chips.Ncr — TODO

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Ncr\TODO.md`

This package owns the NCR 53C90 ESP SCSI core. Work items here are
written from the chip's perspective; consumer machines reference them
by item id rather than duplicating the checklist.

## Consumers

- `RetroCore.Machines.Sun4m` (blocked NOW on S1 for
  SunOS boot)
- `RetroCore.Machines.Sun4c` (blocked LATER at its M3)
- Future Sun2 / Sun3 SCSI-equipped variants

## S1. ESP target-side command completion

The 53C90 core accepts SELECT, but the SCSI target side returns no
data for the CDBs OpenBoot's `boot disk` issues. OBP reports
`No valid state has been set by load or init-program` because the
target NAKs every command.

CDB decoder + phase machine lives in the partner package
`RetroCore.Buses.SCSI` (SELECT → COMMAND → DATA-IN/OUT
→ STATUS → MESSAGE-IN). The 53C90 here drives the phase transitions.

- [ ] CDB decoder + phase machine in `Buses.SCSI`.
- [ ] Default Unit-Attention on first contact after power-on.
- [ ] `INQUIRY` returns a Sun-shaped 36-byte response (vendor `SUN`,
      product matching one in `/usr/etc/format.dat`, ANSI=2).
- [ ] `READ CAPACITY` from mounted-image byte length / 512.
- [ ] `READ(6)` + `READ(10)` block transfer via DATA-IN phase, bytes
      sourced through the wired `BlockReadCallback` (the host adapter is an
      `IStorageCallbackReceiver` registered via `AddController("scsi0", …)`,
      backed by `MachineStorageManager`).
- [ ] NUnit test in `Chips.Ncr.Tests`: full `boot disk` CDB trace
      against stub sector-0 image; assert OBP retrieves bootblk.

## Reference

- QEMU `hw/scsi/esp.c` and `hw/scsi/scsi-disk.c` — canonical CDB
  responses for Sun-style targets.
- `src/docs/storage.md` — `AddController` + `MachineStorageManager`
  block-device mount contract.
