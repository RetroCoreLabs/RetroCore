//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Terminal.Terminals;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.CPU.ND500;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
#if SINTRAN_EMULATION
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Machines.ND500.Shell;
#endif

namespace RetroCore.Machines.ND500
{
    /// <summary>
    /// Norsk Data ND-500 Machine
    /// </summary>
    // The host programs offer every machine of a package they carry, and make it with no
    // arguments: that constructor is in ND500Machine.Processors.cs.
    [Machine(
        Id = "nd500",
        DisplayName = "ND-500 (stand-alone)",
        Description = "Norsk Data ND-500 processor without its ND-100. Runs one program (.dom file) at a time; the emulator answers the program's SINTRAN monitor calls itself.",
        Vendor = "Norsk Data",
        Family = "ND-500",
        Tags = new[] { "minicomputer", "nd", "norsk-data", "nd500", "32-bit" },
        CpuClockHz = DeviceTicksPerSecond, // the host counts what the CPU counts: instructions
        FolderName = "ND500",
        WindowTitle = "ND-500 Emulator",
        ScreenWidth = 640,
        ScreenHeight = 480)]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Program files (.dom, .seg, .bin)")]
    [MediaDirectory(MachineMediaType.SaveStates, "SaveStates", "Save state files")]
    public partial class ND500Machine : MachineBase
    {
        CpuND500 cpu500;
        InterruptInfo ii = new InterruptInfo();
        // (old: MachineMemory mem - the old plain memory class. The 16 MB of RAM is on the
        // machine's bus now, made in BuildBus below.)
        bool _domLoaded = false;

#if SINTRAN_EMULATION
        BlockingConsoleIO? _sintranConsole;
#endif

        // The machine base class of this repository is given the finished bus and CPU, so both are
        // made before its constructor runs: this constructor hands on the bus, the next one the
        // CPU, and the third is the old constructor's body. (The old constructor also took a
        // terminal type, TDV 2200 unless told otherwise, for the screen the old base class owned.
        // The machine has no screen of its own here: the host puts one on the console port.)
        public ND500Machine(MachineEnvironment env, string configID = "")
            : this(env, BuildBus())
        {
        }

        private static RetroCore.SystemBus.SystemBus BuildBus()
        {
            // Create memory system (16MB RAM - ND-500 typical configuration)
            // 16MB = 0x1000000 bytes = 8192 pages of 2KB each
            // (old: mem = new GenericMachineMemory(0x1000000), one RAM of that size, and)

            // Create SystemBus adapter
            // (around it. The bus builder makes the same here: one bus with 16 MB of RAM on it.)
            return new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 0x1000000 - 1, "RAM").Build();
        }

        private ND500Machine(MachineEnvironment env, RetroCore.SystemBus.SystemBus bus)
            // Initialize CPU with system bus (pass null for regs, CPU creates its own)
            : this(env, bus, new CpuND500(null, bus))
        {
        }

