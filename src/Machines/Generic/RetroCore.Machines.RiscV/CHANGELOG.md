# Changelog — RetroCore.Machines.RiscV

## Unreleased

- `--jit=true` on a computer that cannot run generated code: the machine runs without it and one line says so. Before,
  the start failed with an error.
- The VirtIO devices read and write RAM over the bus, so the activity window, the trace and data breakpoints see them.
- The machines without a disk of their own (bare metal, FreeRTOS, NuttX, xv6 and the two Linux ones)
  declare the folder `Media/HardDisks` for the disk `vda`, so it is made and the disk picker opens it.
- Configure, Ports, `net`: a TAP card with its name (`tap`) and a TCP link with its computer and port (`tcp`), and
  fields for the ports of `listen`, `hub` and `udp`. A card that does not exist is said in a red line, with the
  commands that make it; the machine starts without a network.
- RISC-V 64 (Linux), RISC-V 64 (Linux, screen), xv6 and NuttX run a 1 GHz core on the 10 MHz
  timer (`RiscV64DebianMachine.CoreCyclesPerTick`, 100 cycles a tick), as the Debian machines
  already did. Before, they declared a 10 MHz core, one instruction per timer tick, and the host
  paces a machine to its declared clock, so in the app they ran at 10 million instructions a
  second whatever the emulator could do. The 32-bit machines stay at 10 MHz.
  `RiscVNuttxTests` gives `sleep 2` three seconds of machine time in slices of a million cycles
  (it gave 100 slices, which were 10 seconds at 10 MHz and are 0.1 s at 1 GHz); the 2.0 to 2.2 s
  check on the sleep is unchanged. Tests: 121/121; the Linux, xv6 and NuttX boot tests and the
  xv6 JIT-on/off gate pass.
- The tests project takes Iced as its own package: `RiscVJitSamplingTests` decodes the generated
  code with it, and the JIT package no longer brings it in.
- `RiscVBootSpeedTests.DesktopBoot_FortyBillionInstructions_SpeedPerBillion_JitThreshold`
  (`[Explicit]`, thresholds 1000, 200, 50, 10): the 40-billion run at a given JIT threshold, which
  also prints the lookup outcomes, what blocks that translate nothing start with, the lost
  counts, why generated code returned, what making blocks cost, and the process CPU time beside
  the wall time. `RiscVJitSamplingTests` (`[Explicit]`): samples the emulator thread's
  instruction pointer every millisecond over the middle of the desktop boot and reports the time
  by generated block (body and exits), host module and .NET method.
- `RiscVBootSpeedTests.DesktopBoot_FortyBillionInstructions_SpeedPerBillion` (`[Explicit]`, JIT
  off and on): the Debian desktop boot for 40 billion instructions with a debugger attached, as
  the app runs it, printing per billion the speed, the share in decoded runs and in generated
  code, the JIT's blocks made, calls, code clears, set evictions, byte mismatches and lookups, and
  why single steps were taken; then the hottest decoded runs. Also
  `DesktopBoot_FirstTwoBillionInstructions_SpeedWithTheDebuggerAttachedAndTheJitOn`.
- `RiscVBootSpeedTests.DesktopBoot_ToTheSerialLoginPrompt_Speed` (`[Explicit]`, JIT off and on,
  with and without a debugger attached): the Debian desktop boot to `localhost login: ` on the
  serial console, timed. Measured 2026-11-01: JIT on 99.1 s (82.2 s with a debugger), off 213.8 s
  (190.6 s), about 18.1 billion instructions.
- `RiscVVirt.DeadlineSteps(device)`: how many single steps `Run` took because a device deadline
  (CLINT, UART, stimecmp, RTC) was due within a cycle.

- `RiscVBootSpeedTests.LinuxBoot_ToTheLoginPrompt_Speed` (`[Explicit]`, JIT off and on): the
  Linux image from reset to its login prompt, timed, with the JIT at its default threshold. First
  measured 2026-11-01, Release, two runs each: 19.8 and 19.5 s with the JIT off, 9.3 and 9.3 s with
  it on (about 2 billion instructions, 1.82 billion of them in generated code).
- Machine option `entropy` (`--entropy=host|<decimal number>`, `host` by default) on every RISC-V
  machine: where the device tree's `rng-seed` and the virtio-rng bytes come from. A number gives
  the same bytes on every run (not secret), so two machines can run the same guest identically.
  Any other value is refused.
