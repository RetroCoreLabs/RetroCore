//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Runs a <see cref="MachineBase"/> on a dedicated background thread and exposes its display,
    /// audio, input, and debug surfaces to any front end without coupling to a UI toolkit.
    /// </summary>
    /// <remarks>
    /// <para><b>Threading contract</b></para>
    /// The CPU is driven on one private thread, never the caller's UI thread. The thread executes
    /// a tick loop: drain queued input, run a clock-scaled slice of the machine, publish a frame.
    /// Cross-thread hand-off is done through the lock-free <see cref="Frames"/> and
    /// <see cref="Input"/> surfaces and the pull-model <see cref="Audio"/> pump, so the UI never
    /// blocks the emulation thread and vice versa.
    ///
    /// A single state lock guards machine attach/detach and the per-tick machine use. It is taken
    /// once per frame (around 60 Hz), never per instruction, so it adds no measurable hot-path
    /// cost; it simply guarantees the machine cannot be swapped out mid-run.
    ///
    /// <para><b>Real-time pacing</b></para>
    /// Each tick runs at most <c>CpuClockSpeed / TargetFps</c> instructions (clamped), so a fast
    /// 32-bit guest and a slow 8-bit guest both approximate wall-clock speed. A stopwatch sleeps
    /// out the remainder of each frame. Machines with audio are additionally throttled by the
    /// backend pulling on the <see cref="Audio"/> pump.
    /// </remarks>
    public sealed class EmulationEngine : IDisposable, IRenderedDisplayProvider
    {
        /// <summary>
        /// A per-frame service callback run on the emulation thread each tick (e.g. polling a network link).
        /// </summary>
        public delegate void FrameServiceHook();

        /// <summary>
        /// Asks the front end whether it is in text-input mode (typed characters reach the machine
        /// as characters) or raw mode (physical keys only).
        /// </summary>
        /// <returns>
        /// True in text-input mode.
        /// </returns>
        public delegate bool TextInputModeQuery();

        /// <summary>
        /// Called when the machine starts or stops running.
        /// </summary>
        /// <param name="running">
        /// True when the run loop runs the machine again, false when it stopped or paused it.
        /// </param>
        public delegate void RunStateChanged(bool running);

        /// <summary>
        /// Raised when the machine starts or stops running, whatever caused it: a pause or run
        /// command, the debugger, a breakpoint, the watchdog or a fault.
        /// </summary>
        /// <remarks>
        /// Raised on the thread that made the change, often the emulation thread, so a front end
        /// marshals to its own UI thread. The RetroCore window shows its Continue button from
        /// this (11 November 2026: the button showed while the machine was running).
        /// </remarks>
        public event RunStateChanged? OnRunStateChanged;

        /// <summary>Default frames-per-second the loop paces to when not overridden.</summary>
        private const int DefaultTargetFps = 60;

        /// <summary>Lower clamp on the per-frame instruction budget.</summary>
        private const int MinInstructionsPerFrame = 1_000;

        /// <summary>
        /// The most cycles one slice runs before the loop looks at input, control requests and the
        /// overrun guard again (guards a hung guest). A frame bigger than this runs as several slices.
        /// </summary>
        private const int MaxInstructionsPerFrame = 2_000_000;

        /// <summary>Fallback per-frame budget for machines with no scheduler clock (~1 MHz at 60 Hz).</summary>
        private const int FallbackInstructionsPerFrame = 17_000;

        /// <summary>
        /// The mixer backlog, in samples per chip, the run loop holds while the audio device is
        /// pulling: it waits while the backlog is above this and runs while it is below.
        /// </summary>
        /// <remarks>
        /// 3072 samples is about 70 ms at 44.1 kHz: room for several 512-frame device pulls in a
        /// row, and well inside the mixer's 8192-sample rings.
        /// </remarks>
        private const int AudioTargetBacklog = 3072;

        /// <summary>
        /// How recent the device's last pull must be for the device clock to pace the machine. Past
        /// this the device counts as stopped and the wall clock paces it.
        /// </summary>
        private const int AudioPullingWindowMs = 250;

        /// <summary>
        /// The shortest wait <see cref="WaitUntil"/> sleeps for, in milliseconds: half of what a sleep
        /// of 1 ms takes, so a wait ends as close to its moment as a sleep can.
        /// </summary>
        private const double ShortestSleepMs = 0.5;

        /// <summary>The longest single sleep, in milliseconds, so a stop of the engine is seen soon.</summary>
        private const int LongestSleepMs = 50;

        /// <summary>
        /// Emulated time the last <see cref="TickOnce"/> ran, in milliseconds of wall time at the speed
        /// setting; 0 when the machine did not run or does not count time (emulation thread only).
        /// </summary>
        private double _tickEmulatedMs;

        /// <summary>
        /// The most calls of the machine's Run that <see cref="RunToPictureEnd"/> makes for one frame.
        /// About six are used; the limit only stops a machine whose time hardly moves.
        /// </summary>
        private const int MaxRunsPerPicture = 64;

        /// <summary>Works out where the machine's pictures end (see <see cref="OnPictureDone"/>).</summary>
        private readonly PictureFollower _pictures = new PictureFollower();

        /// <summary>
        /// Scheduler ticks one unit of the machine's Run takes, learned as it runs: on the high side,
        /// so a frame comes up to the picture's end from below (emulation thread only).
        /// </summary>
        private double _ticksPerRunUnit = FirstTicksPerRunUnit;

        /// <summary>
        /// What <see cref="_ticksPerRunUnit"/> starts at: more than an instruction of most CPUs takes.
        /// </summary>
        private const double FirstTicksPerRunUnit = 8.0;

        /// <summary>Works out when the next frame of <see cref="RunLoop"/> is due (emulation thread only).</summary>
        private readonly FramePacer _pacer = new FramePacer();

        /// <summary>Plays the sound slower when the machine cannot keep its speed (emulation thread only).</summary>
        private readonly SoundStretch _stretch = new SoundStretch();

        /// <summary>
        /// Whether the sound buffer ran low and is being filled without waits (emulation thread only).
        /// </summary>
        private bool _fillingSound;

        /// <summary>When the last frame that was measured began, in stopwatch milliseconds (emulation thread only).</summary>
        private double _stretchFromMs;

        /// <summary>Triple-buffered framebuffer hand-off to the UI.</summary>
        private readonly FrameBufferExchange _frames = new FrameBufferExchange();

        /// <summary>Lock-free input ring filled by the UI, drained by the emulation thread.</summary>
        private readonly InputEventQueue _input = new InputEventQueue();

        /// <summary>
        /// The host's game pads: the front end's pad reader fills it (from any thread), the
        /// controller router reads it on the emulation thread.
        /// </summary>
        private readonly GamepadInbox _gamepads = new GamepadInbox();

        /// <summary>
        /// Maps the game pads and the keyboard joystick keys onto the attached machine's controller
        /// ports, once per frame on the emulation thread (see DrainInput).
        /// </summary>
        private readonly ControllerRouter _controllers;

        /// <summary>Audio pull pump bridging the machine mixer to the front end's audio backend.</summary>
        private readonly AudioPump _audio = new AudioPump();

        /// <summary>The clock behind <see cref="Clock"/>.</summary>
        private readonly HostClock _clock = new HostClock();

        /// <summary>
        /// The current machine mixer's statistics for run-loop audio back-pressure, or <c>null</c>
        /// for a silent machine. Written under <see cref="_stateLock"/> on attach; read (atomic
        /// reference) by the run loop for pacing.
        /// </summary>
        private Abstractions.Chips.IAudioStatistics? _audioStats;

        // How often a paused machine is asked for changed battery-backed memory, and when next
        // (on _clock; 0 = as soon as it pauses).
        private const double PauseSaveIntervalMs = 1000;
        private double _pauseSaveDueMs;

        /// <summary>The attached machine's sound mixer, told how fast the sound plays; null without one.</summary>
        private Abstractions.Chips.ISoundMixer? _soundMixer;

        /// <summary>Disk-activity aggregation feeding the UI's drive LEDs.</summary>
        private readonly StorageActivityHub _storageActivity = new StorageActivityHub();

        /// <summary>
        /// Wall-clock drip-feed queue for pasted / typed-in text (latch keyboards). One char per
        /// frame at 60 FPS (~60 chars/sec) — fast for paste while still letting a latch keyboard's
        /// firmware read each character before the next overwrites it.
        /// </summary>
        private readonly PasteQueue _pasteQueue = new PasteQueue(framesBetweenBatches: 1);

        /// <summary>Lazily-attached DAP gate; zero CPU cost until a debugger engages.</summary>
        private readonly DebugGate _debug;

        /// <summary>Guards machine swap and per-tick machine use across UI and emulation threads.</summary>
        private readonly object _stateLock = new object();

        /// <summary>The attached machine, or <c>null</c> when none. Guarded by <see cref="_stateLock"/>.</summary>
        private MachineBase? _machine;

        /// <summary>Per-frame service callbacks (e.g. a network link Poll), run on the emulation thread each tick.</summary>
        private readonly List<FrameServiceHook> _frameHooks = new List<FrameServiceHook>();

        /// <summary>Cached primary display chip of the attached machine, or <c>null</c>.</summary>
        private IDisplayChip? _display;

        // Stand-in display for a machine that has NO framebuffer of its own (IConsoleHost but not
        // IGraphicsMachine — ACCP, CP/M, ND-100). The host supplies a console renderer's surface
        // here; without it PublishFrame has nothing to publish and the window stays black with no
        // explanation, which is exactly how a serial-only machine used to look.
        private IDisplayChip? _fallbackDisplay;

        // Host notice screen — plain words painted for the user when something is wrong that the
        // machine itself cannot report. Takes precedence over BOTH displays above, because the
        // case it exists for is a machine that renders a perfectly valid black rectangle: with a
        // required ROM missing the CPU executes zeroed memory, so the machine's own framebuffer is
        // real, live and completely uninformative. Cleared on detach and by ClearNotice().
        private IDisplayChip? _noticeDisplay;

        private const string ScreenRomTitle = "Graphics card ROM missing";

        // The missing screen ROM last told about, so that it is said once and can be dismissed.
        private string? _screenRomNotice;

        // Plain-text form of the notice above, so a host can also show it in a status bar, a
        // dialog, or a log window without re-deriving it from pixels.
        private string _noticeText = string.Empty;

        // Set when a notice is raised, cleared once its frame has actually been handed to the
        // exchange. A notice is painted ONCE, and TerminalDisplay reports HasNewFrame only until
        // its buffer is read — so anything that reads the buffer first (host.screenshot,
        // display.save, a test) would consume the single "new frame" signal and the publisher
        // would then skip it forever, leaving the black window the notice exists to replace. This
        // flag forces the first publish regardless of HasNewFrame.
        private bool _noticePending;

        // Set when a console surface becomes the stand-in display, cleared once its frame has been
        // handed to the exchange. Same reason as _noticePending: the console paints its first
        // screen (the attach banner) once, and if that single HasNewFrame signal is lost - read by
        // someone else, or drained by the window wiping the previous machine's picture - a machine
        // that prints nothing more shows a black window for ever (S/370, 2026-12-02).
        private bool _fallbackPending;

        // Set while a host pause with a notice (PauseWithNotice) stands, so Continue and Reset take
        // the notice away again, exactly as they do for the engine's own stops.
        private bool _pauseNoticeShown;

        // One guest fault is reported per attached machine. A machine that faults on its first
        // instruction faults on every one, so without this the loop would log and repaint sixty
        // times a second. Reset on attach and detach so the NEXT machine can report its own.
        private bool _faultReported;

        // Console port that receives typed bytes when the machine has console ports but no
        // keyboard. Without it every keystroke aimed at a serial-only machine was dropped.
        private Abstractions.Machines.Console.IMachineConsole? _fallbackConsole;

        // Ctrl held? Tracked here because a Ctrl chord raises no text-input event, so the console
        // path has to synthesise the control byte itself.
        private bool _ctrlHeld;

        // The keyboard sink the text-input mode was last told to, and the mode it was told. The
        // mode is pushed again when either changes (a new machine, or input.mode flipped).
        private IInputMachine? _textModeTarget;
        private bool _textModePushed;

        /// <summary>Static [Machine] horizontal pixel-aspect factor — fallback when a chip leaves its capability 0.</summary>
        private int _machineXFactor = 1;

        /// <summary>Static [Machine] vertical pixel-aspect factor — fallback when a chip leaves its capability 0.</summary>
        private int _machineYFactor = 1;

        /// <summary>
        /// Secondary display chips of the attached machine (C128 VDC, multi-head Sun), excluding the
        /// primary. Empty for single-display machines. Swapped under <see cref="_stateLock"/> on attach.
        /// </summary>
        private IDisplayChip[] _secondaryDisplays = System.Array.Empty<IDisplayChip>();

        /// <summary>
        /// One framebuffer hand-off per secondary display, index-aligned with <see cref="_secondaryDisplays"/>.
        /// Each head publishes independently so resolutions and refresh can differ.
        /// </summary>
        private FrameBufferExchange[] _secondaryFrames = System.Array.Empty<FrameBufferExchange>();

        /// <summary>
        /// Terminal screens the host shows for the machine's serial ports (one VT100 surface per
        /// port, "Terminal 1", "Terminal 2", ...). Empty when the host shows none. Swapped under
        /// <see cref="_stateLock"/> by <see cref="SetTerminalDisplays"/>.
        /// </summary>
        private IDisplayChip[] _terminalDisplays = System.Array.Empty<IDisplayChip>();

        /// <summary>
        /// One framebuffer hand-off per terminal screen, index-aligned with <see cref="_terminalDisplays"/>.
        /// </summary>
        private FrameBufferExchange[] _terminalFrames = System.Array.Empty<FrameBufferExchange>();

        /// <summary>
        /// The console port typed keys go to while the user has a terminal tab in front, or
        /// <c>null</c> when the machine's own screen is in front. Wins over
        /// <see cref="_fallbackConsole"/>, because the user picked it by bringing that tab forward.
        /// </summary>
        private Abstractions.Machines.Console.IMachineConsole? _inputConsole;

        /// <summary>Cached keyboard sink of the attached machine, or <c>null</c>.</summary>
        private IInputMachine? _inputMachine;

        /// <summary>Cached pointer sink of the attached machine, or <c>null</c>.</summary>
        private IPointerInputMachine? _pointerMachine;

        /// <summary>The emulation thread, or <c>null</c> when not started.</summary>
        private Thread? _thread;

        /// <summary>
        /// Monotonic stopwatch owned by <see cref="TickFrame"/> for host-driven (single-thread) pacing
        /// of the effective-clock metric. Created lazily on the first <see cref="TickFrame"/> call so it
        /// stays null on the thread-based path (which owns its own stopwatch inside <see cref="RunLoop"/>).
        /// Browser/WASM hosts cannot spawn a background thread, so they drive <see cref="TickFrame"/> from
        /// their own animation-frame callback instead of calling <see cref="Start"/>.
        /// </summary>
        private Stopwatch? _tickFrameStopwatch;

        /// <summary><see cref="_tickFrameStopwatch"/> ticks at the previous <see cref="TickFrame"/> call (wall-clock governor).</summary>
        private long _tickFrameLastTicks;

        /// <summary>Emulated CPU cycles owed to the wall clock, carried between <see cref="TickFrame"/> calls.</summary>
        private double _tickFrameOwedCycles;

        /// <summary>Max emulated frames a single <see cref="TickFrame"/> call will catch up, bounding post-stall bursts.</summary>
        private const int MaxCatchUpFrames = 4;

        /// <summary>Loop run flag; cleared to stop the thread.</summary>
        private volatile bool _running;

        // The host drives the machine itself with TickFrame (a web page), so there is no thread and
        // _running stays false. A frame of several slices must not take that for a stop.
        private volatile bool _drivenByTickFrame;

        /// <summary>
        /// When set, the loop runs the machine for the whole of every frame instead of one
        /// sixtieth of its rated clock (see <see cref="FullSpeed"/>).
        /// </summary>
        private volatile bool _fullSpeed;

        // What was asked for through FullSpeed. A machine that starts at full speed by itself sets only
        // _fullSpeed, so the next machine gets this choice back.
        private volatile bool _fullSpeedChosen;

        /// <summary>
        /// The speed setting in percent of the rated clock (see <see cref="SpeedPercent"/>).
        /// </summary>
        private volatile int _speedPercent = MachineBase.DefaultSpeedPercent;

        /// <summary>Number of callers currently waiting for, or holding, the state lock for control.</summary>
        /// <remarks>
        /// Read by the run loop so it stands aside instead of barging back in. See
        /// <see cref="ControlHandoffMaxWaitMs"/>.
        /// </remarks>
        private int _controlWaiters;

        /// <summary>Number of control calls that no longer wait for a turn.</summary>
        /// <remarks>
        /// <see cref="Invoke"/> counts when its action has run or thrown. <see cref="TryInvoke"/> counts when
        /// it has the lock, before its action runs, or when it gives up. Both as <see cref="_controlWaiters"/>.
        /// The run loop reads it to tell the callers it stood aside for from those that came later.
        /// It turns over after 2^32 calls; only differences of it are used, so that does not matter.
        /// </remarks>
        private int _controlDone;

        /// <summary>The door that callers pass before they wait for the state lock.</summary>
        /// <remarks>
        /// The run loop holds it while it waits for the state lock. Monitor is not fair: callers that
        /// come one after another could take the state lock past the run loop each time. Nobody holds
        /// the door while running the machine or a command, and a thread that has the state lock
        /// already does not go through it, so it cannot make two threads wait for each other.
        /// </remarks>
        private readonly object _controlDoor = new object();

        /// <summary>
        /// Longest the run loop will stand aside for control callers before running a tick anyway.
        /// </summary>
        /// <remarks>
        /// Bounded on purpose. A control caller that never finishes must not be able to stop
        /// emulation for ever — that would only move the freeze from one thread to the other.
        /// </remarks>
        private const int ControlHandoffMaxWaitMs = 250;

        /// <summary>Wall-clock ticks when the current <c>machine.Run</c> call began; 0 when not inside one.</summary>
        private long _runEnteredTicks;

        /// <summary>
        /// The default for <see cref="RunOverrunStopMs"/>: thirty seconds.
        /// </summary>
        /// <remarks>
        /// It was two seconds until 10 November 2026. That stopped a live OS/2 Warp 3 install
        /// when a debugger trace made one frame step slow for a moment: the machine was busy,
        /// not hung. Thirty seconds still catches a machine that is truly not coming back, and
        /// a slow moment no longer ends a session.
        /// </remarks>
        public const int DefaultRunOverrunStopMs = 30000;

        /// <summary>
        /// How long one <c>machine.Run</c> slice (or one tick phase) may take before the
        /// machine is force-stopped, in milliseconds.
        /// </summary>
        private volatile int _runOverrunStopMs = DefaultRunOverrunStopMs;

        /// <summary>
        /// How long one <c>machine.Run</c> slice (or one tick phase) may take before the
        /// machine is force-stopped, in milliseconds.
        /// </summary>
        /// <remarks>
        /// A slice is meant to be a fraction of a frame, so anything near this limit means the
        /// guest is stuck. Values below one millisecond are taken as one.
        /// </remarks>
        public int RunOverrunStopMs
        {
            get { return _runOverrunStopMs; }
            set { _runOverrunStopMs = value < 1 ? 1 : value; }
        }

        /// <summary>Set when the engine force-stopped a machine for overrunning, so it is reported once.</summary>
        private bool _overrunReported;

        /// <summary>Measured cycles retired per unit of the machine's Run argument.</summary>
        /// <remarks>
        /// 1.0 means Run counts cycles; about 9 means it counts Z80 instructions. Learned from
        /// what the CPU actually retires — see <see cref="RunOneFrameOfCycles"/>. Reset on attach,
        /// because it describes the machine, not the engine.
        /// </remarks>
        private double _cyclesPerRunUnit = 1.0;

        /// <summary>How fast the cycles-per-unit estimate follows what was just measured.</summary>
        /// <remarks>
        /// A quarter converges within a handful of frames while still smoothing out a single odd
        /// one. Snapping straight to the last frame makes the machine's speed visibly uneven.
        /// </remarks>
        private const double CycleEstimateSmoothing = 0.25;

        /// <summary>Which part of a tick the emulation thread is currently inside.</summary>
        /// <remarks>
        /// Written by the emulation thread, read by the watchdog and by diagnostics, both without
        /// the lock — the whole point is to be readable when the lock cannot be taken. It answers
        /// "stuck WHERE", which is the first question when a tick stops returning and the only one
        /// a frozen UI cannot otherwise answer.
        /// </remarks>
        private volatile int _tickPhase;

        /// <summary>Wall-clock ticks when the current tick phase was entered.</summary>
        private long _tickPhaseEnteredTicks;

        /// <summary>Tick phase: not inside a tick.</summary>
        private const int PhaseIdle = 0;

        /// <summary>Tick phase: draining host input into the machine.</summary>
        private const int PhaseInput = 1;

        /// <summary>Tick phase: running the CPU slice.</summary>
        private const int PhaseRun = 2;

        /// <summary>Tick phase: running per-frame host services.</summary>
        private const int PhaseHooks = 3;

        /// <summary>Tick phase: publishing the frame.</summary>
        private const int PhasePublish = 4;

        /// <summary>Watchdog thread; supervises the emulation thread without ever taking the lock.</summary>
        private Thread? _watchdogThread;

        /// <summary>How often the watchdog checks on the emulation thread.</summary>
        private const int WatchdogPollMs = 250;

        /// <summary>Set once the watchdog has force-stopped the current machine.</summary>
        private volatile bool _watchdogTripped;

        /// <summary>
        /// Whether the watchdog has stopped the attached machine for not responding.
        /// </summary>
        /// <remarks>
        /// Lock-free on purpose, like the rest of the watchdog's surface: a caller asking whether
        /// the machine was killed must not have to wait on the machine that was killed.
        /// </remarks>
        public bool WatchdogTripped
        {
            get { return _watchdogTripped; }
        }

        /// <summary>When <c>false</c> the loop skips running the CPU (paused for debugging).</summary>
        private volatile bool _autoRun = true;

        /// <summary>Target frames per second; read each tick so it can be changed live.</summary>
        private volatile int _targetFps = DefaultTargetFps;

        // ─── Live effective-CPU-clock metric (measured, not configured) ─────────────────────────
        // FPS is NOT measured here — the display chip already runs a FrameRateTracker, surfaced via
        // IDisplayChip.GetDisplayStatistics().CurrentFPS, and MeasuredFps simply passes that through
        // (no duplicate frame counting). The effective CPU clock has no existing live measurement
        // (PerfRecorder is a test-time JSONL recorder), so the run loop samples CpuBase.TotalCycles
        // against the wall clock over a short rolling window. The backing fields are written only on
        // the emulation thread and read racily (by design — display stat) on the UI thread.

        /// <summary>Length of the effective-clock sampling window. Long enough to be steady, short enough to feel live.</summary>
        private const double MetricsWindowMs = 500.0;

        /// <summary><c>CpuBase.TotalCycles</c> snapshot at the last clock sample (run-loop thread only).</summary>
        private long _metricsLastCycles;

        /// <summary>Time of the last clock sample, in milliseconds (run-loop thread only).</summary>
        private double _metricsLastMs;

        /// <summary>Most recent measured effective CPU clock, in Hz (emulated cycles per real second).</summary>
        private double _measuredClockHz;

        /// <summary>Instruction counter at the start of the current metrics window.</summary>
        private long _metricsLastInstructions;

        /// <summary>
        /// Initializes a new <see cref="EmulationEngine"/>.
        /// </summary>
        /// <remarks>
        /// Pass <paramref name="debugSession"/> to share one DAP session with the CLI
        /// <c>dap.*</c> commands; leave it <c>null</c> to let the gate own its own.
        /// </remarks>
        /// <param name="debugSession">
        /// An externally-owned DAP session to share, or <c>null</c>.
        /// </param>
        public EmulationEngine(Debugger.Dap.Server.DapDebugSession? debugSession = null)
        {
            // The gate forwards DAP continue/pause straight to our run flag.
            _debug = new DebugGate(SetAutoRun, debugSession, new EngineDapHost(this));
            _controllers = new ControllerRouter(_gamepads);
        }

        /// <summary>
        /// Gets the clock the engine paces the machine by.
        /// </summary>
        /// <value>
        /// The computer's clock, unless another one was given when the engine was made.
        /// </value>
        public HostClock Clock
        {
            get { return _clock; }
            init
            {
                _clock = value ?? throw new ArgumentNullException(nameof(value));
                _audio.Clock = value;
            }
        }

        /// <summary>
        /// Gets the framebuffer hand-off surface the UI consumes to draw frames.
        /// </summary>
        /// <value>
        /// The triple-buffered <see cref="FrameBufferExchange"/>.
        /// </value>
        public FrameBufferExchange Frames
        {
            get { return _frames; }
        }

        /// <summary>
        /// Gets the number of secondary displays the attached machine drives (0 for a single screen).
        /// </summary>
        /// <value>
        /// The secondary display count; the primary is exposed separately through <see cref="Frames"/>.
        /// </value>
        public int SecondaryDisplayCount
        {
            get { return _secondaryDisplays.Length; }
        }

        /// <summary>
        /// Gets the framebuffer hand-off surface for a secondary display.
        /// </summary>
        /// <param name="index">
        /// Zero-based secondary index in the range 0..<see cref="SecondaryDisplayCount"/>-1.
        /// </param>
        /// <returns>
        /// The secondary display's <see cref="FrameBufferExchange"/>, or <c>null</c> when out of range.
        /// </returns>
        public FrameBufferExchange? SecondaryFrames(int index)
        {
            FrameBufferExchange[] frames = _secondaryFrames;
            if (index < 0 || index >= frames.Length)
            {
                return null;
            }

            return frames[index];
        }

        /// <summary>
        /// Gets a secondary display chip (for its dimensions and <see cref="DisplayCapabilities.Type"/>).
        /// </summary>
        /// <param name="index">
        /// Zero-based secondary index in the range 0..<see cref="SecondaryDisplayCount"/>-1.
        /// </param>
        /// <returns>
        /// The secondary <see cref="IDisplayChip"/>, or <c>null</c> when out of range.
        /// </returns>
        public IDisplayChip? SecondaryDisplay(int index)
        {
            IDisplayChip[] displays = _secondaryDisplays;
            if (index < 0 || index >= displays.Length)
            {
                return null;
            }

            return displays[index];
        }

        /// <summary>
        /// Gets the number of terminal screens set by <see cref="SetTerminalDisplays"/>.
        /// </summary>
        /// <value>
        /// The terminal screen count; 0 when the host shows no serial-port terminals.
        /// </value>
        public int TerminalDisplayCount
        {
            get { return _terminalDisplays.Length; }
        }

        /// <summary>
        /// Gets the framebuffer hand-off for one terminal screen.
        /// </summary>
        /// <param name="index">
        /// Zero-based terminal index in the range 0..<see cref="TerminalDisplayCount"/>-1.
        /// </param>
        /// <returns>
        /// The terminal's <see cref="FrameBufferExchange"/>, or <c>null</c> when out of range.
        /// </returns>
        public FrameBufferExchange? TerminalFrames(int index)
        {
            FrameBufferExchange[] frames = _terminalFrames;
            if (index < 0 || index >= frames.Length)
            {
                return null;
            }

            return frames[index];
        }

        /// <summary>
        /// Gets the host's game pads; the front end's pad reader publishes each pad's state here.
        /// </summary>
        /// <value>
        /// The inbox the controller router reads once per frame.
        /// </value>
        public GamepadInbox Gamepads
        {
            get { return _gamepads; }
        }

        /// <summary>
        /// Gets the controller router of the attached machine's controller ports. The UI asks it
        /// which keys belong to the keyboard joystick (<see cref="ControllerRouter.ClaimsKey"/>).
        /// </summary>
        /// <value>
        /// The router; attached to every machine this engine runs.
        /// </value>
        public ControllerRouter Controllers
        {
            get { return _controllers; }
        }

        /// <summary>
        /// Gets the input queue the UI enqueues keyboard, pointer, and keyboard joystick events into.
        /// </summary>
        /// <value>
        /// The single-producer/single-consumer <see cref="InputEventQueue"/>.
        /// </value>
        public InputEventQueue Input
        {
            get { return _input; }
        }

        /// <summary>
        /// Gets the audio pump the front end's audio backend pulls samples from.
        /// </summary>
        /// <value>
        /// The <see cref="AudioPump"/> bridging the active machine's mixer.
        /// </value>
        public AudioPump Audio
        {
            get { return _audio; }
        }

        /// <summary>
        /// Gets the paste / type-in drip-feed queue, shared with the <c>kb.queue</c> / <c>kb.paste</c>
        /// commands. The engine drains it into the attached machine's keyboard each tick.
        /// </summary>
        /// <value>
        /// The <see cref="PasteQueue"/>.
        /// </value>
        public PasteQueue PasteQueue
        {
            get { return _pasteQueue; }
        }

        /// <summary>
        /// Gets or sets where the engine reads the front end's input mode, or null when the front end
        /// does not report one.
        /// </summary>
        /// <remarks>
        /// The engine tells the attached keyboard machine the mode (IInputMachine.SetTextInputMode)
        /// on the emulation thread, before it delivers keys, and again whenever the mode or the
        /// machine changes. A machine that receives characters in text mode drops the physical
        /// Shift key there, because it makes its own Shift for each character. Without this the
        /// desktop app never told the machine, so on a Norwegian keyboard Shift+0 reached the PC/AT
        /// as the character = AND a held Shift, and MINIX read + (2026-11-02). With no source set
        /// nothing is pushed, as before.
        /// </remarks>
        /// <value>
        /// The mode query, or null.
        /// </value>
        public TextInputModeQuery? TextInputModeSource { get; set; }

        /// <summary>
        /// Gets the disk-activity hub feeding the UI's drive LEDs.
        /// </summary>
        /// <value>
        /// The <see cref="StorageActivityHub"/> aggregating block activity.
        /// </value>
        public StorageActivityHub StorageActivity
        {
            get { return _storageActivity; }
        }

        /// <summary>
        /// Gets the attached machine's device-activity hub feeding the host's activity LEDs (drive
        /// lamps + serial TX/RX), or <c>null</c> when no machine is attached.
        /// </summary>
        /// <value>
        /// The current machine's <see cref="Machines.Base.Activity.DeviceActivityHub"/>, or <c>null</c>.
        /// </value>
        public Machines.Base.Activity.DeviceActivityHub? DeviceActivity
        {
            get { return _machine?.DeviceActivity; }
        }

        /// <summary>
        /// Runs an action exclusively with the emulation tick, so it never races a running CPU slice.
        /// </summary>
        /// <remarks>
        /// The action runs under the same lock <c>TickOnce</c> holds while executing the machine, so
        /// the UI can safely mutate the attached machine (insert a cartridge, reset it, swap media)
        /// without colliding with the background thread mid-instruction. The action runs on the
        /// caller's thread; the caller briefly blocks until the current tick finishes.
        /// </remarks>
        /// <param name="action">
        /// The mutation to run; ignored when <c>null</c>.
        /// </param>
        public void Invoke(Action action)
        {
            if (action == null)
            {
                return;
            }

            // Announce the wait BEFORE blocking. Monitor is not fair: the emulation thread
            // finishes a tick, releases the lock and re-acquires it immediately, and on a machine
            // whose slice costs more than a frame period that happens continuously — so a waiter
            // here can be barged past indefinitely. Measured 2026-09-05 with the Macintosh SE:
            // every 50 ms TryInvoke failed, and the first blocking property read after it never
            // returned, which is what the user saw as "cannot power off, cannot quit".
            // The run loop reads this counter and stands aside.
            System.Threading.Interlocked.Increment(ref _controlWaiters);

            // A machine thread asleep in an idle wait inside Run wakes now and ends its slice, so
            // the wait here is not as long as that sleep.
            _machine?.WakeMachineThread();
            try
            {
                if (!System.Threading.Monitor.IsEntered(_stateLock))
                {
                    // Shut while the machine waits for its turn (see _controlDoor).
                    lock (_controlDoor)
                    {
                    }
                }

                lock (_stateLock)
                {
                    action();
                }
            }
            finally
            {
                System.Threading.Interlocked.Increment(ref _controlDone);
                System.Threading.Interlocked.Decrement(ref _controlWaiters);
            }
        }

        /// <summary>
        /// Tells whether the calling thread holds the machine lock now: it is the emulation thread
        /// inside a tick, or a caller inside <see cref="Invoke"/>. The command stack uses it to
        /// decide whether a command that needs the machine thread must go through <see cref="Invoke"/>.
        /// </summary>
        /// <returns>True when the caller holds the lock.</returns>
        public bool IsMachineLockHeldByCaller()
        {
            return System.Threading.Monitor.IsEntered(_stateLock);
        }

        /// <summary>
        /// Asks the attached machine to stop WITHOUT taking the state lock.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when a machine was attached and asked to stop.
        /// </returns>
        /// <remarks>
        /// <para><b>The kill switch. It must work when everything else does not.</b></para>
        /// Every other control path — power off, machine swap, quit — goes through
        /// <see cref="Invoke"/> and therefore waits on the state lock, which the emulation thread
        /// holds across the CPU slice. That is exactly the wrong dependency for the one operation
        /// whose entire job is to rescue a machine that has stopped behaving.
        ///
        /// <para>So this deliberately takes NO lock. It reads the machine reference and calls
        /// <c>Stop</c>, which sets a volatile flag every machine's Run loop tests between
        /// instruction batches. The slice then returns on its own and the lock is released
        /// normally. Nothing is mutated here, so there is nothing for the lock to protect.</para>
        /// </remarks>
        public bool RequestMachineStop()
        {
            MachineBase? machine = _machine;
            if (machine == null)
            {
                return false;
            }

            SetRunFlag(false);
            machine.Stop();
            return true;
        }

        /// <summary>
        /// Milliseconds the current CPU slice has been running, or 0 when no slice is in progress.
        /// </summary>
        /// <remarks>
        /// Lock-free by design, for the same reason as <see cref="RequestMachineStop"/>: a caller
        /// asking "is the machine stuck?" cannot be made to wait on the machine that is stuck.
        /// </remarks>
        public long CurrentRunSliceMs
        {
            get
            {
                long entered = System.Threading.Interlocked.Read(ref _runEnteredTicks);
                if (entered == 0) return 0;
                long elapsed = Stopwatch.GetTimestamp() - entered;
                return elapsed * 1000 / Stopwatch.Frequency;
            }
        }

        /// <summary>
        /// Runs an action under the emulation lock ONLY if the lock is free within
        /// <paramref name="timeoutMs"/>; otherwise does nothing and reports failure.
        /// </summary>
        /// <param name="action">
        /// The action to run; ignored when <c>null</c>.
        /// </param>
        /// <param name="timeoutMs">
        /// How long to wait for the lock before giving up.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the action ran; <see langword="false"/> when the lock was busy.
        /// </returns>
        /// <remarks>
        /// This exists for READ-ONLY observers that poll on the UI thread — the debugger's 150 ms
        /// refresh above all. <see cref="Invoke"/> blocks until the current CPU slice finishes,
        /// and <c>TickOnce</c> holds the lock across the WHOLE slice (up to two million
        /// instructions), so a polling observer on the UI thread stalls the window several times
        /// a second and then holds the lock itself while it reads. The two threads end up taking
        /// turns freezing each other, which is what made opening the debugger hang the app.
        ///
        /// Skipping a refresh is free — the next one is 150 ms away and shows the same data. Use
        /// this for observation. Never use it for a MUTATION: a dropped cartridge insert or reset
        /// would be silently lost, and those must keep using <see cref="Invoke"/>.
        /// </remarks>
        public bool TryInvoke(Action action, int timeoutMs)
        {
            if (action == null)
            {
                return false;
            }

            // Same hand-off as Invoke: announce the wait so the run loop stands aside, or this
            // poll loses the race every time on a machine that overruns its frame budget.
            System.Threading.Interlocked.Increment(ref _controlWaiters);
            _machine?.WakeMachineThread();
            bool entered = false;
            try
            {
                int left = timeoutMs;
                bool passed = System.Threading.Monitor.IsEntered(_stateLock);
                if (!passed)
                {
                    // Shut while the machine waits for its turn (see _controlDoor). The time spent
                    // here comes off the caller's limit; a negative limit means no limit.
                    long start = Environment.TickCount64;
                    passed = System.Threading.Monitor.TryEnter(_controlDoor, timeoutMs);
                    if (passed)
                    {
                        System.Threading.Monitor.Exit(_controlDoor);
                        if (timeoutMs > 0)
                        {
                            left = (int)Math.Max(0, timeoutMs - (Environment.TickCount64 - start));
                        }
                    }
                }
                entered = passed && System.Threading.Monitor.TryEnter(_stateLock, left);
            }
            finally
            {
                System.Threading.Interlocked.Increment(ref _controlDone);
                System.Threading.Interlocked.Decrement(ref _controlWaiters);
            }

            if (!entered)
            {
                return false;
            }

            try
            {
                action();
            }
            finally
            {
                System.Threading.Monitor.Exit(_stateLock);
            }

            return true;
        }

        /// <summary>
        /// Registers a callback run once per frame on the emulation thread, after the CPU slice and
        /// before the frame is published. Use for per-frame host services such as polling a network
        /// link. Idempotent; safe to call from the UI thread.
        /// </summary>
        /// <param name="hook">
        /// The per-frame callback; ignored when <c>null</c> or already registered.
        /// </param>
        public void AddFrameServiceHook(FrameServiceHook hook)
        {
            if (hook == null)
            {
                return;
            }

            lock (_stateLock)
            {
                if (!_frameHooks.Contains(hook))
                {
                    _frameHooks.Add(hook);
                }
            }
        }

        /// <summary>
        /// Removes a previously registered per-frame service callback.
        /// </summary>
        /// <param name="hook">
        /// The callback to remove; a no-op when not registered.
        /// </param>
        public void RemoveFrameServiceHook(FrameServiceHook hook)
        {
            lock (_stateLock)
            {
                _frameHooks.Remove(hook);
            }
        }

        /// <summary>
        /// Gets the debug gate that lazily attaches a DAP session when debugging engages.
        /// </summary>
        /// <value>
        /// The <see cref="DebugGate"/> owning the optional <see cref="Debugger.Dap.Server.DapDebugSession"/>.
        /// </value>
        public DebugGate Debug
        {
            get { return _debug; }
        }

        /// <summary>
        /// Gets the currently attached machine, or <c>null</c> when none is attached.
        /// </summary>
        /// <value>
        /// The attached <see cref="MachineBase"/>, or <c>null</c>.
        /// </value>
        public MachineBase? CurrentMachine
        {
            get { return _machine; }
        }

        /// <summary>
        /// Gets a value indicating whether the emulation thread is running.
        /// </summary>
        /// <value>
        /// <c>true</c> between <see cref="Start"/> and <see cref="Stop"/>.
        /// </value>
        public bool IsRunning
        {
            get { return _running; }
        }

        /// <summary>
        /// Gets a value indicating whether the CPU loop is currently executing instructions.
        /// </summary>
        /// <value>
        /// <c>true</c> when running; <c>false</c> when parked for debugging.
        /// </value>
        public bool AutoRun
        {
            get { return _autoRun; }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the machine runs as fast as the host can, instead
        /// of at its rated clock.
        /// </summary>
        /// <value>
        /// <c>true</c> at full speed; <c>false</c> (the default) at the rated clock.
        /// </value>
        /// <remarks>
        /// <para>
        /// Normally a frame runs one sixtieth of the rated clock and the loop then waits out the rest
        /// of the frame - that wait is the only thing that holds a 10 MHz machine at 10 MHz. At full
        /// speed the loop keeps running the machine, slice after slice, until the frame's time is
        /// used up, then draws and starts the next frame at once. A frame still takes about one
        /// sixtieth of a second of wall time, so the screen, input and the control hand-off keep
        /// their normal rhythm.
        /// </para>
        /// <para>
        /// The machine is not changed. A guest that counts time in CPU cycles sees the same time;
        /// it only reaches it sooner. Sound is not kept in time: the machine makes samples faster
        /// than the device plays them and the mixer drops the extra ones.
        /// </para>
        /// </remarks>
        public bool FullSpeed
        {
            get { return _fullSpeed; }
            set
            {
                _fullSpeedChosen = value;
                _fullSpeed = value;
                PushRunSpeedToMachine();
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether a machine that says so
        /// (<see cref="Abstractions.Machines.MachineAttribute.StartsAtFullSpeed"/>) is attached at full speed.
        /// </summary>
        /// <value><see langword="true"/> from the start. A host switches it off when the user gave a speed to hold.</value>
        public bool MachineMayStartAtFullSpeed { get; set; } = true;

        /// <summary>
        /// Gets or sets how fast the machine runs when not at <see cref="FullSpeed"/>, in percent
        /// of its rated clock.
        /// </summary>
        /// <value>
        /// 100 is the real machine's speed. Clamped to <see cref="MachineBase.MinSpeedPercent"/> ..
        /// <see cref="MachineBase.MaxSpeedPercent"/>.
        /// </value>
        /// <remarks>
        /// <para>
        /// The loop gives the machine this share of its rated clock each frame: at 200 % a 1 MHz
        /// machine gets two million cycles a second, at 50 % half a million. The machine's own
        /// CPU throttle gets the same factor (see <c>MachineBase.ApplyRunSpeed</c>), or it would
        /// hold the old speed.
        /// </para>
        /// <para>
        /// As with full speed, the guest itself is not changed: it counts the same cycles; only
        /// the wall clock passes faster or slower against them. Sound stays whole; its pitch moves
        /// with the speed, an octave up at 200 % and an octave down at 50 %.
        /// </para>
        /// </remarks>
        public int SpeedPercent
        {
            get { return _speedPercent; }
            set
            {
                _speedPercent = MachineBase.ClampSpeedPercent(value);
                PushRunSpeedToMachine();
            }
        }

        /// <summary>
        /// Gets the clock the machine is asked to run at now: the rated clock times the speed
        /// setting, in hertz.
        /// </summary>
        /// <value>
        /// <see cref="RatedClockHz"/> times <see cref="SpeedPercent"/> / 100, or 0 when no machine
        /// is attached. At full speed this is the target the setting would give; the real rate is
        /// <see cref="MeasuredClockHz"/>.
        /// </value>
        public double TargetClockHz
        {
            get { return RatedClockHz * _speedPercent / 100.0; }
        }

        /// <summary>
        /// Gets or sets the target frame rate the loop paces to, in frames per second.
        /// </summary>
        /// <remarks>
        /// Used for a machine whose pictures cannot be followed. Otherwise a frame ends where the
        /// machine's picture ends (see <see cref="PictureFollower"/>), and the rate is the machine's own.
        /// </remarks>
        /// <value>
        /// Frames per second; values below one are clamped to one.
        /// </value>
        public int TargetFps
        {
            get { return _targetFps; }
            set { _targetFps = value < 1 ? 1 : value; }
        }

        /// <summary>
        /// Gets the most recently measured rate at which the engine publishes frames, in frames per
        /// second. This is the <i>actual</i> achieved rate (≈ <see cref="TargetFps"/> when the host
        /// keeps up, lower when it cannot). Updated about twice a second; 0 until the first sample.
        /// </summary>
        /// <value>
        /// The measured published-frame rate in FPS.
        /// </value>
        public double MeasuredFps
        {
            // Reuse the display chip's own FrameRateTracker (sliding 1 s window) rather than counting
            // frames a second time here. The chip is the one whose frames the host shows: the
            // machine's own screen, else the console stand-in for a serial-only machine (before,
            // only the machine's own screen counted, so a console machine always said 0 fps),
            // 0 when the machine has neither: a host that shows something else in the main display
            // (the drawn operator panel) measures that itself.
            get
            {
                IDisplayChip? display = _display ?? _fallbackDisplay;
                return display == null ? 0.0 : display.GetDisplayStatistics().CurrentFPS;
            }
        }

        /// <summary>
        /// Gets the most recently measured <i>effective</i> CPU clock — emulated cycles executed per
        /// real-world second — in hertz. Compare against <see cref="RatedClockHz"/> to see how close
        /// to real-time the machine is running. Updated about twice a second; 0 until the first
        /// sample or when no machine is attached.
        /// </summary>
        /// <value>
        /// The measured effective CPU clock in Hz.
        /// </value>
        public double MeasuredClockHz
        {
            get { return _measuredClockHz; }
        }

        /// <summary>
        /// Gets the attached machine's rated (nominal) CPU clock in hertz — the speed the real
        /// hardware ran at — or 0 when no machine is attached or it declares no scheduler clock.
        /// </summary>
        /// <remarks>
        /// This is the configured target, not a measurement; pair it with <see cref="MeasuredClockHz"/>
        /// to compute the "percent of real-time" the host is achieving. Read live each call.
        /// </remarks>
        /// <value>
        /// The rated CPU clock in Hz.
        /// </value>
        public double RatedClockHz
        {
            get
            {
                // Same precedence as the pacing path uses: the machine's DECLARED clock first,
                // the scheduler only as a fallback. Reading the scheduler alone reported 0 for
                // every machine that declares a clock without enabling a scheduler — CpmZ80 and
                // the CP/M 2.2 machine among them — so the host displayed a blank speed for a
                // machine that knows perfectly well how fast it is meant to run.
                MachineBase? machine = _machine;
                return machine == null ? 0.0 : MachineClockHz(machine);
            }
        }

        /// <summary>
        /// Attaches a machine for the engine to run.
        /// </summary>
        /// <remarks>
        /// The machine must already be constructed, configured, and reset (ROMs loaded) by the
        /// caller. Detaches any previously attached machine first, caches its display/input/audio
        /// capability interfaces, and wires its storage activity into the LED hub. If a debugger
        /// is engaged it is re-homed onto the new machine.
        /// </remarks>
        /// <param name="machine">
        /// The machine to run; must not be <c>null</c>.
        /// </param>
        public void AttachMachine(MachineBase machine)
        {
            if (machine == null)
            {
                throw new ArgumentNullException(nameof(machine));
            }

            lock (_stateLock)
            {
                DetachMachineCore();

                _machine = machine;

                Abstractions.Machines.MachineAttribute? machineAttr =
                    (Abstractions.Machines.MachineAttribute?)System.Attribute.GetCustomAttribute(
                        machine.GetType(), typeof(Abstractions.Machines.MachineAttribute));
                _fullSpeed = _fullSpeedChosen
                    || (MachineMayStartAtFullSpeed && machineAttr != null && machineAttr.StartsAtFullSpeed);

                // The machine's own CPU throttle follows the host's speed setting.
                machine.ApplyRunSpeed(_speedPercent / 100.0, _fullSpeed);

                // The engine holds the speed from here on (RunLoop and TickFrame), so the machine's
                // own throttle must not do it as well.
                machine.SetHostPaces(true);

                // Capability detection is cold-path: done once on attach, cached for the loop.
                IGraphicsMachine? graphics = machine as IGraphicsMachine;
                FollowDisplay(machine, graphics?.Display);

                // Cache the static [Machine] pixel-aspect factors as the fallback for any display
                // whose runtime Capabilities leave XFactor/YFactor at 0 ("not provided").
                _machineXFactor = machineAttr != null && machineAttr.XFactor > 0 ? machineAttr.XFactor : 1;
                _machineYFactor = machineAttr != null && machineAttr.YFactor > 0 ? machineAttr.YFactor : 1;

                // Multi-display machines (C128 VIC-II + VDC, multi-head Sun) publish each secondary
                // head into its own exchange. Secondaries are every display except the primary chip.
                BuildSecondaryDisplays(machine as IMultiDisplayMachine, _display);

                // The divisor describes the machine that is going away, not the one arriving.
                _cyclesPerRunUnit = 1.0;
                _ticksPerRunUnit = FirstTicksPerRunUnit;

                _inputMachine = machine as IInputMachine;
                _pointerMachine = machine as IPointerInputMachine;

                // From now on the machine's controller ports get the pads and the keyboard joystick.
                _controllers.Attach(machine);

                IAudioMachine? audioMachine = machine as IAudioMachine;
                _audio.SetMixer(audioMachine?.Mixer);

                // Cache the mixer's statistics so the run loop can pace the emulation to the audio
                // device (back-pressure) — keeps the ring buffer in a healthy band so sound doesn't
                // distort. Null for silent machines (then we pace purely by wall-clock).
                _soundMixer = audioMachine?.Mixer;
                _audioStats = audioMachine?.Mixer as Abstractions.Chips.IAudioStatistics;

                _storageActivity.Attach(machine.StorageManager);

                // Register the machine's device-activity indicators (drive bays + serial ports) now its
                // slots/ports are built, so the host shows the full complement immediately. The managers
                // drive these entries via events from here on (no polling).
                machine.InitializeActivity();
            }

            // Outside the lock (ShowMissingRomNotice takes it itself): if a REQUIRED ROM could not
            // be resolved, put words on the screen. The machine still runs — refusing to attach
            // would break the construct-then-load-ROM and override paths — but the user is told
            // why the output is meaningless instead of being shown a black window.
            ShowMissingRomNotice(machine);
            FollowMissingScreenRom();

            // Outside the lock: the gate may attach a DAP session to the machine.
            _debug.SetMachine(machine);
        }

        /// <summary>
        /// Detaches the current machine, leaving the engine idle.
        /// </summary>
        public void DetachMachine()
        {
            lock (_stateLock)
            {
                DetachMachineCore();
            }

            _debug.SetMachine(null);
        }

        /// <summary>
        /// Starts the emulation thread.
        /// </summary>
        /// <remarks>
        /// Idempotent: calling while already running does nothing.
        /// </remarks>
        public void Start()
        {
            if (_thread != null)
            {
                return;
            }

            _running = true;
            _drivenByTickFrame = false;
            _watchdogTripped = false;
            _thread = new Thread(RunLoop)
            {
                IsBackground = true,
                Name = "RetroCore-Emulation",
            };
            _thread.Start();

            // The supervisor. It exists so that a machine which stops returning cannot take the
            // application with it: see WatchdogLoop.
            _watchdogThread = new Thread(WatchdogLoop)
            {
                IsBackground = true,
                Name = "RetroCore-Watchdog",
            };
            _watchdogThread.Start();
        }

        /// <summary>
        /// Runs exactly one frame on the calling thread — the host-driven alternative to <see cref="Start"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the single-thread entry point for hosts that cannot spawn a background emulation thread,
        /// most notably browser/WebAssembly (Blazor) hosts which run on the page's single thread and must be
        /// driven from <c>requestAnimationFrame</c>. Such a host calls <see cref="TickFrame"/> once per
        /// animation frame and NEVER calls <see cref="Start"/>; the two paths are mutually exclusive.
        /// </para>
        /// <para>
        /// Unlike one iteration of <see cref="RunLoop"/>, this cannot pace with <c>Thread.Sleep</c> (a
        /// single-thread host would freeze the page) — and the browser may invoke the animation-frame
        /// callback at the monitor's refresh rate (often well above 60 Hz, and uncapped in headless), so
        /// "run one frame per call" would make the machine run faster than real time on a fast display.
        /// Instead this is a WALL-CLOCK GOVERNOR: it measures real elapsed time and runs as many (or as
        /// few — possibly zero) <see cref="TickOnce"/> frames as are needed to keep emulated time in step
        /// with real time, independent of how often the host calls it. The per-frame work itself is the
        /// very same private <see cref="TickOnce"/> the thread loop calls, so the two paths never drift.
        /// Catch-up is capped (no "spiral of death" after a stall). Audio back-pressure is the host's job.
        /// </para>
        /// </remarks>
        /// <returns>
        /// The number of emulated frames actually advanced this call (0 when the host called again before a
        /// full frame-period of real time had elapsed). The host should only publish video / pull audio
        /// when this is greater than zero.
        /// </returns>
        public int TickFrame()
        {
            // Lazily start (and seed) the metrics stopwatch on the first host-driven tick, mirroring the
            // seeding RunLoop performs before its loop so the first SampleEffectiveClock measures against a
            // real baseline rather than zero.
            Stopwatch stopwatch = _tickFrameStopwatch ??= StartTickFrameStopwatch();
            _drivenByTickFrame = true;

            MachineBase? machine = _machine;
            if (machine == null)
            {
                // No machine: keep the clock baseline current so the first real frame doesn't see a huge
                // elapsed gap, and do nothing else.
                _tickFrameLastTicks = stopwatch.ElapsedTicks;
                _tickFrameOwedCycles = 0.0;
                return 0;
            }

            // Pace by CYCLES against the wall clock, not by frame count. The desktop hosts wait between
            // frames (RunLoop), but a wait would freeze the page here - so a fixed per-frame
            // instruction budget would run the CPU faster than its rated clock. Instead: accrue "owed"
            // emulated cycles from real time elapsed, then run whole frames (a frame is the right
            // granularity for video) and subtract the ACTUAL cycles each frame consumed. Because we
            // subtract real consumption, the loop self-corrects for any per-frame budget overshoot and
            // converges on the rated CpuClockSpeed.
            double clockHz = MachineClockHz(machine) * _speedPercent / 100.0;
            long nowTicks = stopwatch.ElapsedTicks;
            double elapsedSeconds = (nowTicks - _tickFrameLastTicks) / (double)Stopwatch.Frequency;
            _tickFrameLastTicks = nowTicks;

            // Full speed (or an unknown clock): one frame per call. At full speed that frame already
            // runs the machine for a whole frame period of wall time, so there is no debt to keep.
            if (_fullSpeed)
            {
                _tickFrameOwedCycles = 0.0;
                TickOnce();
                SampleEffectiveClock(stopwatch.Elapsed.TotalMilliseconds);
                return 1;
            }

            if (clockHz <= 0.0)
            {
                // Unknown clock — fall back to one frame per call (cannot cycle-pace).
                TickOnce();
                SampleEffectiveClock(stopwatch.Elapsed.TotalMilliseconds);
                return 1;
            }

            _tickFrameOwedCycles += elapsedSeconds * clockHz;

            // Cap the backlog (≈ MaxCatchUpFrames frames) so a stall doesn't trigger a freeze-inducing
            // burst of catch-up; accept a brief slowdown instead.
            double cyclesPerFrame = clockHz / _targetFps;
            double maxOwed = cyclesPerFrame * MaxCatchUpFrames;
            if (_tickFrameOwedCycles > maxOwed)
            {
                _tickFrameOwedCycles = maxOwed;
            }

            int framesRun = 0;
            while (_tickFrameOwedCycles >= cyclesPerFrame && framesRun < MaxCatchUpFrames)
            {
                long before = machine.Cpu != null ? machine.Cpu.TotalCycles : 0;
                TickOnce();
                long consumed = (machine.Cpu != null ? machine.Cpu.TotalCycles : 0) - before;

                // Subtract the cycles actually executed (guard against a counter reset on a swap/halt:
                // never credit a negative, and always drain at least a frame so we can't livelock).
                _tickFrameOwedCycles -= consumed > 0 ? consumed : cyclesPerFrame;
                framesRun++;
            }

            if (framesRun > 0)
            {
                SampleEffectiveClock(stopwatch.Elapsed.TotalMilliseconds);
            }

            return framesRun;
        }

        /// <summary>Creates and seeds the <see cref="TickFrame"/> metrics stopwatch (see <see cref="RunLoop"/>).</summary>
        private Stopwatch StartTickFrameStopwatch()
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            _metricsLastMs = stopwatch.Elapsed.TotalMilliseconds;
            _metricsLastCycles = 0;
            _metricsLastInstructions = 0;
            _tickFrameLastTicks = stopwatch.ElapsedTicks;
            _tickFrameOwedCycles = 0.0;
            return stopwatch;
        }

        /// <summary>
        /// Stops the emulation thread and waits briefly for it to exit.
        /// </summary>
        public void Stop()
        {
            _running = false;

            Thread? watchdog = _watchdogThread;
            _watchdogThread = null;
            watchdog?.Join(1000);

            Thread? thread = _thread;
            _thread = null;
            thread?.Join(2000);
        }

        /// <summary>
        /// Sets whether the CPU loop executes instructions.
        /// </summary>
        /// <remarks>
        /// Wired to the <see cref="DebugGate"/> so DAP continue/pause park and resume the loop.
        /// </remarks>
        /// <param name="run">
        /// <c>true</c> to run the CPU; <c>false</c> to park it for inspection.
        /// </param>
        public void SetAutoRun(bool run)
        {
            if (run)
            {
                // The CPU may stand at a bus event (bus.stop).
                _machine?.DebugBuses.Stops.LetGo();

                // Or somebody on its console line stopped it (IConsoleCommandLine).
                (_machine as RetroCore.Abstractions.Machines.Console.IConsoleCommandLine)?.EndStop();
            }

            // Running again after the engine stopped the machine (watchdog, overrun, guest
            // fault) is the user deciding to carry on, so it clears the fault exactly as Reset
            // does: the latches, and the notice that would otherwise stay over a machine that is
            // running. Seen 10 November 2026: OS/2 Warp 3 carried on installing after machine.run
            // while "Machine stopped: it stopped responding" stayed on the screen.
            if (run && ClearFault())
            {
                return;
            }
            SetRunFlag(run);
        }

        /// <summary>
        /// Stops the thread and detaches the machine.
        /// </summary>
        public void Dispose()
        {
            Stop();
            DetachMachine();
        }

        /// <summary>
        /// The emulation thread body: tick the machine and pace to the target frame rate.
        /// </summary>
        private void RunLoop()
        {
            // Raise the OS timer resolution to 1 ms for the lifetime of the loop. Without this,
            // Thread.Sleep on Windows rounds up to ~15.6 ms, so the 60 Hz frame pacing is jittery
            // and the audio ring buffer swings between near-empty and overfull → audible distortion.
            // 1 ms granularity keeps the pacing tight. No-op / harmless on non-Windows.
            BeginHighResolutionTimer();
            try
            {
                // Seed the effective-clock window so the first sample measures against a real baseline.
                _metricsLastMs = _clock.NowMs;
                _metricsLastCycles = 0;
                _metricsLastInstructions = 0;

                while (_running)
                {
                    double startMs = _clock.NowMs;

                    // Stand aside for anyone waiting to take control. Without this the loop
                    // re-acquires the lock the instant it drops it, and a UI thread asking to
                    // power off, swap machine or quit can be barged past for ever — which is
                    // precisely what the Macintosh SE did on 2026-09-05. Bounded, so a control
                    // caller that never finishes cannot stop emulation instead.
                    //
                    // Only for those that wait now, not for those that come after them: commands
                    // given one after another would otherwise hold the machine still for the whole
                    // of ControlHandoffMaxWaitMs before every frame. Found by the test
                    // MachineLoad_OfTapes_WhileTheSpectrumRuns_DoesNotStopIt. The count of those
                    // that are done is read first: a caller that finishes between the two reads
                    // then makes this wait shorter, never longer.
                    int doneBefore = System.Threading.Volatile.Read(ref _controlDone);
                    int waiting = System.Threading.Volatile.Read(ref _controlWaiters);
                    int handoffWaited = 0;
                    while (_running
                           && System.Threading.Volatile.Read(ref _controlWaiters) > 0
                           && unchecked(System.Threading.Volatile.Read(ref _controlDone) - doneBefore) < waiting
                           && handoffWaited < ControlHandoffMaxWaitMs)
                    {
                        Thread.Sleep(1);
                        handoffWaited++;
                    }

                    Abstractions.Chips.IAudioStatistics? audio = _audioStats;
                    long generatedBefore = audio != null ? audio.SamplesGenerated : 0;

                    // Shut the door until the machine has the lock, so that the callers who come
                    // now cannot take it first (see _controlDoor). TickOnce takes it once more,
                    // which a thread that holds it may do.
                    bool hasLock = false;
                    try
                    {
                        lock (_controlDoor)
                        {
                            System.Threading.Monitor.Enter(_stateLock, ref hasLock);
                        }
                        TickOnce();
                    }
                    finally
                    {
                        if (hasLock) System.Threading.Monitor.Exit(_stateLock);
                    }

                    // Fold this tick into the rolling effective-CPU-clock window (no-op until full).
                    SampleEffectiveClock(_clock.NowMs);

                    // Full speed: the tick already ran the machine for the whole frame period (see
                    // RunFullSpeedFrame), so there is nothing to wait for - neither the wall clock nor
                    // the sound device. Waiting on the sound backlog here would hold the machine back
                    // to real time again, which is the one thing full speed is asked not to do.
                    //
                    // Only when the machine ran. Paused, halted, at a debugger stop or not there at all, the
                    // tick takes no time, and without a wait the loop kept a whole processor core busy.
                    if (_fullSpeed && _tickEmulatedMs > 0.0)
                    {
                        _pacer.Restart();
                        PlaySoundNormally(_clock.NowMs);
                        continue;
                    }

                    // One clock holds the speed: the time the machine should have taken for the ticks
                    // it ran, added up. The sound device only nudges it. The device's clock and this
                    // computer's never agree exactly, so while the device pulls, the frames are made up
                    // to half a percent longer or shorter to keep the sound buffer at its target; a
                    // buffer that is nearly empty is filled at once.
                    //
                    // Only when this tick made samples: a paused machine, or one whose sound chips push
                    // nothing, would otherwise run flat out to fill a buffer it never adds to. It holds at
                    // every speed setting: the mixer makes as many samples as the device takes (see
                    // ISoundMixer.SetRunSpeed).
                    double frameMs = _tickEmulatedMs > 0.0 ? _tickEmulatedMs : 1000.0 / _targetFps;
                    if (audio != null
                        && audio.SamplesGenerated != generatedBefore
                        && _audio.IsPulling(AudioPullingWindowMs))
                    {
                        int buffered = audio.BufferedSamples;
                        StretchSound(_clock.NowMs, frameMs, buffered);

                        // Once it ran low it is filled up all the way: at half a percent a frame that
                        // would take seconds, with little left for the next stop of this computer.
                        if (buffered < AudioTargetBacklog / 2) _fillingSound = true;
                        else if (buffered >= AudioTargetBacklog) _fillingSound = false;
                        if (_fillingSound)
                        {
                            _pacer.Restart();
                            continue;
                        }

                        frameMs = FramePacer.FollowSound(frameMs, buffered, AudioTargetBacklog);
                    }
                    else
                    {
                        PlaySoundNormally(_clock.NowMs);
                    }

                    double nowMs = _clock.NowMs;
                    WaitUntil(nowMs + _pacer.NextWait(startMs, nowMs, frameMs));
                }
            }
            finally
            {
                EndHighResolutionTimer();
            }
        }

        /// <summary>
        /// Plays the sound slower when the machine does not reach its speed, so it stays whole.
        /// </summary>
        /// <param name="nowMs">Now, on <see cref="Clock"/>.</param>
        /// <param name="machineMs">How long the frame just run should take, in milliseconds.</param>
        /// <param name="buffered">Samples in the sound buffer.</param>
        private void StretchSound(double nowMs, double machineMs, int buffered)
        {
            double stretch = _stretch.Next(machineMs, nowMs - _stretchFromMs, buffered, AudioTargetBacklog);
            _stretchFromMs = nowMs;
            _soundMixer?.SetRunSpeed(stretch * _speedPercent / 100.0);
        }

        /// <summary>
        /// Plays the sound at the speed setting again: nothing follows the sound buffer now.
        /// </summary>
        /// <param name="nowMs">Now, on <see cref="Clock"/>.</param>
        private void PlaySoundNormally(double nowMs)
        {
            _stretch.Restart();
            _stretchFromMs = nowMs;
            _fillingSound = false;
            _soundMixer?.SetRunSpeed(_speedPercent / 100.0);
        }

        /// <summary>
        /// Sleeps the emulation thread until a moment on <see cref="Clock"/>, or until the engine stops.
        /// </summary>
        /// <param name="dueMs">The moment, in milliseconds.</param>
        /// <remarks>
        /// It ends up to half a millisecond early or late instead of burning a processor core on the
        /// last piece. That does not add up: the next moment is counted from the time due, not from
        /// the time the thread woke.
        /// </remarks>
        private void WaitUntil(double dueMs)
        {
            double left = dueMs - _clock.NowMs;
            if (left < ShortestSleepMs)
            {
                // Behind or just on time: still let another thread in, as the loop always did.
                _clock.Yield();
                return;
            }

            while (_running && left >= ShortestSleepMs)
            {
                _clock.Sleep(left < 1.0 ? 1 : left > LongestSleepMs ? LongestSleepMs : (int)left);
                left = dueMs - _clock.NowMs;
            }
        }

        /// <summary>
        /// Supervises the emulation thread and rescues the host from a machine that stops
        /// returning.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a separate thread is required</b></para>
        /// The engine holds the state lock across a whole tick. Power off, machine swap and quit
        /// all wait on that lock, so a tick that never returns freezes every one of them — the
        /// user sees a window that ignores them, with nothing to click that can help. Checking for
        /// an overrun AFTER the slice returns cannot catch this, because the slice never does.
        /// Measured 2026-09-05 with the Macintosh SE: no frame published for 27 seconds while the
        /// lock stayed held.
        ///
        /// <para><b>What it does, and what it cannot do</b></para>
        /// It reads lock-free counters only, and its rescue is <c>machine.Stop()</c>, which sets a
        /// volatile flag every machine's Run loop tests between instruction batches. That returns
        /// the slice, releases the lock, and hands the application back.
        ///
        /// <para>It cannot rescue a machine stuck inside a SINGLE instruction, because nothing
        /// tests the flag there. In that case it still reports the fact, and
        /// <see cref="CurrentTickPhase"/> says where the thread is — which is the difference
        /// between a user staring at a dead window and a user being told what happened.</para>
        /// </remarks>
        private void WatchdogLoop()
        {
            while (_running)
            {
                Thread.Sleep(WatchdogPollMs);

                if (!_running || _watchdogTripped)
                {
                    continue;
                }

                long phaseMs = CurrentTickPhaseMs;
                if (phaseMs < RunOverrunStopMs)
                {
                    continue;
                }

                // Read the machine WITHOUT the lock. Taking it here would make the watchdog wait
                // on the very thing it is supposed to be rescuing.
                MachineBase? machine = _machine;
                if (machine == null)
                {
                    continue;
                }

                _watchdogTripped = true;
                string phase = CurrentTickPhase;
                string machineName = machine.GetType().Name;

                Common.Logger.Log(
                    "[EmulationEngine] Watchdog: " + machineName + " has been in tick phase '"
                        + phase + "' for " + phaseMs + " ms and is holding the engine lock. "
                        + "Asking it to stop so the host stays usable.",
                    Common.Logger.LogLevel.Error);

                SetRunFlag(false);
                machine.Stop();

                // SAY SO ON SCREEN, not only in the log. This used to park the machine silently:
                // auto-run went false, the CPU stopped retiring instructions, and the user was
                // left with a window that looked alive and a machine that would never run again.
                // Measured 2026-09-06 chasing a Macintosh SE that reported zero cycles - the only
                // clue was a log line, and the log is not where anyone looks first.
                System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
                lines.Add("Machine: " + machineName);
                lines.Add(string.Empty);
                lines.Add("The machine spent " + phaseMs + " ms inside one step of a single frame");
                lines.Add("(" + phase + ") while holding the emulation lock, so it was stopped to");
                lines.Add("keep the rest of the application usable.");
                lines.Add(string.Empty);
                lines.Add("Press Continue (toolbar or Machine menu) to carry on from where it");
                lines.Add("stopped: this notice goes away and the machine's screen comes back.");
                lines.Add("Reset or Power Cycle starts the machine again instead.");
                ShowNotice("Machine stopped: it stopped responding", lines);

                // Give the machine a chance to notice the flag and unwind, then say whether it
                // did. A machine that ignores a stop request is a much more serious fault than one
                // that is merely slow, and the difference matters to whoever reads the log.
                Thread.Sleep(WatchdogPollMs * 4);
                if (CurrentTickPhaseMs >= phaseMs)
                {
                    Common.Logger.Log(
                        "[EmulationEngine] Watchdog: " + machineName + " did NOT return after a "
                            + "stop request. It is stuck inside a single instruction or an inner "
                            + "loop that never tests StopRequested. The user interface cannot be "
                            + "recovered without restarting the application.",
                        Common.Logger.LogLevel.Error);
                }
            }
        }

        /// <summary>Requests 1 ms OS timer resolution on Windows (no-op elsewhere).</summary>
        private static void BeginHighResolutionTimer()
        {
            if (OperatingSystem.IsWindows())
            {
                try { TimeBeginPeriod(1); }
                catch (System.DllNotFoundException) { }
                catch (System.EntryPointNotFoundException) { }
            }
        }

        /// <summary>Releases the 1 ms OS timer resolution request on Windows (no-op elsewhere).</summary>
        private static void EndHighResolutionTimer()
        {
            if (OperatingSystem.IsWindows())
            {
                try { TimeEndPeriod(1); }
                catch (System.DllNotFoundException) { }
                catch (System.EntryPointNotFoundException) { }
            }
        }

        /// <summary>winmm: raise the system timer resolution (milliseconds).</summary>
        [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
        private static extern uint TimeBeginPeriod(uint period);

        /// <summary>winmm: release a prior timer-resolution request (milliseconds).</summary>
        [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
        private static extern uint TimeEndPeriod(uint period);

        /// <summary>
        /// Runs one frame: drain input, run a CPU slice, publish a frame.
        /// </summary>
        private void TickOnce()
        {
            _tickEmulatedMs = 0.0;
            lock (_stateLock)
            {
                MachineBase? machine = _machine;
                if (machine == null)
                {
                    return;
                }

                EnterPhase(PhaseInput);
                DrainInput(machine);

                // Console bytes queued by transport threads (COM port, socket, SSH) and by paste
                // reach their chips here, on the emulation thread, the same way keys do.
                machine.DrainConsoleInput();

                // A print job that has had no byte for the printer's idle time ends here, on the
                // emulation thread, so its PDF and raw file are written.
                machine.PollPrinters();

                // Drain any Ethernet frames captured off the host wire and inject them into
                // the machine's NIC on THIS (emulation) thread, before the CPU slice. No-op
                // for a machine with no NIC / no attached backend (one null check).
                machine.Ethernet.Poll();

                // Drip-feed pasted / typed-in text (kb.queue / kb.paste) into a latch keyboard.
                // Matrix machines bypass this queue (their own scan loop paces QueueChar), so it
                // only carries latch-machine text. Paced internally by the queue.
                if (_autoRun && _inputMachine != null)
                {
                    _pasteQueue.Tick(_inputMachine);
                }

                if (_autoRun && machine.RunState != MachineRunState.Halted)
                {
                    long frameCycles = ComputeFrameCycles(machine);
                    int budget = SliceOf(frameCycles);
                    long ticksBefore = machine.DeviceScheduler?.CurrentTick ?? 0;
                    long cyclesBefore = machine.Cpu?.TotalCycles ?? 0;
                    EnterPhase(PhaseRun);
                    System.Threading.Interlocked.Exchange(ref _runEnteredTicks, Stopwatch.GetTimestamp());
                    try
                    {
                        if (_fullSpeed || machine.RunsAtHostSpeed)
                        {
                            RunFullSpeedFrame(machine, budget);
                        }
                        else
                        {
                            long toPictureEnd = TicksToPictureEnd(machine);
                            if (toPictureEnd > 0)
                            {
                                RunToPictureEnd(machine, toPictureEnd);
                            }
                            else
                            {
                                RunRatedFrame(machine, budget, frameCycles);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        // Keep the loop alive on a guest fault — but never silently. This used to
                        // swallow the exception whole, on the claim that "the failure surfaces
                        // through RunState / the debugger". Measured: it does not. A machine whose
                        // Run throws on the very first tick leaves RunState at exactly the value a
                        // healthy machine shows, so the fault surfaced nowhere at all and the user
                        // got a black window, no message, and no clue — for as long as they cared
                        // to wait, at sixty silently-failing ticks a second.
                        ReportGuestFault(machine, ex);
                    }
                    finally
                    {
                        long enteredAt = System.Threading.Interlocked.Exchange(ref _runEnteredTicks, 0);
                        if (enteredAt != 0)
                        {
                            long sliceMs = (Stopwatch.GetTimestamp() - enteredAt) * 1000 / Stopwatch.Frequency;
                            if (sliceMs >= RunOverrunStopMs)
                            {
                                ForceStopOverrunningMachine(machine, sliceMs);
                            }
                        }
                    }

                    _tickEmulatedMs = EmulatedMs(machine, ticksBefore, cyclesBefore);

                    // Debugger break: when a debugger panel is engaged and the CPU entered a stop
                    // (a code breakpoint sets StopMode=PAUSED), park auto-run so the loop doesn't
                    // spin re-hitting the same breakpoint. The DAP session emits its own 'stopped'
                    // event to any IDE separately; this is the host-side pause. A bus event the user
                    // asked to stop at (bus.stop) parks it also with no debugger there. So does a
                    // machine that says it is Paused: only a debugger's stop makes it that, and the
                    // debugger may have been attached past this gate (the dap.* and break.* commands
                    // of retrocore-cli). Without it the loop ran the stopped machine again and again
                    // and it reported the same stop each time.
                    if (machine.DebugBuses.Stops.TakeJustCame())
                    {
                        SetRunFlag(false);
                    }
                    else if (StandsAtDebugStop(machine))
                    {
                        SetRunFlag(false);
                        // A debugger client may have let the machine go between the look and the
                        // line above (it answers on its own thread); its wish to run stands.
                        if (!StandsAtDebugStop(machine))
                        {
                            SetRunFlag(true);
                        }
                    }
                }

                SaveBatteryMemoryWhilePaused(machine);

                // Per-frame host services (e.g. an Econet UDP link Poll): on the emulation thread,
                // inside the state lock, so any frames they inject stay serialised with the CPU.
                EnterPhase(PhaseHooks);
                for (int i = 0; i < _frameHooks.Count; i++)
                {
                    try
                    {
                        _frameHooks[i]();
                    }
                    catch
                    {
                        // A failing host service must not tear down the loop.
                    }
                }

                EnterPhase(PhasePublish);
                PublishFrame();
                EnterPhase(PhaseIdle);
            }
        }

        // True while a debugger holds the machine: a debugger panel is open and the CPU stands, or
        // the machine says it is Paused and the CPU has not been let go since.
        private bool StandsAtDebugStop(MachineBase machine)
        {
            return (_debug.IsEnabled || machine.RunState == MachineRunState.Paused) && machine.IsCpuAtDebugStop;
        }

        /// <summary>
        /// Writes changed battery-backed memory when the machine pauses, and looks once a second for
        /// a later change (a debugger's) as long as it stands.
        /// </summary>
        /// <param name="machine">The attached machine; the state lock is held.</param>
        /// <remarks>
        /// A running machine saves its own changes about once a second of its own time, which does
        /// not pass while it stands. The program may be killed in the pause, or the machine never
        /// run again.
        /// </remarks>
        private void SaveBatteryMemoryWhilePaused(MachineBase machine)
        {
            if (_autoRun && machine.RunState != MachineRunState.Halted)
            {
                _pauseSaveDueMs = 0;
                return;
            }

            double nowMs = _clock.NowMs;
            if (nowMs < _pauseSaveDueMs) return;
            _pauseSaveDueMs = nowMs + PauseSaveIntervalMs;
            machine.SaveNonVolatileMemory();
        }

        /// <summary>
        /// Records which part of a tick the emulation thread has just entered.
        /// </summary>
        /// <param name="phase">
        /// One of the Phase constants.
        /// </param>
        private void EnterPhase(int phase)
        {
            _tickPhase = phase;
            System.Threading.Interlocked.Exchange(ref _tickPhaseEnteredTicks, Stopwatch.GetTimestamp());
        }

        /// <summary>
        /// Names the part of a tick the emulation thread is currently inside.
        /// </summary>
        /// <remarks>
        /// Lock-free, deliberately. When a tick stops returning, every lock-taking member of this
        /// class blocks with it, so a property that needed the lock could never report the one
        /// situation worth reporting.
        /// </remarks>
        public string CurrentTickPhase
        {
            get
            {
                switch (_tickPhase)
                {
                    case PhaseInput: return "input";
                    case PhaseRun: return "cpu-slice";
                    case PhaseHooks: return "frame-hooks";
                    case PhasePublish: return "publish-frame";
                    default: return "idle";
                }
            }
        }

        /// <summary>
        /// Milliseconds spent in the current tick phase, or 0 when idle.
        /// </summary>
        /// <remarks>
        /// Lock-free, for the same reason as <see cref="CurrentTickPhase"/>.
        /// </remarks>
        public long CurrentTickPhaseMs
        {
            get
            {
                if (_tickPhase == PhaseIdle) return 0;
                long entered = System.Threading.Interlocked.Read(ref _tickPhaseEnteredTicks);
                if (entered == 0) return 0;
                return (Stopwatch.GetTimestamp() - entered) * 1000 / Stopwatch.Frequency;
            }
        }

        /// <summary>
        /// Runs one frame's worth of CPU CYCLES, whatever unit the machine's Run loop counts in.
        /// </summary>
        /// <param name="machine">The machine to run.</param>
        /// <param name="budget">The CYCLE budget of this slice, from <see cref="SliceOf"/>.</param>
        /// <remarks>
        /// <para><b>The bug this fixes</b></para>
        /// The budget is computed as <c>clockHz / fps</c>, which is a count of CYCLES, and was
        /// then handed to <c>machine.Run</c>, which most machines spend as INSTRUCTIONS. On any
        /// CPU where an instruction is worth several cycles the machine ran that many times too
        /// fast. Measured 2026-09-06 as a fraction of real time: cpmz80 932 percent (Z80, about 9
        /// cycles per instruction), appleiie 400 percent (6502, about 4), coco3 177 percent. The
        /// machines that read near 100 percent were simply the ones whose Run loop happened to
        /// treat the argument as cycles already.
        ///
        /// <para><b>Why a measured divisor rather than a table</b></para>
        /// Settling what <c>Run(int)</c> means would reach every machine in the catalogue, and a
        /// per-CPU cycles-per-instruction constant would be a guess that drifts with the code
        /// being run. Instead the engine watches what actually happened — cycles retired against
        /// units requested — and scales the next frame by it. That is self-correcting and needs no
        /// machine to change:
        ///  - a Run that counts cycles retires about one cycle per unit, so the divisor stays 1.
        ///  - a Run that counts instructions retires about nine, so the next frame asks for a
        ///    ninth as many and lands on the right number of cycles.
        ///
        /// <para>A CPU that does not count cycles at all leaves the divisor at 1 and therefore
        /// behaves exactly as it did before.</para>
        /// </remarks>
        private void RunOneFrameOfCycles(MachineBase machine, int budget)
        {
            CPU.Base.CpuBase? cpu = machine.Cpu;
            if (cpu == null)
            {
                machine.Run(budget);
                return;
            }

            double divisor = _cyclesPerRunUnit;
            if (divisor < 1.0) divisor = 1.0;

            int request = (int)(budget / divisor);
            if (request < 1) request = 1;

            long before = cpu.TotalCycles;
            RunUntil(machine, request, TickAfter(machine, budget));
            long consumed = cpu.TotalCycles - before;

            // No cycle accounting: nothing to learn from, and nothing to correct.
            if (consumed <= 0)
            {
                return;
            }

            // What one unit of Run actually cost in cycles, this frame.
            double observed = (double)consumed / request;
            if (observed < 1.0) observed = 1.0;

            // Ease towards it rather than snapping. A single frame can be unrepresentative — an
            // interrupt storm, a tight loop of long instructions — and an estimate that lurches
            // makes the machine's speed visibly uneven.
            _cyclesPerRunUnit += (observed - _cyclesPerRunUnit) * CycleEstimateSmoothing;
            if (_cyclesPerRunUnit < 1.0) _cyclesPerRunUnit = 1.0;
        }

        /// <summary>
        /// Runs the machine for a number of its units, and no further than a moment of its time.
        /// </summary>
        /// <param name="machine">The machine to run.</param>
        /// <param name="units">What <see cref="MachineBase.Run"/> is asked for.</param>
        /// <param name="endTick">The scheduler tick where the run ends, for a machine that follows
        /// <see cref="MachineBase.RunEndTick"/>.</param>
        /// <remarks>
        /// The units are worked out from what a unit took lately. On the PC/AT a unit is an
        /// instruction, and one repeated string instruction takes as long as thousands of others, so
        /// frames in the memory test of its BIOS became up to 1.9 seconds long.
        /// </remarks>
        private static void RunUntil(MachineBase machine, int units, long endTick)
        {
            machine.RunEndTick = endTick;
            try
            {
                machine.Run(units);
            }
            finally
            {
                machine.RunEndTick = MachineBase.NoRunEnd;
            }
        }

        /// <summary>
        /// Says which scheduler tick comes a number of CPU cycles from now.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="cycles">The cycles.</param>
        /// <returns>The tick, or <see cref="MachineBase.NoRunEnd"/> when the machine's clocks are unknown.</returns>
        private long TickAfter(MachineBase machine, int cycles)
        {
            Machines.Base.Scheduler.DeviceScheduler? scheduler = machine.DeviceScheduler;
            double clockHz = MachineClockHz(machine);
            if (scheduler == null || scheduler.CpuClockSpeed <= 0.0 || clockHz <= 0.0)
            {
                return MachineBase.NoRunEnd;
            }

            // Rounded up: a run always moves, however few cycles are left.
            return scheduler.CurrentTick + (long)Math.Ceiling(cycles * scheduler.CpuClockSpeed / clockHz);
        }

        /// <summary>
        /// Runs the machine slice after slice until one frame period of wall time is used up - the
        /// CPU part of a frame at <see cref="FullSpeed"/>.
        /// </summary>
        /// <param name="machine">The machine to run.</param>
        /// <param name="budget">The size of one slice, in cycles: the normal per-frame budget.</param>
        /// <remarks>
        /// Each slice is an ordinary <see cref="RunOneFrameOfCycles"/>, so the cycles-per-run-unit
        /// estimate keeps learning exactly as it does at normal speed. The loop stops early, and the
        /// frame ends, when the machine stops (halt, power-off, a debugger stop), when auto-run is
        /// switched off, or when another thread is waiting to take control - so a power-off or a
        /// machine swap never waits longer than one slice.
        /// </remarks>
        private void RunFullSpeedFrame(MachineBase machine, int budget)
        {
            double start = _clock.NowMs;
            double frameMs = 1000.0 / _targetFps;
            CPU.Base.CpuBase? cpu = machine.Cpu;
            while (true)
            {
                RunOneFrameOfCycles(machine, budget);

                if ((!_fullSpeed && !machine.RunsAtHostSpeed)
                    || SlicesMustStop(machine, cpu)
                    || _clock.NowMs - start >= frameMs)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Runs one frame at the machine's rated clock: one slice when the frame fits in one, and
        /// otherwise slice after slice until the frame's cycles are done or its wall time is used up.
        /// </summary>
        /// <param name="machine">The machine to run.</param>
        /// <param name="slice">The size of one slice, in cycles, from <see cref="SliceOf"/>.</param>
        /// <param name="frameCycles">The frame's cycles at the rated clock, from <see cref="ComputeFrameCycles"/>.</param>
        /// <remarks>
        /// <para><b>The bug this fixes</b></para>
        /// The frame budget used to be clamped to <see cref="MaxInstructionsPerFrame"/> (2 million
        /// cycles) and the loop then slept out the rest of the frame. At 60 frames a second that
        /// caps every machine at 120 MHz, whatever its rated clock. The 1 GHz RISC-V Debian
        /// machines never reached their clock in the app: while the guest computes, the host
        /// cannot do 2 million instructions in a frame anyway, so nothing showed; but while it
        /// waits in WFI the hart skips idle cycles almost for free, finished its 2 million in a
        /// fraction of the frame, and the engine slept the rest - so every guest timer wait ran at
        /// an eighth of real time. Measured 2026-10-30 on the XFCE desktop machine in the app: the
        /// first full frame came at 16 m 19 s before this change and at 7 m 6 s after it together
        /// with the debugger fix of the same day (IWatchpointManager.WatchesTheBusItself); the two
        /// were not measured apart. A unit test shows the cap itself: a 600 MHz machine got exactly
        /// 120,000,000 cycles in one second.
        ///
        /// <para><b>What stays the same</b></para>
        /// A machine rated at up to 120 MHz has a frame no bigger than one slice and runs exactly
        /// as before. The slice cap still bounds how long the machine runs between two looks at
        /// input, control requests and the overrun guard, which is what it was for. The stop rules
        /// are the full-speed loop's (<see cref="SlicesMustStop"/>), and the frame also ends when a
        /// slice retires no cycles, so a CPU that does not count cycles is never run flat out.
        /// </remarks>
        private void RunRatedFrame(MachineBase machine, int slice, long frameCycles)
        {
            CPU.Base.CpuBase? cpu = machine.Cpu;
            if (cpu == null || frameCycles <= slice)
            {
                RunOneFrameOfCycles(machine, slice);
                return;
            }

            double start = _clock.NowMs;
            double frameMs = 1000.0 / _targetFps;
            long first = cpu.TotalCycles;
            while (true)
            {
                long before = cpu.TotalCycles;
                long left = frameCycles - (before - first);
                RunOneFrameOfCycles(machine, left < slice ? (int)left : slice);

                long done = cpu.TotalCycles - first;
                if (done >= frameCycles
                    || cpu.TotalCycles == before
                    || _fullSpeed
                    || SlicesMustStop(machine, cpu)
                    || _clock.NowMs - start >= frameMs)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Takes a chip as the machine's primary display and follows its pictures. Caller must hold the
        /// state lock.
        /// </summary>
        /// <param name="machine">The machine the display belongs to.</param>
        /// <param name="display">The display chip, or null for none.</param>
        private void FollowDisplay(MachineBase machine, IDisplayChip? display)
        {
            if (_display != null)
            {
                _display.PictureDone -= OnPictureDone;
            }

            _display = display;

            // A screen shows between 20 and 200 pictures a second; two signals further apart or closer
            // together do not say how long a picture takes.
            double clockHz = machine.DeviceScheduler?.CpuClockSpeed ?? 0.0;
            _pictures.Restart((long)(clockHz / 200.0), (long)(clockHz / 20.0));
            if (display != null)
            {
                display.PictureDone += OnPictureDone;
            }
        }

        /// <summary>
        /// Notes the machine's time at which its display chip finished a picture.
        /// </summary>
        private void OnPictureDone()
        {
            // Some chips draw when their buffer is read and set the flag then, after the run. That says
            // nothing about the time of their pictures.
            if (_tickPhase != PhaseRun)
            {
                return;
            }

            Machines.Base.Scheduler.DeviceScheduler? scheduler = _machine?.DeviceScheduler;
            if (scheduler != null)
            {
                _pictures.PictureDone(scheduler.CurrentTick);
            }
        }

        /// <summary>
        /// Says how far to run the machine so this frame ends where a picture ends.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <returns>Scheduler ticks, or 0 when the machine's pictures cannot be followed.</returns>
        private long TicksToPictureEnd(MachineBase machine)
        {
            Machines.Base.Scheduler.DeviceScheduler? scheduler = machine.DeviceScheduler;
            if (scheduler == null || scheduler.CpuClockSpeed <= 0.0)
            {
                return 0;
            }

            long frameTicks = (long)(scheduler.CpuClockSpeed * _speedPercent / 100.0 / _targetFps);
            return frameTicks > 0 ? _pictures.TicksToRun(scheduler.CurrentTick, frameTicks) : 0;
        }

        /// <summary>
        /// Runs the machine for a number of its scheduler's ticks, a little at a time towards the end.
        /// </summary>
        /// <param name="machine">The machine to run; it has a scheduler.</param>
        /// <param name="ticks">The ticks, from <see cref="TicksToPictureEnd"/>.</param>
        /// <remarks>
        /// The machine's Run counts instructions, not time. Each call asks for a little less than what
        /// is left, by the ticks an instruction took lately, so the frame ends within an instruction or
        /// two of the picture's end. The rules for stopping early are those of
        /// <see cref="RunRatedFrame"/>, and so is the limit of wall time for a machine whose frame is
        /// bigger than one slice.
        /// </remarks>
        private void RunToPictureEnd(MachineBase machine, long ticks)
        {
            Machines.Base.Scheduler.DeviceScheduler scheduler = machine.DeviceScheduler!;
            CPU.Base.CpuBase? cpu = machine.Cpu;
            double start = _clock.NowMs;
            double frameMs = 1000.0 / _targetFps;
            long end = scheduler.CurrentTick + ticks;
            for (int runs = 0; runs < MaxRunsPerPicture; runs++)
            {
                long before = scheduler.CurrentTick;
                double units = (end - before) / _ticksPerRunUnit;
                int request = units < 1.0 ? 1 : units > MaxInstructionsPerFrame ? MaxInstructionsPerFrame : (int)units;
                RunUntil(machine, request, end);

                long ran = scheduler.CurrentTick - before;
                if (ran <= 0)
                {
                    return;
                }

                // Up at once and down slowly: too high costs one more short call, too low runs past
                // the picture's end.
                double observed = (double)ran / request;
                _ticksPerRunUnit = observed > _ticksPerRunUnit
                    ? observed
                    : _ticksPerRunUnit + ((observed - _ticksPerRunUnit) * CycleEstimateSmoothing);

                if (scheduler.CurrentTick >= end
                    || _fullSpeed
                    || SlicesMustStop(machine, cpu)
                    || (ticks > MaxInstructionsPerFrame && _clock.NowMs - start >= frameMs))
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Whether a frame that runs several slices must end now: the engine is stopping, auto-run
        /// is off, the machine has stopped (halt, power-off, a debugger stop), or another thread is
        /// waiting to take control - so a power-off or a machine swap never waits longer than one
        /// slice.
        /// </summary>
        /// <param name="machine">The machine being run.</param>
        /// <param name="cpu">Its CPU, or null.</param>
        /// <returns>True when the frame must end.</returns>
        private bool SlicesMustStop(MachineBase machine, CPU.Base.CpuBase? cpu)
        {
            return (!_running && !_drivenByTickFrame) || !_autoRun
                || machine.RunState == MachineRunState.Halted
                || (cpu != null && (cpu.StopMode & (CPU.Base.StopMode.PAUSED | CPU.Base.StopMode.STOP | CPU.Base.StopMode.HALT | CPU.Base.StopMode.CRASHED)) != 0)
                || System.Threading.Volatile.Read(ref _controlWaiters) > 0;
        }

        /// <summary>
        /// Updates <see cref="MeasuredClockHz"/> once per <see cref="MetricsWindowMs"/> window from the
        /// CPU's cumulative cycle counter against the wall clock.
        /// </summary>
        /// <remarks>
        /// Called every tick on the emulation thread; cheap and a no-op until a full window elapses.
        /// Effective clock = (TotalCycles now − TotalCycles at window start) ÷ elapsed real seconds, so
        /// a machine pinned at real-time reads its rated clock and one running behind reads lower. The
        /// counter is monotonic; a machine swap (which can reset it) only yields one discarded sample.
        /// </remarks>
        /// <param name="nowMs">
        /// Now, in milliseconds on the caller's clock.
        /// </param>
        private void SampleEffectiveClock(double nowMs)
        {
            double elapsedMs = nowMs - _metricsLastMs;
            if (elapsedMs < MetricsWindowMs)
            {
                return;
            }

            // Read the counters through the cached machine reference; null mid-swap → skip.
            MachineBase? machine = _machine;
            long cyclesNow = machine?.Cpu != null ? machine.Cpu.TotalCycles : _metricsLastCycles;
            long instructionsNow = machine?.Cpu != null ? machine.Cpu.TotalInstructionsExecuted : _metricsLastInstructions;

            long deltaCycles = cyclesNow - _metricsLastCycles;
            long deltaInstructions = instructionsNow - _metricsLastInstructions;
            double elapsedSeconds = elapsedMs / 1000.0;

            // Guard against a counter reset (swap/reset makes the delta negative) — report 0,
            // don't lie.
            if (elapsedSeconds <= 0.0)
            {
                _measuredClockHz = 0.0;
            }
            else if (deltaCycles > 0)
            {
                // A CPU that counts cycles: use them, they are the real thing.
                _measuredClockHz = deltaCycles / elapsedSeconds;
            }
            else if (deltaInstructions > 0 && machine != null)
            {
                // A CPU that counts instructions and no cycles. Instructions per second is a real
                // measurement; the machine supplies the only missing piece, what an instruction
                // costs in clock cycles.
                double cyclesPerInstruction = machine.CpuCyclesPerInstruction;
                if (cyclesPerInstruction <= 0.0) cyclesPerInstruction = 1.0;
                _measuredClockHz = deltaInstructions / elapsedSeconds * cyclesPerInstruction;
            }
            else
            {
                _measuredClockHz = 0.0;
            }

            _metricsLastCycles = cyclesNow;
            _metricsLastInstructions = instructionsNow;
            _metricsLastMs = nowMs;
        }

        /// <summary>
        /// Applies all queued host input events to the machine.
        /// </summary>
        /// <param name="machine">
        /// The machine receiving typed characters (keyboard/pointer go to the cached sinks).
        /// </param>
        /// <remarks>
        /// Last, the controller router maps the game pads and the held keyboard joystick keys onto
        /// the machine's controller ports, so a port sees this frame's keys.
        /// </remarks>
        private void DrainInput(MachineBase machine)
        {
            IInputMachine? keyboard = _inputMachine;
            IPointerInputMachine? pointer = _pointerMachine;
            // A terminal tab the user brought forward wins over the serial-only fallback.
            Abstractions.Machines.Console.IMachineConsole? console = _inputConsole ?? _fallbackConsole;

            // Keep the machine's idea of the input mode in step with the front end's, before any
            // key of this batch is delivered.
            TextInputModeQuery? modeSource = TextInputModeSource;
            if (keyboard != null && modeSource != null)
            {
                bool textMode = modeSource();
                if (!ReferenceEquals(keyboard, _textModeTarget) || textMode != _textModePushed)
                {
                    keyboard.SetTextInputMode(textMode);
                    _textModeTarget = keyboard;
                    _textModePushed = textMode;
                }
            }

            while (_input.TryDequeue(out HostInputEvent evt))
            {
                // Track Ctrl so the console path can build a chord byte; a Ctrl chord never
                // produces a text-input event of its own.
                if (evt.Kind == HostInputEventKind.KeyDown
                    && (evt.Key == HostKey.LeftCtrl || evt.Key == HostKey.RightCtrl))
                {
                    _ctrlHeld = true;
                }
                else if (evt.Kind == HostInputEventKind.KeyUp
                    && (evt.Key == HostKey.LeftCtrl || evt.Key == HostKey.RightCtrl))
                {
                    _ctrlHeld = false;
                }

                // Delivery rules live in HostInputDispatch so they are unit-testable in isolation.
                HostInputDispatch.Apply(evt, machine, keyboard, pointer, console, _ctrlHeld, _controllers);
            }

            _controllers.Update();
        }

        /// <summary>
        /// The display currently being published: a host notice screen when one is showing,
        /// otherwise the attached machine's own framebuffer when it has one, otherwise the
        /// host-supplied stand-in, otherwise <see langword="null"/>.
        /// </summary>
        /// <value>The chip whose frames reach <see cref="Frames"/>.</value>
        public IDisplayChip? ActiveDisplay
        {
            get
            {
                lock (_stateLock)
                {
                    return _noticeDisplay ?? _display ?? _fallbackDisplay;
                }
            }
        }

        /// <summary>
        /// The display the host is painting — <see cref="ActiveDisplay"/> under the interface name,
        /// so commands like <c>display.save</c> can capture a console-only machine's screen.
        /// </summary>
        /// <value>The chip whose frames reach <see cref="Frames"/>.</value>
        IDisplayChip? IRenderedDisplayProvider.RenderedDisplay => ActiveDisplay;

        /// <summary>
        /// Read the attached machine's display chips again, after something changed which chip
        /// the machine shows.
        /// </summary>
        /// <remarks>
        /// <see cref="AttachMachine"/> reads <see cref="IGraphicsMachine.Display"/> (and the
        /// <see cref="IMultiDisplayMachine"/> list) once. A machine whose options choose the
        /// framebuffer card — the Sun-3 <c>display=color</c> option swaps the bwtwo for a CG4,
        /// the PC/XT <c>video=cga</c> option swaps MDA for CGA — returns a different chip
        /// after <c>ConfigureFromArgs</c>, and without this call the host kept publishing the old
        /// one. No-op when no machine is attached.
        /// </remarks>
        public void RefreshMachineDisplays()
        {
            lock (_stateLock)
            {
                MachineBase? machine = _machine;
                if (machine == null)
                {
                    return;
                }

                IGraphicsMachine? graphics = machine as IGraphicsMachine;
                IDisplayChip? display = graphics?.Display;
                bool sameFirst = ReferenceEquals(display, _display);
                if (sameFirst && HasTheSecondaryDisplaysOf(machine as IMultiDisplayMachine))
                {
                    // Same chips: leave the secondary exchanges alone. A host window may already
                    // hold them (C128 VDC), and rebuilding would hand it dead objects.
                    return;
                }

                if (!sameFirst) FollowDisplay(machine, display);
                BuildSecondaryDisplays(machine as IMultiDisplayMachine, _display);
            }
        }

        /// <summary>
        /// Supply a stand-in display for machines that expose no framebuffer of their own, so the
        /// host still has something to blit (typically a console renderer's VT100 surface).
        /// </summary>
        /// <param name="display">The stand-in surface, or <see langword="null"/> to clear it.</param>
        /// <remarks>
        /// Ignored while the attached machine has its own <see cref="IGraphicsMachine.Display"/> —
        /// a real framebuffer always wins, so calling this can never hide a machine's own screen.
        /// </remarks>
        public void SetFallbackDisplay(IDisplayChip? display)
        {
            lock (_stateLock)
            {
                _fallbackDisplay = display;
                _fallbackPending = display != null;
            }
        }

        /// <summary>
        /// Supply the console port that should receive typed input when the attached machine has
        /// console ports but no keyboard.
        /// </summary>
        /// <param name="console">The console port, or <see langword="null"/> to clear it.</param>
        /// <remarks>
        /// Routing is exclusive: while this is set, keyboard events go to the console instead of
        /// the machine's <see cref="IInputMachine"/>, so nothing is delivered twice.
        /// </remarks>
        public void SetFallbackConsole(Abstractions.Machines.Console.IMachineConsole? console)
        {
            lock (_stateLock)
            {
                _fallbackConsole = console;
                _ctrlHeld = false;
            }
        }

        /// <summary>
        /// Sets the terminal screens to publish for the machine's serial ports.
        /// </summary>
        /// <param name="displays">
        /// One VT100 surface per terminal, in tab order; empty to stop publishing terminals.
        /// </param>
        /// <remarks>
        /// A fresh <see cref="FrameBufferExchange"/> is made for each surface, so a host must read
        /// <see cref="TerminalFrames"/> again after every call. The terminals are published in the
        /// same frame pass as the machine's own screens.
        /// </remarks>
        public void SetTerminalDisplays(System.Collections.Generic.IReadOnlyList<IDisplayChip> displays)
        {
            if (displays == null)
            {
                throw new ArgumentNullException(nameof(displays));
            }

            IDisplayChip[] chips = new IDisplayChip[displays.Count];
            FrameBufferExchange[] frames = new FrameBufferExchange[displays.Count];
            for (int i = 0; i < chips.Length; i++)
            {
                chips[i] = displays[i];
                frames[i] = new FrameBufferExchange();
            }

            lock (_stateLock)
            {
                _terminalDisplays = chips;
                _terminalFrames = frames;
            }
        }

        /// <summary>
        /// Sends typed keys to one console port, for as long as the user has that port's
        /// terminal tab in front.
        /// </summary>
        /// <param name="console">
        /// The port behind the front terminal tab, or <see langword="null"/> when the machine's
        /// own screen is in front again.
        /// </param>
        /// <remarks>
        /// While set, keys go to this port and NOT to the machine's keyboard, the same exclusive
        /// rule as <see cref="SetFallbackConsole"/>, so a key typed into Terminal 1 never also
        /// reaches the guest's keyboard. Ctrl tracking restarts, because the Ctrl key went down
        /// for the other target.
        /// </remarks>
        public void SetInputConsole(Abstractions.Machines.Console.IMachineConsole? console)
        {
            lock (_stateLock)
            {
                _inputConsole = console;
                _ctrlHeld = false;
            }
        }

        #region Host notice screen

        /// <summary>
        /// True while a host notice is being shown in place of the machine's output.
        /// </summary>
        public bool HasNotice
        {
            get { lock (_stateLock) { return _noticeDisplay != null; } }
        }

        /// <summary>
        /// The plain-text form of the notice currently showing, or an empty string when there is
        /// none. Lets a host repeat the message in a status bar or dialog without reading pixels.
        /// </summary>
        public string NoticeText
        {
            get { lock (_stateLock) { return _noticeText; } }
        }

        /// <summary>
        /// Paint a plain human-readable message onto the surface the host is already blitting, in
        /// place of the machine's output.
        /// </summary>
        /// <param name="title">Headline, e.g. <c>Required ROM missing</c>.</param>
        /// <param name="lines">Body lines: what is wrong, and what the user can do about it.</param>
        /// <remarks>
        /// Overrides both the machine's own display and any fallback until
        /// <see cref="ClearNotice"/> is called or a different machine is attached. Every UI gets
        /// this by sitting on the existing framebuffer path — no per-host support code.
        /// </remarks>
        public void ShowNotice(string title, System.Collections.Generic.IReadOnlyList<string> lines)
        {
            Chips.Terminal.TerminalDisplay screen = Chips.Terminal.NoticeScreen.Build(title, lines);

            System.Text.StringBuilder text = new System.Text.StringBuilder();
            text.Append(title);
            if (lines != null)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    text.Append(Environment.NewLine).Append(lines[i]);
                }
            }

            lock (_stateLock)
            {
                _noticeDisplay = screen;
                _noticeText = text.ToString();
                _noticePending = true;
            }
        }

        /// <summary>
        /// Pauses the machine the way <see cref="SetAutoRun"/> does and shows why, in place of the
        /// machine's output, until the user carries on (<see cref="SetAutoRun"/>), resets the machine
        /// or attaches another one.
        /// </summary>
        /// <param name="title">Headline.</param>
        /// <param name="lines">What happened and what the user can do.</param>
        /// <remarks>
        /// Safe from any thread: the run flag stops the machine at the end of its slice on its own
        /// thread. The memory limit uses it.
        /// </remarks>
        public void PauseWithNotice(string title, System.Collections.Generic.IReadOnlyList<string> lines)
        {
            SetRunFlag(false);
            lock (_stateLock)
            {
                _pauseNoticeShown = true;
            }
            ShowNotice(title, lines);
        }

        /// <summary>
        /// Remove any notice screen, so the machine's own output is published again.
        /// </summary>
        public void ClearNotice()
        {
            lock (_stateLock)
            {
                _noticeDisplay = null;
                _noticeText = string.Empty;
                _noticePending = false;

                // _faultReported is deliberately NOT reset here. A faulting machine faults on every
                // tick, so re-arming the report on dismiss would repaint the notice microseconds
                // later and the user could never get rid of it. The flag clears on detach, which is
                // the point at which a different machine deserves its own chance to report.
            }
        }

        /// <summary>
        /// Clears a latched fault so a stopped machine can be started again.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when a fault was latched and has now been cleared;
        /// <see langword="false"/> when there was nothing to clear.
        /// </returns>
        /// <remarks>
        /// <para><b>The bug this fixes, 11 September 2026</b></para>
        /// A machine stopped by the watchdog or by an overrunning slice could not be brought back.
        /// Reset and Power cycle both went straight to the machine — <c>Reset</c> / <c>ColdReset</c>
        /// — and the machine side recovers on its own, because every Run loop calls
        /// <c>EnterRunning</c> which clears its stop request. What nothing cleared was the ENGINE's
        /// own state: auto-run had been parked, the watchdog latch stayed set, and the notice
        /// stayed on screen. So the machine reset correctly and then sat there, never being run,
        /// behind a notice that would not go away. The only way out was restarting the
        /// application.
        ///
        /// <para><b>Why auto-run is only restored for a FAULT</b></para>
        /// Auto-run is also parked deliberately — by a debugger breakpoint, or by whoever paused
        /// the machine. Turning it back on unconditionally would make Reset silently un-pause a
        /// machine somebody had stopped on purpose. So this restores it only when a fault was
        /// actually latched, and otherwise leaves a deliberate pause exactly as it was.
        ///
        /// <para>The report latches are cleared too, so the NEXT fault is reported rather than
        /// swallowed as a repeat of the one just dismissed.</para>
        /// </remarks>
        public bool ClearFault()
        {
            bool wasFaulted;
            lock (_stateLock)
            {
                wasFaulted = _watchdogTripped || _overrunReported || _faultReported || _pauseNoticeShown;
                if (!wasFaulted)
                {
                    return false;
                }

                _watchdogTripped = false;
                _overrunReported = false;
                _faultReported = false;
                _pauseNoticeShown = false;

                _noticeDisplay = null;
                _noticeText = string.Empty;
                _noticePending = false;
            }

            // Outside the lock: a plain volatile write, and it is the thing that actually lets the
            // run loop touch the machine again.
            SetRunFlag(true);
            return wasFaulted;
        }

        /// <summary>
        /// Sets whether the run loop runs the machine, and announces a change.
        /// </summary>
        /// <param name="run">
        /// True to run the machine, false to stop it.
        /// </param>
        /// <remarks>
        /// Every change of the run flag goes through here, so <see cref="OnRunStateChanged"/>
        /// cannot miss one of the six places that stop or start the machine.
        /// </remarks>
        private void SetRunFlag(bool run)
        {
            bool was = _autoRun;
            _autoRun = run;

            // A pause is seen when the slice ends: wake a machine thread asleep in an idle wait.
            if (!run) _machine?.WakeMachineThread();
            if (was != run)
            {
                OnRunStateChanged?.Invoke(run);
            }
        }

        /// <summary>
        /// Stops a machine whose CPU slice overran, and says so on screen.
        /// </summary>
        /// <param name="machine">
        /// The machine that overran.
        /// </param>
        /// <param name="sliceMs">
        /// How long the offending slice took, in milliseconds.
        /// </param>
        /// <remarks>
        /// The engine holds the state lock across a slice, so a slice that runs away takes the
        /// whole application with it — power off, machine swap and quit all wait on that lock. A
        /// machine is therefore not allowed to overrun indefinitely: past
        /// <see cref="RunOverrunStopMs"/> it is stopped and auto-run is parked, which hands
        /// control back rather than leaving the user with a window that ignores them.
        ///
        /// <para>Reported once per machine, like a guest fault: repeating it every tick would
        /// bury the log and change nothing.</para>
        /// </remarks>
        private void ForceStopOverrunningMachine(MachineBase machine, long sliceMs)
        {
            SetRunFlag(false);
            machine.Stop();

            if (_overrunReported)
            {
                return;
            }
            _overrunReported = true;

            string machineName = machine.GetType().Name;
            Common.Logger.Log(
                "[EmulationEngine] " + machineName + " overran a CPU slice by "
                    + sliceMs + " ms and was stopped so the host stays usable.",
                Common.Logger.LogLevel.Error);

            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            lines.Add("Machine: " + machineName);
            lines.Add(string.Empty);
            lines.Add("One CPU slice ran for " + sliceMs + " ms. A slice is meant to take a");
            lines.Add("fraction of a frame, so the machine is not going to come back on its own.");
            lines.Add(string.Empty);
            lines.Add("It has been stopped. Press Continue (toolbar or Machine menu) to carry on");
            lines.Add("from where it stopped: this notice goes away and the machine's screen");
            lines.Add("comes back. Reset, Power Cycle or another machine are the other ways out.");
            lines.Add(string.Empty);
            lines.Add("This is a fault in the emulated machine, not in the user interface.");

            ShowNotice("Machine stopped: CPU slice overran", lines);
        }

        /// <summary>
        /// Surface a fault thrown out of <see cref="MachineBase.Run"/>: once on the error log, and
        /// once on the screen.
        /// </summary>
        /// <param name="machine">The machine that threw.</param>
        /// <param name="ex">The fault.</param>
        /// <remarks>
        /// Reported ONCE per attached machine, not once per tick. A machine that faults on its
        /// first instruction faults on every one of them, so an unguarded report would write sixty
        /// identical lines a second and repaint the notice just as often — burying the message it
        /// is trying to deliver and stealing the emulation thread to do it.
        /// </remarks>
        private void ReportGuestFault(MachineBase machine, Exception ex)
        {
            lock (_stateLock)
            {
                // The notice says the machine is stopped, so it is. Until 29 December 2026 it ran on
                // behind the notice: an LX came to its login while the window said "stopped".
                // Continue and Reset start it again (ClearFault).
                SetRunFlag(false);
                if (_faultReported) return;
                _faultReported = true;
            }

            string machineName = machine.GetType().Name;

            Common.Logger.Log(
                "[EmulationEngine] " + machineName + " faulted in Run(): "
                    + ex,
                Common.Logger.LogLevel.Error);

            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            lines.Add("Machine: " + machineName);
            lines.Add(string.Empty);
            lines.Add("A part of the emulated machine met something it cannot handle, so the");
            lines.Add("machine has been stopped where it was. RetroCore itself keeps running.");
            lines.Add(string.Empty);
            lines.Add(ex.GetType().Name + ":");
            lines.Add("  " + ex.Message);
            lines.Add(string.Empty);
            lines.Add("This is a fault in the emulated machine, not in the user interface.");
            lines.Add("The log window (View > Log Messages) keeps the full record.");
            lines.Add(string.Empty);
            lines.Add("Press Continue (toolbar or Machine menu) to try to carry on, or Reset.");

            ShowNotice("Machine stopped by an error", lines);
        }

        /// <summary>
        /// Build and show the missing-ROM notice for <paramref name="machine"/>, listing every
        /// required slot that could not be satisfied and where to put the file.
        /// </summary>
        /// <param name="machine">The machine whose <c>RomReport</c> to read.</param>
        /// <returns><see langword="true"/> when a notice was shown (at least one required slot was unsatisfied).</returns>
        /// <remarks>
        /// Called automatically from <see cref="AttachMachine"/>. Public so a host that resolves
        /// ROMs later, or lets the user pick a file and re-resolve, can re-run the check.
        /// </remarks>
        public bool ShowMissingRomNotice(MachineBase machine)
        {
            if (machine == null || !machine.HasMissingRequiredRoms)
            {
                return false;
            }

            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            lines.Add("Machine: " + machine.GetType().Name);
            lines.Add(string.Empty);
            lines.Add("This machine cannot boot without the ROM images below. Without them the CPU");
            lines.Add("executes zeroed memory, which is why the screen would otherwise be blank.");
            lines.Add(string.Empty);

            System.Collections.Generic.IReadOnlyList<Machines.Base.RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                Machines.Base.RomSlotResult slot = report[i];
                if (!slot.IsCritical) continue;

                lines.Add("MISSING  slot '" + slot.Slot + "'  (" + slot.State + ")");
                if (slot.Description.Length > 0) lines.Add("  " + slot.Description);
                if (slot.Message.Length > 0) lines.Add("  " + slot.Message);
                lines.Add(string.Empty);
            }

            lines.Add("Drop the file into the machine's ROMs folder, or point at it directly with");
            lines.Add("the console command:  machine.rom <slot> <path>");

            System.Collections.Generic.IReadOnlyList<Abstractions.Machines.MachineFreeRomAttribute> free =
                Machines.Base.FreeRoms.ForMissing(machine.GetType(), report);
            if (free.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add("Free to download: " + Machines.Base.FreeRoms.Describe(free));
                lines.Add("The console command  machine.rom.download  fetches it.");
            }

            ShowNotice("Required ROM missing", lines);

            // Also on the error log, so the same fact is available to a host with no display and
            // survives in the log window's history after the notice is dismissed.
            Common.Logger.Log(
                "[EmulationEngine] " + machine.GetType().Name + " attached with unsatisfied REQUIRED ROM slots — showing the missing-ROM notice screen instead of machine output.",
                Common.Logger.LogLevel.Error);

            return true;
        }

        /// <summary>
        /// Shows on the machine's screen which ROM its graphics card has not got, and takes the
        /// notice away once the card has it or another card is fitted.
        /// </summary>
        /// <remarks>
        /// The machine keeps running behind the notice, with its text on a terminal
        /// (<see cref="MachineBase.MissingScreenRom"/>). A notice that is already up, such as a
        /// missing boot ROM or a fault, stays. Called on attach and once a frame.
        /// </remarks>
        public void FollowMissingScreenRom()
        {
            string? missing = _machine?.MissingScreenRom;
            if (ReferenceEquals(missing, _screenRomNotice) || string.Equals(missing, _screenRomNotice, StringComparison.Ordinal))
            {
                return;
            }

            bool ours;
            bool free;
            lock (_stateLock)
            {
                ours = _noticeDisplay != null && _noticeText.StartsWith(ScreenRomTitle, StringComparison.Ordinal);
                free = _noticeDisplay == null;
            }
            _screenRomNotice = missing;
            if (missing == null)
            {
                if (ours)
                {
                    ClearNotice();
                }
                return;
            }
            if (ours || free)
            {
                ShowNotice(ScreenRomTitle, new[]
                {
                    missing,
                    string.Empty,
                    "The machine runs, but it cannot draw on this screen.",
                    "Its text is on its first serial port, the first terminal.",
                    string.Empty,
                    "Put the file there and start the machine again.",
                });
            }
        }

        #endregion

        /// <summary>
        /// Copies each display's latest frame into its framebuffer exchange when one is ready.
        /// </summary>
        /// <remarks>
        /// Publishes the primary into <see cref="_frames"/> and every secondary head into its own
        /// exchange. Each head is independent — a head with no new frame is simply skipped.
        /// </remarks>
        private void PublishFrame()
        {
            // The machine may have swapped its screen chip since it was attached: a saved setup's
            // option (Sun-3 display=cgfour swaps the bwtwo for a CG4), a startup script, an MCP or
            // typed command. Hosts were told to call RefreshMachineDisplays after such a change,
            // and a path that did not (retrocore-cli's saved setup at start, 2026-12-09) published
            // the old chip for ever: a blank window while the machine drew on the new card. Asking
            // here, once per frame, covers every route; it is one reference compare when nothing
            // changed.
            RefreshMachineDisplays();
            FollowMissingScreenRom();

            // A machine with no framebuffer of its own falls back to the host-supplied surface.
            // A freshly-raised notice is forced through once: it is painted a single time, so its
            // one HasNewFrame signal must not be lost to whoever read the buffer first.
            IDisplayChip? primary;
            bool forcePrimary;
            bool forceFallback;
            lock (_stateLock)
            {
                primary = _noticeDisplay ?? _display ?? _fallbackDisplay;
                forcePrimary = _noticeDisplay != null && _noticePending;
                forceFallback = _noticeDisplay == null && _display == null && _fallbackDisplay != null && _fallbackPending;
            }

            if (forceFallback) forcePrimary = true;

            bool published = PublishOne(primary, _frames, _machineXFactor, _machineYFactor, forcePrimary);

            // Clear the pending flag only once the frame has ACTUALLY been handed over. Clearing it
            // alongside the read above would spend the one forced publish on an attempt that
            // returned early (no buffer, zero size), and the notice would then never appear — the
            // very failure it exists to prevent.
            if (forcePrimary && published)
            {
                lock (_stateLock)
                {
                    if (forceFallback) _fallbackPending = false;
                    else _noticePending = false;
                }
            }

            // Read the array references once so an attach swap mid-loop cannot desynchronise them.
            IDisplayChip[] displays = _secondaryDisplays;
            FrameBufferExchange[] frames = _secondaryFrames;
            int count = displays.Length < frames.Length ? displays.Length : frames.Length;
            for (int i = 0; i < count; i++)
            {
                PublishOne(displays[i], frames[i], _machineXFactor, _machineYFactor);
            }

            // Serial-port terminals. A VT100 surface has square pixels, so the machine's aspect
            // factors are not used for it.
            IDisplayChip[] terminals = _terminalDisplays;
            FrameBufferExchange[] terminalFrames = _terminalFrames;
            int terminalCount = terminals.Length < terminalFrames.Length ? terminals.Length : terminalFrames.Length;
            for (int i = 0; i < terminalCount; i++)
            {
                PublishOne(terminals[i], terminalFrames[i], 1, 1);
            }
        }

        /// <summary>
        /// Copies one display's latest frame into the given exchange, if a new frame is ready.
        /// </summary>
        /// <param name="display">
        /// The display chip to read, or <c>null</c> to do nothing.
        /// </param>
        /// <param name="exchange">
        /// The framebuffer exchange to publish into.
        /// </param>
        /// <param name="fallbackXFactor">
        /// Horizontal pixel-aspect factor to use when the chip's capability is 0 (the [Machine] value).
        /// </param>
        /// <param name="fallbackYFactor">
        /// Vertical pixel-aspect factor to use when the chip's capability is 0 (the [Machine] value).
        /// </param>
        /// <param name="force">
        /// Publish even when the chip reports no new frame. Used for a one-shot surface (the notice
        /// screen) whose single new-frame signal may already have been consumed by a reader.
        /// </param>
        private static bool PublishOne(IDisplayChip? display, FrameBufferExchange exchange, int fallbackXFactor, int fallbackYFactor, bool force = false)
        {
            if (display == null)
            {
                return false;
            }

            // A render-on-read chip (MacVDC) builds its frame INSIDE GetDisplayBuffer and sets the
            // new-frame latch at the end of that walk, so the latch can never be true beforehand.
            // Gating the read on it deadlocks — latch false, so no read; no read, so latch stays
            // false — and the screen is black for ever with nothing reported. That is precisely
            // why the Mac Classic worked in the SDL host, whose blitter pulls every frame without
            // consulting the latch, and showed nothing here.
            //
            // Reading HasNewFrame is also destructive (it clears the latch), so it is skipped
            // entirely for those chips rather than read and ignored.
            if (!force && !display.RendersOnBufferRead && !display.HasNewFrame)
            {
                return false;
            }

            // Pull the buffer FIRST. Lazy-decode chips (e.g. the Atari ST Shifter) decode their
            // pixels and refresh their Capabilities only when the buffer is pulled, so reading
            // Capabilities before this would use a stale size.
            ReadOnlySpan<uint> source = display.GetDisplayBufferSpan();

            DisplayCapabilities capabilities = display.Capabilities;
            int width = capabilities.Width;
            int height = capabilities.Height;
            if (width <= 0 || height <= 0)
            {
                return false;
            }

            int needed = width * height;
            if (source.Length < needed)
            {
                return false;
            }

            // Pixel-aspect: the chip's per-mode XFactor/YFactor when it provides them (>0), else the
            // static [Machine] attribute factor. Lets the renderer show non-square pixels correctly
            // (Tiki-100 1024x256 → 1024x512, Apple II 280x192 → unsqueezed, Atari ST per-mode).
            int xFactor = capabilities.XFactor > 0 ? capabilities.XFactor : fallbackXFactor;
            int yFactor = capabilities.YFactor > 0 ? capabilities.YFactor : fallbackYFactor;

            Span<uint> destination = exchange.BeginWrite(width, height, xFactor, yFactor);
            source.Slice(0, needed).CopyTo(destination);
            exchange.Publish();
            return true;
        }

        /// <summary>
        /// Builds the secondary-display arrays from a multi-display machine, excluding the primary.
        /// </summary>
        /// <remarks>
        /// Caller must hold <see cref="_stateLock"/>. One fresh <see cref="FrameBufferExchange"/> is
        /// allocated per secondary head. A single-display machine (or a null capability) leaves both
        /// arrays empty.
        /// </remarks>
        /// <param name="multi">
        /// The multi-display capability, or <c>null</c> when the machine drives a single screen.
        /// </param>
        /// <param name="primary">
        /// The primary display chip to exclude from the secondary list.
        /// </param>
        private void BuildSecondaryDisplays(IMultiDisplayMachine? multi, IDisplayChip? primary)
        {
            if (multi == null)
            {
                _secondaryDisplays = System.Array.Empty<IDisplayChip>();
                _secondaryFrames = System.Array.Empty<FrameBufferExchange>();
                return;
            }

            System.Collections.Generic.IReadOnlyList<IDisplayChip> all = multi.Displays;
            System.Collections.Generic.List<IDisplayChip> secondaries = new System.Collections.Generic.List<IDisplayChip>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                IDisplayChip chip = all[i];
                // Skip the primary instance — it is already published through _frames.
                if (chip != null && !ReferenceEquals(chip, primary))
                {
                    secondaries.Add(chip);
                }
            }

            IDisplayChip[] displays = secondaries.ToArray();
            FrameBufferExchange[] frames = new FrameBufferExchange[displays.Length];
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = new FrameBufferExchange();
            }

            _secondaryDisplays = displays;
            _secondaryFrames = frames;
        }

        /// <summary>
        /// Tells whether the extra screens shown now are still those of the machine.
        /// </summary>
        /// <param name="multi">
        /// The multi-display capability, or <c>null</c> when the machine drives a single screen.
        /// </param>
        /// <returns>
        /// False when a card was put in or taken out since.
        /// </returns>
        private bool HasTheSecondaryDisplaysOf(IMultiDisplayMachine? multi)
        {
            if (multi == null) return _secondaryDisplays.Length == 0;
            System.Collections.Generic.IReadOnlyList<IDisplayChip> all = multi.Displays;
            int found = 0;
            for (int i = 0; i < all.Count; i++)
            {
                IDisplayChip chip = all[i];
                if (chip == null || ReferenceEquals(chip, _display)) continue;
                if (found == _secondaryDisplays.Length || !ReferenceEquals(chip, _secondaryDisplays[found])) return false;
                found++;
            }
            return found == _secondaryDisplays.Length;
        }

        /// <summary>
        /// The machine's CPU clock in Hz, or zero when it declares none.
        /// </summary>
        /// <param name="machine">
        /// The machine to ask.
        /// </param>
        /// <returns>
        /// The clock in Hz, or <c>0.0</c> when the machine declares no clock at all.
        /// </returns>
        /// <remarks>
        /// Prefers <c>MachineBase.CpuClockHz</c> — the one declared clock, introduced 2026-09-04
        /// — and falls back to the DeviceScheduler's base rate. It used to read ONLY the
        /// scheduler, which meant a machine without one was paced by
        /// <see cref="FallbackInstructionsPerFrame"/>: about 1.0M instructions/second, whatever
        /// the machine's real speed. Twelve machines had no scheduler, so they all ran at that
        /// guess — the cpuville Z80 at roughly a quarter of its true speed, and Sun4c, a 20 MHz
        /// machine, at about a twentieth.
        ///
        /// The symptom is not obviously "slow": the guest simply reaches everything later, so it
        /// reads as a long blank start and a keyboard that ignores you for many seconds.
        /// </remarks>
        private static double MachineClockHz(MachineBase machine)
        {
            if (machine.CpuClockHz > 0.0)
            {
                return machine.CpuClockHz;
            }

            return machine.DeviceScheduler != null ? machine.DeviceScheduler.CpuClockSpeed : 0.0;
        }

        /// <summary>
        /// Hands the speed setting to the attached machine's own CPU throttle.
        /// </summary>
        private void PushRunSpeedToMachine()
        {
            MachineBase? machine = _machine;
            if (machine != null)
            {
                machine.ApplyRunSpeed(_speedPercent / 100.0, _fullSpeed);
            }
        }

        /// <summary>
        /// Computes how many cycles one frame is worth at the machine's rated clock times the speed setting.
        /// </summary>
        /// <param name="machine">
        /// The machine whose clock scales the frame.
        /// </param>
        /// <returns>
        /// The cycles in one frame at the current target FPS, at least
        /// <see cref="MinInstructionsPerFrame"/>. There is no upper clamp here: the size of one
        /// slice is clamped instead (see <see cref="SliceOf"/>), and a frame bigger than a slice
        /// runs as several (see <see cref="RunRatedFrame"/>).
        /// </returns>
        private long ComputeFrameCycles(MachineBase machine)
        {
            double clockHz = MachineClockHz(machine);
            if (clockHz <= 0.0)
            {
                return FallbackInstructionsPerFrame;
            }

            // The speed setting: 100 % is the rated clock.
            double speed = _speedPercent / 100.0;

            Machines.Base.Scheduler.DeviceScheduler? scheduler = machine.DeviceScheduler;
            if (scheduler == null || scheduler.CpuClockSpeed <= 0.0)
            {
                // Declared clock but no scheduler — still pace properly rather than guessing.
                double declaredPerFrame = clockHz * speed / _targetFps;
                if (declaredPerFrame < MinInstructionsPerFrame) declaredPerFrame = MinInstructionsPerFrame;
                return (long)declaredPerFrame;
            }

            double perFrame = scheduler.CpuClockSpeed * speed / _targetFps;
            if (perFrame < MinInstructionsPerFrame)
            {
                perFrame = MinInstructionsPerFrame;
            }

            return (long)perFrame;
        }

        /// <summary>
        /// Computes how much wall time the machine should take for what it ran since two counter readings.
        /// </summary>
        /// <param name="machine">The machine that ran.</param>
        /// <param name="ticksBefore">The scheduler's tick before the run.</param>
        /// <param name="cyclesBefore">The CPU's cycle count before the run.</param>
        /// <returns>
        /// Milliseconds at the speed setting, or 0 when it cannot be told: the machine keeps its own
        /// time, stands at a debugger stop, or counted nothing. The caller then waits a whole frame.
        /// </returns>
        /// <remarks>
        /// The frame is a budget, not what was run: a slice ends on a whole instruction, and the budget
        /// itself is an estimate (see <see cref="RunOneFrameOfCycles"/>). The scheduler's tick is the
        /// machine's own time and is used first; it stays right when a CPU changes its clock or another
        /// CPU takes over, as on the C128. The CPU's cycles are used for a machine without a scheduler.
        /// </remarks>
        private double EmulatedMs(MachineBase machine, long ticksBefore, long cyclesBefore)
        {
            if (machine.RunsAtHostSpeed || machine.IsCpuAtDebugStop)
            {
                return 0.0;
            }

            double speed = _speedPercent / 100.0;
            Machines.Base.Scheduler.DeviceScheduler? scheduler = machine.DeviceScheduler;
            if (scheduler != null && scheduler.CpuClockSpeed > 0.0 && scheduler.CurrentTick > ticksBefore)
            {
                return (scheduler.CurrentTick - ticksBefore) * 1000.0 / (scheduler.CpuClockSpeed * speed);
            }

            double clockHz = MachineClockHz(machine);
            long cycles = (machine.Cpu?.TotalCycles ?? 0) - cyclesBefore;
            return clockHz > 0.0 && cycles > 0 ? cycles * 1000.0 / (clockHz * speed) : 0.0;
        }

        /// <summary>
        /// The size of one slice of a frame: the whole frame, or
        /// <see cref="MaxInstructionsPerFrame"/> cycles when the frame is bigger.
        /// </summary>
        /// <param name="frameCycles">The frame, from <see cref="ComputeFrameCycles"/>.</param>
        /// <returns>The slice, in cycles.</returns>
        private static int SliceOf(long frameCycles)
        {
            return frameCycles > MaxInstructionsPerFrame ? MaxInstructionsPerFrame : (int)frameCycles;
        }

        /// <summary>
        /// Clears the attached machine and its cached surfaces. Caller must hold the state lock.
        /// </summary>
        private void DetachMachineCore()
        {
            if (_machine == null)
            {
                return;
            }

            _storageActivity.Detach();
            _audio.SetMixer(null);
            _audioStats = null;
            _soundMixer = null;
            FollowDisplay(_machine, null);

            // A notice describes the machine being detached, so it goes with it — otherwise the
            // next machine would boot behind the previous one's error screen.
            _noticeDisplay = null;
            _screenRomNotice = null;
            _noticeText = string.Empty;
            _noticePending = false;
            _faultReported = false;
            _pauseNoticeShown = false;

            _secondaryDisplays = System.Array.Empty<IDisplayChip>();
            _secondaryFrames = System.Array.Empty<FrameBufferExchange>();

            // The terminals watch the outgoing machine's ports, so they go with it. A key typed
            // after the swap must not land on a port of a machine that is no longer attached.
            _terminalDisplays = System.Array.Empty<IDisplayChip>();
            _terminalFrames = System.Array.Empty<FrameBufferExchange>();
            _inputConsole = null;

            _inputMachine = null;
            _pointerMachine = null;
            _controllers.Detach();

            // The network cables come out with the machine: an open port or adapter would stay
            // taken until the program ends, and the next machine could not have it.
            _machine.ReleaseHostResources();

            // Whoever runs the machine after this gets it with its own throttle back.
            _machine.SetHostPaces(false);
            _machine = null;
        }
    }
}