        private ND500Machine(MachineEnvironment env, RetroCore.SystemBus.SystemBus bus, CpuND500 ndCpu)
            : base(bus, ndCpu)
        {
            Environment = env;
            cpu500 = ndCpu;

            // (old: cpu500.OnClockOut += Cpu_OnClockOut - the CPU raised an event after every
            // clock cycle and the machine clocked its lines from it. The device scheduler does
            // that here.)
            RegisterScheduledDevices();

            // Set CPU clock speed to actual ND-500 frequency (40MHz)
            // This enables CpuBase throttling for accurate timing and debugger compatibility
            // ClockSpeed=0 disables throttling causing lock contention issues with debugger
            cpu500.ClockSpeed = 40_000_000.0f;

            // Set cycles per frame for terminal-based machine
            // Without this, EmulationService calculates ClockSpeed/50 = 800,000 cycles
            // which holds the lock too long for debugger operations
            // (old: cycles_pr_frame = 10000 - a field of the old base class for the host's batch
            // size. This repository's machine base has none: the host sizes its own batches.)

            // Start in HALT state until a DOM file is loaded
            cpu500.SetStopMode(cpu500.StopMode | StopMode.HALT);

#if SINTRAN_EMULATION
            // Enable I/O wait signal for efficient blocking I/O
            // (old: EnableIOWaitSignal() - a signal of the old base class that the old host
            // programs slept on between two Run calls. Nothing in this repository waits on it:
            // the host calls Run once per picture, after it has delivered the typed keys.)

            // Set up SINTRAN console I/O with blocking support
            _sintranConsole = new BlockingConsoleIO();
            if (cpu500.SintranEmulation != null)
            {
                cpu500.SintranEmulation.ConsoleIO = _sintranConsole;
                // Route SINTRAN output to terminal display
                _sintranConsole.OnOutput += (ch) =>
                {
                    // Route to terminal display (works in GUI/Web environments)
                    if (!AddConsoleChar((char)ch))
                    {
                        // Fallback to console for terminal environment
                        if (Environment == MachineEnvironment.Console)
                        {
                            Console.Write((char)ch);
                        }
                    }
                };
            }
#endif

            // Initialize UI parameters
            // (old: base.WindowTitle = "ND-500". This repository's machine base has no such field;
            // the host takes the title from the [Machine] attribute above.)

            Logger.Log("[ND500] Machine initialized (halted - load DOM file to start)", Logger.LogLevel.Machine);

            // Display startup message on terminal
            AddTerminalText("ND-500 Emulator\r\n");
            AddTerminalText("===============\r\n\r\n");
            AddTerminalText("CPU halted. Use Analysis > Load from File to load a DOM file.\r\n\r\n");
        }

        #region DOM File Loading

        /// <summary>
        /// Load a DOM file and start execution.
        /// </summary>
        /// <param name="domFilePath">Path to the DOM file</param>
        /// <param name="targetDomain">Target domain number (default 1)</param>
        /// <returns>Load result message</returns>
        public string LoadDOMFile(string domFilePath, byte targetDomain = 1)
        {
            AddTerminalText($"Loading: {System.IO.Path.GetFileName(domFilePath)}\r\n");

            string result = cpu500.LoadDOMFile(domFilePath, targetDomain, autoStart: true, verbose: false);

            _domLoaded = true;

            // Clear HALT state to allow execution
            cpu500.SetStopMode(cpu500.StopMode & ~StopMode.HALT);

            // A run that met the halted CPU marked the machine halted, and the host does not run
            // a halted machine again. A program is loaded now, so the machine may run.
            if (RunState == MachineRunState.Halted) EnterStopped();

            AddTerminalText($"DOM loaded. Starting execution at PC=0x{cpu500.CpuRegisters.PC:X8}\r\n\r\n");

            Logger.Log($"[ND500] DOM file loaded: {domFilePath}, starting at PC=0x{cpu500.CpuRegisters.PC:X8}", Logger.LogLevel.Machine);

            return result;
        }

        /// <summary>
        /// Returns true if a DOM file has been loaded and the machine is ready to run.
        /// </summary>
        public bool IsDomLoaded => _domLoaded;

        #endregion

        #region CPU Clock and I/O

        // (old: Cpu_OnClockOut(bool state), the handler of the CPU's per-cycle event, called
        // ClockIO. The device scheduler calls ClockIO here, once per CPU step as before; see
        // RegisterScheduledDevices.)

        private void ClockIO()
        {
            ii.Clear();

            // Clock all devices/memory
            // (old: mem.Clock(ii). The old plain memory class had an empty Clock: its own
            // comment said to add calls there if I/O devices were put on the memory map.)

            // Clock ConnectionManager for TCP server polling, exactly as ND100Machine does.
            // Without this the generic "tcp start <port>" / "device add ... --port=" commands bind
            // a socket that is then never serviced, so a client connects and sees nothing.
            ConnectionManager.Clock();
        }

        #endregion

#if SINTRAN_EMULATION
        #region SINTRAN Shell Session

