//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intel8080;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Generic8080;
using RetroCore.SystemBus;

namespace RetroCore.Machines.CPM80
{
    /// <summary>
    /// Minimal CP/M 2.2 machine — Intel 8080 CPU + flat 64 KB RAM + a BDOS
    /// syscall trap at <c>0x0005</c>. Designed for running CP/M diagnostic
    /// <c>.COM</c> binaries (8080PRE, TEST8080, 8080EXM, 8080EXER) against
    /// the <see cref="Cpu8080"/> port without pulling in disk emulation, the
    /// CCP command interpreter, or any FCB machinery.
    ///
    /// <para><b>Memory map</b>:</para>
    /// <list type="bullet">
    ///   <item><description><c>0x0000</c>: reset vector — <c>JMP 0x0100</c> so Reset lands on the loaded program.</description></item>
    ///   <item><description><c>0x0005</c>: BDOS trap — a single <c>RET</c> at this address. The machine's <see cref="Run"/>
    ///     loop detects when PC reaches this address and services the syscall from C#. CP/M's <c>OUT</c> / <c>IN</c>
    ///     Port 0 isn't wired; diagnostics use the documented <c>CALL 0x0005</c> ABI which this trap handles.</description></item>
    ///   <item><description><c>0x0100..0xFEFF</c>: user program + heap (CP/M 2.2 TPA).</description></item>
    ///   <item><description><c>0xFF00..0xFFFF</c>: top-of-memory, initial SP. The CP/M loader sets SP to
    ///     end-of-RAM; programs typically push a return address to <c>0x0000</c> on startup so <c>RET</c> at the
    ///     end of the program returns to the reset vector (= warm-boot / exit back to BDOS).</description></item>
    /// </list>
    ///
    /// <para><b>BDOS dispatch</b>: every time <c>PC == 0x0005</c>, the run loop
    /// reads <c>C</c> (function number) and <c>E</c> / <c>DE</c> (arguments)
    /// and delegates to <see cref="HandleBdosCall"/>. Implementations currently
    /// cover the three functions used by the 8080 diagnostic suite:</para>
    /// <list type="bullet">
    ///   <item><description><b>Function 0</b> — P_TERMCPM: terminate, set <see cref="Terminated"/>.</description></item>
    ///   <item><description><b>Function 2</b> — C_WRITE: write the byte in E to the console (emitted via <see cref="PrimaryConsole"/>).</description></item>
    ///   <item><description><b>Function 9</b> — C_WRITESTR: write the <c>$</c>-terminated string at DE.</description></item>
    /// </list>
    /// <para>A synthetic <c>RET</c> is then executed by popping the return
    /// address from the 8080 stack and restoring PC — matching the real CP/M
    /// silicon behaviour. Cost on the hot path when BDOS isn't hit: one byte
    /// compare per instruction.</para>
    /// </summary>
    // Nominal 2 MHz 8080. Declared so the host paces this machine from a real number rather
    // than falling back to its fixed ~1.0M instructions/second guess.
    [Machine(
        CpuClockHz = 2_000_000,
        FolderName = "CPM80",
        WindowTitle = "CP/M 2.2 on Intel 8080",
        Description = "Minimal CP/M 2.2 machine for running 8080 diagnostic .COM files — no disk, no FCB, no CCP.",
        Id = "cpm80",
        DisplayName = "CP/M 2.2",
        Family = "8080",
        Vendor = "Digital Research",
        Tags = new[] { "8080", "cp/m", "operating-system" })]
    [RetroCore.Machines.Base.Help.MachineHelp("Cpm80")]
    public sealed class CPM80Machine : MachineBase, IConfigurableMachine, IConsoleHost
    {
        /// <summary>Address of the BDOS entry point. CP/M programs call <c>CALL 0x0005</c> to invoke a syscall.</summary>
        public const ushort BdosEntry = 0x0005;

        /// <summary>Address the CP/M 2.2 loader places user <c>.COM</c> binaries at.</summary>
        public const ushort ComLoadAddress = 0x0100;

        /// <summary>Initial stack pointer — top of user RAM, below the BIOS jump table.</summary>
        public const ushort InitialStackPointer = 0xFF00;

        /// <summary>Default DMA buffer address matched by CP/M 2.2 after cold boot (128-byte buffer at 0x0080..0x00FF).</summary>
        public const ushort DefaultDmaAddress = 0x0080;
        // The machine's REAL bus: the canonical SystemBus, composed by MachineBuilder.
        // CPM80 and Generic8080 were the last two machines running on a hand-rolled
        // ISystemBus instead of the canonical one.
        private readonly SystemBus.SystemBus _bus;

        // The 64 KB RAM holder. Its byte[] IS the array handed to the bus as fast memory,
        // so the BDOS code below can keep poking _ram.Memory[...] directly and the CPU sees
        // the same bytes.
        private readonly FlatRamBus _ram;
        private readonly Cpu8080 _cpu;
        private readonly StringBuilder _consoleBuffer = new StringBuilder();
        // ── Console port ────────────────────────────────────────────────────
        // One IMachineConsole port owned by the machine. BDOS console reads
        // drain its input ring; BDOS console writes call EmitByteToHost so
        // subscribers (the host runner, a renderer, a transport) see every
        // byte. Tests pre-queue via QueueConsoleInput → port.TryWriteByte.
        // Interactive runners set _blockOnEmptyConsoleRead so BDOS Func 1 / 10
        // spin-yield with Thread.Sleep(1) until a byte arrives instead of
        // returning 0 (the test-safe default).
        // TX-history retention for late `console.show` attach is NOT wired here —
        // MachineBase does it centrally for every IConsoleHost machine.
        private readonly MachineConsole _consolePort;
        private readonly IMachineConsole[] _consoles;
        private volatile bool _blockOnEmptyConsoleRead;
        private volatile bool _consoleShutdownRequested;

        /// <summary>Filesystem used by the F_OPEN / F_CLOSE / F_READ / F_WRITE / F_MAKE / F_DELETE BDOS functions. Defaults to an empty in-memory filesystem; tests swap in seeded instances or host-backed stores.</summary>
        public ICpmFileSystem FileSystem { get; set; } = new InMemoryCpmFileSystem();

