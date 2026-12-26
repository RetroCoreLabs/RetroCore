# riscv-arch-test configuration: retrocore-rv64gc

The configuration the official RISC-V architecture test suite
([riscv-arch-test](https://github.com/riscv/riscv-arch-test), ACT4 framework) is built with for
the RetroCore RISC-V hart: RV64GC with S and U mode, Zicntr, Zihpm, Zba, Zbb, Zbs, Sstc, Sv39,
Svadu and 16 PMP entries, on the virt board's memory map with 64 MiB of RAM.

| File | What it holds |
|---|---|
| `test_config.yaml` | Names the compiler, the Sail reference model and the files below |
| `retrocore-rv64gc.yaml` | The hart's extensions and parameters, in the Unified Database (UDB) format the tests are selected from |
| `sail.json` | The same choices for the Sail reference model, which works out each test's expected results |
| `rvmodel_macros.h` | How a test reaches the board: UART, CLINT, PLIC, the pass/fail exit and the access-fault address |
| `link.ld` | Where a test is linked: RAM at 0x80000000 |

Every value that differs from the files these were made from was read from the CPU code
(`src/CPU/RetroCore.CPU.RiscV`), not assumed.

Build the tests with `src/eng/scripts/riscv/build-guests.ps1 -Only archtest -ArchtestWork <folder>`;
it pins the test suite's commit, the Sail version and the compiler release. Run them with
`RiscVArchTests` in `RetroCore.Machines.RiscV`.

## Where the files come from

They were made from `config/cores/cvw/cvw-rv64gc/` in riscv-arch-test, commit
`1dc6e770546f00b47d9a95ea0c397d7c24a50c1d`. That repository licenses its code under the BSD
3-clause licence or the Apache License 2.0 (its README, "Licensing"); the source files carry
no header saying which. The changes for this hart are RetroCore's.
