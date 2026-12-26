# Commodore LCD — IEC bridge design / handoff (2026-07-02)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\commodore-lcd-iec-bridge-DESIGN.md`

Status: **IMPLEMENTED + VERIFIED (2026-07-02).** The CLCD now loads a disk over the
authentic bit-level IEC serial bus. This note is kept for the hardware reference below;
the "why deferred" reasoning is superseded — the blocker it described (no functional
bit-level load path) no longer holds.

## UPDATE 2026-07-02 — done, and why the original blocker was stale

The premise for deferring ("nothing loads over the bit-level bus yet") was already stale
when written: the C64's `LoadOverBus_TrapDisabled_RealKernal_LoadsFile` test proves the
shared drive FSM (`IecSerialDevice` ↔ real KERNAL) loads over the bit-level bus. The same
was then confirmed on the C128. So the CLCD did **not** need a bespoke KERNAL trap — the
shared FSM interoperates with the CLCD KERNAL's standard Butterfield handshake once VIA0
Port B is bridged to `IECBus`.

What was built:
- `CommodoreLcdMachine.Iec.cs` — `IECBus` + `IecController` + four HLE drives (8-11) +
  `IecBusManager` + printers, bridged to VIA0 Port B (PB3/4/5 out, PB6/7 in), clocked per
  CPU cycle, with `IIecBusMachine` + `IPrinterMachine` + `IStorageMountable` implemented.