        /// <summary>Current DMA buffer address (set by BDOS function 26, read by F_READ / F_WRITE / F_READRAND / F_WRITERAND). Defaults to <see cref="DefaultDmaAddress"/> at cold boot.</summary>
        public ushort DmaAddress { get; set; } = DefaultDmaAddress;

        /// <summary>Currently-selected default drive — 0=A, 1=B, etc. Functions with an FCB drive code of 0 use this. Default is 0 (A:).</summary>
        public byte DefaultDrive { get; set; } = 0;

        /// <summary>CP/M 2.2 user area (0..15). Programs switch user areas via BDOS function 32 — most run in user 0.</summary>
        public byte CurrentUser { get; set; } = 0;

        // ── Directory search state (F_SFIRST / F_SNEXT) ────────────────────

        private List<string>? _searchResults;
        private int _searchCursor;
        private byte[] _searchPatternName = new byte[8];  // upper-case + space-padded, '?' for wildcard
        private byte[] _searchPatternExt = new byte[3];

        /// <summary>
        /// Enable BDOS Function 1 / 10 (blocking-read) spin-yield semantics.
        /// When enabled, an empty console input ring causes the BDOS handler
        /// to <c>Thread.Sleep(1)</c> in a loop until a byte arrives via the
        /// port's <see cref="IMachineConsole.TryWriteByte"/> (the host runner
        /// pushes stdin bytes from a background thread). When disabled
        /// (default — test-safe), BDOS Func 1 returns 0x00 on empty so unit
        /// tests don't deadlock. Call <see cref="ShutdownConsole"/> to break
        /// any active spin so the machine can be cleanly detached.
        /// </summary>
        public void EnableBlockingConsoleInput() => _blockOnEmptyConsoleRead = true;

        /// <summary>
        /// Signal active BDOS blocking-read spin loops to exit immediately.
        /// Used by the host runner on detach so the BDOS thread doesn't hang
        /// waiting for input forever. Once requested, blocking reads return
        /// 0x04 (EOT) so the running CP/M program sees end-of-input.
        /// </summary>
        public void ShutdownConsole() => _consoleShutdownRequested = true;

        /// <summary>
        /// Pre-queue console input bytes for BDOS console-read functions (1, 6, 10).
        /// Pushes into the same <see cref="MachineConsole.TryWriteByte"/> ring
        /// the host runner uses, so test pre-queue and host live input share
        /// one path. Tests enqueue input before calling <see cref="Run"/>.
        /// </summary>
        public void QueueConsoleInput(string input)
        {
            if (input == null) return;
            for (int i = 0; i < input.Length; i++) _consolePort.TryWriteByte((byte)input[i]);
        }

        /// <summary>Enqueue a single byte of console input — companion to <see cref="QueueConsoleInput(string)"/>.</summary>
        public void QueueConsoleInput(byte ch) => _consolePort.TryWriteByte(ch);

        /// <summary>Count of bytes still queued for BDOS console-read functions.</summary>
        public int QueuedConsoleInputCount => _consolePort.PendingInputCount;

        /// <summary>
        /// True once BDOS function 0 (P_TERMCPM) has been invoked, or the CPU
        /// RET's past the reset vector. Drives the <see cref="Run"/> loop to
        /// bail and transition the machine to <see cref="MachineRunState.Halted"/>.
        /// </summary>
        public bool Terminated { get; private set; }

        /// <summary>Human-readable reason for the most recent termination — populated alongside <see cref="Terminated"/>. Surfaced to the host via <see cref="MachineBase.OnRunStateChanged"/> when the Run loop exits.</summary>
        public string? TerminationReason { get; private set; }

        /// <summary>Cumulative BDOS-routed console output — every byte emitted via functions 2 and 9, in order. Tests assert against this.</summary>
        public string ConsoleOutput => _consoleBuffer.ToString();

        /// <summary>Total count of BDOS calls serviced — useful sanity metric for tests.</summary>
        public long BdosCallCount { get; private set; }

        /// <summary>Strongly-typed accessor for the 8080 CPU — register inspection from tests.</summary>
        public Cpu8080 Intel8080 => _cpu;

        /// <summary>Strongly-typed accessor for the flat RAM bus — tests load the <c>.COM</c> image by writing into <c>Ram.Memory</c> directly.</summary>
        public FlatRamBus Ram => _ram;

        /// <summary>
        /// Construct a fresh CP/M machine: flat 64 KB RAM, 8080 CPU, reset
        /// vector and BDOS trap pre-installed. The caller loads a <c>.COM</c>
        /// image via <see cref="LoadCom(byte[])"/> before calling <see cref="Reset"/>
        /// / <see cref="Run(int)"/>.
        /// </summary>
        public CPM80Machine()
            : this(new FlatRamBus())
        {
        }

        /// <summary>
        /// Construct with a caller-supplied bus — useful for tests that want to
        /// wire custom IO callbacks before the machine runs.
        /// </summary>
        public CPM80Machine(FlatRamBus bus)
            : this(bus, BuildBus(bus))
        {
        }

        /// <summary>
        /// Compose the canonical <see cref="SystemBus"/> over the RAM holder's existing array.
        /// </summary>
        /// <param name="ram">
        /// The RAM holder whose 64 KB array becomes the bus's fast memory.
        /// </param>
        /// <returns>
        /// The composed bus.
        /// </returns>
        /// <remarks>
        /// The <c>Ram(start, end, existingData, name)</c> overload ADOPTS the array instead of
        /// allocating one, so the BDOS emulation can keep writing <c>_ram.Memory[...]</c> while
        /// the CPU runs on the canonical bus. One array, two views, nothing to keep in sync.
        /// </remarks>
        private static SystemBus.SystemBus BuildBus(FlatRamBus ram)
        {
            if (ram == null) throw new ArgumentNullException(nameof(ram));

            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.I8080)
                .Memory()
                    .Ram(0x0000, 0xFFFF, ram.Memory, "CPM_RAM_64KB")
                .Build();
        }

        private CPM80Machine(FlatRamBus ram, SystemBus.SystemBus bus)
            : this(ram, bus, new Cpu8080(bus, Cpu8080.CpuType.Cpu8080))
        {
        }

