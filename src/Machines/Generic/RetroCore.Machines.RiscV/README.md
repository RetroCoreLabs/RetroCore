# RetroCore.Machines.RiscV

**First start:** [the machine's help](src/Help/RiscV/about.md). In the program: `machine.help riscv64-linux`.

RISC-V machines for the RetroCore ecosystem on the memory map of QEMU's virt board, so a
program built for `qemu-system-riscv32 -machine virt -bios none` runs here unchanged.

| Machine ID | Hart | RAM | Starts |
|---|---|---|---|
| `riscv32-bare` | RV32IMC + Zicsr, Zifencei, Zicntr, Zihpm | 128 MiB | nothing: load your own ELF |
| `riscv32-rtos` | the same | 128 MiB | the FreeRTOS QEMU virt demo from the media root |
| `riscv64-xv6` | RV64GC + S-mode (Sv39), Zifencei, Zicntr, Sstc | 128 MiB | the xv6-riscv kernel (upstream `e93dabe`), its file system on virtio-blk |
| `riscv64-nuttx` | RV64GC + Zifencei, Zicntr (M-mode only) | 128 MiB | NuttX 13.1.0 (`rv-virt:nsh64`) to its NSH shell |
| `riscv64-linux` | RV64IMAC + S-mode (Sv39), Zifencei, Zicntr, Zihpm | 256 MiB | OpenSBI v1.7 fw_jump, then Linux 6.19 with a BusyBox initramfs |
| `riscv64-linux-screen` | the same as `riscv64-linux` | 256 MiB | the same Linux, with the kernel log drawn on a 1280x800 virtio-gpu screen (`console=tty0 console=ttyS0`; the shell stays on the UART); a virtio keyboard and a virtio tablet in slots 4 and 5 |
| `riscv64-debian` | RV64GC + S-mode (Sv39), Zba, Zbb, Zbs, Zicntr, Zihpm; 1 GHz core | 1 GiB | OpenSBI v1.7 fw_jump, then Debian 13's own kernel, initrd and disk (a snapshot: the image is never written) |
| `riscv64-debian-desktop` | the same as `riscv64-debian` | 1 GiB | OpenSBI v1.7 fw_jump, then Debian 13 with XFCE on its own disk (written to, or only read with `--snapshot=true`), LightDM logging the user debian in; a 1280x800 virtio-gpu screen, a virtio keyboard and a virtio tablet in slots 3 to 5 |

Memory map (QEMU virt): boot ROM `0x0000_1000`, SiFive test device `0x0010_0000`, Goldfish
RTC `0x0010_1000` (PLIC source 11), CLINT `0x0200_0000`, PLIC `0x0C00_0000` (M and S
contexts), NS16550A console `0x1000_0000` (PLIC source 10), eight virtio-mmio slots from
`0x1000_1000` (sources 1 to 8, a virtio-blk disk in the first, a virtio-net card in the
second, a virtio-rng entropy source in the third), RAM at `0x8000_0000`.

The network card is `eth0` to Linux, MAC 52:54:00:12:34:56. With `--net=none` (the default)
it has no wire and what it sends is dropped; `--net=pcap` bridges it to a host adapter
(`--net-device=` picks one) when the host has registered a pcap backend.

The CPU runs one instruction per cycle, and a tick of the 10 MHz timebase is a fixed number
of cycles: 100 on the 64-bit machines (a 1 GHz core; on Debian it also keeps systemd's
90-second device waits from running out), 1 on the 32-bit ones (a 10 MHz core). The host runs
a machine at its core clock, so this is also how fast it runs in the app. mtime counts cycles, so every run has the
same timing. A hart idle in WFI skips straight to the next device deadline, landing where
stepping each cycle would. The RTC starts from the host's wall time. The hart has 16 PMP
entries, 16 writable mhpmcounters and 2 debug triggers, as QEMU virt's does.

The machine builds its own device tree from its parts and writes it at the top 2 MiB-aligned
block of RAM, with a 32-byte `rng-seed` in its chosen node, as QEMU's has. The boot ROM is real RISC-V code: a0 = hart ID, a1 = device tree address,
jump to the entry.

Guest images are built by `src/eng/scripts/riscv/build-guests.ps1` (WSL) into the media root
(`RiscV/freertos/`, `RiscV/xv6/`, `RiscV/nuttx/`, `RiscV/opensbi/`, `RiscV/linux/`, `RiscV/debian/`, `RiscV/debian-desktop/`), never
committed; `hello` (RV32 and RV64) is committed in `tests/assets/`.

An access where nothing is mapped (address 0x100, a gap between devices) is an access fault
of its kind, as on QEMU's virt board: the bus tells the hart that nothing answered.

The hart passes the official RISC-V architecture test suite (riscv-arch-test, ACT4 framework):
918 self-checking tests, built for this hart's configuration and checked against the Sail
reference model. The configuration is in `src/eng/scripts/riscv/arch-test/retrocore-rv64gc/`
(every value read from the CPU code). `build-guests.ps1 -Only archtest -ArchtestWork <folder>`
builds the tests into the media root (`RiscV/riscv-arch-test/`); the work folder needs about
7.5 GB (the test sources with their generated tests 4.1 GB, the compiler 2.6 GB, the build
0.6 GB, measured 2026-10-30). `RiscVArchTests` runs them, by name since it is `[Explicit]`.

## ROMs and firmware

- **Boot ROM** (4 KB at 0x1000): written by this package itself (`RiscVVirt.WriteBootRom`, eight
  words of RISC-V code), so it is in the repository and under the repository's MIT licence. There
  is no file.
- **OpenSBI firmware** (`fw_jump-rv64.bin`, used by `riscv64-linux`, `riscv64-linux-screen`,
  `riscv64-debian` and `riscv64-debian-desktop`): the user supplies it, in the `RiscV/opensbi`
  folder under the RetroCore machines folder; it is not in the repository. Without it those
  machines start without it. The file is built by `src/eng/scripts/riscv/build-guests.sh` (run by
  `build-guests.ps1`) from <https://github.com/riscv-software-src/opensbi>, tag v1.7, with
  `make PLATFORM=generic PLATFORM_RISCV_ISA=rv64imac_zicsr_zifencei PLATFORM_RISCV_ABI=lp64 FW_JUMP=y`
  and GCC 13.2.0; a `MANIFEST.txt` beside the file records the build. The copy built on 2026-10-28:
  273,008 bytes, MD5 `46f0935378c4f41f3af6c80b7b7f8e0c`, SHA-1
  `26053590d9a0f65ef06a06e85970a697d83eefa1` (another build may differ). Licence: BSD 2-clause
  (OpenSBI's `COPYING.BSD`).

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.RiscV.html) for the full surface area exposed by this NuGet package.

## Screenshots

What the RetroCore app shows once each system has booted. The pictures in
[`screenshots/`](https://github.com/RetroCoreLabs/RetroCore/tree/main/src/Machines/Generic/RetroCore.Machines.RiscV/screenshots) are written by `RiscVOsInTheHostTests` in
`RetroCore.Desktop.Tests` each time it runs: the test starts the machine in the app,
types into the window as a person would, and saves the app's own picture only after it has
checked that the picture is not blank.

| xv6 after `ls` | NuttX after `uname -a` | FreeRTOS demo |
|---|---|---|
| ![xv6](screenshots/riscv64-xv6-2-ls.png) | ![NuttX](screenshots/riscv64-nuttx-2-uname.png) | ![FreeRTOS](screenshots/riscv32-rtos-1-output.png) |

| Linux and BusyBox: root logged in, `uname -m` | Debian 13: root logged in, `uname -m` |
|---|---|
| ![Linux](screenshots/riscv64-linux-2-uname.png) | ![Debian](screenshots/riscv64-debian-2-uname.png) |

Linux on `riscv64-linux-screen`: the kernel's virtio-gpu driver has taken the screen and its
frame buffer console has drawn the boot log, up to starting `/init`. The test
(`LinuxScreen_DrawsTheKernelLog_OnTheVirtioGpuScreen`) took about 13 minutes, against about
40 for the desktop below at the time, so it is the quick check that a guest's screen reaches the app.

![Linux kernel log on the virtio-gpu screen](screenshots/riscv64-linux-screen-1-kernel-log.png)

Debian 13 with XFCE (`riscv64-debian-desktop`), drawn on the machine's virtio-gpu screen
after LightDM has logged the user debian in. The test (`TheDesktopMachine_DrawsXfce_ThroughTheHost`
in the same project) took 29 to 36 minutes in Release builds on 30 October 2026, 21 minutes
the same day after the hart was made faster, and 12 minutes after two fixes in the app's host
(the first full desktop frame at 7 minutes; the test then lets XFCE draw for five more), and
10 minutes on 31 October 2026 once the hart ran decoded runs of instructions (first frame at
5 minutes 15 seconds). The image has
`librsvg2-common`, the SVG loader XFCE needs for its built-in wallpaper. The pointer is the
guest's own, drawn by virtio-gpu over the screen with its alpha.

![Debian 13 with XFCE](screenshots/riscv64-debian-desktop.png)

## Installation

```bash
dotnet add package RetroCore.Machines.RiscV
```

## License

MIT License — see [LICENSE](LICENSE).

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `RetroCoreTestReports\RiscV\Reports\<test name>.md` in the computer's temporary folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Screenshots\` beside `Reports\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
