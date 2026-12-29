# <!--=name-->RISC-V 64 (Linux)<!--/-->

A computer with a RISC-V processor, with the same memory map as the "virt" board of QEMU.

<!--only: riscv32-bare-->
It starts no system: it is there for your own programs, ELF files for a 32-bit RISC-V processor.
<!--end-->
<!--only: riscv32-rtos-->
It starts the demonstration program of FreeRTOS.
<!--end-->
<!--only: riscv64-xv6-->
It starts xv6, a small Unix made for teaching.
<!--end-->
<!--only: riscv64-nuttx-->
It starts NuttX, a small system for controllers, with its shell.
<!--end-->
<!--only: riscv64-linux-->
It starts Linux with the small BusyBox tools.
<!--end-->
<!--only: riscv64-linux-screen-->
It starts Linux with the small BusyBox tools, and has a screen, a keyboard and a mouse.
<!--end-->
<!--only: riscv64-debian-->
It starts Debian 13.
<!--end-->
<!--only: riscv64-debian-desktop-->
It starts Debian 13 with the XFCE desktop.
<!--end-->

1. [First start](start.md).
2. [Problems](problems.md).

Automatic tests start each system. The steps in this help are not tested by hand.
