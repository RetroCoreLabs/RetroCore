//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RetroCore.Abstractions.Machines;
using RetroIO.Network.Ethernet;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.NationalSemi;
using RetroCore.Chips.RiscV;
using RetroCore.Chips.VirtIO;
using RetroCore.Common.Format;
using RetroCore.CPU.Base;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Network;
using RetroCore.SystemBus;

namespace RetroCore.Machines.RiscV
{
    /// <summary>
    /// A one-hart RISC-V machine on the memory map of QEMU's virt board. Each scenario (bare
    /// metal, RTOS, and later xv6 and Linux) is a small subclass with its own machine entry.
    /// </summary>
    /// <remarks>
    /// Addresses, interrupt numbers and clocks come from the device tree QEMU's virt board
    /// prints (qemu-system-riscv32 -machine virt,dumpdtb), so a program built for QEMU runs here
    /// unchanged:
    ///  - 0x0000_1000: boot ROM, 4 KiB.
    ///  - 0x0010_0000: SiFive test device (power off 0x5555, reset 0x7777).
    ///  - 0x0010_1000: Goldfish RTC, PLIC source 11; it starts at the host's time when the
    ///    machine is built, or at the time the rtc-base option names, and then runs on the
    ///    CPU's clock.
    ///  - 0x0200_0000: CLINT; mtime runs at the 10 MHz timebase.
    ///  - 0x0C00_0000: PLIC, 53 sources, context 0 = M-mode (MEIP), context 1 = S-mode (SEIP).
    ///  - 0x1000_0000: NS16550A console UART, PLIC source 10.
    ///  - 0x1000_1000 to 0x1000_8000: eight virtio-mmio slots, 4 KiB apart, PLIC sources 1 to 8.
    ///    The first holds the virtio-blk disk (storage slot "vda"), the second the virtio-net
    ///    card "eth0" (MAC 52:54:00:12:34:56, the host network chosen with the net option), the
    ///    third the virtio-rng entropy source; the others are empty.
    ///  - 0x8000_0000: RAM.
    /// <para>
    /// VirtIO devices reach RAM only: a descriptor or buffer anywhere else is a DMA fault, and
    /// the device then needs a reset.
    /// </para>
    /// <para>
    /// The CPU retires one instruction per cycle, and a timebase tick is
    /// <see cref="CyclesPerTick"/> cycles: 1 runs the core at <see cref="ClockHz"/>, 100 at
    /// 1 GHz on the same 10 MHz timer, as real RV64GC boards pair a fast core with a slow
    /// timebase. mtime counts executed cycles (and cycles spent waiting in WFI) divided by that
    /// ratio, so time is the same on every run, whatever the host does.
    /// </para>
    /// <para>
    /// A hart waiting in WFI with nothing to wake it skips straight to the cycle before the
    /// next device deadline (CLINT, UART, RTC), which is what stepping one idle cycle at a time
    /// reaches, only faster.
    /// </para>
    /// <para>
    /// The boot ROM is what QEMU's -bios none boot does: it puts the hart ID in a0, the device
    /// tree address in a1 and jumps to the program's entry point. It is real RISC-V code run by
    /// the CPU.
    /// </para>
    /// <para>
    /// The device tree is built from the machine's own parts, so it lists exactly what is there:
    /// the hart with its ISA string, RAM, CLINT, PLIC, UART, the eight virtio-mmio slots and the
    /// test device as poweroff and reboot. It is written into the top 2 MiB-aligned block of RAM
    /// at every reset; a program that does not read it may overwrite it.
    /// </para>
    /// </remarks>
    [MachineOption(Tab = MachineOptionTab.Ports, Name = HostNetworkOptions.Net, Default = "none",
        Values = HostNetworkOptions.NetValues,
        ValueLabels = HostNetworkOptions.NetValueLabels,
        ValueDescriptions = HostNetworkOptions.NetValueDescriptions,
        ValueParameters = HostNetworkOptions.NetValueParameters,
        RequiresReset = false,
        Description = "Host networking for the virtio-net card eth0: none = no wire (transmits dropped); pcap = bridge a real host adapter (needs a pcap driver; pick the adapter with net-device)."
            + HostNetworkOptions.PcapHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = HostNetworkOptions.NetDevice, Default = "",
        RequiresReset = false,
        DynamicValues = "ethernet-adapters",
        Description = "When net=pcap, the host adapter to bind to; empty binds the first available adapter.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForward, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PortForwards, RequiresReset = false,
        ValueCheck = typeof(RetroCore.Machines.Base.Network.PortForwardRuleCheck),
        Description = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForwardHelp)]
    [MachineOption(Name = RtcBaseOption, Default = "host",
        Description = "The time the RTC starts at: host = the host's clock when the machine starts; or a UTC time written 2000-01-01T00:00:00Z, for the same date on every run. The clock then runs on the CPU's cycles.")]
    [MachineOption(Name = EntropyOption, Default = "host",
        Description = "Where the random bytes come from (the device tree's rng-seed and the virtio-rng device): host = the host's cryptographic generator; or a decimal number, for the same bytes on every run (not secret; for repeatable runs and tests).")]
    [MachineOption(Name = JitOption, Kind = MachineOptionKind.Bool, Default = "false",
        Description = "Run the CPU's code through generated x86-64 code (x86-64 Windows and Linux only). Being built: for now it translates integer code, multiply and divide, branches, jumps, integer loads and stores and the atomics; the machine runs the same as with it off, about twice as fast.")]
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "uart0", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What the serial port (the UART) is connected to: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--uart0=shared\".")]
    public abstract class RiscVVirt : MachineBase, IConsoleHost, IConfigurableMachine, IProgramLoadable, RetroCore.Abstractions.Machines.IGuestPowerOff
    {
        /// <summary>
        /// Boot ROM base; the hart starts here after reset.
        /// </summary>
        public const uint BootRomBase = 0x0000_1000;

        /// <summary>
        /// SiFive test device base.
        /// </summary>
        public const uint TestBase = 0x0010_0000;

        /// <summary>
        /// CLINT base.
        /// </summary>
        public const uint ClintBase = 0x0200_0000;

        /// <summary>
        /// PLIC base.
        /// </summary>
        public const uint PlicBase = 0x0C00_0000;

        /// <summary>
        /// Console UART base.
        /// </summary>
        public const uint UartBase = 0x1000_0000;

        /// <summary>
        /// RAM base.
        /// </summary>
        public const uint RamBase = 0x8000_0000;

        /// <summary>
        /// Most RAM a machine can have: 2 GiB, up to the top of the 32-bit physical space.
        /// </summary>
        /// <remarks>
        /// QEMU virt places RAM from 2 GiB upward with no such limit, but the system bus here
        /// carries 32-bit physical addresses (Nuget/BUGS.md), so RAM past 4 GiB cannot exist yet.
        /// </remarks>
        public const uint MaxRamBytes = 0x8000_0000;

        /// <summary>
        /// The timebase and CPU clock: 10 MHz (timebase-frequency in the virt device tree).
        /// </summary>
        public const double ClockHz = 10_000_000;

        /// <summary>
        /// PLIC source of the console UART.
        /// </summary>
        public const int UartIrq = 10;

        /// <summary>
        /// The console UART's input clock: 3.6864 MHz (clock-frequency of the serial node).
        /// </summary>
        public const uint UartClockHz = 3_686_400;

        /// <summary>
        /// Number of PLIC sources (riscv,ndev in the virt device tree).
        /// </summary>
        public const int PlicSources = 53;

        /// <summary>
        /// Base of the first virtio-mmio slot.
        /// </summary>
        public const uint VirtioBase = 0x1000_1000;

        /// <summary>
        /// Number of virtio-mmio slots (QEMU virt has eight).
        /// </summary>
        public const int VirtioSlots = 8;

        /// <summary>
        /// PLIC source of the first virtio-mmio slot; slot n uses this plus n.
        /// </summary>
        public const int VirtioIrq = 1;

        /// <summary>
        /// What the hard disk folder of the machines without a disk of their own is for. The two Debian
        /// machines declare the folder of their own disk instead.
        /// </summary>
        internal const string HardDiskFolderDescription = "Hard disk images for the virtio-blk disk vda (.img, .raw)";

        /// <summary>
        /// Storage slot and controller ID of the virtio-blk disk in the first virtio-mmio slot.
        /// </summary>
        public const string DiskSlot = "vda";

        /// <summary>
        /// The virtio-mmio slot that holds the virtio-net card.
        /// </summary>
        public const int NetSlot = 1;

        /// <summary>
        /// The virtio-mmio slot that holds the virtio-rng entropy source.
        /// </summary>
        public const int RngSlot = 2;

        /// <summary>
        /// The virtio-mmio slot that holds the virtio-gpu display, on a machine built with the
        /// desktop devices.
        /// </summary>
        public const int GpuSlot = 3;

        /// <summary>
        /// The virtio-mmio slot that holds the virtio keyboard, on a machine built with the
        /// desktop devices.
        /// </summary>
        public const int KeyboardSlot = 4;

        /// <summary>
        /// The virtio-mmio slot that holds the virtio tablet, on a machine built with the desktop
        /// devices.
        /// </summary>
        public const int TabletSlot = 5;

        /// <summary>
        /// Width of the virtio-gpu scanout in pixels.
        /// </summary>
        public const int ScreenWidth = 1280;

        /// <summary>
        /// Height of the virtio-gpu scanout in pixels.
        /// </summary>
        public const int ScreenHeight = 800;

        /// <summary>
        /// Goldfish RTC base (rtc@101000 in the virt device tree).
        /// </summary>
        public const uint RtcBase = 0x0010_1000;

        /// <summary>
        /// PLIC source of the Goldfish RTC.
        /// </summary>
        public const int RtcIrq = 11;

        /// <summary>
        /// Name of the machine option that sets the time the RTC starts at.
        /// </summary>
        public const string RtcBaseOption = "rtc-base";

        /// <summary>
        /// Name of the machine option that switches the CPU's JIT on (<c>--jit=true|false</c>).
        /// </summary>
        public const string JitOption = "jit";

        /// <summary>
        /// Name of the machine option that sets where the random bytes come from
        /// (<c>--entropy=host</c> or <c>--entropy=12345</c>).
        /// </summary>
        public const string EntropyOption = "entropy";

        /// <summary>
        /// The form a fixed <c>rtc-base</c> time is written in: a UTC date and time, seconds
        /// included, ending in Z.
        /// </summary>
        public const string RtcBaseFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

        /// <summary>
        /// Length of the chosen node's rng-seed, 32 bytes as in QEMU's virt tree.
        /// </summary>
        public const int RngSeedBytes = 32;

        // Nanoseconds per tick of the 10 MHz timebase.
        private const ulong NanosecondsPerTick = 100;

        private const uint BootRomSize = 0x1000;
        private const uint UartSize = 0x100;

        // What a host may drop on the window or offer in its file picker: an ELF program.
        private static readonly string[] s_programExtensions = { ".elf" };

        private readonly ulong _cyclesPerTick;
        private readonly ulong _maxTicks;
        private readonly ulong _nsPerCycle;
        private readonly CpuRiscV _cpu;
        private readonly byte[] _ram;
        private readonly byte[] _bootRom;
        private readonly Clint _clint;
        private readonly Plic _plic;
        private readonly Ns16550 _uart;
        private readonly SiFiveTest _test;
        private readonly VirtioMmio[] _virtio;
        private readonly VirtioBlk _disk;
        private readonly VirtioNet _net;
        private readonly VirtioRng _rng;
        private readonly GoldfishRtc _rtc;
        private readonly MachineEntropy _entropy;
        private readonly VirtioGpu? _gpu;
        private readonly VirtioInput? _keyboard;
        private readonly VirtioInput? _tablet;
        private readonly MachineConsole _console;
        private readonly IMachineConsole[] _consoles;

        // The serial port's connection setting (--uart0=terminal|shared).
        private readonly RetroCore.Machines.Base.Console.TerminalPortConnections _portConnections;
        private byte[] _deviceTree = Array.Empty<byte>();
        private uint _deviceTreeAddress;
        private ulong _entry = RamBase;
        private string _bootArgs = string.Empty;
        private ulong _initrdStart;
        private ulong _initrdEnd;
        private bool _poweredOff;
        private readonly long[] _deadlineSteps = new long[4];
        private SiFiveTestRequest _finish;
        private ushort _exitCode;

        /// <summary>
        /// Builds the machine.
        /// </summary>
        /// <param name="xlen">
        /// Register width.
        /// </param>
        /// <param name="extensions">
        /// The hart's extensions.
        /// </param>
        /// <param name="ramBytes">
        /// RAM size in bytes.
        /// </param>
        protected RiscVVirt(Xlen xlen, IsaExtensions extensions, uint ramBytes)
            : this(xlen, extensions, ramBytes, 1)
        {
        }

        /// <summary>
        /// Builds the machine with a core clock faster than the timebase.
        /// </summary>
        /// <param name="xlen">
        /// Register width.
        /// </param>
        /// <param name="extensions">
        /// The hart's extensions.
        /// </param>
        /// <param name="ramBytes">
        /// RAM size in bytes.
        /// </param>
        /// <param name="cyclesPerTick">
        /// CPU cycles per timebase tick: 1 runs the core at the 10 MHz timebase, 100 at 1 GHz.
        /// It must divide 100, so a cycle is a whole number of nanoseconds for the RTC.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="cyclesPerTick"/> is not a divisor of 100.
        /// </exception>
        protected RiscVVirt(Xlen xlen, IsaExtensions extensions, uint ramBytes, int cyclesPerTick)
            : this(xlen, extensions, ramBytes, cyclesPerTick, false)
        {
        }

        /// <summary>
        /// Builds the machine, with or without the desktop devices.
        /// </summary>
        /// <param name="xlen">
        /// Register width.
        /// </param>
        /// <param name="extensions">
        /// The hart's extensions.
        /// </param>
        /// <param name="ramBytes">
        /// RAM size in bytes.
        /// </param>
        /// <param name="cyclesPerTick">
        /// CPU cycles per timebase tick; it must divide 100.
        /// </param>
        /// <param name="desktop">
        /// True to fill slots <see cref="GpuSlot"/>, <see cref="KeyboardSlot"/> and
        /// <see cref="TabletSlot"/> with a virtio-gpu display, a virtio keyboard and a virtio
        /// tablet; false leaves them empty.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="cyclesPerTick"/> is not a divisor of 100, or
        /// <paramref name="ramBytes"/> is 0 or more than <see cref="MaxRamBytes"/>.
        /// </exception>
        protected RiscVVirt(Xlen xlen, IsaExtensions extensions, uint ramBytes, int cyclesPerTick, bool desktop)
            : this(Build(xlen, extensions, CheckRamBytes(ramBytes), CheckCyclesPerTick(cyclesPerTick), desktop))
        {
        }

        private RiscVVirt(Parts parts)
            : base(parts.Bus, parts.Cpu)
        {
            _cyclesPerTick = parts.Clock.CyclesPerTick;
            _maxTicks = ulong.MaxValue / _cyclesPerTick;
            _nsPerCycle = NanosecondsPerTick / _cyclesPerTick;
            _cpu = parts.Cpu;
            _ram = parts.Ram;
            _bootRom = parts.BootRom;
            _clint = parts.Clint;
            _plic = parts.Plic;
            _uart = parts.Uart;
            _test = parts.Test;
            _virtio = parts.Virtio;
            _disk = parts.Disk;
            _net = parts.Net;
            _rng = parts.Rng;
            _rtc = parts.Rtc;
            _entropy = parts.Entropy;
            _gpu = parts.Gpu;
            _keyboard = parts.Keyboard;
            _tablet = parts.Tablet;
            parts.Clock.Cpu = _cpu;
            PlaceDeviceTree();
            WriteBootRom(_bootRom, _cpu.Xlen);

            _console = new MachineConsole("uart0", ConsoleKind.Serial);
            _consoles = new IMachineConsole[] { _console };
            _portConnections = new RetroCore.Machines.Base.Console.TerminalPortConnections(CharacterDevices, "uart0");

            _uart.OnTransmit += _console.EmitByteToHost;
            _uart.OnInterruptChanged += asserted => _plic.SetLine(UartIrq, asserted);
            _clint.OnTimerInterrupt += (hart, asserted) => SetCpuLine(CSRFile.MIP_MTIP, asserted);
            _clint.OnSoftwareInterrupt += (hart, asserted) => SetCpuLine(CSRFile.MIP_MSIP, asserted);
            // Context 0 is the M-mode external line (MEIP); context 1 the S-mode one, which
            // mip.SEIP ORs with its software bit. A hart without S ignores context 1.
            _plic.OnInterruptChanged += (context, asserted) =>
            {
                if (context == 0) SetCpuLine(CSRFile.MIP_MEIP, asserted);
                else _cpu.State.Csrs.SetSupervisorExternalLine(asserted);
            };
            _test.OnRequest += OnTestRequest;
            _rtc.OnInterruptChanged += asserted => _plic.SetLine(RtcIrq, asserted);
            for (int i = 0; i < _virtio.Length; i++)
            {
                int source = VirtioIrq + i;
                _virtio[i].OnInterruptChanged += asserted => _plic.SetLine(source, asserted);
            }

            // The network card joins the Ethernet manager, which owns the host side. A frame from
            // the wire has the transport walk the receive queue for a buffer to put it in.
            Ethernet.Register(_net);
            _net.OnQueueWaiting += queue => _virtio[NetSlot].ServeQueue(queue);

            // An input event waits for an eventq buffer; the transport walks the queue for one.
            if (_keyboard != null) _keyboard.OnQueueWaiting += queue => _virtio[KeyboardSlot].ServeQueue(queue);
            if (_tablet != null) _tablet.OnQueueWaiting += queue => _virtio[TabletSlot].ServeQueue(queue);

            // The disk pulls its sectors from the storage manager, which owns the image.
            AddController(DiskSlot, _disk);
            Storage.RegisterSlot(
                new StorageSlotDescriptor(DiskSlot, MachineMediaType.HardDisks, 1,
                    "virtio-blk disk", new[] { ".img", ".raw" }, _disk),
                mountHandler: (unit, stream, name, readOnly) => unit == 0 && StorageManager.MountFromData(DiskSlot, 0, name, ReadAll(stream), readOnly),
                mountFileHandler: (unit, path, readOnly) => unit == 0 && StorageManager.Mount(DiskSlot, 0, path, readOnly),
                unmountHandler: unit => unit == 0 && StorageManager.Unmount(DiskSlot, 0),
                isMountedHandler: unit => unit == 0 && StorageManager.IsMounted(DiskSlot, 0));

            Reset();
        }

        /// <summary>
        /// The CPU.
        /// </summary>
        public CpuRiscV RiscVCpu => _cpu;

        /// <summary>
        /// CPU cycles per timebase tick.
        /// </summary>
        public int CyclesPerTick => (int)_cyclesPerTick;

        /// <summary>
        /// The core clock: <see cref="ClockHz"/> times <see cref="CyclesPerTick"/>.
        /// </summary>
        public double CpuHz => ClockHz * _cyclesPerTick;

        /// <summary>
        /// The console UART.
        /// </summary>
        public Ns16550 Uart => _uart;

        /// <summary>
        /// The CLINT.
        /// </summary>
        public Clint Clint => _clint;

        /// <summary>
        /// The PLIC.
        /// </summary>
        public Plic Plic => _plic;

        /// <summary>
        /// The virtio-blk disk in the first virtio-mmio slot.
        /// </summary>
        public VirtioBlk Disk => _disk;

        /// <summary>
        /// The virtio-net card in slot <see cref="NetSlot"/>.
        /// </summary>
        public VirtioNet Net => _net;

        /// <summary>
        /// The virtio-rng entropy source in slot <see cref="RngSlot"/>.
        /// </summary>
        public VirtioRng Rng => _rng;

        /// <summary>
        /// The Goldfish RTC.
        /// </summary>
        public GoldfishRtc Rtc => _rtc;

        /// <summary>
        /// The virtio-gpu display in slot <see cref="GpuSlot"/>, or null without the desktop
        /// devices.
        /// </summary>
        public VirtioGpu? Gpu => _gpu;

        /// <summary>
        /// The virtio keyboard in slot <see cref="KeyboardSlot"/>, or null without the desktop
        /// devices.
        /// </summary>
        public VirtioInput? Keyboard => _keyboard;

        /// <summary>
        /// The virtio tablet in slot <see cref="TabletSlot"/>, or null without the desktop
        /// devices.
        /// </summary>
        public VirtioInput? Tablet => _tablet;

        /// <summary>
        /// The virtio-mmio transport of a slot.
        /// </summary>
        /// <param name="slot">
        /// Slot number, 0 to <see cref="VirtioSlots"/> minus one.
        /// </param>
        /// <returns>
        /// The transport.
        /// </returns>
        public VirtioMmio VirtioSlot(int slot) => _virtio[slot];

        /// <summary>
        /// The flattened device tree the boot ROM hands over in a1.
        /// </summary>
        public ReadOnlySpan<byte> DeviceTree => _deviceTree;

        /// <summary>
        /// The whole of RAM, from <see cref="RamBase"/> up, read-only: for comparing two machines
        /// that ran the same guest (the JIT's lockstep test).
        /// </summary>
        public ReadOnlySpan<byte> Ram => _ram;

        /// <summary>
        /// Where in RAM the device tree is written at reset.
        /// </summary>
        public uint DeviceTreeAddress => _deviceTreeAddress;

        /// <summary>
        /// True once software has powered the machine off through the test device.
        /// </summary>
        public bool PoweredOff => _poweredOff;

        /// <inheritdoc/>
        /// <remarks>Raised by the test device's pass or fail write (poweroff); a reset write
        /// resets the machine instead and raises nothing.</remarks>
        public event RetroCore.Abstractions.Machines.GuestPoweredOffHandler? OnGuestPoweredOff;

        /// <inheritdoc/>
        /// <remarks>The same flag as <see cref="PoweredOff"/>, the machine's own since before the
        /// shared signal existed.</remarks>
        public bool GuestPoweredOff => _poweredOff;

        /// <summary>
        /// How many single steps <see cref="Run"/> took because a device deadline was due within a
        /// cycle, counted on the device whose deadline came first: 0 the CLINT, 1 the UART, 2 the
        /// supervisor timer (stimecmp), 3 the RTC alarm.
        /// </summary>
        /// <param name="device">0 to 3, as above.</param>
        /// <returns>The count since the machine was created.</returns>
        public long DeadlineSteps(int device) => _deadlineSteps[device];

        /// <summary>
        /// The power-off request: <see cref="SiFiveTestRequest.Pass"/> or
        /// <see cref="SiFiveTestRequest.Fail"/>. Meaningful when <see cref="PoweredOff"/> is true.
        /// </summary>
        public SiFiveTestRequest PowerOffRequest => _finish;

        /// <summary>
        /// The exit code of a failing power-off.
        /// </summary>
        public ushort ExitCode => _exitCode;

        /// <summary>
        /// The program's entry point, where the boot ROM jumps.
        /// </summary>
        public ulong EntryPoint => _entry;

        /// <summary>
        /// Gets the program files a host may load: ELF files.
        /// </summary>
        public string[] ProgramFileExtensions => s_programExtensions;

        /// <inheritdoc/>
        public IMachineConsole PrimaryConsole => _console;

        /// <inheritdoc/>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

        /// <summary>
        /// Reads an <c>rtc-base</c> value as nanoseconds since 1970-01-01 UTC.
        /// </summary>
        /// <param name="value">
        /// <c>host</c> for the host's clock now, or a UTC time in <see cref="RtcBaseFormat"/>.
        /// </param>
        /// <returns>
        /// The time, in nanoseconds since 1970-01-01 UTC.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="value"/> is neither <c>host</c> nor a UTC time from 1970 on.
        /// </exception>
        public static ulong ParseRtcBase(string value)
        {
            if (string.Equals(value, "host", StringComparison.OrdinalIgnoreCase))
            {
                return (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
            }
            if (!DateTimeOffset.TryParseExact(value, RtcBaseFormat, CultureInfo.InvariantCulture,
                                              DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                                              out DateTimeOffset at)
                || at < DateTimeOffset.UnixEpoch)
            {
                throw new ArgumentException(
                    RtcBaseOption + " must be host or a UTC time from 1970 on, written like 2000-01-01T00:00:00Z; got '" + value + "'.",
                    nameof(value));
            }
            return (ulong)at.ToUnixTimeSeconds() * 1_000_000_000ul;
        }

        /// <summary>
        /// Loads an ELF program into RAM, points the boot ROM at its entry and resets.
        /// </summary>
        /// <param name="path">
        /// The ELF file.
        /// </param>
        /// <returns>
        /// True when the program was loaded.
        /// </returns>
        public override bool TryLoadFile(string path)
        {
            if (!File.Exists(path)) return false;
            return LoadProgram(File.ReadAllBytes(path), true);
        }

        /// <summary>
        /// Loads an ELF program from its bytes into RAM, points the boot ROM at its entry and
        /// resets: what a host does with an ELF file dropped on the window.
        /// </summary>
        /// <remarks>
        /// The reset makes the hart start the program from the boot ROM, so there is no separate
        /// start step: whether the machine runs on is the host's run state, as after any reset.
        /// <paramref name="autoRun"/> is therefore not used.
        /// </remarks>
        /// <param name="data">
        /// The ELF file's bytes.
        /// </param>
        /// <param name="autoRun">
        /// Not used; see the remarks.
        /// </param>
        /// <returns>
        /// True when the bytes are an ELF file and were loaded.
        /// </returns>
        public bool LoadProgram(byte[] data, bool autoRun)
        {
            if (!ElfReader.IsElf(data)) return false;
            LoadElf(ElfReader.Parse(data));
            return true;
        }

        /// <summary>
        /// Copies a flat binary into RAM, as QEMU's -bios and -kernel do with a raw image.
        /// </summary>
        /// <param name="image">
        /// The bytes, copied as they are.
        /// </param>
        /// <param name="address">
        /// Where the first byte goes.
        /// </param>
        /// <param name="isEntry">
        /// True to point the boot ROM at <paramref name="address"/> and reset, as for firmware;
        /// false to leave the entry alone, as for a kernel the firmware jumps to.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The image does not fit in RAM at <paramref name="address"/>.
        /// </exception>
        public void LoadImage(ReadOnlySpan<byte> image, ulong address, bool isEntry)
        {
            if (address < RamBase || address - RamBase + (ulong)image.Length > (ulong)_ram.Length)
            {
                throw new InvalidOperationException("Image of " + image.Length + " bytes at 0x" + address.ToString("X") + " is outside RAM.");
            }
            image.CopyTo(_ram.AsSpan((int)(address - RamBase)));
            if (!isEntry) return;
            _entry = address;
            WriteBootRom(_bootRom, _cpu.Xlen);
            Reset();
        }

        /// <summary>
        /// Sets what the device tree's chosen node tells the kernel: its command line and where
        /// its initial RAM disk lies. The tree is rebuilt and the machine reset.
        /// </summary>
        /// <remarks>
        /// The properties are the devicetree.org chosen-node ones: <c>bootargs</c>,
        /// <c>linux,initrd-start</c> and <c>linux,initrd-end</c> (end is one past the last byte),
        /// written as 64-bit values. Load the initrd with <see cref="LoadImage"/> first; it must lie
        /// below the device tree, which sits in the top 2 MiB-aligned block of RAM.
        /// </remarks>
        /// <param name="bootArgs">
        /// The kernel command line; empty for none.
        /// </param>
        /// <param name="initrdStart">
        /// Physical address of the initrd's first byte; equal to <paramref name="initrdEnd"/> for none.
        /// </param>
        /// <param name="initrdEnd">
        /// Physical address one past the initrd's last byte.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The initrd range is backwards, outside RAM, or reaches the device tree.
        /// </exception>
        public void SetBootArguments(string bootArgs, ulong initrdStart, ulong initrdEnd)
        {
            _bootArgs = bootArgs;
            _initrdStart = initrdStart;
            _initrdEnd = initrdEnd;
            PlaceDeviceTree();
            if (initrdEnd < initrdStart || (initrdEnd > initrdStart && (initrdStart < RamBase || initrdEnd > _deviceTreeAddress)))
            {
                throw new InvalidOperationException("initrd 0x" + initrdStart.ToString("X") + "-0x" + initrdEnd.ToString("X") +
                    " is not in RAM below the device tree at 0x" + _deviceTreeAddress.ToString("X") + ".");
            }
            WriteBootRom(_bootRom, _cpu.Xlen);
            Reset();
        }

        /// <summary>
        /// Loads a parsed ELF program into RAM, points the boot ROM at its entry and resets.
        /// </summary>
        /// <param name="elf">
        /// The program.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The program is for the other register width, or a segment falls outside RAM.
        /// </exception>
        public void LoadElf(ElfReader.ElfInfo elf)
        {
            const ushort EmRiscV = 243;
            if (elf.Machine != EmRiscV || elf.IsBigEndian)
            {
                throw new InvalidOperationException("Not a little-endian RISC-V ELF file.");
            }
            if (elf.Is32Bit != (_cpu.Xlen == Xlen.Rv32))
            {
                throw new InvalidOperationException("The ELF file is for " + (elf.Is32Bit ? "RV32" : "RV64") + ", the machine is " + _cpu.Xlen + ".");
            }
            for (int i = 0; i < elf.LoadSegments.Count; i++)
            {
                ElfReader.LoadSegment segment = elf.LoadSegments[i];
                ulong offset = segment.PhysicalAddress - RamBase;
                if (segment.PhysicalAddress < RamBase || offset + segment.MemorySize > (ulong)_ram.Length)
                {
                    throw new InvalidOperationException("ELF segment at 0x" + segment.PhysicalAddress.ToString("X") + " is outside RAM.");
                }
                // The file bytes, then zeros up to the segment's memory size (.bss).
                Array.Copy(segment.Bytes, 0, _ram, (long)offset, segment.Bytes.Length);
                Array.Clear(_ram, (int)offset + segment.Bytes.Length, (int)(segment.MemorySize - (ulong)segment.Bytes.Length));
            }
            _entry = elf.EntryPoint;
            WriteBootRom(_bootRom, _cpu.Xlen);
            Reset();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Storage flags go to the shared storage parser; <c>--net=none|pcap</c> and
        /// <c>--net-device=adapter</c> choose the host network for the virtio-net card;
        /// <c>--rtc-base=host</c> or <c>--rtc-base=2000-01-01T00:00:00Z</c> sets the RTC;
        /// <c>--entropy=host</c> or <c>--entropy=12345</c> sets where the random bytes come from
        /// (a number rebuilds the device tree with its rng-seed and resets the machine);
        /// <c>--jit=true|false</c> switches the CPU's JIT on or off.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// An <c>rtc-base</c> value is neither <c>host</c> nor a UTC time from 1970 on, an
        /// <c>entropy</c> value is neither <c>host</c> nor a decimal number that fits 64 bits, or a
        /// <c>jit</c> value is neither <c>true</c> nor <c>false</c>.
        /// </exception>
        /// <exception cref="PlatformNotSupportedException">
        /// <c>--jit=true</c> on a host where generated code cannot run (anything but x86-64 Windows or Linux).
        /// </exception>
        public virtual void ConfigureFromArgs(string[] args)
        {
            StorageArgParser.ApplyAll(this, args);

            string rtcPrefix = "--" + RtcBaseOption + "=";
            string jitPrefix = "--" + JitOption + "=";
            string entropyPrefix = "--" + EntropyOption + "=";
            for (int i = 0; i < args.Length; i++)
            {
                if (_portConnections.TryConfigure(args[i])) continue;
                if (args[i].StartsWith(rtcPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    _rtc.SetTime(ParseRtcBase(args[i].Substring(rtcPrefix.Length).Trim()));
                }
                else if (args[i].StartsWith(entropyPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string value = args[i].Substring(entropyPrefix.Length).Trim();
                    if (string.Equals(value, "host", StringComparison.OrdinalIgnoreCase)) _entropy.UseHost();
                    else if (ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed)) _entropy.UseSeed(seed);
                    else throw new ArgumentException("riscv: " + EntropyOption + " must be host or a decimal number, not '" + value + "'.");
                    // The tree's rng-seed was drawn when it was built; build it again from the new source.
                    PlaceDeviceTree();
                    WriteBootRom(_bootRom, _cpu.Xlen);
                    Reset();
                }
                else if (args[i].StartsWith(jitPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string value = args[i].Substring(jitPrefix.Length).Trim();
                    if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)) _cpu.JitEnabled = true;
                    else if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) _cpu.JitEnabled = false;
                    else throw new ArgumentException("riscv: jit must be true or false, not '" + value + "'.");
                }
            }

            // net and net-device arrive as two flags; apply them together at the end.
            string netMode = "";
            string netDevice = "";
            bool netSeen = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (HostNetworkOptions.TryRead(a, ref netMode, ref netDevice))
                {
                    netSeen = true;
                }
            }
            if (netSeen)
            {
                ApplyNetworking(netMode, netDevice);
            }

            // The port forwards saved with the setup (net-forward), on the backend just chosen.
            RetroCore.Machines.Base.Network.PortForwardOptions.Apply(Ethernet, args);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _cpu.Reset();
            // The CPU reset builds a fresh CSR file: give it the timer again.
            _cpu.State.Csrs.Time = () => _clint.Mtime;
            _cpu.State.PC = BootRomBase;
            _deviceTree.CopyTo(_ram, (int)(_deviceTreeAddress - RamBase));
            _clint.Reset();
            _plic.Reset();
            _uart.Reset();
            _test.Reset();
            _rtc.Reset();
            for (int i = 0; i < _virtio.Length; i++) _virtio[i].Reset();
            _poweredOff = false;
            _exitCode = 0;
            // Lines that are high stay high across the CPU reset.
            SetCpuLine(CSRFile.MIP_MTIP, _clint.IsTimerInterruptAsserted(0));
            SetCpuLine(CSRFile.MIP_MSIP, _clint.IsSoftwareInterruptAsserted(0));
            SetCpuLine(CSRFile.MIP_MEIP, _plic.IsAsserted(0));
            _cpu.State.Csrs.SetSupervisorExternalLine(_plic.IsAsserted(1));
            EnterStopped();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (_poweredOff) return 0;
            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested && !_poweredOff)
                {
                    FeedConsole();
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    int i = 0;
                    while (i < batch && !_poweredOff)
                    {
                        // Up to the first device deadline in one go: a run of decoded
                        // instructions stops on the cycle a deadline falls due, so the checks
                        // below see every deadline after the same instruction as single steps.
                        long room = Room((ulong)_cpu.TotalCycles, batch - i);
                        if (room <= 1) CountDeadlineStep();
                        i += room > 1 ? _cpu.ExecuteBlock((int)room) : _cpu.ExecuteOne();
                        ulong now = (ulong)_cpu.TotalCycles;
                        // CLINT, UART and Sstc deadlines are in timebase ticks, the RTC's in nanoseconds.
                        if (now >= CyclesOf(_clint.NextDeadline)) _clint.Update();
                        if (now >= CyclesOf(_uart.NextDeadline)) _uart.Update();
                        if (now * _nsPerCycle >= _rtc.NextDeadline) _rtc.Update();
                        if (now >= CyclesOf(_cpu.State.Csrs.SupervisorTimerDeadline())) _cpu.State.Csrs.UpdateSupervisorTimer();
                        // The debugger, as in MachineBase.RunScheduled. After the devices: a data breakpoint
                        // stops after its instruction, and a deadline may have come with it.
                        if (_cpu.StopMode != StopMode.NONE)
                        {
                            EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                            return executed + i;
                        }
                        if (_cpu.State.stopMode == StopMode.WAIT)
                        {
                            i += (int)_cpu.SkipIdle(IdleGap(now, batch - i));
                        }
                    }
                    executed += i;
                }
            }
            finally
            {
                if (_poweredOff)
                {
                    EnterHalted(_finish == SiFiveTestRequest.Pass ? "powered off" : "powered off, exit code " + _exitCode);
                }
                else if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
            }
            return executed;
        }

        // The CPU cycle at which a deadline in timebase ticks falls due.
        private ulong CyclesOf(ulong ticks)
        {
            return ticks > _maxTicks ? ulong.MaxValue : ticks * _cyclesPerTick;
        }

        // How many cycles an idle hart can let pass at once: up to the cycle before the first
        // device deadline, so the next stalled step lands on it exactly as single steps would,
        // and no further than the batch allows (console input is fed between batches).
        private long IdleGap(ulong now, int batchLeft)
        {
            ulong first = FirstDeadline();
            if (first <= now + 1) return 0;
            ulong gap = first - now - 1;
            return gap < (ulong)batchLeft ? (long)gap : batchLeft;
        }

        // How many steps the hart may take before the checks in Run must look at the devices:
        // up to and including the cycle of the first device deadline, and no further than the
        // batch allows. 0 when a deadline is already due.
        private long Room(ulong now, int batchLeft)
        {
            ulong first = FirstDeadline();
            if (first <= now) return 0;
            ulong room = first - now;
            return room < (ulong)batchLeft ? (long)room : batchLeft;
        }

        // The CPU cycle of the first device deadline: the CLINT, the UART, the Sstc timer or
        // the RTC alarm. ulong.MaxValue when none is set.
        private ulong FirstDeadline()
        {
            ulong first = CyclesOf(_clint.NextDeadline);
            ulong uart = CyclesOf(_uart.NextDeadline);
            if (uart < first) first = uart;
            ulong stimecmp = CyclesOf(_cpu.State.Csrs.SupervisorTimerDeadline());
            if (stimecmp < first) first = stimecmp;
            ulong rtcNs = _rtc.NextDeadline;
            if (rtcNs != ulong.MaxValue)
            {
                // The first cycle whose time in nanoseconds reaches the alarm.
                ulong rtc = (rtcNs + _nsPerCycle - 1) / _nsPerCycle;
                if (rtc < first) first = rtc;
            }
            return first;
        }

        // Counts one single step Run took because a device deadline was due within a cycle, on
        // the device whose deadline came first (DeadlineSteps).
        private void CountDeadlineStep()
        {
            ulong clint = CyclesOf(_clint.NextDeadline);
            ulong uart = CyclesOf(_uart.NextDeadline);
            ulong stimecmp = CyclesOf(_cpu.State.Csrs.SupervisorTimerDeadline());
            ulong first = FirstDeadline();
            int device = first == clint ? 0 : first == uart ? 1 : first == stimecmp ? 2 : 3;
            _deadlineSteps[device]++;
        }

        // Host bytes go into the UART only while it has room for them.
        private void FeedConsole()
        {
            while (_uart.CanReceive && _console.TryDequeueInput(out byte b))
            {
                _uart.Receive(b);
            }
        }

        private void SetCpuLine(uint bit, bool asserted)
        {
            if (asserted)
            {
                _cpu.State.Csrs.SetInterruptPending(bit);
            }
            else
            {
                _cpu.State.Csrs.ClearInterruptPending(bit);
            }
        }

        private void OnTestRequest(SiFiveTestRequest request, ushort code)
        {
            if (request == SiFiveTestRequest.Reset)
            {
                Reset();
                return;
            }
            _finish = request;
            _exitCode = request == SiFiveTestRequest.Fail ? code : (ushort)0;
            bool first = !_poweredOff;
            _poweredOff = true;
            // The shared signal (IGuestPowerOff): the hosts power the machine off the way
            // machine.poweroff does once Run has returned.
            if (first)
            {
                OnGuestPoweredOff?.Invoke(this, request == SiFiveTestRequest.Pass
                    ? "the test device's poweroff"
                    : "the test device's poweroff, exit code " + _exitCode);
            }
        }

        // The boot ROM: a0 = mhartid, a1 = device tree address, jump to the entry point.
        //   0x00 auipc t0, 0
        //   0x04 csrr  a0, mhartid
        //   0x08 lw    a1, 28(t0)      (lwu on RV64)
        //   0x0C lw    t0, 24(t0)      (lwu on RV64)
        //   0x10 jr    t0
        //   0x18 entry point, 32 bits
        //   0x1C device tree address, 32 bits
        // lwu on RV64 so an address at or above 0x8000_0000 is not sign-extended.
        private void WriteBootRom(byte[] rom, Xlen xlen)
        {
            bool rv64 = xlen == Xlen.Rv64;
            Put(rom, 0x00, 0x00000297u);
            Put(rom, 0x04, 0xF1402573u);
            Put(rom, 0x08, rv64 ? 0x01C2E583u : 0x01C2A583u);
            Put(rom, 0x0C, rv64 ? 0x0182E283u : 0x0182A283u);
            Put(rom, 0x10, 0x00028067u);
            Put(rom, 0x14, 0u);
            Put(rom, 0x18, (uint)_entry);
            Put(rom, 0x1C, _deviceTreeAddress);
        }

        // Builds the device tree from the parts and the boot arguments and finds its place: the
        // top 2 MiB-aligned block of RAM that holds the whole tree; in less than 2 MiB of RAM,
        // the top 8-byte-aligned spot.
        private void PlaceDeviceTree()
        {
            _deviceTree = BuildDeviceTree(_cpu.Xlen, _cpu.EnabledExtensions, (uint)_ram.Length, _bootArgs, _initrdStart, _initrdEnd, _entropy);
            uint top = RamBase + (uint)_ram.Length - (uint)_deviceTree.Length;
            _deviceTreeAddress = (top & ~0x1F_FFFFu) >= RamBase ? top & ~0x1F_FFFFu : top & ~7u;
        }

        // The device tree of this machine: only what it has. Bindings: devicetree.org schemas
        // for riscv cpus, sifive,plic-1.0.0, sifive,clint0, ns16550a, virtio,mmio, syscon, and
        // the chosen node (bootargs, stdout-path, rng-seed, linux,initrd-start, linux,initrd-end).
        // The seed is drawn each time the tree is built, so every machine boots with its own,
        // unless the entropy option fixes it.
        private static byte[] BuildDeviceTree(Xlen xlen, IsaExtensions extensions, uint ramBytes,
                                              string bootArgs, ulong initrdStart, ulong initrdEnd,
                                              MachineEntropy entropy)
        {
            const uint CpuIntc = 1;
            const uint PlicHandle = 2;
            const uint TestHandle = 3;
            bool hasS = (extensions & IsaExtensions.S) != 0;

            DeviceTreeWriter dt = new DeviceTreeWriter();
            dt.BeginNode(string.Empty);
            dt.Cells("#address-cells", 2);
            dt.Cells("#size-cells", 2);
            dt.Strings("compatible", "riscv-virtio");
            dt.Strings("model", "riscv-virtio,retrocore");

            dt.BeginNode("chosen");
            if (bootArgs.Length > 0)
            {
                dt.Strings("bootargs", bootArgs);
            }
            dt.Strings("stdout-path", "/soc/serial@10000000");
            // rng-seed: 32 random bytes Linux mixes into its generator at boot, as QEMU's virt
            // tree carries them. Without them the kernel waits for entropy in late start-up,
            // and on a machine whose clock is its instruction count that wait is very long.
            Span<byte> seed = stackalloc byte[RngSeedBytes];
            entropy.FillTreeSeed(seed);
            dt.Property("rng-seed", seed);
            if (initrdEnd > initrdStart)
            {
                dt.Cells64("linux,initrd-start", initrdStart);
                dt.Cells64("linux,initrd-end", initrdEnd);
            }
            dt.EndNode();

            dt.BeginNode("memory@80000000");
            dt.Strings("device_type", "memory");
            dt.Cells64("reg", RamBase, ramBytes);
            dt.EndNode();

            dt.BeginNode("cpus");
            dt.Cells("#address-cells", 1);
            dt.Cells("#size-cells", 0);
            dt.Cells("timebase-frequency", (uint)ClockHz);
            dt.BeginNode("cpu@0");
            dt.Strings("device_type", "cpu");
            dt.Cells("reg", 0);
            dt.Strings("status", "okay");
            dt.Strings("compatible", "riscv");
            dt.Strings("riscv,isa", IsaString(xlen, extensions));
            dt.Strings("riscv,isa-base", xlen == Xlen.Rv64 ? "rv64i" : "rv32i");
            dt.Strings("riscv,isa-extensions", IsaExtensionNames(extensions));
            dt.Strings("mmu-type", hasS ? (xlen == Xlen.Rv64 ? "riscv,sv39" : "riscv,sv32") : "riscv,none");
            dt.BeginNode("interrupt-controller");
            dt.Cells("#interrupt-cells", 1);
            dt.Property("interrupt-controller");
            dt.Strings("compatible", "riscv,cpu-intc");
            dt.Cells("phandle", CpuIntc);
            dt.EndNode();
            dt.EndNode();
            dt.EndNode();

            dt.BeginNode("soc");
            dt.Cells("#address-cells", 2);
            dt.Cells("#size-cells", 2);
            dt.Strings("compatible", "simple-bus");
            dt.Property("ranges");

            // CLINT: machine software (3) and machine timer (7) of the hart.
            dt.BeginNode("clint@2000000");
            dt.Strings("compatible", "sifive,clint0", "riscv,clint0");
            dt.Cells64("reg", ClintBase, 0x10000);
            dt.Cells("interrupts-extended", CpuIntc, 3, CpuIntc, 7);
            dt.EndNode();

            // PLIC: context 0 to machine external (11), context 1 to supervisor external (9).
            dt.BeginNode("plic@c000000");
            dt.Strings("compatible", "sifive,plic-1.0.0", "riscv,plic0");
            dt.Cells64("reg", PlicBase, Plic.WindowSize);
            dt.Cells("#address-cells", 0);
            dt.Cells("#interrupt-cells", 1);
            dt.Property("interrupt-controller");
            dt.Cells("riscv,ndev", PlicSources);
            if (hasS)
            {
                dt.Cells("interrupts-extended", CpuIntc, 11, CpuIntc, 9);
            }
            else
            {
                dt.Cells("interrupts-extended", CpuIntc, 11);
            }
            dt.Cells("phandle", PlicHandle);
            dt.EndNode();

            dt.BeginNode("rtc@101000");
            dt.Strings("compatible", "google,goldfish-rtc");
            dt.Cells64("reg", RtcBase, GoldfishRtc.WindowSize);
            dt.Cells("interrupt-parent", PlicHandle);
            dt.Cells("interrupts", RtcIrq);
            dt.EndNode();

            dt.BeginNode("serial@10000000");
            dt.Strings("compatible", "ns16550a");
            dt.Cells64("reg", UartBase, UartSize);
            dt.Cells("clock-frequency", UartClockHz);
            dt.Cells("interrupt-parent", PlicHandle);
            dt.Cells("interrupts", UartIrq);
            dt.EndNode();

            for (int i = 0; i < VirtioSlots; i++)
            {
                uint slot = VirtioBase + (uint)i * VirtioMmio.WindowSize;
                dt.BeginNode("virtio_mmio@" + slot.ToString("x"));
                dt.Strings("compatible", "virtio,mmio");
                dt.Cells64("reg", slot, VirtioMmio.WindowSize);
                dt.Cells("interrupt-parent", PlicHandle);
                dt.Cells("interrupts", (uint)(VirtioIrq + i));
                dt.EndNode();
            }

            dt.BeginNode("test@100000");
            dt.Strings("compatible", "sifive,test1", "sifive,test0", "syscon");
            dt.Cells64("reg", TestBase, 0x1000);
            dt.Cells("phandle", TestHandle);
            dt.EndNode();

            dt.BeginNode("poweroff");
            dt.Strings("compatible", "syscon-poweroff");
            dt.Cells("regmap", TestHandle);
            dt.Cells("offset", 0);
            dt.Cells("value", 0x5555);
            dt.EndNode();

            dt.BeginNode("reboot");
            dt.Strings("compatible", "syscon-reboot");
            dt.Cells("regmap", TestHandle);
            dt.Cells("offset", 0);
            dt.Cells("value", 0x7777);
            dt.EndNode();

            dt.EndNode();   // soc
            dt.EndNode();   // root
            return dt.ToArray();
        }

        // The ISA string: base and single-letter extensions in canonical order (IMAFDC), then the
        // multi-letter ones, each after an underscore. S is not a letter here: it is a privilege
        // mode, given by mmu-type.
        private static string IsaString(Xlen xlen, IsaExtensions extensions)
        {
            StringBuilder isa = new StringBuilder(xlen == Xlen.Rv64 ? "rv64i" : "rv32i");
            if ((extensions & IsaExtensions.M) != 0) isa.Append('m');
            if ((extensions & IsaExtensions.A) != 0) isa.Append('a');
            if ((extensions & IsaExtensions.F) != 0) isa.Append('f');
            if ((extensions & IsaExtensions.D) != 0) isa.Append('d');
            if ((extensions & IsaExtensions.C) != 0) isa.Append('c');
            string[] multi = MultiLetter(extensions);
            for (int i = 0; i < multi.Length; i++) isa.Append('_').Append(multi[i]);
            return isa.ToString();
        }

        // riscv,isa-extensions: every extension by name, single letters first.
        private static string[] IsaExtensionNames(IsaExtensions extensions)
        {
            List<string> names = new List<string>();
            names.Add("i");
            if ((extensions & IsaExtensions.M) != 0) names.Add("m");
            if ((extensions & IsaExtensions.A) != 0) names.Add("a");
            if ((extensions & IsaExtensions.F) != 0) names.Add("f");
            if ((extensions & IsaExtensions.D) != 0) names.Add("d");
            if ((extensions & IsaExtensions.C) != 0) names.Add("c");
            string[] multi = MultiLetter(extensions);
            for (int i = 0; i < multi.Length; i++) names.Add(multi[i]);
            return names.ToArray();
        }

        // Zicsr is always there (the CPU has no build without it); the rest follow their flags.
        private static string[] MultiLetter(IsaExtensions extensions)
        {
            List<string> names = new List<string>();
            if ((extensions & IsaExtensions.Zicntr) != 0) names.Add("zicntr");
            names.Add("zicsr");
            if ((extensions & IsaExtensions.Zifencei) != 0) names.Add("zifencei");
            if ((extensions & IsaExtensions.Zihpm) != 0) names.Add("zihpm");
            if ((extensions & IsaExtensions.Zba) != 0) names.Add("zba");
            if ((extensions & IsaExtensions.Zbb) != 0) names.Add("zbb");
            if ((extensions & IsaExtensions.Zbs) != 0) names.Add("zbs");
            // S-prefixed extensions come after the Z ones.
            if ((extensions & IsaExtensions.Sstc) != 0) names.Add("sstc");
            return names.ToArray();
        }

        // none or empty: no host network, transmits are dropped. pcap (with an optional adapter)
        // asks the host-registered backend factory, so the machine carries no pcap code; with no
        // factory registered the result is no backend. The shared EthernetManager helper does
        // the work, so every machine refuses an unknown value the same way (ArgumentException).
        private void ApplyNetworking(string mode, string device)
        {
            Ethernet.ApplyHostNetworking(mode, device);
        }

        private static void Put(byte[] rom, int offset, uint value)
        {
            rom[offset] = (byte)value;
            rom[offset + 1] = (byte)(value >> 8);
            rom[offset + 2] = (byte)(value >> 16);
            rom[offset + 3] = (byte)(value >> 24);
        }

        private static int CheckCyclesPerTick(int cyclesPerTick)
        {
            if (cyclesPerTick < 1 || NanosecondsPerTick % (ulong)cyclesPerTick != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cyclesPerTick), cyclesPerTick, "must divide " + NanosecondsPerTick);
            }
            return cyclesPerTick;
        }

        private static uint CheckRamBytes(uint ramBytes)
        {
            if (ramBytes == 0 || ramBytes > MaxRamBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(ramBytes), ramBytes,
                    "RAM must be 1 byte to 2 GiB: the system bus carries 32-bit physical addresses, so RAM cannot reach past 4 GiB (Nuget/BUGS.md)");
            }
            return ramBytes;
        }

        private static Parts Build(Xlen xlen, IsaExtensions extensions, uint ramBytes, int cyclesPerTick, bool desktop)
        {
            CycleClock clock = new CycleClock((ulong)cyclesPerTick);
            ulong nsPerCycle = NanosecondsPerTick / (ulong)cyclesPerTick;
            byte[] ram = new byte[ramBytes];
            byte[] bootRom = new byte[BootRomSize];
            Clint clint = new Clint(ClintBase, 1, clock.Ticks);
            Plic plic = new Plic(PlicBase, PlicSources, 2);
            // The UART reads the same time as the CLINT, for its receive character timeout.
            Ns16550 uart = new Ns16550(UartBase, UartSize, Ns16550Variant.Ns16550A, 0,
                                       clock.Ticks, (ulong)ClockHz, UartClockHz);
            SiFiveTest test = new SiFiveTest(TestBase);
            GuestMemory dma = new GuestMemory(ramBytes);
            VirtioBlk disk = new VirtioBlk();
            VirtioNet net = new VirtioNet("eth0", VirtioNet.DefaultMac);
            MachineEntropy entropy = new MachineEntropy();
            VirtioRng rng = new VirtioRng(entropy.FillDevice);
            // The RTC counts the CPU's cycles from the host's wall time at build; the rtc-base
            // option can set it again before the machine runs.
            GoldfishRtc rtc = new GoldfishRtc(RtcBase, () => clock.Cycles() * nsPerCycle, ParseRtcBase("host"));
            VirtioGpu? gpu = desktop ? new VirtioGpu(ScreenWidth, ScreenHeight, dma.Read) : null;
            VirtioInput? keyboard = desktop ? VirtioInput.CreateKeyboard() : null;
            VirtioInput? tablet = desktop ? VirtioInput.CreateTablet() : null;
            VirtioMmio[] virtio = new VirtioMmio[VirtioSlots];
            for (int i = 0; i < VirtioSlots; i++)
            {
                IVirtioDevice? device = i == 0 ? disk : i == NetSlot ? net : i == RngSlot ? rng
                    : i == GpuSlot ? gpu : i == KeyboardSlot ? keyboard : i == TabletSlot ? tablet : null;
                virtio[i] = new VirtioMmio(VirtioBase + (uint)i * VirtioMmio.WindowSize, device, dma.Read, dma.Write);
            }

            MemoryBuilder memory = new MachineBuilder()
                .Memory()
                    .ROM(BootRomBase, BootRomBase + BootRomSize - 1, "Boot ROM").LoadArray(bootRom)
                    .Ram(RamBase, RamBase + ramBytes - 1, ram, "RAM")
                    .Chip(test, "SiFive test").Memory()
                    .Chip(rtc, "RTC").Memory()
                    .Chip(clint, "CLINT").Memory()
                    .Chip(plic, "PLIC").Memory()
                    .Chip(uart, "UART0").Memory();
            for (int i = 0; i < VirtioSlots; i++)
            {
                memory = memory.Chip(virtio[i], "virtio" + i).Memory();
            }
            SystemBus.SystemBus bus = memory.Build();
            dma.Bus = bus;

            CpuRiscV cpu = new CpuRiscV(bus, xlen, extensions);
            // Nothing mapped at an address: the hart's access there is an access fault, as on
            // QEMU's virt board (and the riscv-arch-test, which probes address 0x100). Reads of
            // the boot ROM's unused bytes and writes to it are not misses; the ROM answers them.
            bus.SetUnmappedAccessHandler(cpu.SignalNoMemory);
            cpu.MemoryAt = bus.IsAddressMapped;
            // Every fetch, load and store of the hart calls the bus; it only has to know which addresses
            // are RAM. The window is for the code the JIT makes (the option is off by default); the bus
            // closes it while anybody listens, and then the JIT makes and runs none.
            cpu.SetRam(RamBase, ramBytes);
            cpu.DirectRam = bus.OpenDirectWindow(RamBase);
            // QEMU virt's hart has 16 PMP entries (OpenSBI reports "PMP Count : 16" there).
            cpu.PmpEntries = 16;
            // and 16 writable mhpmcounter3-18 that count nothing ("MHPM Info : 16 (0x0007fff8)").
            cpu.HpmCounters = 16;
            // and two Sdtrig triggers ("Debug Triggers : 2 triggers").
            cpu.Triggers = 2;
            return new Parts(bus, cpu, ram, bootRom, clint, plic, uart, test, clock, virtio, disk, net, rng, rtc, entropy, gpu, keyboard, tablet);
        }

        private static byte[] ReadAll(Stream stream)
        {
            using MemoryStream copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        // What a VirtIO device reaches by DMA: RAM, and nothing else. Every transfer goes over the
        // bus, which the devices themselves sit on, so it is filled in once both exist.
        private sealed class GuestMemory
        {
            private readonly uint _ramBytes;

            public GuestMemory(uint ramBytes)
            {
                _ramBytes = ramBytes;
            }

            public SystemBus.SystemBus? Bus { get; set; }

            public bool Read(ulong address, Span<byte> destination)
            {
                if (!InRam(address, destination.Length)) return false;
                SystemBus.SystemBus bus = Bus!;
                uint at = (uint)address;
                int done = 0;
                // Whole words where the address allows it, as a bus master moves them.
                while (done < destination.Length)
                {
                    if ((at & 3) == 0 && destination.Length - done >= 4)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(done, 4), bus.ReadMemory32(at));
                        at += 4;
                        done += 4;
                    }
                    else
                    {
                        destination[done++] = bus.ReadMemory(at++);
                    }
                }
                return true;
            }

            public bool Write(ulong address, ReadOnlySpan<byte> source)
            {
                if (!InRam(address, source.Length)) return false;
                SystemBus.SystemBus bus = Bus!;
                uint at = (uint)address;
                int done = 0;
                while (done < source.Length)
                {
                    if ((at & 3) == 0 && source.Length - done >= 4)
                    {
                        bus.WriteMemory32(at, BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(done, 4)));
                        at += 4;
                        done += 4;
                    }
                    else
                    {
                        bus.WriteMemory(at++, source[done++]);
                    }
                }
                return true;
            }

            private bool InRam(ulong address, int length)
                => address >= RamBase && address - RamBase + (ulong)length <= _ramBytes;
        }

        // The CLINT's tick source. It needs the CPU, which needs the bus the CLINT sits on, so
        // the CPU is filled in once both exist. A tick is CyclesPerTick CPU cycles: 1 when the
        // CPU runs at the timebase.
        private sealed class CycleClock
        {
            public readonly ulong CyclesPerTick;
            public CpuRiscV? Cpu;

            public CycleClock(ulong cyclesPerTick)
            {
                CyclesPerTick = cyclesPerTick;
            }

            public ulong Cycles() => Cpu == null ? 0ul : (ulong)Cpu.TotalCycles;

            public ulong Ticks() => Cycles() / CyclesPerTick;
        }

        // Where the machine's random bytes come from: the device tree's rng-seed and the
        // virtio-rng device. The host's cryptographic generator by default. With the entropy
        // option set to a number, SplitMix64 (Steele, Lea and Flood, "Fast splittable
        // pseudorandom number generators", OOPSLA 2014) from that number, one stream for the
        // tree's seed and one for the device, so two machines given the same number see the same
        // bytes in the same order. Not secret, and not meant to be.
        private sealed class MachineEntropy
        {
            private bool _fixed;
            private ulong _seed;
            private ulong _device;

            private const ulong Golden = 0x9E37_79B9_7F4A_7C15ul;
            // Two different starting points, so the tree's seed and the device's bytes differ.
            private const ulong TreeStream = 0x5452_4545ul;   // "TREE"
            private const ulong DeviceStream = 0x4445_5649ul; // "DEVI"

            public void UseHost()
            {
                _fixed = false;
            }

            public void UseSeed(ulong seed)
            {
                _fixed = true;
                _seed = seed;
                _device = seed ^ DeviceStream;
            }

            // The tree's seed starts its stream again each time, so a tree built twice carries the
            // same bytes.
            public void FillTreeSeed(Span<byte> destination)
            {
                if (!_fixed)
                {
                    RandomNumberGenerator.Fill(destination);
                    return;
                }
                ulong state = _seed ^ TreeStream;
                Fill(ref state, destination);
            }

            public void FillDevice(Span<byte> destination)
            {
                if (!_fixed)
                {
                    RandomNumberGenerator.Fill(destination);
                    return;
                }
                Fill(ref _device, destination);
            }

            private static void Fill(ref ulong state, Span<byte> destination)
            {
                int i = 0;
                while (i < destination.Length)
                {
                    state += Golden;
                    ulong z = state;
                    z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9ul;
                    z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBul;
                    z ^= z >> 31;
                    for (int k = 0; k < 8 && i < destination.Length; k++, i++)
                    {
                        destination[i] = (byte)(z >> (k * 8));
                    }
                }
            }
        }

        private readonly struct Parts
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly CpuRiscV Cpu;
            public readonly byte[] Ram;
            public readonly byte[] BootRom;
            public readonly Clint Clint;
            public readonly Plic Plic;
            public readonly Ns16550 Uart;
            public readonly SiFiveTest Test;
            public readonly CycleClock Clock;
            public readonly VirtioMmio[] Virtio;
            public readonly VirtioBlk Disk;
            public readonly VirtioNet Net;
            public readonly VirtioRng Rng;
            public readonly GoldfishRtc Rtc;
            public readonly MachineEntropy Entropy;
            public readonly VirtioGpu? Gpu;
            public readonly VirtioInput? Keyboard;
            public readonly VirtioInput? Tablet;

            public Parts(SystemBus.SystemBus bus, CpuRiscV cpu, byte[] ram, byte[] bootRom, Clint clint, Plic plic,
                         Ns16550 uart, SiFiveTest test, CycleClock clock, VirtioMmio[] virtio, VirtioBlk disk, VirtioNet net,
                         VirtioRng rng, GoldfishRtc rtc, MachineEntropy entropy, VirtioGpu? gpu, VirtioInput? keyboard, VirtioInput? tablet)
            {
                Entropy = entropy;
                Gpu = gpu;
                Keyboard = keyboard;
                Tablet = tablet;
                Virtio = virtio;
                Disk = disk;
                Net = net;
                Rng = rng;
                Rtc = rtc;
                Bus = bus;
                Cpu = cpu;
                Ram = ram;
                BootRom = bootRom;
                Clint = clint;
                Plic = plic;
                Uart = uart;
                Test = test;
                Clock = clock;
            }
        }
    }
}
