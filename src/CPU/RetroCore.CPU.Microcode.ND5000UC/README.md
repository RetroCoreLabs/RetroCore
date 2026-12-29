# RetroCore.CPU.Microcode.ND5000UC

Microcode-level ND-5000 (SAMSON) CPU emulator. Executes the **real** ND-5000/5800 128-bit
control-store microcode (the preserved `MICRO-5800-*.DATA` images), the way the hardware
does: SINTRAN loads the control store through the ACCP, STARTMIC starts the sequencer, and
every macro instruction, trap, and mailbox operation runs as genuine microcode.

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
