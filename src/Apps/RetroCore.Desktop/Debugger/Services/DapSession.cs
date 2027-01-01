using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting;
using RetroCore.Machines.Base;

using RetroCore.Desktop.Debugger.Models;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// The debugger session — owns the connection state and ALL observable debug state every panel
    /// reads (mirrors <c>DebuggerClient</c>, AVALONIA_PORT_SPEC.md §1.1).
    /// </summary>
    /// <remarks>
    /// <para><b>Backend.</b></para>
    /// When constructed with an <see cref="EmulationEngine"/> it reads <b>live</b> state from the
    /// in-process engine (registers / disassembly / call-stack / breakpoints / run-state) under the
    /// engine lock, exactly like the legacy debugger window — so the panels show the actually-running
    /// machine. When constructed without one it seeds static mock data (design-time / preview).
    ///
    /// A machine in another program is reached with the debug protocol (see <see cref="Connect"/>) and fills the
    /// same observable surface, so the panels do not know the difference. Breakpoints, the call stack, the trace and
    /// the console are asked for with the same requests in both cases.
    /// </remarks>
    public partial class DapSession : ObservableObject
    {
        /// <summary>The in-process engine, or <c>null</c> in mock mode.</summary>
        private readonly EmulationEngine? _engine;

        /// <summary>Last PC the disassembly was built for (gates disasm rebuilds).</summary>
        private uint _lastDisasmPc = 0xFFFFFFFF;

        /// <summary>How many lines the disassembly view shows above the current instruction; grows with <see cref="ShowEarlierDisassembly"/>.</summary>
        private int _disasmLinesBefore = DisassemblyLinesBeforeDefault;

        /// <summary>The <see cref="_disasmLinesBefore"/> the shown disassembly was built with.</summary>
        private int _lastDisasmLinesBefore = -1;

        /// <summary>Lines shown above the current instruction when the view opens.</summary>
        public const int DisassemblyLinesBeforeDefault = 16;

        /// <summary>Lines added above by each <see cref="ShowEarlierDisassembly"/>.</summary>
        public const int DisassemblyLinesBeforeStep = 32;

        /// <summary>Most lines shown above the current instruction.</summary>
        public const int DisassemblyLinesBeforeMax = 512;

        /// <summary>How many lines the disassembly view asks for above the current instruction now.</summary>
        public int DisassemblyLinesBefore => _disasmLinesBefore;

        /// <summary>The breakpoints the shown disassembly was marked with (gates disasm rebuilds when one changes).</summary>
        private long _lastBreakpointMarks = -1;

        /// <summary>Whether the debug panel gate is currently held.</summary>
        private bool _panelEnabled;

        /// <summary>Current session state.</summary>
        [ObservableProperty]
        private DebuggerState _state = DebuggerState.Disconnected;

        /// <summary>Connection label shown on the toolbar pill.</summary>
        [ObservableProperty]
        private string _connectionLabel = "Disconnected";

        /// <summary>Stop reason in parentheses on the status bar.</summary>
        [ObservableProperty]
        private string _stopReason = string.Empty;

        /// <summary>Why the last step was not made, for the status bar. Empty when it was.</summary>
        [ObservableProperty]
        private string _stepMessage = string.Empty;

        /// <summary>Top-frame location summary for the status bar.</summary>
        [ObservableProperty]
        private string _location = string.Empty;

        /// <summary>Attached process / machine name.</summary>
        [ObservableProperty]
        private string _processName = string.Empty;

        /// <summary>Server capability: reverse execution (gates Step Back).</summary>
        [ObservableProperty]
        private bool _supportsStepBack;

        /// <summary>Server capability: data breakpoints (gates the Watchpoints tab).</summary>
        [ObservableProperty]
        private bool _supportsDataBreakpoints;

        /// <summary>Active source file title.</summary>
        [ObservableProperty]
        private string _sourceTitle = "Source";

        /// <summary>Memory panel start address as an editable hex string (e.g. <c>0400</c>).</summary>
        [ObservableProperty]
        private string _memoryAddressText = "0000";

        /// <summary>Memory panel: bytes per row (8, 16 or 32).</summary>
        [ObservableProperty]
        private int _memoryBytesPerRow = 16;

        /// <summary>Memory panel: rows per dump.</summary>
        [ObservableProperty]
        private int _memoryRowCount = 16;

        /// <summary>Memory panel: bytes per shown unit.</summary>
        [ObservableProperty]
        private MemoryWidthChoice _memoryWidth = MemoryWidthChoice.Auto;

        /// <summary>Memory panel: number base for addresses and values.</summary>
        [ObservableProperty]
        private MemoryRadixChoice _memoryRadix = MemoryRadixChoice.Auto;

        /// <summary>Memory panel: what to search for.</summary>
        [ObservableProperty]
        private string _memorySearchText = string.Empty;

        /// <summary>Memory panel: whether the search box holds hex bytes or text.</summary>
        [ObservableProperty]
        private MemorySearchKind _memorySearchKind = MemorySearchKind.Hex;

        /// <summary>Memory panel: outcome of the last search, in plain words.</summary>
        [ObservableProperty]
        private string _memorySearchStatus = string.Empty;

        /// <summary>
        /// Where the last memory search stopped: the hit, or the end of the span it scanned. Null
        /// when the next search should start from the address box. Reset when the user edits the
        /// address.
        /// </summary>
        private uint? _memorySearchCursor;

        /// <summary>
        /// How many bytes one press of Next or Prev scans. Bounded so one press never holds the
        /// emulation lock for the whole of a 32-bit address space; pressing again continues from
        /// where the last scan stopped.
        /// </summary>
        private const uint MemorySearchStepBytes = 0x10000;

        /// <summary>How long a search may wait for the emulation lock. Longer than a refresh: the user asked for it.</summary>
        private const int MemorySearchLockTimeoutMs = 500;

        /// <summary>Whether the CPU trace ring is enabled.</summary>
        [ObservableProperty]
        private bool _traceEnabled;

        /// <summary>CPU-trace status line (ring on/off, capacity, total instructions).</summary>
        [ObservableProperty]
        private string _traceStatus = "Trace is off.";

        /// <summary>Debug Status dashboard text (state / capabilities / session stats).</summary>
        [ObservableProperty]
        private string _statusReport = string.Empty;

        /// <summary>
        /// Creates a mock session (design-time / preview) with static sample data.
        /// </summary>
        public DapSession()
        {
            SeedMockData();
        }

        /// <summary>
        /// Creates a live session over the in-process emulation engine.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine to read debug state from.
        /// </param>
        public DapSession(EmulationEngine engine)
        {
            _engine = engine;
            // Hold the debug panel gate open so the session stays attached while the window is open.
            engine.Debug.EnableForPanel();
            _panelEnabled = true;
            SupportsDataBreakpoints = true;
            SupportsStepBack = false;
            ListenToEvents();
            Listen();
            Refresh();
        }

        /// <summary>
        /// Append one line to the protocol transcript, trimming it so a long session cannot grow
        /// without bound.
        /// </summary>
        /// <remarks>
        /// The window reads the machine in this program directly, not with requests (see <see cref="Refresh"/>), and
        /// what it looks at several times a second is not written here. So the panel shows the events of the
        /// debugger, and the requests the user's own actions send; it stays quiet while nothing happens.
        /// </remarks>
        /// <param name="text">
        /// The line to add.
        /// </param>
        private void AppendProtocolLine(string text)
        {
            // The DAP session raises these from the emulation thread; the collection is bound to
            // the UI, so marshal before touching it.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                AppendLine(ProtocolLog, text, "dap");
            });
        }

        private static void AppendLine(ObservableCollection<LogLineItem> log, string text, string category)
        {
            log.Add(new LogLineItem { Text = text, Category = category });

            const int MaxLines = 500;
            while (log.Count > MaxLines)
            {
                log.RemoveAt(0);
            }
        }

        // One of the session's steps.
        private delegate bool SessionStep(DapDebugSession session, out string? refusal);

        // ── Derived gating (AVALONIA_PORT_SPEC.md §1.2) ────────────────────────────────

        /// <summary>Whether Continue / Run is enabled (<c>Stopped || Initialized</c>).</summary>
        public bool CanRun => State == DebuggerState.Stopped || State == DebuggerState.Initialized;

        /// <summary>Whether Break / Pause is enabled (<c>Running</c>).</summary>
        public bool IsRunning => State == DebuggerState.Running;

        /// <summary>Whether stepping / inspection is enabled (<c>Stopped</c>).</summary>
        public bool IsStopped => State == DebuggerState.Stopped;

        /// <summary>Whether the session is connected at all.</summary>
        public bool IsConnected => State != DebuggerState.Disconnected;

        /// <summary>Human-readable state text for the status pill.</summary>
        public string StateText => State.ToString();

        // ── Observable debug state ──────────────────────────────────────────────────────

        /// <summary>CPU registers (Variables panel, Registers scope).</summary>
        public BatchObservableCollection<RegisterItem> Registers { get; } = new BatchObservableCollection<RegisterItem>();

        /// <summary>Disassembly around the current PC (the live code view for RetroCore machines).</summary>
        public BatchObservableCollection<DisasmLineItem> Disassembly { get; } = new BatchObservableCollection<DisasmLineItem>();

        /// <summary>Call-stack frames (Stack panel).</summary>
        public BatchObservableCollection<StackFrameItem> StackFrames { get; } = new BatchObservableCollection<StackFrameItem>();

        /// <summary>Source lines of the active file (Source panel).</summary>
        public ObservableCollection<SourceLineItem> SourceLines { get; } = new ObservableCollection<SourceLineItem>();

        /// <summary>All breakpoints on instructions, those set on source lines included (Breakpoints panel, Instruction tab).</summary>
        public BatchObservableCollection<BreakpointItem> SourceBreakpoints { get; } = new BatchObservableCollection<BreakpointItem>();

        /// <summary>The breakpoints that were set on a line of a source file (Breakpoints panel, Source tab).</summary>
        public BatchObservableCollection<BreakpointItem> LineBreakpoints { get; } = new BatchObservableCollection<BreakpointItem>();

        /// <summary>The breakpoints on memory, I/O ports and registers (Breakpoints panel, Watchpoints tab).</summary>
        public BatchObservableCollection<BreakpointItem> Watchpoints { get; } = new BatchObservableCollection<BreakpointItem>();

        /// <summary>Console + log lines (Console panel).</summary>
        public ObservableCollection<LogLineItem> ConsoleLog { get; } = new ObservableCollection<LogLineItem>();

        /// <summary>Raw DAP protocol transcript (DAP Protocol Log panel).</summary>
        public ObservableCollection<LogLineItem> ProtocolLog { get; } = new ObservableCollection<LogLineItem>();

        /// <summary>Live memory hex-dump rows (Memory panel).</summary>
        public BatchObservableCollection<MemoryRowItem> MemoryRows { get; } = new BatchObservableCollection<MemoryRowItem>();

        /// <summary>Retired-instruction rows from the CPU trace ring (CPU Trace panel).</summary>
        public BatchObservableCollection<TraceItem> TraceEntries { get; } = new BatchObservableCollection<TraceItem>();

        /// <summary>User watch expressions + live values (Watch panel).</summary>
        public ObservableCollection<WatchItem> Watches { get; } = new ObservableCollection<WatchItem>();

        /// <summary>The processors of the machine: each is a thread of the debug protocol.</summary>
        public ObservableCollection<ThreadItem> Threads { get; } = new ObservableCollection<ThreadItem>();

        // ── Lifecycle / refresh ─────────────────────────────────────────────────────────

        /// <summary>
        /// Releases the debug panel gate when the debugger window closes.
        /// </summary>
        public void Shutdown()
        {
            StopListening();
            LeaveRemote();
            if (_panelEnabled && _engine != null)
            {
                _engine.Debug.DisableForPanel();
                _panelEnabled = false;
            }
        }

        /// <summary>
        /// Pulls a fresh snapshot from the engine (called on the UI thread by the window's refresh timer).
        /// </summary>
        /// <remarks>
        /// Reads under <c>engine.Invoke</c> (the state lock) into locals, then updates the observable
        /// collections on the UI thread. No-op in mock mode (the static data stays put).
        /// </remarks>
        public void Refresh()
        {
            if (_remote != null)
            {
                RefreshRemote();
                return;
            }

            if (_engine == null || !_panelEnabled)
            {
                return;
            }

            Listen();
            DebugPicture picture = new DebugPicture();

            // TryInvoke, NOT Invoke. This runs on the UI thread every 150 ms, and Invoke blocks
            // until the emulation thread finishes its current CPU slice — which that thread
            // executes while HOLDING this same lock, for up to two million instructions.
            // Blocking the UI thread on that, six times a second, and then holding the lock
            // ourselves while building registers/disassembly/memory/trace, is what made opening
            // the debugger hang the window and eventually take the app down.
            //
            // A refresh is pure observation, so dropping one costs nothing: the next is 150 ms
            // away and shows the same state. The MUTATING calls further down this file keep
            // using Invoke, because a dropped reset or breakpoint would be a real bug.
            bool refreshed = _engine.TryInvoke(() =>
            {
                ReadMachine(picture);
            },
            // A slice at 60 fps is ~16 ms of work. Waiting a couple of frames absorbs a normal
            // long instruction; anything past that means the emulation thread is genuinely busy,
            // and the right answer is to leave the UI responsive and try again in 150 ms.
            timeoutMs: 30);

            if (!refreshed)
            {
                // The emulation thread was busy. Keep the previous snapshot on screen rather
                // than blanking the panels — a dropped frame of debugger data is invisible,
                // a flickering one is not.
                return;
            }

            Show(picture);
        }

        // Reads the machine in this program. Runs under the engine's lock.
        private void ReadMachine(DebugPicture picture)
        {
            MachineBase? machine = _engine!.CurrentMachine;
            if (machine == null)
            {
                return;
            }

            CpuBase cpu = machine.Cpu;
            DapDebugSession? session = _engine.Debug.Session;
            picture.HasMachine = true;
            picture.Running = _engine.AutoRun;
            picture.Process = TrimMachineName(machine.GetType().Name);
            picture.Instructions = cpu.TotalInstructionsExecuted;
            picture.ProcessorStopReason = cpu.LastStopReason;
            _localStops.Fill(picture);

            RegistersBase? regs = cpu.CpuRegisters;
            if (regs != null)
            {
                picture.Pc = (uint)regs.PC;
                picture.Registers = SnapshotRegisters(regs);
            }

            if (session != null)
            {
                DapAsk look = session.Look;
                picture.Breakpoints = DapReader.Breakpoints(look);
                picture.Watchpoints = DapReader.Watchpoints(look);
                DapReader.Stack(look, picture);
                DapReader.Trace(look, picture);
                picture.Threads = DapReader.Threads(look);
                if (TerminalCapture) picture.ConsoleOutput = DapReader.Body<RetroCore.Debugger.Dap.Protocol.Responses.ConsoleReadResponseBody>(look, DapCommands.ConsoleRead, null)?.Output ?? string.Empty;
            }

            // Only rebuild the (heavier) disassembly when the PC moved or a breakpoint changed.
            // The code address is BreakpointAddress, not PC: on the x86 PC is the offset in
            // the code segment (IP / EIP), while the disassembler, the breakpoints and the
            // instruction history all name code by its linear address. On every other CPU
            // the two are the same.
            uint codeAddr = cpu.BreakpointAddress;
            long marks = MarksOf(picture.Breakpoints);
            if (codeAddr != _lastDisasmPc || marks != _lastBreakpointMarks || _disasmLinesBefore != _lastDisasmLinesBefore)
            {
                picture.Disassembly = SnapshotDisassembly(cpu, session, codeAddr);
                _lastDisasmPc = codeAddr;
                _lastDisasmLinesBefore = _disasmLinesBefore;
                _lastBreakpointMarks = marks;
            }

            picture.Memory = SnapshotMemory(cpu, ParseHex(MemoryAddressText));
            EvaluateWatches(picture, cpu, session);
        }

        // Applies a picture to the observable surface (UI thread).
        private void Show(DebugPicture picture)
        {
            bool running = picture.Running;
            NoteStop(picture);
            State = !picture.HasMachine ? DebuggerState.Disconnected : (running ? DebuggerState.Running : DebuggerState.Stopped);
            ConnectionLabel = !picture.HasMachine ? "No machine" : (running ? "Running" : "Stopped") + (_remote == null ? string.Empty : ", " + _remote.Place);
            ProcessName = picture.Process;
            StopReason = !picture.HasMachine || running ? string.Empty : DescribeStop(picture);
            Location = picture.HasMachine ? "PC @ 0x" + picture.Pc.ToString("X4", CultureInfo.InvariantCulture) : string.Empty;

            if (picture.Registers != null)
            {
                Replace(Registers, picture.Registers);
            }

            if (picture.Disassembly != null)
            {
                Replace(Disassembly, picture.Disassembly);
            }

            if (picture.Breakpoints != null)
            {
                ShowBreakpoints(picture.Breakpoints);
            }

            if (picture.Watchpoints != null)
            {
                Merge(Watchpoints, picture.Watchpoints);
            }

            if (picture.Stack != null)
            {
                Replace(StackFrames, picture.Stack);
            }

            if (picture.Memory != null)
            {
                Replace(MemoryRows, picture.Memory);
            }

            TraceEnabled = picture.Tracing;
            TraceStatus = picture.Tracing ? picture.TraceStatus : "Trace is off.";
            if (picture.Trace != null)
            {
                Replace(TraceEntries, picture.Trace);
            }
            else if (!picture.Tracing && TraceEntries.Count != 0)
            {
                TraceEntries.Clear();
            }

            ShowThreads(picture.Threads);
            ShowSource(picture);
            AppendTerminal(picture.ConsoleOutput);
            StatusReport = BuildStatusReport(picture);

            if (picture.WatchValues != null && picture.WatchNames != null)
            {
                for (int i = 0; i < picture.WatchValues.Count && i < Watches.Count; i++)
                {
                    if (Watches[i].Expression != picture.WatchNames[i])
                    {
                        // Added or removed since the values were read: the next picture has it.
                        break;
                    }

                    Watches[i].Value = picture.WatchValues[i];
                    Watches[i].Changed = WatchChanged(picture, i);
                }
            }
        }

        // ── Execution control (real engine) ────────────────────────────────────────────

        /// <summary>Resume execution.</summary>
        public void Continue()
        {
            StepMessage = string.Empty;
            if (_remote != null)
            {
                Ask(DapCommands.Continue, new ContinueRequest { ThreadId = 1 }, ShowRefusal);
                return;
            }

            if (_engine == null)
            {
                SetMockRunning();
                return;
            }

            _engine.Invoke(() =>
            {
                DapDebugSession? session = _engine.Debug.Session;
                if (session != null)
                {
                    session.Continue();
                }
                else
                {
                    _engine.SetAutoRun(true);
                }
            });
            Refresh();
        }

        /// <summary>Pause a running target.</summary>
        public void Break()
        {
            if (_remote != null)
            {
                Ask(DapCommands.Pause, new PauseRequest { ThreadId = 1 }, ShowRefusal);
                return;
            }

            if (_engine == null)
            {
                SetMockStopped("pause");
                return;
            }

            _engine.Invoke(() =>
            {
                DapDebugSession? session = _engine.Debug.Session;
                if (session != null)
                {
                    session.Pause();
                }
                else
                {
                    _engine.SetAutoRun(false);
                }
            });
            Refresh();
        }

        /// <summary>One instruction, or the whole subroutine when the program stands at a call.</summary>
        public void StepOver()
        {
            Step((DapDebugSession session, out string? refusal) => session.StepOver(out refusal), DapCommands.Next, new NextRequest { ThreadId = 1, Granularity = SteppingGranularity.Instruction });
        }

        /// <summary>One instruction.</summary>
        public void StepIn()
        {
            Step((DapDebugSession session, out string? refusal) => session.StepIn(out refusal), DapCommands.StepIn, new StepInRequest { ThreadId = 1, Granularity = SteppingGranularity.Instruction });
        }

        /// <summary>Until the subroutine the program is in has returned.</summary>
        public void StepOut()
        {
            Step((DapDebugSession session, out string? refusal) => session.StepOut(out refusal), DapCommands.StepOut, new StepOutRequest { ThreadId = 1, Granularity = SteppingGranularity.Instruction });
        }

        /// <summary>
        /// One instruction back. Only a debugger that says it can (<see cref="SupportsStepBack"/>) is asked;
        /// RetroCore's own cannot.
        /// </summary>
        public void StepBack()
        {
            if (SupportsStepBack)
            {
                Ask(DapCommands.StepBack, new StepBackRequest { ThreadId = 1 }, ShowRefusal);
            }
        }

        /// <summary>Re-reads the memory dump at the current <see cref="MemoryAddressText"/>.</summary>
        public void ReadMemory()
        {
            Refresh();
        }

        /// <summary>
        /// Search forward from the address box (or from where the last search stopped) for the
        /// bytes in <see cref="MemorySearchText"/>. On a hit the dump moves to the row holding it.
        /// </summary>
        public void MemorySearchNext()
        {
            RunMemorySearch(forward: true);
        }

        /// <summary>
        /// Search backward from the address box (or from where the last search stopped) for the
        /// bytes in <see cref="MemorySearchText"/>. On a hit the dump moves to the row holding it.
        /// </summary>
        public void MemorySearchPrevious()
        {
            RunMemorySearch(forward: false);
        }

        /// <summary>
        /// The search behind <see cref="MemorySearchNext"/> and <see cref="MemorySearchPrevious"/>.
        /// Pattern syntax and the scan itself are the shared <see cref="MemorySearch"/>; this method
        /// only decides the span to scan and reports the outcome in the panel's words.
        /// </summary>
        /// <param name="forward">Direction.</param>
        private void RunMemorySearch(bool forward)
        {
            byte[]? pattern = MemorySearch.TryParsePattern(MemorySearchText, MemorySearchKind == MemorySearchKind.Text, out string error);
            if (pattern == null)
            {
                MemorySearchStatus = error;
                return;
            }

            if (_remote != null)
            {
                MemorySearchStatus = "Search works on the machine in this program only.";
                return;
            }

            if (_engine == null)
            {
                MemorySearchStatus = "No machine to search.";
                return;
            }

            uint anchor = ParseHex(MemoryAddressText);
            uint mask = 0xFFFFFFFFu;
            long hit = -1;
            uint scanStart = 0;
            uint scanEnd = 0;   // inclusive
            bool scanned = false;

            bool locked = _engine.TryInvoke(() =>
            {
                MachineBase? machine = _engine.CurrentMachine;
                if (machine == null) return;
                CpuBase cpu = machine.Cpu;
                mask = cpu.AddressMask;

                // Where to start: just past the last stop going forward, just before it going back.
                if (forward)
                {
                    ulong from = _memorySearchCursor.HasValue ? (ulong)_memorySearchCursor.Value + 1 : anchor;
                    if (from > mask) return;
                    ulong to = from + MemorySearchStepBytes - 1;
                    if (to > mask) to = mask;
                    scanStart = (uint)from;
                    scanEnd = (uint)to;
                }
                else
                {
                    // The cursor itself was the last hit (or the first byte of the last empty span),
                    // so the backward scan ends one byte below it.
                    long toExclusive = _memorySearchCursor.HasValue ? _memorySearchCursor.Value : anchor;
                    if (toExclusive <= 0) return;
                    long from = toExclusive - MemorySearchStepBytes;
                    if (from < 0) from = 0;
                    scanStart = (uint)from;
                    scanEnd = (uint)(toExclusive - 1);
                }

                scanned = true;
                hit = MemorySearch.Find(cpu.ReadByteForDebugger, pattern, scanStart, scanEnd, forward);
            }, MemorySearchLockTimeoutMs);

            if (!locked)
            {
                MemorySearchStatus = "Machine busy — try again.";
                return;
            }

            if (!scanned)
            {
                MemorySearchStatus = forward ? "Reached the end of the address space." : "Reached address 0.";
                _memorySearchCursor = null;
                return;
            }

            if (hit >= 0)
            {
                _memorySearchCursor = (uint)hit;
                uint rowStart = (uint)hit - (uint)(hit % (uint)MemoryBytesPerRow);
                MemorySearchStatus = "Found at 0x" + ((uint)hit).ToString("X", CultureInfo.InvariantCulture);
                SetMemoryAddressKeepingCursor(rowStart);
                Refresh();
                return;
            }

            _memorySearchCursor = forward ? scanEnd : scanStart;
            MemorySearchStatus = "Not found in 0x" + scanStart.ToString("X", CultureInfo.InvariantCulture)
                + "..0x" + scanEnd.ToString("X", CultureInfo.InvariantCulture)
                + ". Press again to keep going.";
        }

        /// <summary>
        /// Move the dump without forgetting where the search is. Editing the address box normally
        /// resets the search cursor; a hit must not.
        /// </summary>
        /// <param name="address">New start address.</param>
        private void SetMemoryAddressKeepingCursor(uint address)
        {
            uint? cursor = _memorySearchCursor;
            MemoryAddressText = address.ToString("X4", CultureInfo.InvariantCulture);
            _memorySearchCursor = cursor;
        }

        /// <summary>A hand-edited address starts the next search afresh.</summary>
        /// <param name="value">The new address text.</param>
        partial void OnMemoryAddressTextChanged(string value)
        {
            _memorySearchCursor = null;
        }

        /// <summary>Repaint at once rather than waiting for the next timer tick.</summary>
        /// <param name="value">New row width.</param>
        partial void OnMemoryBytesPerRowChanged(int value)
        {
            Refresh();
        }

        /// <summary>Repaint at once rather than waiting for the next timer tick.</summary>
        /// <param name="value">New row count.</param>
        partial void OnMemoryRowCountChanged(int value)
        {
            Refresh();
        }

        /// <summary>Repaint at once rather than waiting for the next timer tick.</summary>
        /// <param name="value">New unit width.</param>
        partial void OnMemoryWidthChanged(MemoryWidthChoice value)
        {
            Refresh();
        }

        /// <summary>Repaint at once rather than waiting for the next timer tick.</summary>
        /// <param name="value">New number base.</param>
        partial void OnMemoryRadixChanged(MemoryRadixChoice value)
        {
            Refresh();
        }

        /// <summary>
        /// Adds a watch expression: a register name, <c>*0xADDR</c> for a memory byte, or what a breakpoint's
        /// condition can hold, such as <c>A + 1</c>.
        /// </summary>
        /// <param name="expression">The expression to watch.</param>
        public void AddWatch(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                return;
            }

            Watches.Add(new WatchItem { Expression = expression.Trim() });
            Refresh();
        }

        /// <summary>Removes a watch.</summary>
        /// <param name="item">The watch row to remove.</param>
        public void RemoveWatch(WatchItem item)
        {
            Watches.Remove(item);
        }

        // The session makes the step, as for a client on the protocol: over a subroutine, out of one,
        // and with the break points left as they are.
        private void Step(SessionStep step, string command, object arguments)
        {
            if (_remote != null)
            {
                StepMessage = string.Empty;
                Ask(command, arguments, ShowRefusal);
                return;
            }

            if (_engine == null)
            {
                SetMockStopped("step");
                return;
            }

            DapDebugSession? session = _engine.Debug.Session;
            if (session == null)
            {
                StepOneWithoutSession(_engine);
                return;
            }
            step(session, out string? refusal);
            StepMessage = refusal ?? string.Empty;
            Refresh();
        }

        private void StepOneWithoutSession(EmulationEngine engine)
        {
            engine.SetAutoRun(false);
            engine.Invoke(() =>
            {
                MachineBase? machine = engine.CurrentMachine;
                if (machine == null)
                {
                    return;
                }

                // No debug session holds the machine here, so no break point can stand in the way.
                machine.Cpu.EnterStopMode(StopMode.NONE, "step");
                machine.Run(1);
                machine.Cpu.EnterStopMode(StopMode.PAUSED, "step");
            });
            Refresh();
        }

        // ── Snapshot helpers (run under the engine lock) ───────────────────────────────

        private List<RegisterItem> SnapshotRegisters(RegistersBase regs)
        {
            List<RegisterItem> list = new List<RegisterItem>();
            RegisterInfo info = regs.GetRegisterInfo();
            foreach (RegisterDetail rd in info.Registers.Values)
            {
                int digits = rd.registerSize > 0 ? rd.registerSize : 1;
                string value = RegisterText(rd, digits);
                int bits = rd.registerBits > 0 ? rd.registerBits : digits * 4;
                list.Add(new RegisterItem
                {
                    Name = rd.registerName,
                    Value = value,
                    Width = rd.IsStringValue ? "text" : bits + "-bit",
                });
            }

            return list;
        }

        private static string RegisterText(RegisterDetail register, int digits)
        {
            if (register.IsStringValue) return register.registerStringValue;
            return "0x" + register.registerValue.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        private List<DisasmLineItem> SnapshotDisassembly(CpuBase cpu, DapDebugSession? session, uint pc)
        {
            List<DisasmLineItem> list = new List<DisasmLineItem>();
            DisassemblerBase? dis = cpu.DebuggerDisassembler;
            if (dis == null)
            {
                list.Add(new DisasmLineItem { Address = string.Empty, Text = "(no disassembler for this CPU)" });
                return list;
            }

            // Lines above the current one too (Ronny, 2026-11-22: "i cannot go back to the
            // previous and see what was above it"). The shared builder decodes them forward
            // from instructions that really ran, and says for each line how sure it is.
            List<DisassemblyLine> lines = DisassemblyWindow.Build(cpu, pc, _disasmLinesBefore, 32, pc);
            for (int i = 0; i < lines.Count; i++)
            {
                uint a = lines[i].Address;
                bool breakpoint = session != null && session.Breakpoints.IsUserBreakpoint(a);
                bool on = breakpoint && (session!.Breakpoints.FindUse(a)?.Enabled ?? true);
                list.Add(new DisasmLineItem
                {
                    Addr = a,
                    Address = "0x" + a.ToString(a > 0xFFFF ? "X8" : "X4", CultureInfo.InvariantCulture),
                    Text = lines[i].Text,
                    IsCurrent = lines[i].Kind == DisassemblyLineKind.Current,
                    HasBreakpoint = breakpoint && on,
                    HasBreakpointOff = breakpoint && !on,
                    Origin = OriginMark(lines[i].Kind),
                    OriginTip = OriginTip(lines[i].Kind),
                });
            }

            return list;
        }

        /// <summary>
        /// Show more of the code above the current instruction in the disassembly view
        /// (<see cref="DisassemblyLinesBeforeStep"/> more lines, up to
        /// <see cref="DisassemblyLinesBeforeMax"/>). Rebuilt on the next refresh.
        /// </summary>
        public void ShowEarlierDisassembly()
        {
            int next = _disasmLinesBefore + DisassemblyLinesBeforeStep;
            _disasmLinesBefore = next > DisassemblyLinesBeforeMax ? DisassemblyLinesBeforeMax : next;
        }

        /// <summary>The one-letter mark in the disassembly view's origin column.</summary>
        private static string OriginMark(DisassemblyLineKind kind) => kind switch
        {
            DisassemblyLineKind.Executed => "x",
            DisassemblyLineKind.Unsure => "?",
            _ => string.Empty,
        };

        /// <summary>The tooltip that explains the origin mark.</summary>
        private static string OriginTip(DisassemblyLineKind kind) => kind switch
        {
            DisassemblyLineKind.Current => "Current instruction",
            DisassemblyLineKind.Executed => "x = this instruction ran",
            DisassemblyLineKind.Decoded => "Decoded from a known instruction start (not seen running)",
            _ => "? = decoded from a guessed start: may be cut out of other instructions or data",
        };

        /// <summary>
        /// Build the Memory panel rows at <paramref name="start"/> using the panel's current row
        /// width, row count, unit width and number base. Runs under the emulation lock.
        /// </summary>
        /// <param name="cpu">CPU whose debugger read path to use.</param>
        /// <param name="start">First address.</param>
        /// <returns>The rows.</returns>
        private List<MemoryRowItem> SnapshotMemory(CpuBase cpu, uint start)
        {
            int cols = MemoryBytesPerRow < 1 ? 16 : MemoryBytesPerRow;
            int rows = MemoryRowCount < 1 ? 16 : MemoryRowCount;
            // Auto width is a byte: the CPU description carries no data width.
            int unitBytes = MemoryWidth == MemoryWidthChoice.Word ? 2 : 1;
            int addressBits = cpu.Description != null && cpu.Description.AddressBits > 0 ? cpu.Description.AddressBits : 16;
            byte[] data = new byte[cols * rows];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = cpu.ReadByteForDebugger(start + (uint)i);
            }

            return FormatMemory(data, start, cols, unitBytes, 1, addressBits, cpu.Endian == Endian.BigEndian, ToNumberBase(cpu, MemoryRadix));
        }

        /// <summary>Writes the rows of a memory dump.</summary>
        /// <param name="data">The bytes.</param>
        /// <param name="start">The address of the first one.</param>
        /// <param name="cols">Bytes per row.</param>
        /// <param name="unitBytes">Bytes per shown number.</param>
        /// <param name="bytesPerAddress">How many bytes one address holds.</param>
        /// <param name="addressBits">How wide an address is.</param>
        /// <param name="bigEndian">Whether the high byte of a word comes first.</param>
        /// <param name="numberBase">The number base.</param>
        /// <returns>The rows.</returns>
        private static List<MemoryRowItem> FormatMemory(byte[] data, uint start, int cols, int unitBytes, int bytesPerAddress, int addressBits, bool bigEndian, NumberBase numberBase)
        {
            int rows = data.Length / cols;
            List<MemoryRowItem> list = new List<MemoryRowItem>(rows);
            System.Text.StringBuilder text = new System.Text.StringBuilder(cols * 4);
            System.Text.StringBuilder ascii = new System.Text.StringBuilder(cols);
            for (int r = 0; r < rows; r++)
            {
                text.Clear();
                ascii.Clear();
                for (int c = 0; c + unitBytes <= cols; c += unitBytes)
                {
                    ReadOnlySpan<byte> bytes = data.AsSpan(r * cols + c, unitBytes);
                    for (int k = 0; k < unitBytes; k++)
                    {
                        ascii.Append(bytes[k] >= 0x20 && bytes[k] < 0x7F ? (char)bytes[k] : '.');
                    }

                    // Joined in the CPU's own byte order, so a 16-bit word reads the way the
                    // machine's documentation writes it.
                    ulong unit = MemoryDumpFormatter.JoinBytes(bytes, bigEndian);
                    if (c > 0) text.Append(' ');
                    text.Append(MemoryDumpFormatter.FormatUnit(unit, unitBytes * 8, numberBase));
                }

                list.Add(new MemoryRowItem
                {
                    Address = MemoryDumpFormatter.FormatUnit(start + (uint)(r * cols / bytesPerAddress), addressBits, numberBase),
                    Hex = text.ToString(),
                    Ascii = ascii.ToString(),
                });
            }

            return list;
        }

        /// <summary>
        /// The number base to show: the user's pick, or for Auto the one the CPU declares in its
        /// description (octal for the ND machines, hex for most others).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="choice">The user's choice.</param>
        /// <returns>A concrete base.</returns>
        private static NumberBase ToNumberBase(CpuBase cpu, MemoryRadixChoice choice)
        {
            switch (choice)
            {
                case MemoryRadixChoice.Hex: return NumberBase.Hex;
                case MemoryRadixChoice.Octal: return NumberBase.Octal;
                case MemoryRadixChoice.Decimal: return NumberBase.Decimal;
                default: return MemoryDumpFormatter.FromDeclaredPresentation(cpu.Description?.NumericPresentation);
            }
        }

        private void EvaluateWatches(DebugPicture picture, CpuBase cpu, DapDebugSession? session)
        {
            List<string> names = new List<string>(Watches.Count);
            List<string> values = new List<string>(Watches.Count);
            for (int i = 0; i < Watches.Count; i++)
            {
                string expression = Watches[i].Expression;
                names.Add(expression);
                values.Add(EvaluateWatch(picture, cpu, session, expression.Trim()));
            }

            picture.WatchNames = names;
            picture.WatchValues = values;
        }

        private static string EvaluateWatch(DebugPicture picture, CpuBase cpu, DapDebugSession? session, string expression)
        {
            // The same text as in the list of registers.
            for (int i = 0; picture.Registers != null && i < picture.Registers.Count; i++)
            {
                if (picture.Registers[i].Name == expression) return picture.Registers[i].Value;
            }

            if (expression.StartsWith('*'))
            {
                // *0xADDR — a single memory byte.
                if (!uint.TryParse(DapReader.HexDigits(expression.Substring(1)), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint address)) return "(no address)";
                return "0x" + cpu.ReadByteForDebugger(address).ToString("X2", CultureInfo.InvariantCulture);
            }

            return session == null ? "(no value)" : DapReader.Evaluate(session.Look, expression);
        }

        private static uint ParseHex(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            string t = text.Trim();
            if (t.StartsWith("0x", System.StringComparison.OrdinalIgnoreCase))
            {
                t = t.Substring(2);
            }

            return uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value) ? value : 0;
        }

        private static string TrimMachineName(string typeName)
        {
            if (typeName.EndsWith("Machine", System.StringComparison.Ordinal))
            {
                return typeName.Substring(0, typeName.Length - "Machine".Length);
            }

            return typeName;
        }

        /// <summary>
        /// Swap a bound list's rows for a fresh snapshot with one change notification.
        /// </summary>
        /// <remarks>
        /// This used to be <c>Clear()</c> plus one <c>Add</c> per row: one change event per row,
        /// every 150 ms, for every list. See <see cref="BatchObservableCollection{T}"/>.
        /// </remarks>
        /// <typeparam name="T">
        /// The row type.
        /// </typeparam>
        /// <param name="target">
        /// The bound list.
        /// </param>
        /// <param name="source">
        /// The new rows.
        /// </param>
        private static void Replace<T>(BatchObservableCollection<T> target, List<T> source)
        {
            target.ReplaceAll(source);
        }

        // ── State transitions (notify gating) + mock seed ──────────────────────────────

        partial void OnStateChanged(DebuggerState value)
        {
            OnPropertyChanged(nameof(CanRun));
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsStopped));
            OnPropertyChanged(nameof(IsConnected));
            OnPropertyChanged(nameof(StateText));
        }

        /// <summary>The debugger's own changes of the capabilities go to the buttons that depend on them.</summary>
        /// <param name="value">Whether a step back can be asked for.</param>
        partial void OnSupportsStepBackChanged(bool value)
        {
            OnPropertyChanged(nameof(StepBackTip));
        }

        private void SetMockRunning()
        {
            StopReason = string.Empty;
            ConnectionLabel = "Running";
            State = DebuggerState.Running;
        }

        private void SetMockStopped(string reason)
        {
            StopReason = reason;
            ConnectionLabel = "Stopped";
            State = DebuggerState.Stopped;
        }

        /// <summary>Seeds static sample data for mock / design-time mode.</summary>
        private void SeedMockData()
        {
            State = DebuggerState.Stopped;
            ConnectionLabel = "Stopped";
            ProcessName = "mock";
            StopReason = "breakpoint";
            Location = "READSEC @ 0x0A41";
            SupportsDataBreakpoints = true;

            Registers.Add(new RegisterItem { Name = "P", Value = "0x0A41", Width = "16-bit" });
            Registers.Add(new RegisterItem { Name = "A", Value = "0x0017", Width = "16-bit", Changed = true });
            StackFrames.Add(new StackFrameItem { Index = 0, Function = "READSEC", Address = "0x0A41", Location = string.Empty });
            ConsoleLog.Add(new LogLineItem { Text = "[mock] no engine attached", Category = "info" });
        }
    }
}
