# RetroCore.CPU.ND500

The processor of the Norsk Data ND-500 and ND-5000, the 32-bit computers that worked beside an ND-100.

| Part | What it does |
|---|---|
| `CpuND500` | the processor: instructions, segments and capabilities, traps, the loader for domain and segment files |
| `DisAssembler` | listing in ND-500 assembler |
| `Servicer` | the ND-500's side of the messages between the two computers |
| `Sintran` | SINTRAN III monitor calls answered by the emulator, for programs run without an ND-100 |
| `CpuND5000Adapter` | the same place in the machine taken by the ND-5000 that runs its own microcode, `RetroCore.CPU.Microcode.ND5000UC` |

The complete computers are in the package `RetroCore.Machines.ND100`: an ND-100 with ND-500 or ND-5000
processors, and an ND-500 that runs programs alone.

## License

The package code is MIT, see [LICENSE](LICENSE).