- Bridge polarity verified against MAME `clcd.cpp` (`via0_pb_w`/`via0_pb_r`): a written 1
  asserts (7406-inverted), read-back on **separate** input pins PB6/PB7 where an asserted
  line reads back as **1** (inverted vs the C64; the KERNAL's `eor #$C0` is guest code).
- The CLCD is **bit-level only** (no LOAD trap): `IIecTransportMachine.SupportsFastKernalTrap`
  = false. C64/C128 keep the fast trap as default and expose `machine.iec.mode fast|bitlevel`.

Verified by (both pass, embedded ROMs so they always run):
- `CommodoreLcdIecLoadTests.Bridge_AtnCommandPhase_DriveAcksWithData_ReflectedOnPb7`
- `CommodoreLcdIecLoadTests.LoadOverBus_RealKernal_LoadsFileFromDevice8` — a stub calls the
  genuine `SETLFS`/`SETNAM`/`LOAD $FFD5` against a folder-disk at device 8; the file lands
  in physical RAM `$4000` and the passive `IecBusSniffer` shows the full round-trip
  (filename out, `00 40 AA BB CC` back). The internal V1541 RAM disk is **device 1**, so
  device 8 is unambiguously the external serial drive.

Note: CLCD BASIC 3.6 uses BASIC-3.5 disk verbs (`DLOAD`/`DIRECTORY` via F-keys, default =
the internal V1541); the KERNAL LOAD vector is the clean way to exercise the external bus.

## (Historical) Why deferred — superseded, kept for context

Nothing in the codebase loads over the **bit-level** IEC bus yet. The C64 bridges
CIA2 ↔ `IECBus` **and** serves `LOAD` via a **KERNAL PC-trap at `$FFD5`**
(`C64Machine.KernalLoadTrap`, `_cpu.RegisterPcTrap`). The drive-side handshake FSM
(`IecController` → `IECDiskDrive` protocol) is a still-open Buses.IEC Phase-A TODO — the
bit-level bus is wired but is NOT the functional load path on any machine.

Consequence for the CLCD: mirroring the C64 IEC wiring would let the IEC-devices /
printer windows *show* drives 8-11 and a printer, but attaching a disk would **not load
or print** — it needs a **CLCD-specific KERNAL LOAD trap** (different ROM/vectors than the
C64's `$FFD5`) or the handshake FSM. Shipping user-facing device slots that silently do
nothing is misleading, so the scaffolding was withheld until the functional path exists.

## Verified hardware wiring (authoritative)

From `CommodoreLcdMachine.cs`'s own comments (aligned with the mnaberez/clcd disasm at
`E:\Dev\Emulators\clcd`) and confirmed in code:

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

## Implementation plan (when the functional path is ready)

1. **Reuse the shared infra** (do NOT fork — same as C64/C128):
   - `IECBus` + `IecController` (add controller to bus), default `IECDiskDrive` at 8-11,
     `IecBusManager(ApplyIecAttach, ApplyIecDetach, OnChanged)` seeded with `Kind1541`,
     `IECPrinter` at 4-7.
   - Implement `IIecBusMachine` + `IPrinterMachine` on `CommodoreLcdMachine`, copying the
     `ApplyIecAttach`/`ApplyIecDetach`/`AvailableIecKinds` shape from `C64Machine`
     (lines ~894-1030). `lle1571` is C128-only → exclude (CLCD is not burst).
   - Register the bus with `DebugBuses.Register("IEC", BusKind.Iec, _iecBus)`.

2. **Bridge VIA0 PB3-5 ↔ IECBus** (mirror `C64Machine`'s CIA2 bridge —
   `_cia2.OnPortWrite` drives the bus; `UpdateIecInputMask` reflects wired-OR CLK/DATA
   back onto the input):
   - On `_via0.OnPortBOutput`, drive IEC ATN/CLK/DATA from PB bits 3/4/5 **without
     disturbing bits 0-2** (SL/CS2/power) — the CS2 handler already hangs off the same
     event, so ADD to it, don't replace.
   - On `_iecBus.OnBusChanged`, reflect the wired-OR CLK/DATA (and ATN if the controller
     needs it) back into VIA0 Port B **input** bits 4/5 via `SetPortBInput`-style masking.
     Check `MOS6522VIA` for the port-B input-set API (VIA0 already uses
     `SetPortAInput`/`PortAOpenDrainInput` for the RTC — find the PB equivalent or add one).
   - GOTCHA: PB is heavily shared; keep the keyboard SL (bit0), CS2 (bit1) and power
     (bit2) behaviour byte-for-byte identical. Regression-guard with the existing CLCD
     keyboard + boot tests.

3. **Functional load/print** — pick ONE:
   - **KERNAL trap (fast, like C64):** find the CLCD KERNAL LOAD entry + the zero-page it
     reads (filename ptr, device, secondary, verify flag) from the mnaberez/clcd disasm,
     `RegisterPcTrap` it, and serve from `IECDiskDrive` (same as `C64Machine.KernalLoadTrap`).
     For printing, trap the CHROUT-to-IEC path or let the printer receive over the bridged bus.
   - **Handshake FSM (correct, reusable):** finish the Buses.IEC handshake FSM so the
     bit-level bridge alone drives the drive/printer — benefits C64/C128 too.

4. **Persistence + UI**: once `IIecBusMachine` is implemented, the existing
   `RetroCoreConfigService` State section, the Avalonia `IecDevicesWindow`/`PrinterWindow`,
   and `machine.iec.*`/`machine.print.*` all apply automatically (no per-machine UI work).

5. **Verify** (REQUIRED before claiming done): boot the CLCD, confirm BASIC still comes up
   (no PB regression), then actually `LOAD`/`DLOAD` a `.d64`/`.d81` and see it work, and
   print a job and see it in the Printer window. Do NOT mark done on "slots attach".

## Key files
- `src\Machines\Commodore\RetroCore.Machines.CommodoreLCD\src\CommodoreLcdMachine.cs`
- Template: `src\Machines\Commodore\RetroCore.Machines.C64\src\C64Machine.cs` (IEC block + `UpdateIecInputMask` + `KernalLoadTrap`)
- Shared infra: `src\Devices\RetroCore.Devices.IEC\` (`IecDeviceFactory`, `IecBusManager`, `IECDiskDrive`, `IECPrinter`), `src\Buses\RetroCore.Buses.IEC\` (`IECBus`, `IecController`).
- Reference: mnaberez/clcd disasm `E:\Dev\Emulators\clcd`; MAME `src\mame\cbm\clcd.cpp`.
