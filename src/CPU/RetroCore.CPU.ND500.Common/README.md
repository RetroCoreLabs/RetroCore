# RetroCore.CPU.ND500.Common

Classes shared by the two Norsk Data ND-500/5000 CPU emulations in RetroCore.

## What's in here

- `Nd500Mmu`: the ND-500 address translator. It walks the three levels (capability, then
  physical segment table, then page table entry) and implements `IAddressTranslator`. Both the
  functional CPU (`CpuND500`) and the microcode CPU (`CpuND5000UC`) use it.
- `IPhysicalMemory`: the memory the translator reads its tables from.

## License

MIT. See the `LICENSE` file in the repository root.
