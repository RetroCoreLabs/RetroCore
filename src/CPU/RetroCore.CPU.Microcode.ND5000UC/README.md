# RetroCore.CPU.Microcode.ND5000UC

Microcode-level ND-5000 (SAMSON) CPU emulator. Executes the **real** ND-5000/5800 128-bit
control-store microcode (the preserved `MICRO-5800-*.DATA` images), the way the hardware
does: SINTRAN loads the control store through the ACCP, STARTMIC starts the sequencer, and
every macro instruction, trap, and mailbox operation runs as genuine microcode.

## Current state (2026-07-20)

- **79/79 NUnit tests green** against the real B30 image.
- **Cold boot works**: from CS 000000 (SAMSON vector) through the full INIT_SAMSON
  startup (SRF wipe, status/cache/TSB clears, math constants, MMS base registers,
  ACCP interrogation, CPUPAR report) to the IDLE mailbox loop.
- **Mailbox lifecycle works**: 3START launch, macro execution, trap-shaped stop with
  doorbell answer — all by the real microcode.
- **Instruction families validated**: loads/stores (`:=`, `=:`), MOVE, ADD/SUB (+
  two-operand ADD2/SUB2), MUL (via the AAP IMUL path), AND/OR/XOR, NEG/INV/CLR,
  INCR/DECR/STZ, TEST/COMP, IF-branches (signed + equality), GO in all widths.
- **ACCP is a packaged component** (`src\Accp\AccpController`) with the boot-verified
  command protocol and SOMB/EOMB frame assembly.
- Open deep-dives: divide-step calibration (Q,Q*DIV), the MmsUnit translation walk,
  the two-byte (0xFC/0xFE) opcode pages, octobus transport integration (P4b).

**Start here:** `docs\ND5000-MICROCODE-CPU-COMPREHENSIVE-2026-07-19.md` — the complete
documentation: architecture, the flattened tick model, every calibrated hardware
discovery with evidence grades, the discovery catalog, test inventory, build history,
and all open items.

**Microcode architecture:** `docs\MICROCODE-ARCHITECTURE.md` — the control-store section map,
the CPU internal units the microword drives, macro dispatch, boot, traps, the ACCP seam,
why there is no interrupt system, and a *measured* implementation-status matrix
(what is validated, what is faked, what throws).

Boot analysis: `docs\BOOT-STARTUP.md` — what the real microcode does from control-store
address 0 (SAMSON reset vector) to the IDLE mailbox loop, validated by `tests\BootTests.cs`.

MMU/register cross-check vs the nd500x C emulator: `docs\MMU-REGISTER-CROSSCHECK.md` —
register coverage table, MMS-latch-to-MMU mapping, and the translation-walk gap list.

Feasibility assessment and phase plan (P0–P7):
`E:\Dev\Ronny\ND5000UC\docs\ND5000-MICROCODE-CPU-FEASIBILITY-2026-07-19.md`

## Layout

| Path | Purpose |
|---|---|
| `src` | The CPU core (control store, microword decode, sequencer, ALU, register files, MMS, access module) |
| `src\Generated` | Auto-generated field/mnemonic tables (`MicroFields.g.cs`, `MicroMnemonics.g.cs`) |
| `src\Accp` | The packaged ACCP behavioral component (`AccpController`): command/reply protocol, SOMB/EOMB frame assembly, doorbell delivery — transport-agnostic (octobus integration at P4b) |
| `stub` | Small stub octobus/ACCP controller for observing and driving the CPU without the OctobusFabric (dev-only, never packaged) |
| `tests` | NUnit suite; validates against the real images in `tests\MC` |
| `tests\MC` | `MICRO-5800-A30/B30.DATA` control-store images + `.LABE` symbol files (copied from the ND5000UC corpus) |
| `tools\ND5000FieldGen` | Code generator: `tools\microcode-5000-def.json` → `src\Generated\*.g.cs` |
| `docs` | Big hardware documentation (linked from `<remarks>` blocks, per house rules) — see `docs\TICK-MODEL.md` |

## Single source of truth

The microword field layout is **generated** from `tools\microcode-5000-def.json` — the
same definition the ND110Compile `ND5000Tokens.cs` assembler tables are generated from,
so the assembler and this emulator can never drift apart. Regenerate after editing the
JSON (from this package folder):

```
dotnet run --project tools\ND5000FieldGen -- tools\microcode-5000-def.json src\Generated
```

The generator enforces that the field partition covers all 128 bits exactly once, and the
test suite proves decode→re-encode reproduces every word of the real A30/B30 images
bit-exactly (all 32,768 words).

## Building and testing

```
dotnet build RetroCore.CPU.Microcode.ND5000UC.sln
dotnet test  RetroCore.CPU.Microcode.ND5000UC.sln
```

## Primary references

- `ND-05.022.1 EN ND-5000 Microprogram Guide` — microword format, registers, sequencer
- `ND-05.020.01 EN ND-5000 Hardware Description` — pipeline, trap system, ACCP, octobus
- `MICROCODE-FIELDS.md` (ND5000UC repo) — decoded field semantics
- `MAILBOX-MICROCODE-PSEUDOCODE.md` (ND5000UC repo) — decoded mailbox/trap/MON paths
