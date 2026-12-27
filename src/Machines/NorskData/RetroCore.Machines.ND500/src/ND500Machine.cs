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
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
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
    [Machine(
        FolderName = "ND500",
        WindowTitle = "ND-500 Emulator",
        ScreenWidth = 640,
        ScreenHeight = 480)]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Program files (.dom, .seg, .bin)")]
    [MediaDirectory(MachineMediaType.SaveStates, "SaveStates", "Save state files")]
    public class ND500Machine : MachineWithConfig
    {
        CpuND500 cpu500;
        InterruptInfo ii = new InterruptInfo();
        MachineMemory mem;
        bool _domLoaded = false;

#if SINTRAN_EMULATION
        BlockingConsoleIO? _sintranConsole;
#endif

        public ND500Machine(MachineEnvironment env, string configID = "", TerminalType termType = TerminalType.TDV2200)
            : base(env, configID, termType)
        {
            // Create memory system (16MB RAM - ND-500 typical configuration)
            // 16MB = 0x1000000 bytes = 8192 pages of 2KB each
            mem = new GenericMachineMemory(0x1000000);

            // Create SystemBus adapter
            systemBus = new SystemBusAdapter(mem);

            // Initialize CPU with system bus (pass null for regs, CPU creates its own)
            cpu500 = new CpuND500(null, systemBus);
            base.cpu = cpu500;
            cpu500.OnClockOut += Cpu_OnClockOut;

            // Set CPU clock speed to actual ND-500 frequency (40MHz)
            // This enables CpuBase throttling for accurate timing and debugger compatibility
            // ClockSpeed=0 disables throttling causing lock contention issues with debugger
            cpu500.ClockSpeed = 40_000_000.0f;

            // Set cycles per frame for terminal-based machine
            // Without this, EmulationService calculates ClockSpeed/50 = 800,000 cycles
            // which holds the lock too long for debugger operations
            cycles_pr_frame = 10000;

            // Start in HALT state until a DOM file is loaded
            cpu500.SetStopMode(cpu500.StopMode | StopMode.HALT);

#if SINTRAN_EMULATION
            // Enable I/O wait signal for efficient blocking I/O
            EnableIOWaitSignal();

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
            base.WindowTitle = "ND-500";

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

        private void Cpu_OnClockOut(bool state)
        {
            ClockIO();
        }

        private void ClockIO()
        {
            ii.Clear();

            // Clock all devices/memory
            mem.Clock(ii);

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
            cpu?.Reset();
            mem?.Reset();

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
        public override bool HasPendingIO => cpu500?.SintranEmulation?.HasPendingIO ?? false;

        /// <summary>
        /// Check if the pending SINTRAN I/O operation is ready to resume.
        /// Called by MachineBase.Run() when WAIT flag is set and HasPendingIO is true.
        /// </summary>
        public override bool IsIOReady() => cpu500?.SintranEmulation?.IsIOReady() ?? false;

        /// <summary>
        /// Resume the pending SINTRAN I/O operation.
        /// Called by MachineBase.Run() when IsIOReady() returns true.
        /// </summary>
        public override void ResumeIO()
        {
            var sintran = cpu500?.SintranEmulation;
            var regs = cpu500?.Registers;

            if (sintran == null || regs == null) return;

            // Clear the I/O ready signal before resuming (reset for next wait cycle)
            ClearIOReady();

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
        public override void AddKeyboardChar(char key)
        {
            // DEBUG: Trace keyboard input
            Logger.Log($"[ND500] AddKeyboardChar: '{key}' (0x{(int)key:X2}), _sintranConsole={(_sintranConsole != null ? "OK" : "NULL")}", Logger.LogLevel.Debug);

            // Send keyboard input to SINTRAN console
            _sintranConsole?.SendInput(key);

            // Signal that I/O is ready (wakes up WaitForIO)
            SetIOReady();
        }

        /// <summary>
        /// Override for serial data output.
        /// In graphics mode (SDL), keyboard input flows through terminal emulator:
        /// SDLKeyDown → TerminalKeyPressed → SerialDataOutput → here
        /// This is the primary input path for graphics mode.
        /// </summary>
        public override void SerialDataOutput(char out_char)
        {
            // Send keyboard input to SINTRAN console
            _sintranConsole?.SendInput(out_char);

            // Signal that I/O is ready (wakes up WaitForIO)
            SetIOReady();
        }

        /// <summary>
        /// Override to handle console key presses.
        /// </summary>
        public override void ConsoleKeyPressed(ConsoleKeyInfo k)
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
