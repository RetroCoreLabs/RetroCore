//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Storage;
using RetroCore.CPU.Z80;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.CpmZ80.Rom;
using RetroCore.SystemBus;

namespace RetroCore.Machines.CpmZ80
{

    /// <summary>
    /// Cpuville-compatible Z80 CP/M machine on the new NuGet stack.
    /// Built around <see cref="RetroCore.CPU.Z80.CpuZ80"/>, a
    /// canonical <see cref="RetroCore.SystemBus.SystemBus"/>
    /// composed via <see cref="MachineBuilder"/>, and the real cpuville
    /// monitor ROM + CP/M BIOS + DUMP.COM shipped as byte arrays in
    /// <c>RetroCore.Machines.CpmZ80.Rom</c>.
    ///
    /// <para><b>Memory map</b>:</para>
    /// <list type="bullet">
    ///   <item><description><c>0x0000</c>..<c>0xFFFF</c> — 64 KB flat RAM.</description></item>
    ///   <item><description><c>0x0000</c>..<c>0x07FF</c> — 2 KB monitor ROM installed as a toggleable overlay (enabled at reset; I/O write to port 0 enables, port 1 disables).</description></item>
    ///   <item><description><c>0x0100</c> — DUMP.COM preloaded as a demonstration CP/M transient.</description></item>
    ///   <item><description><c>0xFA00</c> — CP/M BIOS entry point loaded into RAM.</description></item>
    /// </list>
    ///
    /// <para><b>I/O map</b>:</para>
    /// <list type="bullet">
    ///   <item><description>Port <c>0x00</c> — write: enable monitor ROM overlay (Config 0: 2K ROM + 62K RAM).</description></item>
    ///   <item><description>Port <c>0x01</c> — write: disable ROM overlay (Config 1: all-RAM).</description></item>
    ///   <item><description>Port <c>0x02</c> — serial data (read drains the console port's RX ring; write emits via <see cref="PrimaryConsole"/>).</description></item>
    ///   <item><description>Port <c>0x03</c> — serial status (TxRDY always set, RxRDY set when a key is available).</description></item>
    ///   <item><description>Ports <c>0x08</c>..<c>0x0F</c> — IDE-style disk controller registers (see <see cref="CpmDiskController"/>).</description></item>
    /// </list>
    /// </summary>
    // CpuClockHz is the Cpuville Z80 board's rated 2 MHz. NOTE this figure comes from the
    // board's specification, not from anything in this source tree — nothing here modelled a
    // clock at all, which was the bug: with no declared clock the host fell back to a fixed
    // ~1.0M instructions/second guess, running this machine at roughly half speed. That is why
    // it took so long to show anything and appeared to ignore the keyboard for many seconds.
    // Correct it if the real board differs; the important part is that a number is declared.
    [Machine(
        CpuClockHz = 2_000_000,
        FolderName = "CpmZ80",
        WindowTitle = "Z80 CP/M Emulator",
        Description = "Cpuville Z80 CP/M machine on the new NuGet stack — real CP/M monitor ROM, BIOS, and DUMP.COM.",
        XFactor = 2,
        YFactor = 2,
        Id = "cpmz80",
        DisplayName = "Cpuville Z80 CP/M",
        Family = "Z80",
        Vendor = "Cpuville",
        Tags = new[] { "z80", "cp/m", "hobbyist" })]
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "console", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What the console serial port is connected to: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--console=shared\".")]
    public sealed class CpmZ80Machine : MachineBase, IConfigurableMachine, IConsoleHost
    {
        // The console port's connection setting (--console=terminal|shared).
        private readonly RetroCore.Machines.Base.Console.TerminalPortConnections _portConnections;

        private readonly CpuZ80 _cpu;
        private readonly SystemBus.SystemBus _bus;
        private readonly CpmDiskController _disk;
        // TX-history retention for late `console.show` attach is NOT wired here —
        // MachineBase does it centrally for every IConsoleHost machine.
        private readonly MachineConsole _consolePort;
        private readonly IMachineConsole[] _consoles;
        private byte _currentSerialKey;
        private volatile bool _blockOnEmptyConsoleRead;
        private volatile bool _consoleShutdownRequested;

        /// <summary>Disk controller exposed so the host can mount drive images.</summary>
        public CpmDiskController Disk => _disk;

        /// <summary>Strongly-typed accessor for the Z80 CPU — lets the host app trace / debug without going through the base <see cref="MachineBase.Cpu"/>.</summary>
        public CpuZ80 Z80 => _cpu;

        /// <inheritdoc/>
        public IMachineConsole PrimaryConsole => _consolePort;

        /// <inheritdoc/>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

        /// <summary>Enable blocking-on-empty serial-data reads. When enabled, port 0x02 reads spin (<c>Thread.Sleep(1)</c>) until a byte is available via <see cref="PrimaryConsole"/>'s ring; when disabled (default), they return 0. Interactive runners enable; tests leave disabled.</summary>
        public void EnableBlockingConsoleInput() => _blockOnEmptyConsoleRead = true;

        /// <summary>Break any active blocking-read spin so the machine can be detached without hanging.</summary>
        public void ShutdownConsole() => _consoleShutdownRequested = true;

        /// <summary>Construct the machine with its default memory map. The host subscribes to <see cref="PrimaryConsole"/> for output, and pushes input via <see cref="IMachineConsole.TryWriteByte"/>.</summary>
        public CpmZ80Machine()
            : this(BuildBus())
        {
        }

        private CpmZ80Machine(SystemBus.SystemBus bus)
            : base(bus, new CpuZ80(bus))
        {
            _bus = bus;
            _cpu = (CpuZ80)Cpu;
            _disk = new CpmDiskController();
            _consolePort = new MachineConsole("console", ConsoleKind.Serial);
            _consoles = new IMachineConsole[] { _consolePort };
            _portConnections = new RetroCore.Machines.Base.Console.TerminalPortConnections(CharacterDevices, "console");

            // Register the IDE-style disk controller. AddController stamps the
            // ControllerId ("disk0") and wires the StorageManager block + mount
            // callbacks, so the controller reads its 4 drives by
            // (controllerId, unit) through the machine's backing store.
            AddController("disk0", _disk);

            InstallPeripherals();
            LoadBootImages();
            Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _cpu.Reset();
            _bus.SetOverlayEnabled("Monitor", true);
            while (_consolePort.TryDequeueInput(out _)) { /* drain */ }
            _currentSerialKey = 0;
            _cpu.Registers.PC = 0x0000;
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            EnterRunning();
            long executed = 0;
            while (executed < maxInstructions && !StopRequested)
            {
                int batch = Math.Min(1024, maxInstructions - (int)executed);
                for (int i = 0; i < batch; i++)
                {
                    _cpu.ExecuteOne();
                }
                executed += batch;
            }
            EnterStopped();
            return executed;
        }

        /// <summary>Feed a byte into the serial-input ring. The monitor / CP/M reads it via port <c>0x02</c>.</summary>
        public void PushSerialInput(byte value) => _consolePort.TryWriteByte(value);

        /// <summary>Mount a disk image (from a caller-supplied stream) as drive <paramref name="driveNo"/> (0..3). The stream contents are copied into the StorageManager (in-memory, copy-on-write). For a persistent, file-backed mount use the <c>--disk N=path</c> argument, which mounts straight from the file.</summary>
        public bool MountDisk(byte driveNo, Stream image)
        {
            if (image == null) return false;
            byte[] bytes;
            if (image is MemoryStream ms)
            {
                bytes = ms.ToArray();
            }
            else
            {
                using MemoryStream tmp = new MemoryStream();
                image.CopyTo(tmp);
                bytes = tmp.ToArray();
            }
            return StorageManager.MountFromData("disk0", driveNo, $"disk{driveNo}", bytes, readOnly: false);
        }

        /// <summary>
        /// Apply command-line arguments from the generic <c>machinerun</c>
        /// tool. Recognised flags:
        /// <list type="bullet">
        ///   <item><description><c>--dir PATH</c> — base directory for subsequent <c>--disk</c> paths.</description></item>
        ///   <item><description><c>--disk N=file</c> — mount <c>file</c> as drive <c>N</c> (0..3) in read-write mode. Non-absolute paths resolve against the most recent <c>--dir</c>.</description></item>
        ///   <item><description><c>--install-cpm</c> — if drive 0 is blank on mount, populate it with a fresh bootable cpuville CP/M disk built from the embedded ROM data. Persisted to the underlying file so subsequent boots skip the install step.</description></item>
        /// </list>
        /// </summary>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;

            string? baseDir = null;
            bool installCpm = false;
            List<(byte drive, string path)> pendingDisks = new List<(byte, string)>();

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (_portConnections.TryConfigure(a)) continue;
                if (a == "--dir" && i + 1 < args.Length)
                {
                    baseDir = Path.GetFullPath(args[++i]);
                    if (!Directory.Exists(baseDir)) throw new DirectoryNotFoundException($"--dir not found: {baseDir}");
                }
                else if (a == "--install-cpm")
                {
                    installCpm = true;
                }
                else if (a.StartsWith("--disk", StringComparison.Ordinal))
                {
                    string spec = a == "--disk" && i + 1 < args.Length ? args[++i] : a.Length > 7 && a[6] == '=' ? a.Substring(7) : throw new ArgumentException($"Malformed --disk: {a}");
                    int eq = spec.IndexOf('=');
                    if (eq <= 0) throw new ArgumentException($"Expected --disk N=file, got {spec}");
                    byte driveNo = byte.Parse(spec.Substring(0, eq));
                    string diskPath = spec.Substring(eq + 1);
                    if (!Path.IsPathRooted(diskPath) && baseDir != null) diskPath = Path.Combine(baseDir, diskPath);
                    pendingDisks.Add((driveNo, diskPath));
                }
                else
                {
                    StorageArgParser.TryApply(this, args, ref i, ref baseDir);
                }
            }

            for (int i = 0; i < pendingDisks.Count; i++)
            {
                (byte drive, string path) = pendingDisks[i];

                // Auto-install CP/M into drive 0 when the image is blank — matches the physical cpuville workflow of format + putsys + cpm_loader in one shot.
                if (installCpm && drive == 0 && File.Exists(path))
                {
                    byte[] existing = File.ReadAllBytes(path);
                    if (existing.Length == 0 || CpmBootDisk.IsBlank(existing))
                    {
                        RetroCore.Common.Logger.Log($"[CpmZ80Machine] --install-cpm: seeding bootable CP/M image into {path}", RetroCore.Common.Logger.LogLevel.Device);
                        byte[] bootImage = CpmBootDisk.BuildDisk0();
                        File.WriteAllBytes(path, bootImage);
                    }
                }

                // File-backed, persistent mount: writes (CP/M saves, the
                // --install-cpm seed) flush straight to the host file via the
                // FileSystem backing store.
                if (!StorageManager.Mount("disk0", drive, path, readOnly: false))
                {
                    RetroCore.Common.Logger.Log(
                        $"[CpmZ80Machine] --disk mount failed for drive {drive}: {path}",
                        RetroCore.Common.Logger.LogLevel.Error);
                }
            }
        }

        // ── Bus composition ────────────────────────────────────────────────

        private static SystemBus.SystemBus BuildBus()
        {
            // 64KB flat RAM plus a toggleable 2KB monitor ROM overlay at 0x0000.
            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Ram(0x0000, 0xFFFF, "RAM")
                    .ROM(0x0000, 0x07FF, "Monitor").LoadArrayAsOverlay(CpmMonitor.monitor_v8_rom, enabledAtBoot: true)
                .Build();
        }

        private void InstallPeripherals()
        {
            // ROM-switch ports — writing anything to port 0 enables the overlay (Config 0: 2K ROM + 62K RAM),
            // writing anything to port 1 disables it (Config 1: all-RAM).
            IOPortMapper io = _bus.GetType().GetMethod(nameof(SystemBus.SystemBus.SetOverlayEnabled)) != null
                ? null!   // placeholder for compiler; actual attach uses AttachIODevice below.
                : null!;

            LambdaIOHandler romSwitch = new LambdaIOHandler(
                startPort: 0x00,
                endPort: 0x01,
                readHandler: port => 0xFF,
                writeHandler: (port, value) => _bus.SetOverlayEnabled("Monitor", port == 0x00),
                name: "ROM-switch");
            _bus.AttachIODevice(romSwitch);

            LambdaIOHandler serial = new LambdaIOHandler(
                startPort: 0x02,
                endPort: 0x03,
                readHandler: ReadSerialPort,
                writeHandler: WriteSerialPort,
                name: "Serial");
            _bus.AttachIODevice(serial);

            LambdaIOHandler disk = new LambdaIOHandler(
                startPort: 0x08,
                endPort: 0x0F,
                readHandler: ReadDiskPort,
                writeHandler: WriteDiskPort,
                name: "Disk");
            _bus.AttachIODevice(disk);
        }

        private void LoadBootImages()
        {
            // Preload a couple of known-good CP/M artefacts directly into RAM so the ROM monitor has
            // something to look at without requiring a mounted disk on first boot.
            LoadIntoRam(0x0100, CpmCommands.dump_com);
            LoadIntoRam(0xFA00, CpmBios.z80_cbios);
        }

        private void LoadIntoRam(ushort startAddress, byte[] data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                _bus.WriteMemory((uint)(startAddress + i), data[i]);
            }
        }

        // ── I/O port handlers ─────────────────────────────────────────────

        private byte ReadSerialPort(uint port)
        {
            switch (port & 0xFF)
            {
                case 0x02:
                {
                    // Data port — drain the port's RX ring. When blocking is
                    // enabled and the ring is empty, spin-yield until a byte
                    // arrives (or the host requests shutdown).
                    if (_currentSerialKey == 0)
                    {
                        if (!_consolePort.TryDequeueInput(out _currentSerialKey) && _blockOnEmptyConsoleRead)
                        {
                            // StopRequested is tested here, not just the console shutdown flag.
                            // This loop blocks INSIDE Run, and the host holds its engine lock
                            // across Run — so without this the machine could sit here for ever
                            // and no watchdog could rescue it, which is the Macintosh SE fault
                            // (2026-09-05) in a different machine. A blocking read must always
                            // stay interruptible.
                            while (!_consolePort.TryDequeueInput(out _currentSerialKey))
                            {
                                if (_consoleShutdownRequested) { _currentSerialKey = 0x04; break; } // EOT
                                if (StopRequested) { _currentSerialKey = 0; break; }
                                System.Threading.Thread.Sleep(1);
                            }
                        }
                    }
                    byte k = _currentSerialKey;
                    _currentSerialKey = 0;
                    return k;
                }
                case 0x03:
                {
                    // 8251 UART status: TxRDY always set; RxRDY tracks the port's RX ring.
                    bool keyReady = _currentSerialKey != 0 || _consolePort.PendingInputCount > 0;

                    // NO SLEEP HERE. There used to be a Thread.Sleep(1) on the not-ready path,
                    // to "yield so RxRDY-poll loops don't peg the host CPU". The intent was good
                    // and the effect was ruinous: CP/M polls this status port continuously while
                    // it waits for a key, which at the A> prompt is essentially all the time. A
                    // poll loop is a handful of instructions, so the guest paid a millisecond
                    // every few instructions — and Thread.Sleep(1) on Windows is really 1 to 15 ms.
                    //
                    // Measured 2026-09-06: 194 instructions per second, an effective 1.8 kHz
                    // against a rated 2 MHz. One 33 333-instruction frame slice took 172 SECONDS.
                    // That is the whole of "cpuville z80 ... very slow before something is shown"
                    // and "doesn't care about keyboard input until many many seconds later".
                    //
                    // Nothing gets pegged by removing it. The guest simply spends its instruction
                    // budget polling, exactly as the real board does, and EmulationEngine's run
                    // loop already sleeps out the remainder of each frame. Pacing belongs to the
                    // host loop; a device register read is the wrong place to put it.
                    byte status = 0x01;
                    if (keyReady) status |= 0x02;
                    return status;
                }
                default:
                    return 0xFF;
            }
        }

        private void WriteSerialPort(uint port, byte value)
        {
            switch (port & 0xFF)
            {
                case 0x02:
                    _consolePort.EmitByteToHost(value);
                    break;
                case 0x03:
                    // 8251 control register (mode byte, baud, etc.) — we don't model timing, but accept the write so the monitor's init doesn't see bus errors.
                    break;
            }
        }

        private byte ReadDiskPort(uint port)
        {
            switch (port & 0xFF)
            {
                case 0x08:
                    return _disk.ReadNextByte();
                case 0x0F:
                {
                    byte status = 0;
                    if (_disk.DriveBusy) status |= 0x80;
                    if (_disk.DriveReady) status |= 0x40;
                    if (_disk.DriveDRQ) status |= 0x08;
                    _disk.IntrQ = false;
                    return status;
                }
                default:
                    return 0xFF;
            }
        }

        private void WriteDiskPort(uint port, byte value)
        {
            switch (port & 0xFF)
            {
                case 0x08:
                    _disk.WriteNextByte(value);
                    break;
                case 0x0A:
                    _disk.SectorCount = value;
                    break;
                case 0x0B:
                    _disk.Sector = value;
                    break;
                case 0x0C:
                    _disk.Track = value;
                    break;
                case 0x0D:
                    _disk.DiskNo = value;
                    break;
                case 0x0E:
                    _disk.LBAMode = value;
                    break;
                case 0x0F:
                    _disk.Command = value;
                    _disk.Execute();
                    break;
            }
        }
    }
}