        /// <summary>
        /// SINTRAN file-system root the shell resolves file and domain names against.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Set from the <c>--root=PATH</c> option on the ND500 command, or left at the working
        /// directory. Equivalent to nd500x's <c>sintran-root</c> ini key / <c>--root</c> flag.
        /// </para>
        /// <para>
        /// Setting this ALSO points the MON file layer at the same root. That is not a
        /// convenience - it is the whole contract. There are TWO consumers of the root: the shell
        /// resolves typed names and domain names against it, while a RUNNING domain's MON 50B OPEN
        /// resolves its own file opens against SintranEmulation.FileBaseDirectory. Set only the
        /// first and the shell lists files correctly while every program that opens a file looks in
        /// the process working directory instead - which is exactly how LED failed to find
        /// DDBTABLES-D/E:VTM. nd500x has no such split: --sintran-root calls
        /// mon_config_set_sintran_root at option-parse time, so one root feeds both.
        /// </para>
        /// </remarks>
        public string SintranRoot
        {
            get => _sintranRoot;
            set
            {
                _sintranRoot = string.IsNullOrEmpty(value) ? "." : value;

                // Push to the MON file layer straight away. The CPU is built in the constructor,
                // but stay defensive: a null here would otherwise be a NullReferenceException on a
                // plain property assignment.
                if (cpu500 != null && cpu500.SintranEmulation != null)
                {
                    cpu500.SintranEmulation.FileBaseDirectory = _sintranRoot;
                }
            }
        }

        /// <summary>Backing field for <see cref="SintranRoot"/>; defaults to the working directory.</summary>
        private string _sintranRoot = ".";

        /// <summary>
        /// TCP port a shell session should be served on; 0 means the local console.
        /// </summary>
        /// <remarks>Set from <c>--tcp=PORT</c>; a non-zero value implies shell mode.</remarks>
        public int TelnetPort { get; set; }

        /// <summary>True while a shell session owns the terminal.</summary>
        public bool ShellSessionActive { get; private set; }

        /// <summary>
        /// Run one interactive SINTRAN shell session, BLOCKING until the user types EXIT (or, over
        /// telnet, disconnects).
        /// </summary>
        /// <param name="telnetPort">TCP port to serve the session on; 0 uses the local console.</param>
        /// <returns>0 when a session ran to completion, 1 when the listener could not be started.</returns>
        /// <remarks>
        /// <para>
        /// The machine wires <c>SintranEmulation.ConsoleIO</c> to its own <see cref="BlockingConsoleIO"/>
        /// in the constructor, so a telnet session must TAKE that over (a running DOM's INBT/OUTBT
        /// must reach the telnet client, not the machine's terminal window) and GIVE IT BACK
        /// afterwards. Doing the swap here, in one place with a finally, is what keeps the result
        /// from depending on the order the shell and the machine happened to start in.
        /// </para>
        /// <para>
        /// A local-console session leaves ConsoleIO alone: the machine's console already routes to
        /// the terminal display the user is looking at.
        /// </para>
        /// </remarks>
        public int RunShellSession(int telnetPort)
        {
            if (ShellSessionActive)
            {
                Logger.Log("[ND500] A shell session is already active", Logger.LogLevel.Warning);
                return 1;
            }

            ShellSessionActive = true;
            IConsoleIO savedConsole = _sintranConsole;
            try
            {
                if (telnetPort > 0)
                {
                    return Nd500TelnetShellHost.Run(cpu500, SintranRoot, telnetPort);
                }

                Nd500MachineShell shell = new Nd500MachineShell(new ConsoleShellTerminal(), SintranRoot, cpu500);
                shell.Run();
                return 0;
            }
            finally
            {
                // Hand the console back to the machine no matter how the session ended.
                if (savedConsole != null && cpu500.SintranEmulation != null)
                {
                    cpu500.SintranEmulation.ConsoleIO = savedConsole;
                }
                ShellSessionActive = false;
            }
        }

        #endregion
#endif

        #region Machine Control

        public override void Reset()
        {
#if SINTRAN_EMULATION
            // A session steps the processor on its own thread (ND500Machine.ShellSession.cs).
            StopShellSession();
#endif
            cpu?.Reset();
            // (old: mem?.Reset(), which reset the one RAM. The RAM is on the bus here; a RAM's
            // reset keeps its content, in the old code and in this repository.)
            Bus.Reset();

            // If no DOM loaded, stay halted
            if (!_domLoaded)
            {
                cpu500.SetStopMode(cpu500.StopMode | StopMode.HALT);
            }

            Logger.Log("[ND500] Machine reset", Logger.LogLevel.Machine);
        }

#if SINTRAN_EMULATION
        #region I/O Wait State Support

