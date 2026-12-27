# PRIORITY REQUEST → microword-CPU/oracle lane: unblock the swapper (`A,SPEC,DACR`)

**From:** octobus/context lane. **Priority:** do this BEFORE other oracle-coverage work — it is the
single blocker stopping the real swapper from advancing.

## The blocker
With the DIT/PIA gate now solved (swapper reaches 46 macro instrs), the next throw is a missing
operand/register select in `CpuND5000UC`:

- **`Operand select A,SPEC,DACR not implemented yet`**
- P (Npc) = **0x08000199**, opcode **0xB8 (0o270 = ENTS)**
- `Regs.InstrDt = 0`, `Regs.OcaKind = 3`, `Regs.PrevOcaKind = 2`
- throwing microword `Mpc = 0o4257`

## Reproduce (one test, already green up to the throw)
`dotnet test --filter RealSwapper_Start23B_Diagnostic` — the THROW DUMP prints the above. The DIT PIA
seed (`SeedDomainInfoTablePia`) is already in that test, so it now reaches ENTS at 0x08000199.

## What to do
1. Trace the `A,SPEC,DACR` select for ENTS (0o270) from the raw microword at `Mpc 0o4257` — decode via
   `new Microword(cs.Hi[0o4257], cs.Lo[0o4257])` (NOT the .md; ORCON/MARG render bug). It's an
   A-operand SPEC/DAC read the `OperandRouter` A-side (around the `A,SPEC` group / DAC-register reads)
   currently throws on.
2. Implement it faithfully (no C# special-case). ENTS is the type-less stack-frame op we already
   dataType-0-override in dispatch; DACR is likely a DAC internal-register read used by the ENTS frame
   setup — pin what it reads before modeling.
3. Re-run the swapper diagnostic: it should retire ENTS and advance past 0x08000199. Keep the full
   suite green and the `Sweep_NoRegressionsAgainstBaseline` gate from regressing.

## Context
Full state model: `docs/ND5000-MACHINE-STATE-REFERENCE.md`. Oracle tools + method:
`docs/HANDOFF-MICROCODE-INSTRUCTION-VALIDATION-2026-07-23.md`. Swapper bring-up log: memory
`nd5000-init-datatype-swapper-blocker`.