- `RiscVVirt.Ram`, a read-only view of the machine's RAM, for tests that compare two machines.
- `RiscVJitLockstepTests` (`[Explicit]`): two machines with the same `entropy` and `rtc-base`, one
  with the JIT off and one on at threshold 1, run in slices of 10,000 instructions; registers, PC,
  privilege and counters are compared after every slice, and every CSR and the whole RAM every
  1,000 slices. Over the xv6 boot (600 million instructions) and the first 2 billion instructions
  of the desktop boot. A self-test proves it reports a changed register and a changed RAM byte.
- `RiscVBlockCoverageTests` gains rules E (integer code only, what J4 translates) and F (plus
  integer loads and stores) and counts which kinds of instruction end the blocks.
- The `jit` option's help text says what it now translates (J5: integer loads and stores too).
- J5 lockstep, JIT on at threshold 1: xv6 boot, 600 million instructions, 429 million of them in
  generated code; first 2 billion desktop-boot instructions, 1.90 billion in generated code; the
  same on both machines after every 10,000 instructions.
- Machine option `jit` (`--jit=true|false`, off by default) on every RISC-V machine, for the JIT
  plan's step J3: switches the hart's `JitEnabled`. Any other value is refused. In J3 the blocks
  run nothing, so the machine behaves the same either way.
- The gates run with the JIT on too, threshold 1 so every decoded run calls generated code:
  `RiscVArchJitTests` (all 918) and `RiscVArchJitQuickTests` (36); `RiscVXv6Tests` and
  `RiscVLinuxTests` run every test twice, as `(False)` and `(True)`; and
  `DesktopBoot_FirstTwoBillionInstructions_SpeedWithTheJitOn` (default threshold). All
  `[Explicit]`, like the gates they copy.
- `RiscVBootSpeedTests` lists the eight hottest decoded runs of the boot with their instructions.
- `RiscVBlockCoverageTests` (`[Explicit]`, 20 million or 2 billion instructions) cuts the desktop
  boot into blocks under four rules a JIT could use and prints how long they are and what ends them.
- The architecture tests run in parallel, one ELF per core, and come in two sets:
  `RiscVArchQuickTests`, the first ELF of each of the 36 extension folders (under a second), for
  after each change, and `RiscVArchTests`, all 918, for before a commit. Both are `[Explicit]`.

## 0.12.0 — decoded runs

- `RiscVVirt.Run` hands the hart its distance to the first device deadline (CLINT, UART, Sstc,
  RTC) and the hart runs up to that many steps from decoded runs (`CpuRiscV.ExecuteBlock`), so
  every deadline still falls after the same instruction as with single steps. `Run(1)` from the
  debugger is still one `ExecuteOne`.
- `RiscVBootSpeedTests` gains a second test with a debugger session attached, as the app runs,
  and prints how often the decoded-run cache was emptied for being full.
- Measured on 31 October 2026, Release: `RiscVBootSpeedTests` 95.4 million instructions per
  second (91.8 with the session); `TheDesktopMachine_DrawsXfce_ThroughTheHost` first full desktop
  frame at 5 m 15 s, was 7 m 6 s, the whole test 10 m 16 s, was 12 m 6 s. xv6 `usertests` 16 m.

## 0.11.0 — riscv64-debian-desktop, riscv64-nuttx, upstream xv6, Sstc timer

- An ELF file dropped on a host window loads and runs: the machines implement
  `IProgramLoadable` with `.elf` as their program file. Before, the drop was refused with
  "This machine doesn't accept .elf files" in the desktop app and the browser alike
  (`RiscVProgramDropTests`).
- `Run` leaves its loop when the debugger stops the CPU, as every machine's `Run` does. It
  used to keep calling the CPU, which did nothing at the breakpoint, until the instruction
  budget ran out.
- RISC-V course labs 0 to 2 (`src/docs/riscv/labs/`), their programs and ELF files
  in `tests/assets/labs/`, `RiscVLabTests` for what each chapter says you will see, and
  `RiscVLabDebuggerTests` for each chapter's debugger steps sent as DAP requests.

- `root-password` option on `riscv64-debian` and `riscv64-debian-desktop`: root is locked in
  Debian's image, so in the app nobody could log in on the console. A password here goes on
  the kernel command line as the systemd credential `passwd.plaintext-password.root`, the same
  way the gates set it. Empty keeps root locked; a change starts the machine over.
- Each operating system checked through the app (`RiscVOsInTheHostTests`, Explicit): the
  host's own picture is saved as a PNG and must not be blank, and a login or command typed as
  in the window gets its answer on that picture. xv6, NuttX and FreeRTOS pass (2026-10-29).

