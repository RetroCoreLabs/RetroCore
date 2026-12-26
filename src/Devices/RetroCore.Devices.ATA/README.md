# RetroCore.Devices.ATA

Concrete ATA drives for the RetroCore ecosystem — an IDE/PATA **hard disk** and a
**CompactFlash** card — backed by the machine's `StorageManager`.

These subclass `AtaDevice` from `RetroCore.Buses.ATA` and implement
its 512-byte block hooks through the `IStorageCallbackReceiver` contract, so the
host machine wires them with `MachineBase.AddController(id, drive)` exactly like
the SCSI and floppy controllers — no `Machines.Base` dependency here.

CompactFlash in *True-IDE mode* is ATA, so `AtaCompactFlash` is a thin subclass of
`AtaHardDisk`; the transfer logic is shared.

See `DOCS/Architecture/coco-storage-expansion-plan.md` for the full design.

## Layout

- `AtaHardDisk` — IDE/PATA hard disk; pulls/pushes sectors through the wired
  `BlockReadDelegate` / `BlockWriteDelegate`.
- `AtaCompactFlash` — CompactFlash (True-IDE) drive; subclass of `AtaHardDisk`.
- `AtaDiskConfig` — `IAtaConfigurable` implementation with capacity → CHS geometry
  helpers.
