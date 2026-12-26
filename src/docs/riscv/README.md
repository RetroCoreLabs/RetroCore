# RISC-V documentation

The RISC-V course - the labs, the extension pages and the support matrix - has moved to its
own repository, so it can be public:

- **The course:** <https://retrocorelabs.github.io/riscv-course/>
- **Its repository:** [RetroCoreLabs/riscv-course](https://github.com/RetroCoreLabs/riscv-course)

What stays here are the short developer pages, in [`howto/`](howto/):

- [Add an instruction](howto/add-an-instruction.md)
- [Add an extension](howto/add-an-extension.md)
- [Add a chip](howto/add-a-chip.md)
- [Add a machine variant](howto/add-a-machine-variant.md)

The lab programs and ELF files that RetroCore's own tests run are in
`RetroCore.Machines.RiscV/tests/assets/labs/`. The course carries the same files
in its `labs/` folder; keep the two copies the same. The work items for the course are in the
RISC-V plan, section 10:
[`../architecture/riscv-cpu-and-machines-plan.md`](../architecture/riscv-cpu-and-machines-plan.md).