- `snapshot` option on `riscv64-debian-desktop` (`--snapshot=true|false`, a saved option in
  the app, a line in `machine.info`): the disk is mounted as a snapshot, so Linux's writes stay
  in memory and the image file is only read. A host applies options after the start, so a
  changed value mounts the disk the new way and loads the firmware, kernel and initrd again.

- xv6's own `usertests` prints ALL TESTS PASSED on `riscv64-xv6`
  (`RiscVXv6Tests.Xv6_UserTests_AllPass`, 47 m 35 s from a Release build, 2026-10-29). The test
  writes the console to `xv6-usertests-console.txt` every billion instructions so a long run
  can be watched.

- Machine `riscv64-debian-desktop`: the Debian machine with the virtio-gpu screen, keyboard
  and tablet, booting Debian 13 with XFCE from the media root's `RiscV\debian-desktop` folder
  (`build-guests.ps1 -Only debian-desktop`). The disk is the machine's own and is written to;
  a test mounts it as a snapshot. Its gate `RiscVDebianDesktopTests` logs in as root on the
  serial console, waits for `xfdesktop` of the user debian, and checks the screen holds a
  drawn desktop: it passes in 2 h 7 m (2026-10-29). On QEMU 11 the same image needs
  `-global virtio-mmio.force-legacy=false`, because the virtio-gpu and virtio-input drivers
  need version 1 devices; this machine offers only version 2.
- `host-cursor` is now off by default on the desktop machine: the guest draws its own pointer
  through the virtio-gpu cursor, so the host cursor would put a second arrow on the same pixel.
- The tablet scales the host's position by the scanout the guest has set
  (`PointerScreenWidth`, `PointerScreenHeight`), which is the picture the host shows, instead
  of the fixed 1280x800.
