# First start

<!--only: riscv32-bare-->
Choose "RISC-V 32 (bare metal)" in the machine list, then load your program in the console:

```
machine.create riscv32-bare
machine.load "program.elf"
machine.run
```
<!--end-->
<!--only: riscv32-rtos, riscv64-xv6, riscv64-nuttx, riscv64-linux, riscv64-linux-screen, riscv64-debian, riscv64-debian-desktop-->
## The files of the system

RetroCore holds no system files. Build them on Windows with WSL, or on Linux, with the
[build scripts](https://github.com/RetroCoreLabs/RetroCore/tree/main/src/eng/scripts/riscv). They go into this folder of the
RetroCore data folder:
<!--end-->
<!--only: riscv32-rtos-->

`Machines/RiscV/freertos`: `RTOSDemo-rv32.axf`. The name for the script is `freertos`.
<!--end-->
<!--only: riscv64-xv6-->

`Machines/RiscV/xv6`: `kernel` and `fs.img`. The name for the script is `xv6`.
<!--end-->
<!--only: riscv64-nuttx-->

`Machines/RiscV/nuttx`: `nuttx`. The name for the script is `nuttx`.
<!--end-->
<!--only: riscv64-linux, riscv64-linux-screen-->

- `Machines/RiscV/opensbi`: `fw_jump-rv64.bin`. The name for the script is `opensbi`.
- `Machines/RiscV/linux`: `Image`. The name for the script is `linux`.
<!--end-->
<!--only: riscv64-debian-->

- `Machines/RiscV/opensbi`: `fw_jump-rv64.bin`. The name for the script is `opensbi`.
- `Machines/RiscV/debian`: `vmlinux`, `initrd.img` and `disk.raw`. The name for the script is `debian`.
<!--end-->
<!--only: riscv64-debian-desktop-->

- `Machines/RiscV/opensbi`: `fw_jump-rv64.bin`. The name for the script is `opensbi`.
- `Machines/RiscV/debian-desktop`: `vmlinux`, `initrd.img` and `disk.raw`. The name for the script is `debian-desktop`;
  build `debian` first.
<!--end-->
<!--only: riscv32-rtos, riscv64-xv6, riscv64-nuttx, riscv64-linux, riscv64-linux-screen, riscv64-debian, riscv64-debian-desktop-->

For example, on Windows:

```
pwsh src/eng/scripts/riscv/build-guests.ps1 -Only linux
```

## Start it

Choose "<!--=name-->RISC-V 64 (Linux)<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start riscv64-linux`<!--/-->.
<!--end-->
<!--only: riscv64-debian-->

`root` is locked in Debian's image. Give it a password with the option `root-password` under "Configure", then log in as
`root`. The disk file is never changed: what you write is gone at the next start.
<!--end-->
<!--only: riscv64-debian-desktop-->

The desktop comes after some minutes, with the user `debian` logged in. Debian writes to its disk file: shut it down before
you close RetroCore.
<!--end-->
