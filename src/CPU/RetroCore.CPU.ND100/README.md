# RetroCore.CPU.ND100

The Norsk Data ND-100 processor family: ND-100, ND-100/CE, ND-100/CX, ND-110, ND-110/CX and ND-120/CX.

| Part | What it does |
|---|---|
| `CpuND100` | the processor: instructions, the 16 interrupt levels, paging, traps |
| `Registers` | the register blocks of the 16 levels, the status and paging registers |
| `OpCom` | the operator's communication of the real machine, used from the console |
| `DisAssembler` | octal listing with ND assembler names |
| `SintranLayer` | a set of SINTRAN III monitor calls answered by the emulator, for programs run without SINTRAN |

The processor works on 16-bit words: an address counts words, not bytes. It is made on a bus. One call
is one instruction, or one step of the operator's communication while the processor is stopped; the
answer is the number of clock ticks to give the rest of the machine:

```csharp
CpuND100 cpu = new CpuND100(bus, CpuND100.CpuType.ND100CX);
int ticks = cpu.ExecuteOne();
```

The complete computer, with its cards and its console, is the package `RetroCore.Machines.ND100`.

## License

The package code is MIT, see [LICENSE](LICENSE).

Parts of this package come from [Open SIMH](https://github.com/open-simh/simh), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
