# RetroCore.CPU.PIC16C5x

Cycle-faithful PIC16C5x-family (12-bit core) microcontroller CPU for the RetroCoreLabs
Emulation ecosystem. Primary variant: the GI **PIC1654S** (Apple 342S0440-B ADB
transceiver). The same model-parameterized core also covers PIC16C54/55/56/57/58 and
GI PIC1650/1655.

Inherits from `CPU.Base` (typed Registers / Instructionset / Disassembler fields — no
casts, no generics) with attachable debugger, tracer, disassembler, and the
machine-adaptive perf harness. Modelled on the reference PIC16C5x core.

See the repository README for the variant table, the I/O-port hook API, and the
faithfulness notes (notably: the PIC1654S clock divider is ÷8, and the GI parts
decode `OPTION`/`SLEEP`/`CLRWDT`/`TRIS` as `NOP`).
