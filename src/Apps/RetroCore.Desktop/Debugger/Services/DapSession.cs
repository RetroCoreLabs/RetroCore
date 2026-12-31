using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Dap.Server.Breakpoints;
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
    /// In-process is the interim transport that gets live data flowing now; the eventual TCP DAP-client
    /// transport (the locked decision) fills the same observable surface, so the panels never change.
    /// </remarks>
    public partial class DapSession : ObservableObject
    {
        /// <summary>The in-process engine, or <c>null</c> in mock mode.</summary>
        private readonly EmulationEngine? _engine;

        /// <summary>Previous register values, for change highlighting.</summary>
        private readonly Dictionary<string, ulong> _prevReg = new Dictionary<string, ulong>();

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

        /// <summary>Last breakpoint count (gates disasm rebuilds when a BP is added/removed).</summary>
        private int _lastBpCount = -1;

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
        private string _traceStatus = "Trace ring off.";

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
            SubscribeToDapTraffic();
            Refresh();
        }

        /// <summary>
        /// Mirror the DAP session's outgoing traffic into <see cref="ProtocolLog"/>.
        /// </summary>
        /// <remarks>
        /// The DAP Protocol Log panel was permanently EMPTY (reported 2026-09-05). The cause was
        /// mundane: <see cref="ProtocolLog"/> was declared and bound to the view, and had exactly
        /// ONE reference in the whole codebase — its own declaration. Nothing ever wrote a line.
        ///
        /// It is worth being clear about what this panel can and cannot show, because an empty
        /// log invites the much worse conclusion that DAP has been abandoned. It has not:
        /// <c>DapDebugSession</c> is live and serves external clients (VS Code) over the TCP
        /// server behind the <c>DapTcpEnabled</c> setting.
        ///
        /// The IN-APP debugger, though, deliberately does NOT round-trip through the protocol.
        /// <see cref="Refresh"/> reads <c>machine.Cpu</c> / <c>CpuRegisters</c> directly under
        /// the engine lock, which is why it can repaint at 150 ms without serialising anything.
        /// So this panel legitimately shows only what the SESSION emits — events and reverse
        /// requests — and stays quiet while nothing is attached and nothing has happened. That
        /// is different from "empty for ever", which is what the bug produced.
        /// </remarks>
        private void SubscribeToDapTraffic()
        {
            DapDebugSession? session = _engine?.Debug?.Session;
            if (session == null)
            {
                return;
            }

            session.EventEmitted += evt =>
            {
                if (evt != null) AppendProtocolLine("event: " + evt.Event);
            };

            session.ReverseRequestEmitted += request =>
            {
                if (request != null) AppendProtocolLine("reverse request: " + request.Command);
            };
        }

        /// <summary>
        /// Append one line to the protocol transcript, trimming it so a long session cannot grow
        /// without bound.
        /// </summary>
        /// <param name="text">
        /// The line to add.
        /// </param>
        private void AppendProtocolLine(string text)
        {
            // The DAP session raises these from the emulation thread; the collection is bound to
            // the UI, so marshal before touching it.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                ProtocolLog.Add(new LogLineItem { Text = text, Category = "dap" });

                const int MaxProtocolLines = 500;
                while (ProtocolLog.Count > MaxProtocolLines)
                {
                    ProtocolLog.RemoveAt(0);
                }
            });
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

        /// <summary>Source / instruction breakpoints (Breakpoints panel).</summary>
        public BatchObservableCollection<BreakpointItem> SourceBreakpoints { get; } = new BatchObservableCollection<BreakpointItem>();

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

        /// <summary>Threads (RetroCore CPUs are single-threaded — one entry).</summary>
        public ObservableCollection<ThreadItem> Threads { get; } = new ObservableCollection<ThreadItem>();

        // ── Lifecycle / refresh ─────────────────────────────────────────────────────────

        /// <summary>
        /// Releases the debug panel gate when the debugger window closes.
        /// </summary>
        public void Shutdown()
        {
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
            if (_engine == null)
            {
                return;
            }

            List<RegisterItem>? regSnap = null;
            List<DisasmLineItem>? disSnap = null;
            List<BreakpointItem>? bpSnap = null;
            List<StackFrameItem>? stackSnap = null;
            List<MemoryRowItem>? memSnap = null;
            List<TraceItem>? traceSnap = null;
            List<string>? watchValues = null;
            string traceStatusLocal = TraceStatus;
            bool running = false;
            bool hasMachine = false;
            uint pc = 0;
            string proc = "(no machine)";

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
                MachineBase? machine = _engine.CurrentMachine;
                if (machine == null)
                {
                    return;
                }

                hasMachine = true;
                running = _engine.AutoRun;
                CpuBase cpu = machine.Cpu;
                DapDebugSession? session = _engine.Debug.Session;
                proc = TrimMachineName(machine.GetType().Name);

                RegistersBase? regs = cpu.CpuRegisters;
                if (regs != null)
                {
                    pc = (uint)regs.PC;
                    regSnap = SnapshotRegisters(regs);
                }

                bpSnap = SnapshotBreakpoints(session);
                int bpCount = bpSnap?.Count ?? 0;

                // Only rebuild the (heavier) disassembly when the PC moved or a breakpoint changed.
                // The code address is BreakpointAddress, not PC: on the x86 PC is the offset in
                // the code segment (IP / EIP), while the disassembler, the breakpoints and the
                // instruction history all name code by its linear address. On every other CPU
                // the two are the same.
                uint codeAddr = cpu.BreakpointAddress;
                if (codeAddr != _lastDisasmPc || bpCount != _lastBpCount || _disasmLinesBefore != _lastDisasmLinesBefore)
                {
                    disSnap = SnapshotDisassembly(cpu, session, codeAddr);
                    _lastDisasmPc = codeAddr;
                    _lastDisasmLinesBefore = _disasmLinesBefore;
                    _lastBpCount = bpCount;
                }

                stackSnap = SnapshotStack(cpu, pc);
                memSnap = SnapshotMemory(cpu, ParseHex(MemoryAddressText));

                // Read the trace ring only while stopped (it churns constantly while running).
                if (TraceEnabled && !running)
                {
                    traceSnap = SnapshotTrace(cpu);
                    traceStatusLocal = "ring " + (cpu.TraceRingBufferEnabled ? "on" : "off")
                        + ", cap " + cpu.TraceRingBufferCapacity.ToString(CultureInfo.InvariantCulture)
                        + ", " + cpu.TotalInstructionsExecuted.ToString(CultureInfo.InvariantCulture) + " instr";
                }

                watchValues = EvaluateWatches(regs, cpu);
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

            // Apply the snapshot to the observable surface (UI thread).
            State = !hasMachine ? DebuggerState.Disconnected : (running ? DebuggerState.Running : DebuggerState.Stopped);
            ConnectionLabel = hasMachine ? (running ? "Running" : "Connected") : "No machine";
            ProcessName = proc;
            StopReason = running ? string.Empty : "paused";
            Location = hasMachine ? "PC @ 0x" + pc.ToString("X4", CultureInfo.InvariantCulture) : string.Empty;

            if (regSnap != null)
            {
                Replace(Registers, regSnap);
            }

            if (disSnap != null)
            {
                Replace(Disassembly, disSnap);
            }

            if (bpSnap != null)
            {
                Replace(SourceBreakpoints, bpSnap);
            }

            if (stackSnap != null)
            {
                Replace(StackFrames, stackSnap);
            }

            if (memSnap != null)
            {
                Replace(MemoryRows, memSnap);
            }

            if (traceSnap != null)
            {
                Replace(TraceEntries, traceSnap);
            }

            TraceStatus = traceStatusLocal;
            StatusReport = BuildStatusReport(hasMachine, running, proc, pc, bpSnap?.Count ?? 0);

            if (watchValues != null)
            {
                for (int i = 0; i < watchValues.Count && i < Watches.Count; i++)
                {
                    Watches[i].Value = watchValues[i];
                }
            }

            if (hasMachine && Threads.Count == 0)
            {
                Threads.Add(new ThreadItem { Id = 1, Name = "main", IsCurrent = true });
            }

            if (SourceLines.Count == 0)
            {
                SourceLines.Add(new SourceLineItem { LineNumber = 0, Text = "(no source file for this machine — use the Disassembly tab)" });
            }
        }

        // ── Execution control (real engine) ────────────────────────────────────────────

        /// <summary>Resume execution.</summary>
        public void Continue()
        {
            StepMessage = string.Empty;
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
            Step((DapDebugSession session, out string? refusal) => session.StepOver(out refusal));
        }

        /// <summary>One instruction.</summary>
        public void StepIn()
        {
            Step((DapDebugSession session, out string? refusal) => session.StepIn(out refusal));
        }

        /// <summary>Until the subroutine the program is in has returned.</summary>
        public void StepOut()
        {
            Step((DapDebugSession session, out string? refusal) => session.StepOut(out refusal));
        }

        /// <summary>Step backward (only when supported; unsupported in-process for now).</summary>
        public void StepBack()
        {
        }

        /// <summary>
        /// Toggles an instruction breakpoint at <paramref name="addr"/> (clicked in the disassembly).
        /// </summary>
        /// <param name="addr">
        /// The instruction address.
        /// </param>
        public void ToggleBreakpoint(uint addr)
        {
            if (_engine == null)
            {
                return;
            }

            _engine.Invoke(() =>
            {
                DapDebugSession? session = _engine.Debug.Session;
                if (session == null)
                {
                    return;
                }

                if (session.Breakpoints.Contains(addr))
                {
                    int id = session.Breakpoints.GetId(addr);
                    if (id > 0)
                    {
                        session.Breakpoints.Remove(id);
                    }
                }
                else
                {
                    session.Breakpoints.Add(addr);
                }
            });

            _lastBpCount = -1;   // force the disassembly + breakpoint lists to rebuild
            Refresh();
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

        /// <summary>Adds a watch expression (a register name, or <c>*0xADDR</c> for a memory byte).</summary>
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

        /// <summary>Enables the CPU trace ring buffer (captures retired instructions).</summary>
        public void EnableTrace()
        {
            if (_engine == null)
            {
                return;
            }

            _engine.Invoke(() =>
            {
                MachineBase? machine = _engine.CurrentMachine;
                machine?.Cpu.EnableTraceRingBuffer(4096);
            });
            TraceEnabled = true;
            Refresh();
        }

        /// <summary>Disables the CPU trace ring buffer.</summary>
        public void DisableTrace()
        {
            if (_engine == null)
            {
                return;
            }

            _engine.Invoke(() =>
            {
                MachineBase? machine = _engine.CurrentMachine;
                machine?.Cpu.DisableTraceRingBuffer();
            });
            TraceEnabled = false;
            TraceEntries.Clear();
            TraceStatus = "Trace ring off.";
        }

        // The session makes the step, as for a client on the protocol: over a subroutine, out of one,
        // and with the break points left as they are.
        private void Step(SessionStep step)
        {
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
                string value = "0x" + rd.registerValue.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                bool changed = _prevReg.TryGetValue(rd.registerName, out ulong prev) && prev != rd.registerValue;
                _prevReg[rd.registerName] = rd.registerValue;

                int bits = rd.registerBits > 0 ? rd.registerBits : digits * 4;
                list.Add(new RegisterItem
                {
                    Name = rd.registerName,
                    Value = value,
                    Width = bits + "-bit",
                    Changed = changed,
                });
            }

            return list;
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
                list.Add(new DisasmLineItem
                {
                    Addr = a,
                    Address = "0x" + a.ToString(a > 0xFFFF ? "X8" : "X4", CultureInfo.InvariantCulture),
                    Text = lines[i].Text,
                    IsCurrent = lines[i].Kind == DisassemblyLineKind.Current,
                    HasBreakpoint = session != null && session.Breakpoints.Contains(a),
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

        private static List<BreakpointItem> SnapshotBreakpoints(DapDebugSession? session)
        {
            List<BreakpointItem> list = new List<BreakpointItem>();
            if (session == null)
            {
                return list;
            }

            IReadOnlyList<Breakpoint> bps = session.DescribeInstructionBreakpoints();
            for (int i = 0; i < bps.Count; i++)
            {
                Breakpoint bp = bps[i];
                list.Add(new BreakpointItem
                {
                    Id = bp.Id ?? 0,
                    Location = bp.InstructionReference ?? string.Empty,
                    BoundTo = DescribeBinding(bp),
                    Condition = bp.InstructionBreakpoint?.Condition ?? string.Empty,
                    Status = bp.Verified ? "OK" : "Pend",
                    Verified = bp.Verified,
                });
            }

            return list;
        }

        // The address space, the processor of a machine with several, and the level or program.
        private static string DescribeBinding(Breakpoint bp)
        {
            string text = bp.AddressSpace == DapDataAddressSpace.Physical ? "physical"
                : bp.AddressSpace == DapDataAddressSpace.ISpace ? "instruction space" : "virtual";
            if (bp.Processor != null) text += ", " + bp.Processor;
            if (bp.Pil.HasValue) text += ", level " + bp.Pil.Value.ToString(CultureInfo.InvariantCulture);
            if (bp.Program != null) text += ", " + bp.Program;
            return text;
        }

        private static List<StackFrameItem> SnapshotStack(CpuBase cpu, uint pc)
        {
            List<StackFrameItem> list = new List<StackFrameItem>();
            ICallStackTracker? tracker = cpu.CallStack;
            if (tracker != null)
            {
                System.Collections.Generic.IReadOnlyList<uint> frames = tracker.GetFrames();
                for (int i = 0; i < frames.Count; i++)
                {
                    uint a = frames[frames.Count - 1 - i];
                    list.Add(new StackFrameItem
                    {
                        Index = i,
                        Function = "(0x" + a.ToString("X4", CultureInfo.InvariantCulture) + ")",
                        Address = "0x" + a.ToString("X4", CultureInfo.InvariantCulture),
                        Location = string.Empty,
                    });
                }
            }

            // Innermost frame = current PC.
            list.Insert(0, new StackFrameItem
            {
                Index = 0,
                Function = "(current)",
                Address = "0x" + pc.ToString("X4", CultureInfo.InvariantCulture),
                Location = string.Empty,
            });
            for (int i = 0; i < list.Count; i++)
            {
                list[i].Index = i;
            }

            return list;
        }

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
            NumberBase numberBase = ToNumberBase(cpu, MemoryRadix);
            int addressBits = cpu.Description != null && cpu.Description.AddressBits > 0 ? cpu.Description.AddressBits : 16;
            bool bigEndian = cpu.Endian == Endian.BigEndian;

            List<MemoryRowItem> list = new List<MemoryRowItem>(rows);
            System.Text.StringBuilder data = new System.Text.StringBuilder(cols * 4);
            System.Text.StringBuilder ascii = new System.Text.StringBuilder(cols);
            Span<byte> unitBytesBuffer = stackalloc byte[2];
            for (int r = 0; r < rows; r++)
            {
                uint rowAddr = start + (uint)(r * cols);
                data.Clear();
                ascii.Clear();
                for (int c = 0; c < cols; c += unitBytes)
                {
                    for (int k = 0; k < unitBytes; k++)
                    {
                        byte b = cpu.ReadByteForDebugger(rowAddr + (uint)(c + k));
                        unitBytesBuffer[k] = b;
                        ascii.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
                    }

                    // Joined in the CPU's own byte order, so a 16-bit word reads the way the
                    // machine's documentation writes it.
                    ulong unit = MemoryDumpFormatter.JoinBytes(unitBytesBuffer.Slice(0, unitBytes), bigEndian);
                    if (c > 0) data.Append(' ');
                    data.Append(MemoryDumpFormatter.FormatUnit(unit, unitBytes * 8, numberBase));
                }

                list.Add(new MemoryRowItem
                {
                    Address = MemoryDumpFormatter.FormatUnit(rowAddr, addressBits, numberBase),
                    Hex = data.ToString(),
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

        private List<string> EvaluateWatches(RegistersBase? regs, CpuBase cpu)
        {
            // Build a register name -> formatted value map from the live snapshot.
            Dictionary<string, string> regMap = new Dictionary<string, string>();
            if (regs != null)
            {
                RegisterInfo info = regs.GetRegisterInfo();
                foreach (RegisterDetail rd in info.Registers.Values)
                {
                    int digits = rd.registerSize > 0 ? rd.registerSize : 1;
                    regMap[rd.registerName] = "0x" + rd.registerValue.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                }
            }

            List<string> vals = new List<string>(Watches.Count);
            for (int i = 0; i < Watches.Count; i++)
            {
                string e = Watches[i].Expression.Trim();
                string val;
                if (regMap.TryGetValue(e, out string? rv))
                {
                    val = rv;
                }
                else if (e.StartsWith("*", System.StringComparison.Ordinal))
                {
                    // *0xADDR — a single memory byte.
                    uint addr = ParseHex(e.Substring(1));
                    val = "0x" + cpu.ReadByteForDebugger(addr).ToString("X2", CultureInfo.InvariantCulture);
                }
                else
                {
                    val = "(?)";
                }

                vals.Add(val);
            }

            return vals;
        }

        private static List<TraceItem> SnapshotTrace(CpuBase cpu)
        {
            List<TraceItem> list = new List<TraceItem>();
            System.Collections.Generic.IReadOnlyList<ExecutionTrace> ring = cpu.GetTraceRingSnapshot(200);
            for (int i = 0; i < ring.Count; i++)
            {
                ExecutionTrace t = ring[i];
                list.Add(new TraceItem
                {
                    Pc = "0x" + t.Pc.ToString("X4", CultureInfo.InvariantCulture),
                    OpCode = "0x" + t.OpCode.ToString("X", CultureInfo.InvariantCulture),
                    Mnemonic = t.OpCodeName,
                    Text = t.Text,
                });
            }

            return list;
        }

        private string BuildStatusReport(bool hasMachine, bool running, string proc, uint pc, int bpCount)
        {
            if (!hasMachine)
            {
                return "No machine attached.";
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("State: ").Append(running ? "Running" : "Stopped").Append('\n');
            sb.Append("Process: ").Append(proc).Append('\n');
            sb.Append("PC: 0x").Append(pc.ToString("X4", CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("Breakpoints: ").Append(bpCount.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("supportsStepBack: ").Append(SupportsStepBack ? "Yes" : "No").Append('\n');
            sb.Append("supportsDataBreakpoints: ").Append(SupportsDataBreakpoints ? "Yes" : "No").Append('\n');
            sb.Append("Trace ring: ").Append(TraceEnabled ? "on" : "off");
            return sb.ToString();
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

        private void SetMockRunning()
        {
            StopReason = string.Empty;
            ConnectionLabel = "Running";
            State = DebuggerState.Running;
        }

        private void SetMockStopped(string reason)
        {
            StopReason = reason;
            ConnectionLabel = "Connected";
            State = DebuggerState.Stopped;
        }

        /// <summary>Seeds static sample data for mock / design-time mode.</summary>
        private void SeedMockData()
        {
            State = DebuggerState.Stopped;
            ConnectionLabel = "Connected";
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