        /// <summary>Construct with a pre-built bus and CPU (tests wanting a specific CPU instance, e.g., with a pre-attached tracer).</summary>
        public CPM80Machine(FlatRamBus bus, Cpu8080 cpu)
            : this(bus, BuildBus(bus), cpu)
        {
        }

        private CPM80Machine(FlatRamBus ram, SystemBus.SystemBus bus, Cpu8080 cpu)
            : base(bus, cpu)
        {
            _ram = ram ?? throw new ArgumentNullException(nameof(ram));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            InstallColdStart();

            // ── Console port ──────────────────────────────────────────────
            // Single MachineConsole carries bytes both directions: BDOS C_WRITE
            // / C_WRITESTR / C_RAWIO call _consolePort.EmitByteToHost so every
            // subscriber (host stdout, renderer, transport) sees the byte;
            // BDOS C_READ / C_RAWIO drain _consolePort.TryDequeueInput which
            // the host fills via TryWriteByte from a background stdin thread.
            // No callback hooks, no adapter — one path.
            _consolePort = new MachineConsole("console", ConsoleKind.BdosTrap);
            _consoles = new IMachineConsole[] { _consolePort };

            // Service the RESET pin now so generic runners (Cli machine
            // session, retrocore-cli) see a ready-to-run machine without
            // needing to remember to call Reset(). Without this, the 8080
            // sits at PC=0x0000 after construction — which Run() then
            // mis-detects as the "warm-boot via RET past entry point"
            // termination signal and the machine halts before executing a
            // single instruction. Mirrors the pattern AppleIMachine,
            // Generic8080Machine, and Dragon32Machine all use.
            Reset();
        }

        /// <inheritdoc/>
        public IMachineConsole PrimaryConsole => _consolePort;

        /// <inheritdoc/>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

        /// <summary>
        /// Write the standard CP/M cold-start stubs into RAM:
        /// <list type="bullet">
        ///   <item><description><c>0x0000</c>: <c>JMP 0x0100</c> — after <see cref="Reset"/> the CPU lands on the loaded <c>.COM</c> image.</description></item>
        ///   <item><description><c>0x0005</c>: <c>RET</c> — sentinel the run loop looks for; the real BDOS call is handled in C# before <c>RET</c> executes.</description></item>
        /// </list>
        /// Both stubs survive <see cref="Reset"/> (reset clears RAM then reinstalls them).
        /// </summary>
        private void InstallColdStart()
        {
            _ram.Memory[0x0000] = 0xC3;                                  // JMP 0x0100
            _ram.Memory[0x0001] = (byte)(ComLoadAddress & 0xFF);
            _ram.Memory[0x0002] = (byte)(ComLoadAddress >> 8);
            _ram.Memory[BdosEntry] = 0xC9;                               // RET (sentinel for the BDOS trap)
        }

        /// <summary>
        /// Load a CP/M 2.2 <c>.COM</c> binary into the TPA at <c>0x0100</c>.
        /// <paramref name="com"/> must be no larger than
        /// <c>0xFEFF - 0x0100 = 65,023 bytes</c> — the diagnostic binaries
        /// top out around 2 KB so this is never an issue.
        /// </summary>
        /// <param name="com">Raw <c>.COM</c> file contents.</param>
        public void LoadCom(byte[] com)
        {
            if (com == null) throw new ArgumentNullException(nameof(com));
            int maxLen = 0xFF00 - ComLoadAddress;
            if (com.Length > maxLen)
                throw new ArgumentException($".COM image is {com.Length} bytes; TPA holds at most {maxLen}.", nameof(com));
            Array.Copy(com, 0, _ram.Memory, ComLoadAddress, com.Length);
        }

        /// <summary>
        /// Apply command-line arguments from the generic <c>machinerun</c>
        /// tool. Two positional forms are accepted:
        /// <list type="bullet">
        ///   <item><description><c>DIR COM</c> — mount <paramref name="args"/>[0] as the A: drive via <see cref="HostDirectoryCpmFileSystem"/> and load <paramref name="args"/>[1] into the TPA.</description></item>
        ///   <item><description><c>COM</c> — load the file directly. The <c>.COM</c>'s parent directory is auto-mounted as A: via <see cref="HostDirectoryCpmFileSystem"/> so the program can <c>F_OPEN</c> sibling data files (Zork's <c>.DAT</c>, MBASIC's <c>.BAS</c>, …) without the caller having to spell out the dir explicitly. When the resolved parent directory doesn't exist on disk (in-memory tests using virtual paths) we fall back to an empty <see cref="InMemoryCpmFileSystem"/>.</description></item>
        /// </list>
        /// Must be called after <see cref="Reset"/> so the COM image survives.
        /// </summary>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null || args.Length == 0)
                throw new ArgumentException("CPM80Machine expects at least a .COM file path.", nameof(args));

