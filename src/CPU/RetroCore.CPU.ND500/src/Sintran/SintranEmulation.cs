//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Intercepts calls to segment 31 (37 octal) and executes
    /// SINTRAN monitor functions.
    ///
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    ///
    /// Address format for segment 31 calls:
    /// - Bits 31-27: Segment number (31 = 0x1F)
    /// - Bits 26-0: Byte offset (IS the MON number directly, no multiplication)
    ///
    /// K flag convention:
    /// - K=0 (false): Operation successful
    /// - K=1 (true): Error occurred (check IF K GO)
    /// </summary>
    public partial class SintranEmulation
    {
        #region Static Configuration

        /// <summary>Current MON logging level.</summary>
        private static MonLogLevel _logLevel = MonLogLevel.Info;

        /// <summary>Behavior when unimplemented MON is called.</summary>
        /// <remarks>
        /// DEFAULT IS Continue: log the call in full and hand the caller an error, rather than
        /// stopping the machine. Halting was the old default and it turned every missing call into
        /// a dead run, even for programs that check the K flag and cope perfectly well. Set it to
        /// Halt from the shell (MON-UNIMPLEMENTED HALT) when you WANT the run to stop at the first
        /// gap - that is the right setting when you are hunting for what to implement next.
        /// See DOCS\ND500_MON_PORT_DISAGREEMENTS.md #3.
        /// </remarks>
        private static MonUnimplBehavior _unimplBehavior = MonUnimplBehavior.Continue;

        /// <summary>Behavior when in-progress MON is called.</summary>
        private static MonUnimplBehavior _inProgressBehavior = MonUnimplBehavior.Continue;

        /// <summary>Get or set the MON logging level.</summary>
        public static MonLogLevel LogLevel
        {
            get => _logLevel;
            set => _logLevel = value;
        }

        /// <summary>Get or set behavior when unimplemented MON is called.</summary>
        public static MonUnimplBehavior UnimplBehavior
        {
            get => _unimplBehavior;
            set => _unimplBehavior = value;
        }

        /// <summary>Get or set behavior when in-progress MON is called.</summary>
        public static MonUnimplBehavior InProgressBehavior
        {
            get => _inProgressBehavior;
            set => _inProgressBehavior = value;
        }

        #endregion

        private readonly CpuND500 _cpu;
        private readonly Registers _regs;
        private readonly Dictionary<int, MonitorFunction> _monitorDictionary;

        // File system tables
        private readonly OpenFileTable _openFileTable;
        private readonly ReservationTable _reservationTable;
        private readonly TerminalStateManager _terminalStateManager;
        private IConsoleIO? _consoleIO;

        // Command buffer - stores last command input from terminal
        private string _commandBuffer = string.Empty;
        private int _commandBufferPos = 0;

        // Pending I/O state for yield/resume mechanism
        private PendingIOState _pendingIO;

        /// <summary>
        /// Read one character from the command buffer (device 0).
        /// Returns -1 only when reading PAST the terminating CR.
        /// </summary>
        /// <remarks>
        /// Device 0 = the SINTRAN command buffer = the INVOCATION command line, which is ALWAYS
        /// terminated by CR (015B / 0x0D). Byte-proven in the L07 command processor (nd500x
        /// mon_file_table.c mon_read_command_buffer_char, its comment carries the 050773 SAA 15 ->
        /// SBYT evidence): the buffer a program reads via 1B INBT ends in CR - never raw EOF. A
        /// program launched with NO arguments still reads a lone CR. Returning EOF at end-of-buffer
        /// instead made the ND LINKER busy-spin reading device 0 (its resident line reader waits
        /// for the CR that terminates its - empty - invocation line; the C measured 20,088
        /// consecutive 1B INBT retries at PC=0xB004E759, and OUR runaway was the same loop at
        /// PC=0xB004E762 for 50M steps: LINKER-B01 never bannered). The -1 past the CR is only
        /// reached if a program reads BEYOND the terminator, which the linker does not; the C
        /// treats that as a terminal-style suspend (see INBT). [LINKER-B01 fix 2026-08-09]
        /// </remarks>
        protected int ReadCommandBufferChar()
        {
            string buf = _commandBuffer ?? string.Empty;
            if (_commandBufferPos < buf.Length)
            {
                return buf[_commandBufferPos++];
            }

            // Stored bytes exhausted: deliver exactly one synthetic terminating CR if the line
            // did not already end in one, THEN (only past it) signal end-of-line.
            if (_commandBufferPos == buf.Length && (buf.Length == 0 || buf[buf.Length - 1] != '\r'))
            {
                _commandBufferPos++;   // consume the synthetic terminating CR
                return '\r';
            }
            return -1;  // reading PAST the CR
        }

        /// <summary>
        /// Reset command buffer position to start (for new program execution).
        /// </summary>
        public void ResetCommandBufferPosition()
        {
            _commandBufferPos = 0;
        }

        /// <summary>
        /// Delegate for MON call execution events.
        /// </summary>
        /// <param name="monNumber">MON number</param>
        /// <param name="name">MON name</param>
        /// <param name="success">Whether execution succeeded</param>
        public delegate void MonitorCallExecutedHandler(int monNumber, string name, bool success);

        /// <summary>
        /// Event raised when a MON call is executed (for debugging/logging).
        /// </summary>
        public event MonitorCallExecutedHandler OnMonitorCallExecuted;

        public SintranEmulation(CpuND500 cpu)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = cpu.Registers;
            _monitorDictionary = new Dictionary<int, MonitorFunction>();

            // Initialize file system tables
            _openFileTable = new OpenFileTable();

            // Closing a file that is connected as a segment must flush the segment's pages back to
            // the host file first, or everything the program wrote through the mapping is lost.
            // Routed as a hook so the file table stays free of MMU knowledge.
            _openFileTable.SegmentWriteBack = (segment, hostPath) =>
            {
                _cpu.WriteBackFileSegment((byte)_regs.CED, segment, hostPath);
                _cpu.ReleaseFileSegment((byte)_regs.CED, segment);
            };

            _reservationTable = new ReservationTable();
            _terminalStateManager = new TerminalStateManager();
            // ConsoleIO must be set by the machine (e.g., BlockingConsoleIO)
            // before any terminal I/O MON calls are executed

            InitializeMonitorCalls();
        }

        /// <summary>
        /// Get the open file table.
        /// </summary>
        public OpenFileTable OpenFileTable => _openFileTable;

        /// <summary>
        /// Get the reservation table.
        /// </summary>
        public ReservationTable ReservationTable => _reservationTable;

        /// <summary>
        /// Get the terminal state manager (for break/echo strategies).
        /// </summary>
        public TerminalStateManager TerminalStateManager => _terminalStateManager;

        /// <summary>
        /// Get or set the console I/O handler.
        /// Must be set before any terminal I/O MON calls (INBT, OUTBT, DVINST, etc.).
        /// Use BlockingConsoleIO for GUI/interactive mode, QueuedConsoleIO for unit tests.
        /// </summary>
        /// <summary>
        /// True when a console has been installed.
        /// </summary>
        /// <remarks>
        /// <see cref="ConsoleIO"/> THROWS when nothing is configured, which is right for a MON call
        /// that cannot do its job without one. Callers that legitimately need to ask - a MODE script
        /// swapping the console out and back has to know whether there was one to restore - need a
        /// question they can ask without catching an exception.
        /// </remarks>
        public bool HasConsoleIO => _consoleIO != null;

        /// <exception cref="InvalidOperationException">Thrown when accessed before being set.</exception>
        public IConsoleIO ConsoleIO
        {
            get => _consoleIO ?? throw new InvalidOperationException(
                "ConsoleIO not configured. Set SintranEmulation.ConsoleIO to BlockingConsoleIO " +
                "or QueuedConsoleIO before using terminal I/O MON calls.");
            set => _consoleIO = value;
        }

        /// <summary>
        /// Runs a SINTRAN command as a NESTED program, re-entrantly, sharing this file table.
        /// </summary>
        /// <param name="command">Command text, e.g. "NC-A" or "CAT-CAT5-B".</param>
        /// <returns>
        /// 0 when the program ran to completion, a NEGATIVE value when the name is not a known
        /// program (the caller then falls back to a benign success), and a POSITIVE value when the
        /// program ran but failed.
        /// </returns>
        public delegate int Nd500ExecuteCommandHandler(string command);

        /// <summary>
        /// Optional runner used by MON 317B UECOM to execute a nested program.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Mirrors nd500x's mon_set_execute_command: the monitor-call layer deliberately does NOT
        /// know how to run a program. The frontend - the shell - registers a runner that resolves
        /// the name, snapshots the caller's state (see CpuND500.SaveStateForNestedRun), loads and
        /// runs the child, then restores. Until something registers one, 317B logs the command and
        /// returns benign success, exactly as the C stub does.
        /// </para>
        /// <para>
        /// The runner is responsible for the file-table generation push/pop around the child, so
        /// the child's MON 0B LEAVE closes only its OWN files.
        /// </para>
        /// </remarks>
        public Nd500ExecuteCommandHandler ExecuteCommandHook { get; set; }

        /// <summary>
        /// Set the base directory for file operations.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="Initialize"/> says it must be called AFTER this is set, because it opens
        /// scratch file 64 under whatever root is current. CpuND500 initializes in its constructor,
        /// long before a front end knows the root (the ND500 command's <c>--root=</c> is parsed
        /// later), so in practice that ordering CANNOT be honoured.
        /// </para>
        /// <para>
        /// So rather than leave a contract nothing can keep, changing the root here re-opens
        /// scratch 64 underneath it. Without this, file 64 stays anchored to the process working
        /// directory: every program gets it for free, and MON 412B FSCNT then maps a file living
        /// somewhere the SINTRAN root does not cover. That is how LED trapped 44B - its first FSCNT
        /// could not build the backing segment, so the write that followed hit a read-only page.
        /// </para>
        /// <para>
        /// Closing a scratch entry deletes its host file, which is what we want: the stray
        /// SCRATCH64 under the old root is removed rather than left behind.
        /// </para>
        /// </remarks>
        public string FileBaseDirectory
        {
            get => _openFileTable.BaseDirectory;
            set
            {
                // Nothing to do if the root is unchanged - and re-opening on every assignment would
                // needlessly throw away a scratch file a program may already be using.
                if (string.Equals(_openFileTable.BaseDirectory, value, StringComparison.Ordinal)) return;

                _openFileTable.BaseDirectory = value;

                if (IsInitialized && AutoScratchFile64)
                {
                    _openFileTable.Close(DeviceClassification.FileNumberMin);
                    int result = _openFileTable.OpenScratchFile64();
                    if (result < 0)
                    {
                        Logger.Log($"MON: Warning: could not re-open scratch file 64 under '{value}'", Logger.LogLevel.Warning);
                    }
                }
            }
        }

        /// <summary>
        /// Current SINTRAN user for paths without explicit (USER) prefix.
        /// Default: "GUEST"
        ///
        /// This wraps SintranPath.CurrentUser for convenience.
        /// Example: "FILE:DATA" becomes "{FileBaseDirectory}/{CurrentUser}/FILE.DATA"
        /// </summary>
        public string CurrentUser
        {
            // (The value now lives in this processor's own file table, see SintranPath.DefaultUser.)
            get => _openFileTable.CurrentUser;
            set => _openFileTable.CurrentUser = value ?? FileSystem.SintranPath.DefaultUser;
        }

        /// <summary>
        /// Whether to automatically open scratch file 64 on initialization.
        /// Default: true (matches SINTRAN III behavior).
        /// </summary>
        public bool AutoScratchFile64 { get; set; } = true;

        /// <summary>
        /// Optional fixed "wall clock" for reproducible runs.
        ///
        /// Default (null) = use the real host clock (DateTime.Now / file timestamps /
        /// Environment.TickCount) so an interactive machine shows the real date+time.
        ///
        /// When set to a fixed instant, EVERY SINTRAN time/date source becomes that
        /// instant so a run is bit-for-bit reproducible: MON 113B CLOCK, MON 114B TUSED
        /// (returns 0 elapsed), MON 142B ERMON, MON 503B DVINST, and the host-file
        /// creation/access/write timestamps that MON 41B ROBJE surfaces to the program.
        ///
        /// This exists because NC (and the cross-emulator PC diff against nd500x) is
        /// perturbed by wall-clock jitter: NC reads TUSED/CLOCK and formats the elapsed
        /// compile time, so two otherwise identical runs diverge by a handful of
        /// instructions purely from the host clock. A deterministic clock removes that
        /// so the ONLY remaining run-to-run difference is a genuine emulator bug.
        ///
        /// Static because the file layer (OpenFileTable) and the MON handlers all need
        /// the same instant without threading a clock reference through every call site.
        /// </summary>
        public static DateTime? DeterministicClock = null;

        /// <summary>
        /// The emulated "now" every SINTRAN time/date source must use: the fixed
        /// <see cref="DeterministicClock"/> when set, otherwise the real host clock.
        /// </summary>
        internal static DateTime EmulatedNow => DeterministicClock ?? DateTime.Now;

        /// <summary>
        /// Whether Initialize() has been called.
        /// </summary>
        public bool IsInitialized { get; private set; }

        #region I/O Wait State (Yield/Resume Mechanism)

        /// <summary>
        /// Check if there's a pending I/O operation waiting to resume.
        /// </summary>
        public bool HasPendingIO => _pendingIO != null;

        /// <summary>
        /// Get the type of pending I/O (for EmulationService to check).
        /// </summary>
        public PendingIOType PendingIOTypeValue => _pendingIO?.Type ?? PendingIOType.None;

        /// <summary>
        /// Check if the pending I/O operation is ready to resume.
        /// Called by EmulationService to determine if we should resume vs render frame.
        /// </summary>
        public bool IsIOReady()
        {
            if (_pendingIO == null) return false;

            switch (_pendingIO.Type)
            {
                case PendingIOType.ConsoleInput:
                    return _consoleIO?.IsInputAvailable() ?? false;

                case PendingIOType.FileRead:
                    return true;  // File reads are always "ready" (synchronous in our implementation)

                case PendingIOType.FileWrite:
                    return true;  // File writes are always "ready" (synchronous)

                default:
                    return false;
            }
        }

        /// <summary>
        /// Resume the pending I/O operation.
        /// Called when IsIOReady() returns true.
        /// </summary>
        public MonitorCallResult ResumeIO()
        {
            if (_pendingIO == null)
                throw new InvalidOperationException("No pending I/O to resume");

            var state = _pendingIO;
            _pendingIO = null;  // Clear before resuming (handler may yield again)

            // Dispatch to appropriate MON handler's Resume method
            switch (state.MonNumber)
            {
                case 1:    // INBT - device 0 command buffer exhausted, or terminal with no input
                    return ResumeINBT(state);

                case 503:  // DVINST
                    return ResumeDVINST(state);

                // Add other MON calls as they need yield/resume support
                default:
                    throw new InvalidOperationException($"No resume handler for MON {state.MonNumber}");
            }
        }

        /// <summary>
        /// Set pending I/O state (called by MON handlers when yielding).
        /// </summary>
        public void SetPendingIO(PendingIOState state)
        {
            _pendingIO = state;
        }

        /// <summary>
        /// Clear any pending I/O state (e.g., on reset or shutdown).
        /// </summary>
        public void ClearPendingIO()
        {
            _pendingIO = null;
        }

        /// <summary>
        /// Set the return address for the pending I/O operation.
        /// Called by HandleIndirectSegmentCall when MON call yields.
        /// </summary>
        public void SetPendingReturnAddress(uint returnAddress)
        {
            if (_pendingIO != null)
            {
                _pendingIO.ReturnAddress = returnAddress;
            }
        }

        /// <summary>
        /// Get the return address for resuming after I/O completes.
        /// </summary>
        public uint GetPendingReturnAddress()
        {
            return _pendingIO?.ReturnAddress ?? 0;
        }

        /// <summary>
        /// Resume a suspended INBT. Device 0 (command buffer exhausted past its terminating CR):
        /// refill the buffer with the NEXT LINE from the console, then re-execute the read.
        /// Any other (terminal) device: just re-execute the read - input is now available.
        /// </summary>
        /// <remarks>
        /// The port of nd500x's shell_feed_command_line (nd500x_shell.c): real SINTRAN refills a
        /// background program's command buffer with the next line from the command input device -
        /// the terminal (or the MODE stream feeding it). One line is pulled from ConsoleIO
        /// (echoing it like SINTRAN does), installed as the new command buffer content, and the
        /// INBT re-executes - its retry then reads the fresh line's bytes ending in the synthetic
        /// CR. Deliberately reads the console LINE-wise here rather than falling through to
        /// console reads inside INBT itself: that would steal bytes from programs that interleave
        /// device-0 polls with device-1/DVINST reads (the ND linker) and from MODE script
        /// streams. On console EOF nothing can ever arrive - end the run honestly (batch end)
        /// instead of re-suspending forever. [LINKER-B01 fix 2026-08-09]
        /// </remarks>
        private MonitorCallResult ResumeINBT(PendingIOState state)
        {
            // Resume decision, port of nd500x shell_wait_input_resume (nd500x_shell.c): device 0
            // refills the command buffer from the console; any OTHER device just re-executes the
            // read - the pump only calls ResumeIO once IsInputAvailable() is true, so the retried
            // INBT consumes the waiting byte directly (and yields again if it raced away).
            uint deviceNo = state.ArgAddresses != null && state.ArgAddresses.Length > 0
                ? ReadMemory32(state.ArgAddresses[0]) : 0;
            if (deviceNo != 0)
            {
                MonitorCallResult retriedRead = INBT(state.ArgCount, state.ArgAddresses);
                // K applied here for the same reason as the device-0 path below: the shell pump
                // discards the resume result.
                _regs.ST.K = retriedRead.KFlag;
                return retriedRead;
            }
            var sb = new System.Text.StringBuilder();
            bool sawAny = false;
            while (true)
            {
                int c = _consoleIO?.ReadChar() ?? -1;
                if (c < 0)
                {
                    if (!sawAny)
                    {
                        return MonitorCallResult.CreateHalt("MON 1B INBT - console EOF while waiting for a command line (batch end)");
                    }
                    break;                       // EOF mid-line: deliver what we have
                }
                sawAny = true;
                if (c == '\r' || c == '\n') break;
                sb.Append((char)c);
                _consoleIO?.WriteChar(c);        // echo, like SINTRAN
            }
            _consoleIO?.WriteChar('\r');         // echo the line terminator
            _consoleIO?.WriteChar('\n');

            SetCommandBuffer(sb.ToString());     // resets the read position; the retry reads it
            MonitorCallResult retried = INBT(state.ArgCount, state.ArgAddresses);

            // The SHELL's pump (Nd500MachineShell.RunUntilHalt) discards the resume result, so the
            // K flag must be applied here - the original CALLG path returned early on Pending and
            // never set it, and a stale K=1 from an earlier MON would read as an INBT error.
            // (ND500Machine.ResumeIO applies it again from the result; that is harmless.)
            _regs.ST.K = retried.KFlag;
            return retried;
        }

        /// <summary>
        /// Resume DVINST (MON 503) from I/O wait state.
        /// Called when console input becomes available after yielding.
        /// </summary>
        private MonitorCallResult ResumeDVINST(PendingIOState state)
        {
            // Restore state from the saved dictionary
            uint deviceNo = (uint)state.State["deviceNo"];
            uint maxBytes = (uint)state.State["maxBytes"];
            uint retCountAddr = (uint)state.State["retCountAddr"];
            uint bufferAddr = (uint)state.State["bufferAddr"];
            int breakStrat = (int)state.State["breakStrat"];
            int echoStrat = (int)state.State["echoStrat"];
            bool eightBitIO = (bool)state.State["eightBitIO"];
            uint bytesRead = (uint)state.State["bytesRead"];
            byte[] buffer = (byte[])state.State["buffer"];

            // Get terminal state for echo/break table lookups
            var termState = _terminalStateManager.Get(deviceNo);

            // Re-set blocking state for debugger visibility
            _cpu.EnterBlockingState(BlockingState.WaitingForInput, "MON 503 DVINST - resuming terminal input");

            try
            {
                // Continue the read loop from where we left off
                while (bytesRead < maxBytes)
                {
                    int ch = _consoleIO.ReadChar();
                    if (ch < 0)
                    {
                        // Check if console has been shut down (real EOF)
                        if (_consoleIO.IsShutdown)
                        {
                            break;
                        }

                        // Still no input - check for debugger pause
                        if ((_cpu.StopMode & StopMode.PAUSED) != 0)
                        {
                            break;
                        }

                        // YIELD again: Save state and return
                        // CRITICAL: Preserve ReturnAddress so we return to caller when I/O completes
                        SetPendingIO(new PendingIOState
                        {
                            Type = PendingIOType.ConsoleInput,
                            MonNumber = 503,
                            ArgAddresses = state.ArgAddresses,
                            ArgCount = state.ArgCount,
                            State = new System.Collections.Generic.Dictionary<string, object>
                            {
                                ["deviceNo"] = deviceNo,
                                ["maxBytes"] = maxBytes,
                                ["retCountAddr"] = retCountAddr,
                                ["bufferAddr"] = bufferAddr,
                                ["breakStrat"] = breakStrat,
                                ["echoStrat"] = echoStrat,
                                ["eightBitIO"] = eightBitIO,
                                ["bytesRead"] = bytesRead,
                                ["buffer"] = buffer
                            },
                            OriginalPC = state.OriginalPC,
                            StartTime = state.StartTime,
                            ReturnAddress = state.ReturnAddress
                        });

                        // Return pending (CPU should NOT continue to caller yet)
                        return MonitorCallResult.CreatePending();
                    }

                    // Store character in buffer
                    // Let the calling program handle backspace/delete/control characters
                    // (NC uses BreakStrat=1 and MaxNo=1 to handle its own line editing)
                    buffer[bytesRead++] = (byte)ch;

                    // Echo based on strategy
                    if (ShouldEchoCharEx((byte)ch, echoStrat, termState, eightBitIO))
                    {
                        _consoleIO.WriteChar(ch);
                    }

                    // Check for break character based on strategy
                    if (IsBreakCharEx((byte)ch, breakStrat, termState, eightBitIO))
                    {
                        break;
                    }
                }
            }
            finally
            {
                // Clear blocking state when done
                _cpu.ClearBlockingState();
            }

            // Write buffer to emulator memory
            for (uint i = 0; i < bytesRead; i++)
            {
                WriteMemory8(bufferAddr + i, buffer[i]);
            }

            // Return number of bytes read
            WriteMemory32(retCountAddr, bytesRead);

            // Log completion
            if (bytesRead > 0)
            {
                int displayLen = (int)System.Math.Min(bytesRead, 64);
                char[] displayBuf = new char[displayLen];
                for (int i = 0; i < displayLen; i++)
                {
                    byte c = buffer[i];
                    displayBuf[i] = (c >= 0x20 && c < 0x7F) ? (char)c : '.';
                }
                string content = new string(displayBuf);
                Logger.Log($"MON 503B [DVINST]: RESUME complete: Read {bytesRead} bytes: \"{content}\"", Logger.LogLevel.Debug);
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }

        #endregion

        /// <summary>
        /// Initialize the SINTRAN emulation file system.
        ///
        /// This should be called after setting configuration properties
        /// like FileBaseDirectory and AutoScratchFile64.
        ///
        /// Per SINTRAN III documentation, file 64 is automatically opened
        /// when a program starts. This scratch file is used by compilers
        /// (Pascal CAT) and other programs for temporary buffering.
        /// </summary>
        public void Initialize()
        {
            if (IsInitialized)
            {
                Logger.Log("MON: SintranEmulation already initialized", Logger.LogLevel.Debug);
                return;
            }

            // Open default scratch file 64 if enabled
            if (AutoScratchFile64)
            {
                int result = _openFileTable.OpenScratchFile64();
                if (result < 0)
                {
                    Logger.Log($"MON: Warning: Failed to open default scratch file 64", Logger.LogLevel.Warning);
                }
            }

            IsInitialized = true;
            Logger.Log("MON: SINTRAN emulation initialized", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Shutdown the SINTRAN emulation, closing all open files.
        ///
        /// Scratch files are automatically deleted when closed.
        /// </summary>
        public void Shutdown()
        {
            if (!IsInitialized)
            {
                return;
            }

            // Close all scratch files first (they get deleted)
            _openFileTable.CloseAllScratchFiles();

            // Reset file table (closes any remaining files)
            _openFileTable.Reset();

            // Reset reservations
            _reservationTable.Reset();

            IsInitialized = false;
            Logger.Log("MON: SINTRAN emulation shutdown complete", Logger.LogLevel.Machine);
        }

        #region MON Call Execution

        /// <summary>
        /// Execute a SINTRAN monitor call.
        /// Called when a CALL/CALLG instruction targets segment 31.
        /// </summary>
        /// <param name="monNumber">Monitor call number (byte offset IS the MON number directly)</param>
        /// <param name="argCount">Number of arguments passed by CALLG</param>
        /// <param name="argAddresses">Effective addresses of arguments (memory locations)</param>
        /// <returns>Result of the monitor call</returns>
        public MonitorCallResult ExecuteMonitorCall(int monNumber, uint argCount, uint[] argAddresses)
        {
            // WHO ANSWERED THE MON CALL? Every call that reaches here was answered by THIS C#
            // layer, not by real SINTRAN over the bus/octobus - so it does not count toward the
            // project goal. Announce it once, loudly, and count it so a harness can assert zero.
            // See EmulatedMonPathMarker for why this is unconditional and not log-level gated.
            EmulatedMonPathMarker.NoteEmulatedMonitorCall(monNumber);

            if (!_monitorDictionary.TryGetValue(monNumber, out MonitorFunction mf))
            {
                // CRITICAL: Undefined MON call
                string msg = $"UNDEFINED MON {monNumber} (0{Convert.ToString(monNumber, 8)}) at PC=0x{_regs.PC:X8}";
                LogMon(MonLogLevel.Error, msg);
                throw new UndefinedMonitorCallException(monNumber, (int)argCount);
            }

            // Entry logging removed - implementation files log with input/output values
            // Format: MON {OctalString} [{Name} / {LongName}]: {params} -> {result}

            // Log parameters at debug level
            if (_logLevel >= MonLogLevel.Debug && argCount > 0)
            {
                LogMonArguments(argCount, argAddresses);
            }

            // Check if handler is implemented
            if (mf.Handler == null)
            {
                return HandleUnimplementedMon(monNumber, mf, argCount, argAddresses);
            }

            // Check status for in-progress MON
            if (mf.Status == MonImplStatus.InProgress && _inProgressBehavior != MonUnimplBehavior.Continue)
            {
                LogMon(MonLogLevel.Warn, $"MON {mf.OctalString} [{mf.Name} / {mf.LongName}]: Warning: In-progress implementation");
                if (_inProgressBehavior == MonUnimplBehavior.Break)
                {
                    // Log warning for break request (debugger integration can check this)
                    LogMon(MonLogLevel.Warn, $"MON {mf.OctalString} [{mf.Name} / {mf.LongName}]: Break requested");
                }
            }

            // Execute the handler with CALLG parameters
            MonitorCallResult result = mf.Handler.Invoke(argCount, argAddresses);

            // Log exit at debug level
            if (_logLevel >= MonLogLevel.Debug)
            {
                string kStr = result.KFlag ? "K=1 (error)" : "K=0 (success)";
                LogMon(MonLogLevel.Debug, $"MON {mf.OctalString} [{mf.Name} / {mf.LongName}]: -> {kStr}");
            }

            // Raise event for monitoring
            OnMonitorCallExecuted?.Invoke(monNumber, mf.Name, result.Success);

            return result;
        }

        /// <summary>
        /// Handle a MON call that has no handler delegate at all.
        /// </summary>
        /// <remarks>
        /// There are two ways a call can be unimplemented: no delegate in the dispatch table (this
        /// path), or a stub handler file that runs, logs its inputs and gives up. BOTH now end up in
        /// the same place - <see cref="UnimplementedMon"/> in SintranEmulation.Unimplemented.cs - so
        /// the logging and the abort-or-carry-on setting are identical either way.
        /// </remarks>
        private MonitorCallResult HandleUnimplementedMon(int monNumber, MonitorFunction mf, uint argCount, uint[] argAddresses)
        {
            return UnimplementedMon(monNumber, mf.Name, argCount, argAddresses);
        }

        /// <summary>
        /// Log MON call arguments.
        /// </summary>
        private void LogMonArguments(uint argCount, uint[] argAddresses)
        {
            for (int i = 0; i < argCount && i < argAddresses.Length; i++)
            {
                uint addr = argAddresses[i];
                uint value = 0;
                int signedValue = 0;
                try
                {
                    value = ReadMemory32(addr);
                    signedValue = (int)value;
                }
                catch
                {
                    // Memory read failed
                }
                LogMon(MonLogLevel.Debug, $"  Arg[{i}] @ 0x{addr:X8} = 0x{value:X8} ({signedValue})");
            }
        }

        /// <summary>
        /// Log a MON-related message if level is enabled.
        /// </summary>
        private static void LogMon(MonLogLevel level, string message)
        {
            if (level <= _logLevel)
            {
                Logger.LogLevel loggerLevel = level switch
                {
                    MonLogLevel.Error => Logger.LogLevel.Error,
                    MonLogLevel.Warn => Logger.LogLevel.Warning,
                    MonLogLevel.Info => Logger.LogLevel.Machine,
                    MonLogLevel.Debug => Logger.LogLevel.Debug,
                    MonLogLevel.Trace => Logger.LogLevel.Debug,
                    _ => Logger.LogLevel.Debug
                };
                Logger.Log(message, loggerLevel);
            }
        }

        /// <summary>
        /// Log a MON call with standard format: MON {octal}B [{Short} / {Long}]: {message}
        /// Use this for all MON implementation logging to ensure consistency.
        /// </summary>
        /// <param name="octal">Octal number string (e.g., "11", "143")</param>
        /// <param name="shortName">Short mnemonic (e.g., "TIME", "RSIO")</param>
        /// <param name="longName">Long descriptive name (e.g., "GetBasicTime", "ExecutionInfo")</param>
        /// <param name="message">The log message with input/output values</param>
        /// <param name="level">Log level (default: Machine)</param>
        protected void LogMonCall(string octal, string shortName, string longName, string message, Logger.LogLevel level = Logger.LogLevel.Machine)
        {
            Logger.Log($"MON {octal}B [{shortName} / {longName}]: {message}", level);
        }

        /// <summary>
        /// Log a MON call with standard format using int octal number.
        /// </summary>
        protected void LogMonCall(int octalNum, string shortName, string longName, string message, Logger.LogLevel level = Logger.LogLevel.Machine)
        {
            string octal = System.Convert.ToString(octalNum, 8);
            Logger.Log($"MON {octal}B [{shortName} / {longName}]: {message}", level);
        }

        #endregion

        #region Query Methods

        /// <summary>
        /// Check if a monitor call number is defined (implemented or not).
        /// </summary>
        public bool IsMonitorCallDefined(int monNumber)
        {
            return _monitorDictionary.ContainsKey(monNumber);
        }

        /// <summary>
        /// Check if a monitor call has an implementation.
        /// </summary>
        public bool IsMonitorCallImplemented(int monNumber)
        {
            return _monitorDictionary.TryGetValue(monNumber, out MonitorFunction mf) && mf.Handler != null;
        }

        /// <summary>
        /// Get information about a monitor call.
        /// </summary>
        public MonitorFunction GetMonitorFunction(int monNumber)
        {
            _monitorDictionary.TryGetValue(monNumber, out MonitorFunction mf);
            return mf;
        }

        /// <summary>
        /// Get information about a monitor call by name.
        /// </summary>
        public MonitorFunction GetMonitorFunctionByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            string upperName = name.ToUpperInvariant();
            foreach (KeyValuePair<int, MonitorFunction> kvp in _monitorDictionary)
            {
                if (kvp.Value.Name.ToUpperInvariant() == upperName ||
                    kvp.Value.LongName.ToUpperInvariant() == upperName)
                {
                    return kvp.Value;
                }
            }
            return null;
        }

        /// <summary>
        /// Get total count of registered MON calls.
        /// </summary>
        public int GetTotalCount()
        {
            return _monitorDictionary.Count;
        }

        /// <summary>
        /// Count MON calls by implementation status.
        /// </summary>
        public int CountByStatus(MonImplStatus status)
        {
            int count = 0;
            foreach (KeyValuePair<int, MonitorFunction> kvp in _monitorDictionary)
            {
                if (kvp.Value.Status == status)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// Get list of MON calls by implementation status.
        /// </summary>
        public List<MonitorFunction> GetByStatus(MonImplStatus status)
        {
            List<MonitorFunction> result = new List<MonitorFunction>();
            foreach (KeyValuePair<int, MonitorFunction> kvp in _monitorDictionary)
            {
                if (kvp.Value.Status == status)
                {
                    result.Add(kvp.Value);
                }
            }
            // Sort by ID
            result.Sort((a, b) => a.Id.CompareTo(b.Id));
            return result;
        }

        /// <summary>
        /// Get implementation status summary string.
        /// </summary>
        public string GetStatusSummary()
        {
            int total = GetTotalCount();
            int validated = CountByStatus(MonImplStatus.Validated);
            int inProgress = CountByStatus(MonImplStatus.InProgress);
            int notImpl = CountByStatus(MonImplStatus.NotImplemented);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"MON Call Implementation Status:");
            sb.AppendLine($"  Total registered: {total}");
            sb.AppendLine($"  Validated:        {validated} ({100.0 * validated / total:F1}%)");
            sb.AppendLine($"  In Progress:      {inProgress} ({100.0 * inProgress / total:F1}%)");
            sb.AppendLine($"  Not Implemented:  {notImpl} ({100.0 * notImpl / total:F1}%)");
            return sb.ToString();
        }

        /// <summary>
        /// Get list of MON calls as formatted string.
        /// </summary>
        public string GetListByStatus(MonImplStatus status)
        {
            List<MonitorFunction> list = GetByStatus(status);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"MON calls with status {status}: ({list.Count} total)");
            for (int i = 0; i < list.Count; i++)
            {
                MonitorFunction mf = list[i];
                sb.AppendLine($"  {mf.OctalString,-6} {mf.Name,-10} {mf.LongName}");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Get detailed info about a MON call.
        /// </summary>
        public string GetMonitorCallInfo(int monNumber)
        {
            MonitorFunction mf = GetMonitorFunction(monNumber);
            if (mf == null)
            {
                return $"MON {monNumber} (0{Convert.ToString(monNumber, 8)}) is not defined";
            }
            return mf.GetInfoString();
        }

        #endregion

        #region Registration Methods

        /// <summary>
        /// Add a monitor function definition to the dictionary.
        /// Status is inferred: handler present = InProgress, no handler = NotImplemented.
        /// Use the overload with explicit status parameter to set Validated status.
        /// </summary>
        protected void AddMonitorFunction(
            string octNum,
            string name,
            string longName,
            MonitorFunctionType functionType,
            string description,
            string brf,
            MonitorDelegate? handler = null,
            MonitorDelegate? traceHandler = null)
        {
            // Infer status from handler presence
            MonImplStatus status = handler != null ? MonImplStatus.InProgress : MonImplStatus.NotImplemented;
            AddMonitorFunction(octNum, name, longName, functionType, description, brf, status, handler, traceHandler);
        }

        /// <summary>
        /// Add a monitor function definition with explicit status.
        /// </summary>
        protected void AddMonitorFunction(
            string octNum,
            string name,
            string longName,
            MonitorFunctionType functionType,
            string description,
            string brf,
            MonImplStatus status,
            MonitorDelegate handler,
            MonitorDelegate? traceHandler = null)
        {
            int num = ParseOctal(octNum);
            if (num < 0)
            {
                throw new ArgumentException($"Invalid octal number: {octNum}");
            }

            string octalString = octNum + "B";
            MonitorFunction mf = new MonitorFunction(
                (ushort)num, octalString, name, longName, functionType, description, brf,
                status, 0, string.Empty, handler, traceHandler, true, true);

            _monitorDictionary[mf.Id] = mf;
        }

        /// <summary>
        /// Add a monitor function definition with full metadata.
        /// </summary>
        protected void AddMonitorFunctionEx(
            string octNum,
            string name,
            string longName,
            MonitorFunctionType functionType,
            string description,
            string brf,
            MonImplStatus status,
            int paramCount,
            string paramsDescription,
            MonitorDelegate? handler = null,
            MonitorDelegate? traceHandler = null,
            bool nd100Compatible = true,
            bool nd500Compatible = true)
        {
            int num = ParseOctal(octNum);
            if (num < 0)
            {
                throw new ArgumentException($"Invalid octal number: {octNum}");
            }

            string octalString = octNum + "B";
            MonitorFunction mf = new MonitorFunction(
                (ushort)num, octalString, name, longName, functionType, description, brf,
                status, paramCount, paramsDescription, handler, traceHandler, nd100Compatible, nd500Compatible);

            _monitorDictionary[mf.Id] = mf;
        }

        /// <summary>
        /// Update the status of a MON call.
        /// </summary>
        public void SetMonitorCallStatus(int monNumber, MonImplStatus status)
        {
            if (_monitorDictionary.TryGetValue(monNumber, out MonitorFunction mf))
            {
                mf.Status = status;
            }
        }

        /// <summary>
        /// Parse an octal number string to integer.
        /// </summary>
        private static int ParseOctal(string octNum)
        {
            try
            {
                return Convert.ToInt32(octNum, 8);
            }
            catch
            {
                return -1;
            }
        }

        #endregion

        #region Helper Methods for MON Handlers

        /// <summary>
        /// Read a byte from the CPU's I1 register (low byte).
        /// Used by OUTBT and similar.
        /// </summary>
        protected byte GetOutputByte()
        {
            return (byte)(_regs.I1 & 0xFF);
        }

        /// <summary>
        /// Set input byte in A register (for ND-100 compatibility) or I1.
        /// </summary>
        protected void SetInputByte(byte value)
        {
            _regs.I1 = (_regs.I1 & 0xFFFFFF00u) | value;
        }

        /// <summary>
        /// Set I1 (W1) register directly - used for MON calls that return values in I1.
        /// </summary>
        protected void SetI1(uint value)
        {
            _regs.I1 = value;
        }

        /// <summary>
        /// Get I1 (W1) register value.
        /// </summary>
        protected uint GetI1()
        {
            return _regs.I1;
        }

        /// <summary>
        /// Read 32-bit memory at a virtual address.
        /// </summary>
        protected uint ReadMemory32(uint address)
        {
            return _cpu.ReadVirtualMemory32(address);
        }

        /// <summary>
        /// Write 32-bit memory at a virtual address.
        /// </summary>
        protected void WriteMemory32(uint address, uint value)
        {
            _cpu.WriteVirtualMemory32(address, value);
        }

        /// <summary>
        /// Write 16-bit memory at a virtual address (big-endian).
        /// Used for INTEGER (halfword) parameters.
        /// </summary>
        protected void WriteMemory16(uint address, ushort value)
        {
            // ND-500 is big-endian
            _cpu.WriteVirtualMemory(address, (byte)(value >> 8));
            _cpu.WriteVirtualMemory(address + 1, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Read 16-bit memory at a virtual address (big-endian).
        /// Used for INTEGER (halfword) parameters.
        /// </summary>
        protected ushort ReadMemory16(uint address)
        {
            // ND-500 is big-endian
            byte hi = (byte)_cpu.ReadVirtualMemory(address);
            byte lo = (byte)_cpu.ReadVirtualMemory(address + 1);
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>
        /// Read 8-bit memory at a virtual address.
        /// Used for byte-level file/string operations.
        /// </summary>
        protected byte ReadMemory8(uint address)
        {
            return (byte)_cpu.ReadVirtualMemory(address);
        }

        /// <summary>
        /// Write 8-bit memory at a virtual address.
        /// Used for byte-level file/string operations.
        /// </summary>
        protected void WriteMemory8(uint address, byte value)
        {
            _cpu.WriteVirtualMemory(address, value);
        }

        /// <summary>
        /// Read a SINTRAN string laid out in place at <paramref name="address"/>.
        /// Terminated by 0x00, 0x27 (apostrophe), or 0xFF.
        /// </summary>
        /// <param name="address">Address of the first character.</param>
        /// <param name="maxLength">
        /// BUFFER SIZE, not a character count: at most <c>maxLength - 1</c> characters are returned.
        /// </param>
        /// <remarks>
        /// The buffer-size convention is the C's (mon_read_sintran_string in mon_params.c loops to
        /// <c>max - 1</c>), and it is what <see cref="ReadDescriptorString"/> already used.
        ///
        /// This method used to treat the argument as a CHARACTER COUNT while its sibling treated
        /// the identical parameter name as a buffer size. Two readers in one class, same signature,
        /// different meaning - and that is exactly how MON 50B OPEN ended up asking for 4 and
        /// getting 3, silently turning the file type DATA into DAT. Both now mean the same thing.
        /// </remarks>
        protected string ReadSintranString(uint address, int maxLength)
        {
            var sb = new System.Text.StringBuilder(maxLength);

            for (int i = 0; i < maxLength - 1; i++)
            {
                byte ch = ReadMemory8(address + (uint)i);
                if (ch == 0x00 || ch == 0x27 || ch == 0xFF)
                    break;
                sb.Append((char)ch);
            }

            return sb.ToString();
        }

        /// <summary>
        /// Read a string from a descriptor [Length:4][Pointer:4].
        /// Used by FORTRAN-500 and Pascal compilers.
        /// </summary>
        /// <param name="address">Address of the descriptor.</param>
        /// <param name="maxLength">
        /// BUFFER SIZE, not a character count: at most <c>maxLength - 1</c> characters are returned.
        /// </param>
        /// <returns>
        /// The string the descriptor points at, or EMPTY if what is at
        /// <paramref name="address"/> is not a plausible descriptor.
        /// </returns>
        /// <remarks>
        /// The validity check is the C's (mon_read_descriptor_string, mon_params.c): a zero length,
        /// an absurd length, or a null pointer means the caller did not pass a descriptor at all.
        /// Returning empty is what lets a handler say "not a descriptor - try reading it in place",
        /// which is how hand-written callers and compiler-generated ones both keep working.
        ///
        /// Without the check this happily read from wherever the descriptor's own bytes pointed and
        /// returned junk, so a caller could not tell a real empty string from a bad guess.
        /// </remarks>
        /// <param name="trimTrailingSpaces">
        /// True (the default) strips trailing blanks, which is right for a name padded out to a
        /// fixed field. FALSE keeps them, which is right when the descriptor's length is exact and
        /// a trailing space is part of the message.
        /// </param>
        protected string ReadDescriptorString(uint address, int maxLength, bool trimTrailingSpaces = true)
        {
            uint length = ReadMemory32(address);
            uint strPtr = ReadMemory32(address + 4);

            // Not a descriptor - let the caller fall back to reading the string in place.
            if (length == 0 || length > 10000 || strPtr == 0)
            {
                return string.Empty;
            }

            int strLen = (int)System.Math.Min(length, (uint)(maxLength - 1));
            var sb = new System.Text.StringBuilder(strLen);

            for (int i = 0; i < strLen; i++)
            {
                byte ch = ReadMemory8(strPtr + (uint)i);
                if (ch == 0x00 || ch == 0x27 || ch == 0xFF)
                    break;
                sb.Append((char)ch);
            }

            // Trimming is right for a name padded out to a fixed field, and WRONG when the length
            // is exact. MON 32B MSG proved it: HELLO's FORTRAN runtime passes "\r\nprogram " with
            // length 10, and trimming turned the terminal output into "programHELLO terminated"
            // with the separating space eaten. The C trims unconditionally
            // (mon_read_descriptor_string, "Trim trailing spaces (common in fixed-length strings)")
            // and so produces the same wrong line - the C is the side that should move here.
            return trimTrailingSpaces ? sb.ToString().TrimEnd() : sb.ToString();
        }

        #endregion
    }

    /// <summary>
    /// Types of I/O operations that can be pending (yielded).
    /// Used by the I/O wait state mechanism to allow frame renders during blocking I/O.
    /// </summary>
    public enum PendingIOType
    {
        /// <summary>No pending I/O operation.</summary>
        None = 0,

        /// <summary>DVINST waiting for terminal input.</summary>
        ConsoleInput,

        /// <summary>DVOUT waiting for output buffer.</summary>
        ConsoleOutput,

        /// <summary>RFILE waiting for disk data.</summary>
        FileRead,

        /// <summary>WFILE waiting for disk write complete.</summary>
        FileWrite,

        /// <summary>Future: network read operation.</summary>
        NetworkRead,

        /// <summary>Future: network write operation.</summary>
        NetworkWrite
    }

    /// <summary>
    /// State for a pending (yielded) I/O operation.
    /// Stores all information needed to resume the MON call after I/O becomes available.
    /// </summary>
    public class PendingIOState
    {
        /// <summary>Type of I/O operation pending.</summary>
        public PendingIOType Type { get; set; }

        /// <summary>MON number that is pending (e.g., 503 for DVINST).</summary>
        public int MonNumber { get; set; }

        /// <summary>Argument addresses passed to the MON call.</summary>
        public uint[] ArgAddresses { get; set; }

        /// <summary>Number of arguments.</summary>
        public uint ArgCount { get; set; }

        /// <summary>MON-specific state (varies by MonNumber).</summary>
        public Dictionary<string, object> State { get; set; } = new Dictionary<string, object>();

        /// <summary>Original PC when MON call was initiated.</summary>
        public uint OriginalPC { get; set; }

        /// <summary>Time when I/O wait started (for debugging/timeout).</summary>
        public DateTime StartTime { get; set; }

        /// <summary>Return address to continue to after MON call completes.</summary>
        public uint ReturnAddress { get; set; }
    }

    /// <summary>
    /// Exception thrown when an undefined MON call is executed.
    /// </summary>
    public class UndefinedMonitorCallException : Exception
    {
        public int MonNumber { get; }
        public int ArgCount { get; }

        public UndefinedMonitorCallException(int monNumber, int argCount)
            : base($"Undefined SINTRAN monitor call MON {monNumber} (0{Convert.ToString(monNumber, 8)}) with {argCount} arguments")
        {
            MonNumber = monNumber;
            ArgCount = argCount;
        }
    }

    /// <summary>
    /// Exception thrown when a defined but unimplemented MON call is executed.
    /// </summary>
    public class NotImplementedMonitorCallException : Exception
    {
        public int MonNumber { get; }
        public string Name { get; }
        public int ArgCount { get; }
        public uint[] ArgAddresses { get; }

        public NotImplementedMonitorCallException(int monNumber, string name, int argCount = 0, uint[]? argAddresses = null)
            : base(FormatMessage(monNumber, name, argCount, argAddresses))
        {
            MonNumber = monNumber;
            Name = name;
            ArgCount = argCount;
            ArgAddresses = argAddresses;
        }

        private static string FormatMessage(int monNumber, string name, int argCount, uint[] argAddresses)
        {
            string octalNum = Convert.ToString(monNumber, 8);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"MON {monNumber} (0{octalNum}B) [{name}] is defined but not implemented with {argCount} args");

            if (argAddresses != null && argCount > 0)
            {
                for (int i = 0; i < argCount && i < argAddresses.Length; i++)
                {
                    sb.AppendLine($"  Arg[{i}] @ 0x{argAddresses[i]:X8}");
                }
            }

            return sb.ToString().TrimEnd();
        }
    }
}

#endif
