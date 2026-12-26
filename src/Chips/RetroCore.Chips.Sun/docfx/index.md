# RetroCore.Chips.Sun

Shared emulation of Sun-vendor ASICs and board-level glue used across the
Sun-2, Sun-3, Sun-4c, and Sun-4m machine families. This is a chip
package — pure silicon and small board adapters with no machine
composition, no boot logic, and no host integration.

## What's in the package

- **Buses & MMUs:** `Sun2MMU`, `Sun3MMU`, `Sun4cMMU` (sun4c reference
  MMU), `Srmmu` (sun4m SPARC Reference MMU, 3-level page walk),
  `Sun4mIommu` (DMA IOMMU between SBus masters and main memory), and
  the `Sun4mBus` SBus glue.
- **SLAVIO trio:** `SlavioIntCtl` (system + per-CPU interrupt
  controller), `SlavioTimer` (system + per-CPU counter-timers), and
  `SlavioMisc` (config, diagnostics, reset, power-down).
- **SCSI / DMA:** `SunESPBoard` packages the NCR 53C90 ESP core with
  the sun4c/sun4m DMA engine and bus wiring. `Sun2SCSIBoard` /
  `Sun2SCSIController` cover the earlier Sun-2 SCSI path.
- **Network:** `SunLance` (AMD Am7990 wrapper), `SunOBIE`, and
  `EthernetE3C400`.
- **Framebuffers:** `SunBwTwo` (1-bit), `SunCgTwoBoard`, `SunCgThree`
  (8-bit colour), `SunCgFour`, `SunCgSix` (accelerated), and the
  `SunTcx` 8/24-bit framebuffer used by SS5/SS20.
- **Console + input:** `SunSerialMouse` and `SunKeyboardMapper` (host
  → Sun Type-4/5 keycode translation, routed to a Z8530 channel).
- **Misc support:** `Sun4cAuxIO`, `Sun4cCounterTimer`,
  `Sun4cInterruptRegister`, `Sun4cSystemEnable`, `Sun4mFwCfg`
  (fw_cfg key/value blob), `Sun4mNvramLayout` (CHRP +
  IDPROM NVRAM image builder), and `SunIdpromBlob` (host-ID /
  Ethernet MAC IDPROM helper).

## Consumers

This package has no `[Machine]` types of its own. It is consumed by:

- `RetroCore.Machines.Sun2`
- `RetroCore.Machines.Sun3`
- `RetroCore.Machines.Sun4c`
- `RetroCore.Machines.Sun4m`

Each of those packages composes the chips here onto a canonical
`SystemBus` via `MachineBuilder`, attaches firmware and storage, and
exposes a single `[Machine]` class.

See the [API reference](api/index.md) for the full surface area.

## References

- The NCR89C105 SLAVIO data sheet, the TMS390S10 guide, the SPARC Reference MMU specification and the SunOS `sys/sun4m` and `sys/sbus` headers for register
  semantics and chip-init sequences.
- `RetroCore.Chips.Mostek` — companion package providing
  the MK48T02 / MK48T08 NVRAM-and-TOD chip used on Sun-3/4 boards.
- `RetroCore.Chips.Ncr` — 53C90 ESP core that
  `SunESPBoard` wraps with Sun-side DMA glue.
- `RetroCore.Chips.Amd` — Am7990 LANCE core that
  `SunLance` wraps with Sun-side bus glue.