            string comPath;
            if (args.Length >= 2 && System.IO.Directory.Exists(args[0]))
            {
                // Explicit two-arg form: caller knows which dir is A: and
                // which file is the program. Respected verbatim.
                string dir = System.IO.Path.GetFullPath(args[0]);
                FileSystem = new HostDirectoryCpmFileSystem(dir);
                comPath = System.IO.Path.Combine(dir, args[1]);
            }
            else
            {
                // Single-arg form: auto-mount the .COM's parent directory as
                // A: so the program can open sibling data files. Real-world
                // CP/M binaries (Zork, MBASIC, Wordstar) read .DAT / .BAS /
                // .DOC from the same disk; mounting nothing leaves them
                // staring at an empty FS and printing "Load game disk".
                comPath = args[0];
                string? parent = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(comPath));
                if (!string.IsNullOrEmpty(parent) && System.IO.Directory.Exists(parent))
                    FileSystem = new HostDirectoryCpmFileSystem(parent);
            }

            if (!System.IO.File.Exists(comPath))
                throw new System.IO.FileNotFoundException($".COM not found: {comPath}", comPath);

            byte[] image = System.IO.File.ReadAllBytes(comPath);
            LoadCom(image);
        }

        /// <summary>
        /// Cold reset: clear RAM, reinstall cold-start stubs, reset the CPU,
        /// place PC directly on the <c>.COM</c> entry point at <c>0x0100</c>,
        /// set SP to the top of user RAM, push <c>0x0000</c> onto the stack so
        /// the program's final <c>RET</c> lands back at the reset vector (the
        /// CP/M warm-boot convention), and clear the termination latch + BDOS
        /// counter + console buffer. Call <see cref="LoadCom"/> <b>after</b>
        /// <see cref="Reset"/> — reset clears the TPA.
        /// </summary>
        public override void Reset()
        {
            // Clear RAM through the holder. This preserves the EXACT previous behaviour:
            // _bus.Reset() used to be FlatRamBus.Reset(), which zeroed the 64 KB. The
            // canonical SystemBus.Reset() resets DEVICES and leaves fast memory alone, so
            // without this line a Reset would silently start preserving RAM it used to wipe.
            // (Note the consequence, unchanged: Reset AFTER LoadCom erases the loaded .COM.)
            _ram.Reset();
            _bus.Reset();
            _cpu.Reset();
            InstallColdStart();
            _cpu.Registers.PC = ComLoadAddress;
            _cpu.Registers.SP = InitialStackPointer;
            // Push 0x0000 as the program's outer return address. CP/M programs
            // that exit via the final `RET` (rather than BDOS function 0) will
            // pop this value, land PC at 0x0000, and the Run loop terminates
            // on the warm-boot check below.
            _cpu.StackPushWord(0x0000);
            _consoleBuffer.Clear();
            // Drain any leftover input bytes from the previous run.
            while (_consolePort.TryDequeueInput(out _)) { /* drain */ }
            DmaAddress = DefaultDmaAddress;
            DefaultDrive = 0;
            CurrentUser = 0;
            _searchResults = null;
            _searchCursor = 0;
            Terminated = false;
            TerminationReason = null;
            BdosCallCount = 0;
            RunState = MachineRunState.Stopped;
        }

        /// <summary>
        /// Run up to <paramref name="maxInstructions"/> 8080 instructions.
        /// Intercepts BDOS calls (<c>PC == 0x0005</c>) and dispatches them to
        /// <see cref="HandleBdosCall"/>; the handler does not consume an
        /// instruction budget slot itself (it replaces one instruction — the
        /// <c>RET</c> sentinel — with a C# equivalent).
        ///
        /// Transitions to <see cref="MachineRunState.Halted"/> on BDOS function 0
        /// (P_TERMCPM), HLT, or return past the reset vector. Otherwise
        /// transitions to <see cref="MachineRunState.Stopped"/> when the budget
        /// is reached or <see cref="MachineBase.Stop"/> is requested.
        /// </summary>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            if (IsHeldByDebugger(_cpu)) return 0;
            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested && !Terminated)
                {
                    // Warm-boot detection — CP/M programs exit by RET'ing past their entry
                    // point; the outer return address we push in Reset() lands PC at 0x0000
                    // and the Run loop terminates here. Matches real CP/M silicon where
                    // 0x0000 holds a JMP WBOOT that restarts the CCP.
                    if (_cpu.Registers.PC == 0x0000)
                    {
                        Terminated = true;
                        TerminationReason = "Program returned past entry point (CP/M warm-boot vector at 0x0000)";
                        break;
                    }

                    if (_cpu.Registers.PC == BdosEntry)
                    {
                        // The CPU never runs the RET at this address, so its own look at the breakpoints does not come.
                        if (_cpu.CheckBreakpointAndHaltIfHit())
                        {
                            EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                            return executed;
                        }

                        HandleBdosCall();
                        // Synthetic RET — pop return address and restore PC. This is the one
                        // instruction we're "consuming" in place of the 0x0005 RET sentinel.
                        ushort ret = _cpu.StackPullWord();
                        _cpu.Registers.PC = ret;
                        executed++;
                        if (Terminated) break;
                        continue;
                    }

                    _cpu.ExecuteOne();
                    if (_cpu.StopMode != StopMode.NONE)
                    {
                        // The debugger: a breakpoint, or a data breakpoint the instruction hit.
                        EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                        return executed;
                    }

                    executed++;

                    if (_cpu.Registers.stopMode.HasFlag(StopMode.WAIT))
                    {
                        // HLT — 8080 waits for interrupt. On this machine, no interrupts fire, so
                        // treat HLT as a halt the same as BDOS function 0.
                        Terminated = true;
                        TerminationReason = "HLT instruction (no interrupts wired)";
                        break;
                    }
                }
            }
            finally
            {
                if (Terminated)
                {
                    EnterHalted(TerminationReason);
                }
                else if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
            }
            return executed;
        }

        /// <summary>
        /// Dispatch a BDOS syscall based on the function number in <c>C</c>.
        /// Unknown functions are logged and silently ignored (match CP/M
        /// behaviour — unsupported functions typically return A=0 without
        /// erroring).
        /// </summary>
        private void HandleBdosCall()
        {
            BdosCallCount++;
            byte function = _cpu.Registers.C;

            switch (function)
            {
                case 0: // P_TERMCPM — exit program back to CCP
                    Terminated = true;
                    TerminationReason = "BDOS function 0 (P_TERMCPM — program exit)";
                    break;

                case 1: // C_READ — wait for a keystroke, echo it, return in A
                    BdosFunction1_ConsoleRead();
                    break;

                case 2: // C_WRITE — print the character in E
                    WriteConsoleByte(_cpu.Registers.E);
                    break;

                case 6: // C_RAWIO — raw console IO: E==0xFF read (no wait, no echo); else write E as-is
                    BdosFunction6_RawConsoleIO();
                    break;

                case 9: // C_WRITESTR — print the $-terminated string at DE
                    WriteConsoleString((ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E));
                    break;

                case 10: // C_READSTR — read an edited line into the buffer at DE (max in DE[0], count into DE[1])
                    BdosFunction10_ReadLine();
                    break;

                case 11: // C_STAT — console input status. Returns A=0xFF when ready, A=0x00 when nothing.
                {
                    bool keyReady = _consolePort.PendingInputCount > 0;
                    _cpu.Registers.A = keyReady ? (byte)0xFF : (byte)0x00;
                    // NO SLEEP on the not-ready path. The identical idiom in CpmZ80 (the same
                    // "don't peg the host CPU" comment) was measured on 2026-09-06 at 194
                    // instructions per second — an effective 1.8 kHz against a rated 2 MHz,
                    // because CP/M polls console status continuously while waiting for a key and
                    // paid a millisecond every few instructions. Thread.Sleep(1) on Windows is
                    // really 1 to 15 ms.
                    //
                    // Pacing belongs to EmulationEngine's run loop, which already sleeps out the
                    // remainder of each frame. A BDOS call is the wrong place for it.
                }
                break;

                case 12: // S_BDOSVER — returns CP/M version. 2.2 = 0x0022. L=version low, H=version high, A=L.
                    _cpu.Registers.L = 0x22;
                    _cpu.Registers.H = 0x00;
                    _cpu.Registers.A = 0x22;
                    _cpu.Registers.B = 0x00;
                    break;

                case 14: // DRV_SET — select default drive. E = drive number (0=A, 1=B, ...).
                    DefaultDrive = _cpu.Registers.E;
                    _cpu.Registers.A = 0x00;
                    break;

                case 15: // F_OPEN — locate the file named in the FCB at DE. A = 0 on success, 0xFF on failure.
                    BdosFunction15_OpenFile();
                    break;

                case 16: // F_CLOSE — close FCB. A = 0 on success, 0xFF on failure.
                    BdosFunction16_CloseFile();
                    break;

                case 17: // F_SFIRST — search first matching file. A = 0..3 (DMA slot) or 0xFF.
                    BdosFunction17_SearchFirst();
                    break;

                case 18: // F_SNEXT — continue previous search. A = 0..3 or 0xFF.
                    BdosFunction18_SearchNext();
                    break;

                case 19: // F_DELETE — delete file(s) matching FCB at DE. A = 0 on success, 0xFF on failure.
                    BdosFunction19_DeleteFile();
                    break;

                case 20: // F_READ — read next sequential record into DMA buffer. A = 0 (ok), 1 (EOF), 0xFF (error).
                    BdosFunction20_ReadSequential();
                    break;

                case 21: // F_WRITE — write next sequential record from DMA buffer. A = 0 (ok), 0xFF (error).
                    BdosFunction21_WriteSequential();
                    break;

                case 22: // F_MAKE — create file named in FCB. A = 0 on success, 0xFF on failure.
                    BdosFunction22_MakeFile();
                    break;

                case 25: // DRV_GET — return default drive in A.
                    _cpu.Registers.A = DefaultDrive;
                    break;

                case 23: // F_RENAME — rename the file in the FCB at DE. Old name in FCB[0..11], new name in FCB[16..27]. A = 0 on success, 0xFF on failure.
                    BdosFunction23_RenameFile();
                    break;

                case 26: // F_DMAOFF — set DMA address to DE.
                    DmaAddress = (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E);
                    break;

                case 32: // F_USERNUM — get/set user area. E == 0xFF reads (returns in A); else sets to E.
                    if (_cpu.Registers.E == 0xFF)
                    {
                        _cpu.Registers.A = CurrentUser;
                    }
                    else
                    {
                        CurrentUser = (byte)(_cpu.Registers.E & 0x0F); // CP/M 2.2 has 16 user areas (0..15)
                    }
                    break;

                case 33: // F_READRAND — random-access read. Record # from FCB random-record fields. A = 0 ok, 1 EOF, 0xFF error.
                    BdosFunction33_ReadRandom();
                    break;

                case 34: // F_WRITERAND — random-access write. A = 0 ok, 0xFF error.
                    BdosFunction34_WriteRandom();
                    break;

                default:
                    // Unsupported BDOS function — silently return A=0 to match CP/M's behaviour for
                    // unsupported functions. Programs that probe capabilities don't crash.
                    _cpu.Registers.A = 0x00;
                    break;
            }
        }

        /// <summary>
        /// BDOS function 1 (C_READ). Real CP/M blocks until a key is pressed.
        /// When <see cref="EnableBlockingConsoleInput"/> has been called, an
        /// empty input ring causes a Thread.Sleep(1) spin until a byte
        /// arrives (matching real-silicon semantics for interactive use).
        /// When blocking is disabled (test default), an empty ring returns
        /// 0x00 so unit tests don't deadlock. The byte is echoed to the
        /// console buffer per silicon behaviour. Returned in A and L.
        /// </summary>
        private void BdosFunction1_ConsoleRead()
        {
            byte ch = ReadConsoleByteBlocking();
            _cpu.Registers.A = ch;
            _cpu.Registers.L = ch;
            if (ch != 0) WriteConsoleByte(ch); // echo typed character
        }

        /// <summary>
        /// Block until the console port yields a byte (interactive mode) or
        /// return 0x00 immediately when blocking is disabled (test mode). The
        /// shutdown signal short-circuits to 0x04 (EOT) so detach can break
        /// the spin without leaving the CP/M program hanging.
        /// </summary>
        private byte ReadConsoleByteBlocking()
        {
            if (_consolePort.TryDequeueInput(out byte b)) return b;
            if (!_blockOnEmptyConsoleRead) return 0x00;
            // StopRequested is tested as well as the shutdown flag: this blocks INSIDE Run, and
            // the host holds its engine lock across Run, so an uninterruptible wait here would
            // freeze the application exactly as the Macintosh SE did on 2026-09-05.
            while (!_consolePort.TryDequeueInput(out b))
            {
                if (_consoleShutdownRequested) return 0x04; // EOT
                if (StopRequested) return 0x00;
                System.Threading.Thread.Sleep(1);
            }
            return b;
        }

        /// <summary>
        /// BDOS function 6 (C_RAWIO). When E == 0xFF: non-blocking read —
        /// dequeue one byte if available (no echo); returns A=0x00 when empty,
        /// A=byte when a key was available. When E != 0xFF: write byte in E
        /// to console (no processing, no echo conversion).
        /// </summary>
        private void BdosFunction6_RawConsoleIO()
        {
            if (_cpu.Registers.E == 0xFF)
            {
                // C_RAWIO non-blocking read. One path: drain the port. Yield
                // if empty so a polling-style wait doesn't peg the host CPU.
                if (_consolePort.TryDequeueInput(out byte b))
                {
                    _cpu.Registers.A = b;
                }
                else
                {
                    // Non-blocking read means non-blocking. See the C_STAT note above: sleeping
                    // here throttles a polling guest to a few hundred instructions a second.
                    _cpu.Registers.A = 0x00;
                }
            }
            else
            {
                WriteConsoleByte(_cpu.Registers.E);
            }
        }

        /// <summary>
        /// BDOS function 10 (C_READSTR). Read an edited line into the buffer
        /// pointed to by DE. Buffer layout: <c>DE[0]</c> is the caller-set max
        /// byte count; <c>DE[1]</c> is set by BDOS to the actual count read;
        /// <c>DE[2..]</c> holds the bytes. Read terminates on 0x0D (Enter),
        /// which is NOT stored. Characters are echoed. Our simplified
        /// implementation doesn't process backspace or line-editing keys —
        /// fine for test-harness use, where pre-queued input is well-formed.
        /// </summary>
        private void BdosFunction10_ReadLine()
        {
            ushort bufAddr = (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E);
            byte maxCount = _ram.Memory[bufAddr];
            int pos = 0;
            while (pos < maxCount)
            {
                // One path: read blocking when interactive, or whatever's queued in
                // the port ring for tests. Return 0 ends the line — but only when
                // blocking is disabled AND the ring is empty; in interactive mode
                // this spins until ENTER arrives.
                byte ch = ReadConsoleByteBlocking();
                if (ch == 0 && !_blockOnEmptyConsoleRead) break;
                if (ch == 0x0D) break; // Enter terminates the read
                if (ch == 0x08 || ch == 0x7F) // backspace / delete — basic line editing
                {
                    if (pos > 0)
                    {
                        pos--;
                        // CP/M echoes \b \ b — we use plain backspace.
                        WriteConsoleByte(0x08);
                        WriteConsoleByte((byte)' ');
                        WriteConsoleByte(0x08);
                    }
                    continue;
                }
                _ram.Memory[(bufAddr + 2 + pos) & 0xFFFF] = ch;
                WriteConsoleByte(ch); // echo
                pos++;
            }
            _ram.Memory[(bufAddr + 1) & 0xFFFF] = (byte)pos;
        }

        // ── BDOS file I/O (stage 2) ─────────────────────────────────────────

        /// <summary>
        /// BDOS function 15 (F_OPEN). Looks up the file whose name lives in the
        /// FCB pointed to by DE. Resets the BDOS bookkeeping fields (EX / RC /
        /// CR) so sequential reads start at record 0. Sets <see cref="CpmFcb.RecordCount"/>
        /// to the file's length in records so programs reading without EOF
        /// handling still see a plausible size. Returns A = 0x00 on success
        /// (directory code 0) or 0xFF on "file not found".
        /// </summary>
        private void BdosFunction15_OpenFile()
        {
            CpmFcb fcb = new CpmFcb(_ram.Memory, (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E));
            string name = fcb.GetFilename();
            if (!FileSystem.Exists(name))
            {
                _cpu.Registers.A = 0xFF;
                return;
            }
            fcb.ResetBookkeeping();
            int len = FileSystem.GetFileLength(name);
            if (len >= 0)
            {
                int records = (len + 127) / 128;
                fcb.RecordCount = (byte)Math.Min(128, records);
            }
            _cpu.Registers.A = 0x00;
        }

        /// <summary>
        /// BDOS function 16 (F_CLOSE). On CP/M 2.2 the in-memory in-memory file
        /// metadata lives in the FCB itself, so there is no host-side handle to
        /// release — close is effectively a no-op. Returns A = 0x00 (success).
        /// Real storage back-ends that buffer writes would flush here.
        /// </summary>
        private void BdosFunction16_CloseFile()
        {
            _cpu.Registers.A = 0x00;
        }

        /// <summary>
        /// BDOS function 17 (F_SFIRST). Searches the filesystem for files
        /// matching the wildcard pattern in the FCB at DE. The name/extension
        /// positions may contain <c>'?'</c> bytes that match any character in
        /// that slot; the CP/M convention <c>"????????.???"</c> matches every
        /// file. Remembers the pattern + match cursor so a follow-up F_SNEXT
        /// continues from where we left off.
        ///
        /// <para>On match: populates the DMA buffer with a single 32-byte
        /// directory entry at slot 0 (user number + 8-byte name + 3-byte ext
        /// + extent/S1/S2/RC + 16 bytes of allocation zero). Slots 1..3 of the
        /// DMA buffer are filled with 0xE5 (deleted marker). Returns A=0 (the
        /// slot the first match occupies).</para>
        /// <para>On no match: returns A=0xFF.</para>
        /// </summary>
        private void BdosFunction17_SearchFirst()
        {
            ushort fcbBase = (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E);
            // Capture the 8+3 pattern bytes from the FCB for continuation.
            for (int i = 0; i < 8; i++) _searchPatternName[i] = _ram.Memory[(fcbBase + 1 + i) & 0xFFFF];
            for (int i = 0; i < 3; i++) _searchPatternExt[i] = _ram.Memory[(fcbBase + 9 + i) & 0xFFFF];

            _searchResults = new List<string>();
            foreach (string candidate in FileSystem.EnumerateFiles())
            {
                if (MatchesPattern(candidate, _searchPatternName, _searchPatternExt))
                {
                    _searchResults.Add(candidate);
                }
            }
            _searchCursor = 0;

            EmitSearchResult();
        }

        /// <summary>
        /// BDOS function 18 (F_SNEXT). Continues the search started by the
        /// most recent F_SFIRST. Uses the cached pattern + cursor. If F_SFIRST
        /// was never called (or we've already exhausted the matches), returns
        /// A=0xFF.
        /// </summary>
        private void BdosFunction18_SearchNext()
        {
            if (_searchResults == null)
            {
                _cpu.Registers.A = 0xFF;
                return;
            }
            _searchCursor++;
            EmitSearchResult();
        }

        /// <summary>
        /// Populate the DMA buffer with the directory entry for the current
        /// search cursor (if any) and set A accordingly. Shared by F_SFIRST
        /// and F_SNEXT so the result-formatting logic lives in one place.
        /// </summary>
        private void EmitSearchResult()
        {
            if (_searchResults == null || _searchCursor >= _searchResults.Count)
            {
                _cpu.Registers.A = 0xFF;
                return;
            }

            // Clear slots 1..3 with 0xE5 (deleted marker) — match real CP/M
            // where only the matching slot is meaningful and the rest should
            // not look like valid entries.
            for (int slot = 0; slot < 4; slot++)
            {
                ushort entryBase = (ushort)((DmaAddress + slot * 32) & 0xFFFF);
                _ram.Memory[entryBase] = (byte)(slot == 0 ? 0x00 : 0xE5);
                // Zero the rest of the entry body for the real slot; leave deleted slots untouched beyond the marker.
                if (slot == 0)
                {
                    for (int i = 1; i < 32; i++) _ram.Memory[(entryBase + i) & 0xFFFF] = 0;
                }
            }

            // Write the matching file into slot 0.
            string filename = _searchResults[_searchCursor];
            CpmFcb slotFcb = new CpmFcb(_ram.Memory, DmaAddress);
            slotFcb.Drive = 0x00; // user number 0
            slotFcb.SetFilename(filename);

            int length = FileSystem.GetFileLength(filename);
            if (length >= 0)
            {
                int records = (length + 127) / 128;
                slotFcb.Extent = 0;
                slotFcb.RecordCount = (byte)Math.Min(128, records);
            }

            _cpu.Registers.A = 0x00; // matched slot = 0
        }

        /// <summary>
        /// Match a filesystem-provided filename against an 8+3 pattern using
        /// CP/M wildcard rules. <c>'?'</c> (0x3F) matches any character in the
        /// corresponding position. Case-insensitive. Returns true when every
        /// position of the pattern matches the corresponding position of the
        /// file name (space-padded).
        /// </summary>
        private static bool MatchesPattern(string filename, byte[] patternName, byte[] patternExt)
        {
            string upper = filename.ToUpperInvariant();
            int dotIdx = upper.IndexOf('.');
            string name = dotIdx >= 0 ? upper.Substring(0, dotIdx) : upper;
            string ext = dotIdx >= 0 && dotIdx + 1 < upper.Length ? upper.Substring(dotIdx + 1) : string.Empty;

            // Right-pad to 8 / 3 with spaces, then compare byte-by-byte.
            for (int i = 0; i < 8; i++)
            {
                byte fileByte = i < name.Length ? (byte)name[i] : (byte)' ';
                byte patByte = patternName[i];
                if (patByte == (byte)'?') continue;
                if (patByte != fileByte) return false;
            }
            for (int i = 0; i < 3; i++)
            {
                byte fileByte = i < ext.Length ? (byte)ext[i] : (byte)' ';
                byte patByte = patternExt[i];
                if (patByte == (byte)'?') continue;
                if (patByte != fileByte) return false;
            }
            return true;
        }

        /// <summary>
        /// BDOS function 19 (F_DELETE). Deletes the file whose name is in the
        /// FCB at DE. CP/M 2.2 supports wildcard deletion; this implementation
        /// matches exactly. Returns A = 0 on success, 0xFF when no file matched.
        /// </summary>
        private void BdosFunction19_DeleteFile()
        {
            CpmFcb fcb = new CpmFcb(_ram.Memory, (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E));
            string name = fcb.GetFilename();
            _cpu.Registers.A = FileSystem.Delete(name) ? (byte)0x00 : (byte)0xFF;
        }

        /// <summary>
        /// BDOS function 20 (F_READ). Reads one 128-byte record from the file
        /// into RAM at <see cref="DmaAddress"/>, where the next sequential
        /// record is determined by <c>ExtentNumber × 128 + CurrentRecord</c>.
        /// Short last records are padded with <c>0x1A</c> (Ctrl-Z) per CP/M
        /// convention. Advances CR + auto-rolls EX when CR wraps past 128.
        ///
        /// <para>Return codes in A: <c>0</c> = OK, <c>1</c> = EOF (no bytes
        /// available), <c>0xFF</c> = hard error (file not found).</para>
        /// </summary>
        private void BdosFunction20_ReadSequential()
        {
            CpmFcb fcb = new CpmFcb(_ram.Memory, (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E));
            string name = fcb.GetFilename();
            int record = fcb.Extent * 128 + fcb.CurrentRecord;

            byte[] scratch = new byte[InMemoryCpmFileSystem.RecordSize];
            int bytesRead = FileSystem.Read(name, record, scratch, 0);
            if (bytesRead < 0) { _cpu.Registers.A = 0xFF; return; }
            if (bytesRead == 0) { _cpu.Registers.A = 0x01; return; }
            // Pad short last record with Ctrl-Z per CP/M convention.
            for (int i = bytesRead; i < InMemoryCpmFileSystem.RecordSize; i++) scratch[i] = 0x1A;
            // Copy into DMA buffer.
            for (int i = 0; i < InMemoryCpmFileSystem.RecordSize; i++) _ram.Memory[(DmaAddress + i) & 0xFFFF] = scratch[i];
            AdvanceFcbRecord(fcb);
            _cpu.Registers.A = 0x00;
        }

        /// <summary>
        /// BDOS function 21 (F_WRITE). Writes 128 bytes from RAM at
        /// <see cref="DmaAddress"/> into the file referenced by the FCB at DE,
        /// at the sequential record <c>ExtentNumber × 128 + CurrentRecord</c>.
        /// Advances CR + auto-rolls EX. Returns A = 0 on success, 0xFF when
        /// the filesystem rejects the write (F_MAKE never called).
        /// </summary>
        private void BdosFunction21_WriteSequential()
        {
            CpmFcb fcb = new CpmFcb(_ram.Memory, (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E));
            string name = fcb.GetFilename();
            int record = fcb.Extent * 128 + fcb.CurrentRecord;

            byte[] scratch = new byte[InMemoryCpmFileSystem.RecordSize];
            for (int i = 0; i < InMemoryCpmFileSystem.RecordSize; i++) scratch[i] = _ram.Memory[(DmaAddress + i) & 0xFFFF];
            bool ok = FileSystem.Write(name, record, scratch, 0);
            if (!ok) { _cpu.Registers.A = 0xFF; return; }
            AdvanceFcbRecord(fcb);
            _cpu.Registers.A = 0x00;
        }

        /// <summary>
        /// BDOS function 22 (F_MAKE). Creates a new (empty) file with the name
        /// in the FCB at DE, ready for subsequent F_WRITE calls. Matches
        /// CP/M 2.2's "open newly-created file" step — after F_MAKE the FCB is
        /// in the same state F_OPEN would leave it in, so the caller proceeds
        /// directly to F_WRITE. Returns A = 0 on success, 0xFF on directory
        /// full (in-memory backend never fails).
        /// </summary>
        private void BdosFunction22_MakeFile()
        {
            CpmFcb fcb = new CpmFcb(_ram.Memory, (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E));
            string name = fcb.GetFilename();
            bool ok = FileSystem.Make(name);
            if (!ok) { _cpu.Registers.A = 0xFF; return; }
            fcb.ResetBookkeeping();
            _cpu.Registers.A = 0x00;
        }

        /// <summary>
        /// BDOS function 23 (F_RENAME). The FCB at DE contains two filenames:
        /// the old name in bytes 0..11 (FCB layout), the new name in bytes
        /// 16..27. Matches the CP/M 2.2 convention where F_RENAME treats the
        /// FCB as two back-to-back name fields. Returns A = 0 on success,
        /// 0xFF when the source is missing or the destination already exists.
        /// </summary>
        private void BdosFunction23_RenameFile()
        {
            ushort fcbBase = (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E);
            CpmFcb fromFcb = new CpmFcb(_ram.Memory, fcbBase);
            // New name lives at offset +16 inside the same FCB. Build a temporary FCB view there.
            CpmFcb toFcb = new CpmFcb(_ram.Memory, (ushort)((fcbBase + 16) & 0xFFFF));
            string fromName = fromFcb.GetFilename();
            string toName = toFcb.GetFilename();
            _cpu.Registers.A = FileSystem.Rename(fromName, toName) ? (byte)0x00 : (byte)0xFF;
        }

        /// <summary>
        /// BDOS function 33 (F_READRAND). Random-access variant of F_READ —
        /// instead of using the sequential ExtentNumber*128 + CurrentRecord,
        /// the record number comes from the FCB's 24-bit random-record field
        /// (<see cref="CpmFcb.RandomRecord"/>). Populates the extent / current
        /// record fields after the read so a subsequent F_READ would continue
        /// sequentially from here.
        /// </summary>
        private void BdosFunction33_ReadRandom()
        {
            CpmFcb fcb = new CpmFcb(_ram.Memory, (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E));
            string name = fcb.GetFilename();
            uint record = fcb.RandomRecord;

            byte[] scratch = new byte[InMemoryCpmFileSystem.RecordSize];
            int bytesRead = FileSystem.Read(name, (int)record, scratch, 0);
            if (bytesRead < 0) { _cpu.Registers.A = 0xFF; return; }
            if (bytesRead == 0) { _cpu.Registers.A = 0x01; return; }
            for (int i = bytesRead; i < InMemoryCpmFileSystem.RecordSize; i++) scratch[i] = 0x1A;
            for (int i = 0; i < InMemoryCpmFileSystem.RecordSize; i++) _ram.Memory[(DmaAddress + i) & 0xFFFF] = scratch[i];
            // Update EX / CR so a subsequent F_READ continues sequentially from here.
            fcb.Extent = (byte)(record / 128);
            fcb.CurrentRecord = (byte)(record % 128);
            _cpu.Registers.A = 0x00;
        }

        /// <summary>
        /// BDOS function 34 (F_WRITERAND). Random-access variant of F_WRITE.
        /// Writes the DMA buffer to the record number in the FCB's random-record
        /// field. Extends the file if necessary. Updates EX / CR so a subsequent
        /// F_WRITE continues sequentially from here.
        /// </summary>
        private void BdosFunction34_WriteRandom()
        {
            CpmFcb fcb = new CpmFcb(_ram.Memory, (ushort)((_cpu.Registers.D << 8) | _cpu.Registers.E));
            string name = fcb.GetFilename();
            uint record = fcb.RandomRecord;

            byte[] scratch = new byte[InMemoryCpmFileSystem.RecordSize];
            for (int i = 0; i < InMemoryCpmFileSystem.RecordSize; i++) scratch[i] = _ram.Memory[(DmaAddress + i) & 0xFFFF];
            bool ok = FileSystem.Write(name, (int)record, scratch, 0);
            if (!ok) { _cpu.Registers.A = 0xFF; return; }
            fcb.Extent = (byte)(record / 128);
            fcb.CurrentRecord = (byte)(record % 128);
            _cpu.Registers.A = 0x00;
        }

        /// <summary>
        /// Advance the FCB's sequential record cursor — increment CR, and when
        /// it rolls past 127, zero it and increment EX. Matches the CP/M 2.2
        /// spec where one extent holds 128 records (16 KB).
        /// </summary>
        private static void AdvanceFcbRecord(CpmFcb fcb)
        {
            byte cr = fcb.CurrentRecord;
            cr++;
            if (cr >= 128)
            {
                cr = 0;
                fcb.Extent = (byte)(fcb.Extent + 1);
            }
            fcb.CurrentRecord = cr;
        }

        private void WriteConsoleByte(byte ch)
        {
            _consoleBuffer.Append((char)ch);
            _consolePort.EmitByteToHost(ch);
        }

        private void WriteConsoleString(ushort addr)
        {
            // CP/M C_WRITESTR emits bytes until it hits a '$'. Bail at 64 KB as
            // a runaway guard — no legitimate CP/M program ever uses the whole
            // address space for a single string.
            ushort p = addr;
            int safety = 0x10000;
            while (safety-- > 0)
            {
                byte ch = _ram.Memory[p & 0xFFFF];
                if (ch == (byte)'$') return;
                WriteConsoleByte(ch);
                p++;
            }
        }
    }
}