- The Debian gate's last check expects `riscv64` followed by CR LF, as the terminal sends it.
- Machine `riscv64-nuttx`: RV64GC on the virt map, booting NuttX 13.1.0 (`rv-virt:nsh64`,
  the board's stock configuration, `build-guests.ps1 -Only nuttx`) from the media root's
  `RiscV\nuttx` folder. Its gate boots to `nsh>`, runs `echo`, `ls` and `uname` with QEMU
  11's output, and checks that `sleep 2` returns after 2 to 2.2 seconds of machine time. It
  takes under a second, so it runs in the plain suite.
- `riscv64-xv6` now runs upstream xv6 (commit `e93dabe`, built with its own
  `-march=rv64gc`): the hart is RV64GC with Sstc, which that xv6 uses for its timer. The 2022
  commit `f5b93ef` never read the UART's IIR, so the UART line stayed high and the PLIC set
  the source pending again at every complete; upstream acknowledges the interrupt. Both xv6
  gates pass (boot, `ls`, `echo`, a file written in the copy only), with QEMU 11's text.
- The run loop and the idle skip also watch the Sstc deadline (`stimecmp`), so an idle hart
  wakes on the supervisor timer exactly as single steps would.
- The device tree names `sstc` in `riscv,isa` and `riscv,isa-extensions` when the hart has it.
- The OS boot gates (Linux, xv6, Debian) are `[Explicit]`; the OpenSBI report test accepts
  the documented medeleg bit 18 difference.
- Machine option `rtc-base`: `host` (the default, the host's clock when the machine starts)
  or a UTC time written `2000-01-01T00:00:00Z`, so a guest sees the same date on every run.
  It is a `[MachineOption]`, so it is a `--rtc-base=` flag, a key in the host's saved machine
  options and a line in `machine.info`. Anything else is refused.
- RAM is 1 byte to 2 GiB (`RiscVVirt.MaxRamBytes`); more is refused. The system bus takes
  32-bit physical addresses and RAM starts at `0x8000_0000`.

## 0.10.0 — riscv64-debian, RTC, entropy, a 1 GHz core

- Machine `riscv64-debian`: RV64GC with S-mode and Zba/Zbb/Zbs, 1 GiB, OpenSBI v1.7 fw_jump,
  and Debian 13's own kernel, initrd and disk from its nocloud cloud image
  (`build-guests.ps1 -Only debian`), in the media root's `RiscV\debian` folder. The disk is
  mounted as a snapshot, so the guest's writes never reach the image.
- `RiscVVirt.SetBootArguments`: the kernel command line and the initrd's place, written into
  the device tree's chosen node (`bootargs`, `linux,initrd-start`, `linux,initrd-end`).
- Goldfish RTC at `0x0010_1000`, PLIC source 11 (`rtc@101000`, `google,goldfish-rtc`), as on
  QEMU virt; it starts from the host's wall time and counts machine time. New
  `RiscVVirt.Rtc`, `RtcBase`, `RtcIrq`.
- virtio-rng in the third virtio-mmio slot (`0x1000_3000`, PLIC source 3). New
  `RiscVVirt.Rng`, `RngSlot`.
- The chosen node carries a 32-byte `rng-seed`, as QEMU's does. Without it the Debian kernel
  waits in late init for entropy.
- A core clock apart from the timebase: `RiscVVirt(xlen, extensions, ram, cyclesPerTick)`.
  1 (all existing machines) runs the core at the 10 MHz timebase; `riscv64-debian` uses 100,
  a 1 GHz core, because systemd's 90-second device waits ran out at 10 MIPS and Debian fell
  into emergency mode. The ratio must divide 100. New `CyclesPerTick` and `CpuHz`.
- An idle hart (WFI, nothing pending and enabled) skips to the cycle before the next CLINT,
  UART or RTC deadline instead of stepping each cycle; a test checks that it ends in the same
  state as single steps, at ratio 1 and 100.
- `RiscVVirtDesktop`: the base for a virt machine with a screen: the virtio-gpu display
  (1280x800) in slot 3, the virtio keyboard in slot 4 and the virtio tablet in slot 5. It is
  an `IGraphicsMachine`, `IInputMachine`, `IPointerInputMachine` and
  `IAbsolutePointerMachine`; option `host-cursor` (`--host-cursor=`). The other machines keep
  those slots empty. `ConfigureFromArgs` is now virtual.
- Tests: the RTC and the rng as Linux sees them on QEMU (driver binding, `/proc/interrupts`,
  the boot lines, the hwrng, the clock), the device tree's rtc node and rng-seed, the slot
  test now expecting device ID 4 in slot 2 (renamed `..._DiskNetAndRngInTheFirstThree_...`),
  and the Debian gate `RiscVDebianTests`.

## 0.9.0 — virtio-net card eth0

- Every virt machine has a virtio-net card in the second virtio-mmio slot (`0x1000_2000`,
  PLIC source 2), MAC 52:54:00:12:34:56, registered with the machine's Ethernet manager.
  New `RiscVVirt.NetSlot` and `RiscVVirt.Net`.
- Machine options `net` (none or pcap) and `net-device` (the host adapter for pcap), as
  command-line flags `--net=` and `--net-device=`; `RiscVVirt` is now an
  `IConfigurableMachine`.
- New test `Linux_Network_PingsTheGateway_AsOnQemu`: `ip link show eth0`, the MAC in
  sysfs, and `ping -c 3 10.0.2.2` against a test gateway give the answers QEMU 11 gives with
  `-netdev user` and the card in the same slot.
- Test `Slots_SitFourKiBApart_DiskInTheFirst_OthersEmpty` renamed to
  `..._NetInTheSecond_OthersEmpty`: slot 1 now answers device ID 1.

## 0.8.0 — riscv64-linux machine: Linux to a BusyBox shell

- Machine `riscv64-linux`: RV64IMAC with S-mode, 256 MiB, OpenSBI v1.7 fw_jump at
  `0x8000_0000` and the Linux Image at `0x8020_0000`, both from the media root.
- `build-guests.ps1 -Only linux`: Buildroot 2026.02.3 (pinned) with
  `scripts/riscv/buildroot/retrocore_riscv64_defconfig`: its own soft-float (lp64) glibc
  toolchain, Linux 6.19.14 from the architecture's defconfig, a BusyBox initramfs built into
  the Image, a getty on ttyS0.
- New gate `RiscVLinuxTests` (plan Phase 4): the boot reaches "retrocore login:"; logged in
  as root, `ls /proc`, 200 fork and exec of `/bin/true`, an 8 MiB `dd` piped into `md5sum`
  and `cat /proc/cpuinfo` give the same answers as QEMU 11 with the same images and device tree.
- README: all four machines, the virtio slots, the device tree and the hart settings.

## 0.7.0 — UART character timeout

- The console UART reads the machine's time (the CLINT's 10 MHz count) with its 3.6864 MHz
  crystal, so a byte that waits in its receive FIFO below the trigger level raises the
  character-timeout interrupt after four character times, as Linux's 8250 driver needs for
  single keystrokes. New `RiscVVirt.UartClockHz`.
- Test: one typed byte under a trigger level of 8 interrupts after 3473 cycles at 115200 baud.

## 0.6.0 — OpenSBI

- `build-guests.ps1 -Only opensbi` builds OpenSBI v1.7 fw_jump for RV64IMAC (generic
  platform) into the media root (`RiscV/opensbi/fw_jump-rv64.bin`).
- `RiscVVirt.LoadImage`: copies a raw image into RAM; as the entry it also points the boot
  ROM there and resets.
- The virt hart now has what QEMU virt's hart has: 16 PMP entries, 16 writable mhpmcounters
  (3-18) and 2 debug triggers.
- New gate `RiscVOpenSbiTests`: OpenSBI's whole start-up report against QEMU 11 with the
  same device tree. Red on the last line only, medeleg bit 18.


## 0.5.0 — device tree

- `DeviceTreeWriter`: builds a flattened devicetree blob (Devicetree Specification v0.4,
  chapter 5), version 17.
- `RiscVVirt` builds its device tree from its own parts: the hart (`riscv,isa`,
  `riscv,isa-base`, `riscv,isa-extensions` from the enabled extensions; `mmu-type` sv39, sv32
  or none), RAM, CLINT, PLIC (the S context only with S-mode), UART, the eight virtio-mmio
  slots and the test device as poweroff and reboot. It is written at the top 2 MiB-aligned
  block of RAM at reset, and the boot ROM now hands its address over in a1.
- Tests: the header and blocks, the content for the RV64 xv6 and RV32 bare machines, reset
  rewrites it; the boot ROM test checks a1 and the magic in RAM.

## 0.4.0 — riscv64-xv6 machine

- Machine `riscv64-xv6`: RV64IMAC with S-mode, 128 MiB, the xv6-riscv kernel from the media
  root (`RiscV/xv6/kernel`) and its file system (`RiscV/xv6/fs.img`) mounted from a copy in
  memory, so the image in the media root never changes. Built by `build-guests.ps1 -Only xv6`
  (pinned commit, one hart, RV64IMAC).
- Gates against QEMU's transcript of the same kernel and image: boot to the shell, `ls`,
  `echo`, a file written and read back that a fresh machine does not see. Red: xv6 loops in
  UART interrupts after its banner.

## 0.3.0 — virtio-mmio slots and the virtio-blk disk

- Eight virtio-mmio slots at 0x10001000, 4 KiB apart, PLIC sources 1 to 8, as on QEMU virt.
  The first holds a virtio-blk disk (storage slot `vda`, `.img` and `.raw`); the rest answer
  with device ID 0. A reset resets every transport.
- VirtIO DMA reaches RAM only; a descriptor or buffer elsewhere is a DMA fault and the device
  sets DEVICE_NEEDS_RESET.
- Tests: slot placement and identity, capacity from a mounted image, a sector read served
  through guest RAM that raises PLIC source 1 on the S context, reset, a DMA fault.

## 0.2.0 — PLIC S-mode context

- PLIC context 1 now drives the CPU's S-mode external line (`CSRFile.SetSupervisorExternalLine`),
  which mip.SEIP ORs with its software bit; a reset drives it again from the PLIC. A hart
  without S ignores it.
- Tests: a source enabled in context 1 sets SEIP and not MEIP, and clears it when it drops;
  on a hart without S the PLIC output changes nothing.

## 0.1.0 — QEMU virt map, console, timer, FreeRTOS

- `RiscVVirt`: one hart, boot ROM, SiFive test device, CLINT, PLIC (53 sources, M and S
  contexts; S has no hart input until S-mode exists), NS16550A console, RAM. Built with
  `MachineBuilder`; `IConsoleHost` with one console, `uart0`.
- Machines `riscv32-bare` and `riscv32-rtos`.
- mtime follows the CPU's cycle count (10 MHz timebase, one instruction per cycle); the run
  loop calls the CLINT only when its deadline is reached. The CPU's `time` CSR reads it.
- ELF loading (`TryLoadFile`, `LoadElf`): segments into RAM, .bss cleared, wrong width
  refused, boot ROM pointed at the entry.
- Power off through the test device halts the machine; reset through it resets.
- Gates: `hello` prints `Hello\n` on RV32 and RV64 and powers off; the FreeRTOS demo prints
  QEMU's transcript with Tx lines 10,000,000 mtime ticks apart (±0.1%); the hosts' catalogue
  scanner lists both machines.
