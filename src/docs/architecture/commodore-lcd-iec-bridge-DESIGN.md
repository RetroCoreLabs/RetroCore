# Commodore LCD: how the IEC serial bus is wired

The Commodore LCD loads from a disk drive over the bit-level IEC serial bus. The three bus
lines sit on port B of the first VIA.

## Hardware wiring

From `CommodoreLcdMachine.cs`'s own comments (aligned with the mnaberez/clcd disasm)
and confirmed in code:

- Two `MOS6522VIA`: **VIA0 @ `$F800`** (`_via0`), VIA1 @ `$F880` (`_via1`). The MMU
  forwards `$F800-$F9FF` to them; register select = `(addr - base) & 0x0F`.
- **VIA0 Port B bit map** (the IEC lines live here):
  - bit 0 — keyboard SL (serial-load strobe)
  - bit 1 — RTC CS2 (`_rtc.SetChipSelect2((data & 0x02) != 0)`, already wired via `_via0.OnPortBOutput`)
  - bit 2 — power-on
  - **bit 3 — IEC ATN**
  - **bit 4 — IEC CLK**
  - **bit 5 — IEC DATA**
- VIA0 Port A = keyboard row select; VIA1 Port A = MSM58321 RTC nibble bus (open-drain).

IEC lines are open-collector / wired-OR: each PB bit both drives (low) and is read back.

## Where it is in the code
- `src\Machines\Commodore\RetroCore.Machines.CommodoreLCD\src\CommodoreLcdMachine.cs`
- Template: `src\Machines\Commodore\RetroCore.Machines.C64\src\C64Machine.cs` (IEC block + `UpdateIecInputMask` + `KernalLoadTrap`)
- Shared infra: `src\Devices\RetroCore.Devices.IEC\` (`IecDeviceFactory`, `IecBusManager`, `IECDiskDrive`, `IECPrinter`), `src\Buses\RetroCore.Buses.IEC\` (`IECBus`, `IecController`).
- Reference: mnaberez/clcd disasm; MAME `src\mame\cbm\clcd.cpp`.
