# How to add an extension

For the RISC-V CPU in `RetroCore.CPU.RiscV` and the virt machines.

## 1. The flag

Each extension is one flag in `IsaExtensions`. Most have a flag already, marked "Not
implemented". The CPU constructor throws `NotSupportedException` for any flag outside
`IsaExtensions.Implemented`, so a CPU never runs without an extension it was asked for. Add
the flag to `Implemented` only when the extension is complete.

## 2. Its instructions

Each instruction gets a handler with `Ext = IsaExtensions.YourFlag` on its `[Opcode]`
attribute: see [add-an-instruction.md](add-an-instruction.md).

## 3. misa and the CSRs

- A single-letter extension has a bit in `misa`: set it in `CpuRiscV.ApplyMisaExtensions`.
- New CSRs go into `CSRFile`: a case in `TryRead` and in `Write`, and they exist only when the
  flag is on (`Extensions` holds the flags). Remember the RV32 high halves of 64-bit values.

## 4. The device tree

The virt machines describe the hart in the device tree they build. Add the extension's name to
`RiscVVirt.MultiLetter` (or to the single letters in `IsaString` and `IsaExtensionNames`), so
the guest learns it is there.

## 5. Tests and docs

- Unit tests in the CPU's `tests/` project, expected values from the spec.
- The official suite, if `riscv-tests` has one: add its prefix and flags to
  `ExtensionSuites` in `RiscVOfficialTests`.
- A page in the course's `docs/extensions/` and the row in its `docs/support-matrix.md`
  ([riscv-course](https://github.com/RetroCoreLabs/riscv-course)).
- The CPU's `CHANGELOG.md`.
