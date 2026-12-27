# RetroCore.CPU.Microcode.ND500UC

Microcode-level emulator for the CLASSIC Norsk Data ND-500 CPU (144-bit microword,
8192-word writable control store). It executes the real preserved control store
`CONT-STORE-10611` (the only surviving classic ND-500 microcode, round-trip and
parity verified) one microword per tick.

Milestone 1 (current state): loads the PACKED18 control-store image, verifies the
odd-parity bit 143 on every word, and executes the real power-on init path from
control-store address 0 - prefetch clear, the four register-file constants
(float -1.0 / 0.0 / +1.0 and integer -1), cache/TSB/scratch/status clears - until
the microprogram parks in the IDLE loop at 011014-011021 (octal), spinning on the
S2 trap-status tests exactly like the hardware.

Sibling package: `RetroCore.CPU.ND500UC0` (the 128-bit ND-5000/SAMSON
microword CPU) - this package follows its layout and hot-path conventions.

Sources of truth:
- Field partition and mnemonic values: Appendix A of ND-30.013.02 (see
  `E:\Dev\Ronny\ND500UC\docs\ND500-MNEMONIC-VALUES.md`) and the round-trip-proven
  `ND500Fields.cs` in the ND110Compile assembler.
- Semantics: ND-05.012.01 ND-500 Micro Program Guide (ch. 8-9 sequencing and
  conditions), `E:\Dev\Ronny\ND500UC\docs\FIELD-EXTRACTION-NOTES.md`, and
  `E:\Dev\Ronny\ND500UC\docs\ND500-CPU-DEEP-DIVE-2026-08-10.md`.

See `docs\TICK-MODEL.md` for exactly what is implemented, what is a counted no-op,
and what throws `NotImplementedException`.
