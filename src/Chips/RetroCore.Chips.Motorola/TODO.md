# TODO — RetroCore.Chips.Motorola

```status
package: RetroCore.Chips.Motorola
phase: chip-cli-decoration in progress
boots: n/a (chip library)
tests: see `dotnet test`
blocker: —
```

**Status:** Cli chip-browser decoration sweep landed 2026-05-17. Most chips have full metadata; a few documented gaps below.
**Last update:** 2026-05-17

Chip package containing Motorola peripheral chips used across Dragon 32/64,
CoCo, Mac II, Sun-3, and Atari ST machines. Includes MC6821 PIA, MC6850 ACIA,
MC6883 SAM, MC6847 VDG, MC6845 CRTC, MC6840 PTM, MC68901 MFP, MK48T08 NVRAM.

## Why a Signetics part lives in the Motorola package

`src\DUART\SCN2681\` holds the **SCN2681**, which is a Signetics/Philips part, not a
Motorola one. It is parked here deliberately: MAME shares a single core
(`duart_base_device`) between `scn2681_device` and `mc68681_device`, and the MC68681
*is* a Motorola part. Putting the SCN2681 anywhere else would either split that shared
core across two packages or duplicate it.

The two are register-compatible for everything modelled. **The split is reversible** —
if the MC68681 is ever needed separately, both can move to a neutral package together.
Added 2026-07-28 for the ND ACCP (Samson) machine, whose console DUART is an SCN2681.

## Cli chip-browser decoration status

Cross-reference: `retrocore-chip-cli-decoration` skill. Every chip in this
package should follow the skill's 8-point per-chip checklist.

| Chip       | `[Chip]` | `[ChipRegisterMap]`         | `[ChipRegisterBits]` | `PeekByte/PeekPort` override | Notes                                                                                                            |
|------------|----------|-----------------------------|-----------------------|------------------------------|------------------------------------------------------------------------------------------------------------------|
| MC6821 PIA | ✅       | ✅ `MC6821Register`         | ✅ `MC6821ControlBits` | TBD — see below              | Canonical example referenced by the skill. IRQ flag bits 6/7 clear on peripheral-register read — needs Peek.     |
| MC6850 ACIA | ✅      | ✅ `MC6850Register`         | ✅ `MC6850StatusBits` (read side) / `MC6850ControlBits` (write side, docs only) | ✅ `PeekByte` overrides RDRF + DCD-sticky logic, returns RX FIFO head without dequeuing |
| MC6883 SAM | ✅       | ❌ — indirect access (see below) | n/a              | n/a                           | 16-bit config register spread across $FFC0..$FFDF via even=clear / odd=set scheme. No flat byte mapping.        |
| MC6847 VDG | ✅       | ❌ — no programmable bus registers | n/a            | n/a                           | Mode controlled via dedicated pins wired to PIA1 bits 3-7. Display bytes flow IN via OnReadMemory callback.      |
| MC6845 CRTC | ?      | ?                           | ?                     | ?                             | Indirect access pattern (address-latch port + data port) — needs the same treatment as AY-3-8910. **TBD.**       |
| MC6840 PTM | ?       | ?                           | ?                     | ?                             | Programmable Timer Module — flat register layout, should decorate cleanly. **TBD.**                              |
| MC68901 MFP | ?      | ?                           | ?                     | ?                             | Multi-Function Peripheral on Atari ST — 24 registers, flat-mapped. **TBD.**                                       |
| MK48T08    | ?       | ?                           | ?                     | ?                             | Mostek NVRAM. **TBD** — review for clock-register read semantics.                                                 |

## Open items

### MC6821 PIA — Peek override missing

The Cli skill flags this: the PIA's IRQ flag bits (CRA bit 7 = Irq1Flag, CRA
bit 6 = Irq2Flag) are documented as "cleared by reading the peripheral
register". Confirmed in `MC6821PIA.cs` register documentation and the data
sheet. The chip is decorated `Access = RegisterAccess.ReadWrite` on the
control register today — should be `ReadHasSideEffects` and the
`ReadByte($FFnn + 0)` path needs a `PeekByte` companion that returns the
peripheral byte without clearing the IRQ flag in the paired control
register.

**Action:**
1. Update `MC6821Register.PeripheralA` and `PeripheralB` enum values with
   `[ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]`.
2. Override `PeekByte` in `MC6821PIA.cs` to mirror `ReadByte` but skip the
   `Port.ReadPeripheralRegister()` IRQ-flag-clearing branch (or call a
   non-mutating equivalent).
3. Add regression test in `tests/PIA/MC6821PIATests.cs` along the lines of
   the new `MC6850ACIATests.PeekByte_*` cases.

Validates the rule: any register flagged `ReadHasSideEffects` MUST have a
`Peek*` override or the flag is a lie.

### MC6883 SAM — bit-state inspector command

The SAM's logical 16-bit config register is not directly readable from the
bus. A future `[CommandModule(RequireChipType=typeof(MC6883SAM))]` could
expose a `sam.regs` command that reads from `SAMRegisters` directly and
decodes V0..V2 / F0..F6 / P / R0..R1 / M0..M1 / TY into a bit-decode
table. Not urgent — the SAM's events already drive the machine's overlay
toggles, and `chip.info` shows the chip's identity.

### MC6845 CRTC

Same indirect-access pattern as AY-3-8910 (address-latch port + data port
opening 18 internal registers). Decorating with `[ChipRegisterMap]` would
be misleading for the same reasons documented in
`src/Chips/RetroCore.Chips.GeneralInstruments/src/AY38910.cs`.
When the indirect-access command pattern lands, decorate both chips
together. Until then: `[Chip]` identity only.

### MC6840 PTM / MC68901 MFP / MK48T08

Not in the Dragon32 surface, but used by Atari ST / Sun-3. Decoration
deferred until those machine ports are looked at — flag them here so the
audit doesn't lose them.

## Cross-reference

- Skill: `retrocore-chip-cli-decoration`
- Sample decoration test: `src/tests/RetroCore.Cli.IntegrationTests/tests/MachineIntegration/CliCommandMatrixTests.cs` → `Dragon_MC6821_PIA_chip_ports_lists_four_registers_with_descriptions`.
