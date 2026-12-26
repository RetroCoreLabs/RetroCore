# TODO — RetroCore.Machines.RiscV

```status
package: RetroCore.Machines.RiscV
phase: RISC-V plan Phase 6 in progress (Debian + XFCE desktop boots and draws; login method and host check open); Phases 2, 3 and 5 gates pass (NuttX, xv6 with usertests, Debian to a root shell and uname)
boots: Debian 13 with XFCE to the desktop, LightDM logs debian in (riscv64-debian-desktop); stock Debian 13 riscv64 to "localhost login:" and a root shell (riscv64-debian, 1 GHz core); Linux 6.19 to a BusyBox root shell (riscv64-linux), and with its kernel log on the virtio-gpu screen (riscv64-linux-screen); upstream xv6 to its shell, ls, file writes and usertests ALL TESTS PASSED as on QEMU (riscv64-xv6); NuttX 13.1.0 to NSH, commands and an on-time sleep (riscv64-nuttx); FreeRTOS demo (riscv32-rtos)
tests: 110 passed in a plain run (watched 2026-10-30; the lab chapters 0 to 10 included, chapter 9 needs the OpenSBI and Linux images); riscv-arch-test 918/918 pass (RiscVArchTests, [Explicit], 2026-10-30); the OS boot gates are [Explicit] and run by name: xv6 2/2 pass (4 min) and usertests passes (48 min from a Release build), Linux 5/5 pass (46 min), Debian passes (1 h 49 m, Debug build), Debian desktop passes (2 h 7 m); the gates need the media-root images
blocker: none; the RISC-V machines start, configure and take the mouse in the Avalonia app (RiscVMachinesInTheHostTests); next is the Debian login method and the XFCE picture check in the app
```

**Plan:** [riscv-cpu-and-machines-plan.md](../docs/architecture/riscv-cpu-and-machines-plan.md)
holds the outstanding work for this package (Phases 2 to 6). This file only carries the
status fence.

**History:** the first briefing, kept for reference:
[`rv32i-machine-port-briefing.md`](../docs/architecture/rv32i-machine-port-briefing.md).
