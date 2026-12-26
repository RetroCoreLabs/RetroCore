# TODO — RetroCore.Machines.Vic20

```status
package: RetroCore.Machines.Vic20
phase: briefed (0 / N) — porting agent not yet started
boots: no (package not yet scaffolded)
tests: —
blocker: MOS6561 VIC chip is a NotImplementedException stub in legacy — must be ported first
```

**Status:** **Briefed** (2026-05-17, 827 lines) — ready for porting agent
**Wave:** 1
**Briefing:** [`src/docs/architecture/vic20-machine-port-briefing.md`](src/docs/architecture/vic20-machine-port-briefing.md)
**Briefing-agent honest unknowns:** legacy `MOS6561.cs` is a 52-line `NotImplementedException` stub — must port a minimal VIC chip first (registers + raster + VSYNC); MAME 6560 timing-constant exact path; whether VIC-I generates IRQs (vs all IRQs from VIA #1); exact KERNAL cold-start PC; `MOS6522VIA` public delegate surface in NuGet not verified; `[CartridgeSupport]` attribute existence; legacy default RAM mismatch (code 8KB vs comment 4KB); VIC-20 `.crt` cartridge header format
**CPU dependency:** `RetroCore.CPU.MOS6502` ✅ on master
**Chip dependencies (survey first):** VIC (NOT VIC-II — original VIC chip, 6560/6561), VIA × 2 (6522)
**Owner:** unassigned
**Last update:** 2026-05-17

## Scope

Port the Commodore VIC-20 from `Emulated.Machines/Commodore/VIC20/`. MOS6502 @ ~1 MHz, 5 KB RAM (expandable), 22-column color text, cartridge boot. C64's predecessor with the original VIC chip (different from VIC-II in the C64).

## Blockers

1. Briefing pending.
2. VIC chip (6560/6561) may not be on master — verify in `Chips.MOS` or wherever VIC chips live.

## Quick start for the porting agent

1. Read briefing + `src/PORT-STATUS.md` + skills.
2. Survey for VIC chip in NuGet — if absent, port it first.
3. Follow briefing commit cadence.
4. Update Status. Mark Owner.
5. Boot regression gate: VIC-20 BASIC `READY.` prompt.

## Joystick wiring (add to v1 scope)

The VIC-20 has a **single DE9 joystick port** wired across the two VIAs in
an awkward split (the only stick line that didn't fit on VIA #1 got
moved to VIA #2):

- **VIA #1 PA bits 2–5** (read at `$9111`, active LOW): bit 2 = Up, bit 3 =
  Down, bit 4 = Left, bit 5 = Fire.
- **VIA #2 PB bit 7** (read at `$9120`, active LOW): bit 7 = **Right**.

There is **no second joystick port** on a stock VIC-20 — ignore SDL `port >=
1`. Subscribe to `MachineBase.JoystickPressed` / `JoystickReleased` (no
axis — VIC-20 sticks are digital) and route into the VIA chips.

Pattern: see
`src/Machines/DragonData/RetroCore.Machines.Dragon/src/Joystick/DragonJoystick.cs`
for the overlay-on-port-read approach. VIC-20 specifically needs TWO
overlays — one on VIA #1 PA read for the four normal directions/fire and
one on VIA #2 PB read for the Right line.