        /// <summary>
        /// Check if SINTRAN emulation has pending I/O waiting to complete.
        /// Used by MachineBase.Run() to handle I/O wait states generically.
        /// </summary>
        public bool HasPendingIO => cpu500?.SintranEmulation?.HasPendingIO ?? false;

        /// <summary>
        /// Check if the pending SINTRAN I/O operation is ready to resume.
        /// Called by MachineBase.Run() when WAIT flag is set and HasPendingIO is true.
        /// </summary>
        public bool IsIOReady() => cpu500?.SintranEmulation?.IsIOReady() ?? false;

        /// <summary>
        /// Resume the pending SINTRAN I/O operation.
        /// Called by MachineBase.Run() when IsIOReady() returns true.
        /// </summary>
        public void ResumeIO()
        {
            var sintran = cpu500?.SintranEmulation;
            var regs = cpu500?.Registers;

            if (sintran == null || regs == null) return;

            // Clear the I/O ready signal before resuming (reset for next wait cycle)
            // (old: ClearIOReady(). There is no such signal here; see the constructor.)

            // Get return address BEFORE calling ResumeIO() - it may clear the pending state
            uint returnAddress = sintran.GetPendingReturnAddress();

            var result = sintran.ResumeIO();

            if (!result.Pending)
            {
                // I/O complete - set PC to return address and update flags
                regs.PC = returnAddress;
                regs.ST.K = result.KFlag;

                Logger.Dbg($"[ND500] I/O complete - resuming at PC=0x{regs.PC:X8}, K={result.KFlag}", Logger.LogLevel.Machine);

                if (result.Halt)
                {
                    // Stop the CPU with HALT flag and log reason
                    cpu500.SetStopMode(cpu500.StopMode | StopMode.HALT);
                    Logger.Log($"[ND500] {result.HaltReason ?? "SINTRAN exit"} at PC=0x{regs.PC:X8}", Logger.LogLevel.Machine);
                }
            }
            else
            {
                // Still pending (yielded again) - set WAIT again
                cpu500.SetStopMode(cpu500.StopMode | StopMode.WAIT);
                Logger.Dbg("[ND500] I/O still pending after resume", Logger.LogLevel.Machine);
            }
        }

        #endregion
#endif

        #endregion

#if SINTRAN_EMULATION
        #region SINTRAN Console I/O

        /// <summary>
        /// Override to route keyboard input to SINTRAN console.
        /// This is called from EmulationService.ProcessKeyChar for Console keyboard type machines.
        /// </summary>
        public void AddKeyboardChar(char key)
        {
            // DEBUG: Trace keyboard input
            Logger.Log($"[ND500] AddKeyboardChar: '{key}' (0x{(int)key:X2}), _sintranConsole={(_sintranConsole != null ? "OK" : "NULL")}", Logger.LogLevel.Debug);

            // Send keyboard input to SINTRAN console
            _sintranConsole?.SendInput(key);

            // Signal that I/O is ready (wakes up WaitForIO)
            // (old: SetIOReady(). There is no such signal here; see the constructor.)
        }

        /// <summary>
        /// Override for serial data output.
        /// In graphics mode (SDL), keyboard input flows through terminal emulator:
        /// SDLKeyDown → TerminalKeyPressed → SerialDataOutput → here
        /// This is the primary input path for graphics mode.
        /// </summary>
        public void SerialDataOutput(char out_char)
        {
            // Send keyboard input to SINTRAN console
            _sintranConsole?.SendInput(out_char);

            // Signal that I/O is ready (wakes up WaitForIO)
            // (old: SetIOReady(). There is no such signal here; see the constructor.)
        }

        /// <summary>
        /// Override to handle console key presses.
        /// </summary>
        public void ConsoleKeyPressed(ConsoleKeyInfo k)
        {
            // Send to SINTRAN console
            _sintranConsole?.SendInput(k.KeyChar);
        }

        /// <summary>
        /// Send a string to SINTRAN console (useful for scripted input).
        /// </summary>
        public void SendConsoleInput(string input)
        {
            _sintranConsole?.SendInput(input);
        }

        /// <summary>
        /// Get captured console output.
        /// </summary>
        public string GetConsoleOutput()
        {
            return _sintranConsole?.GetOutput() ?? string.Empty;
        }

        #endregion
#endif
    }
}
