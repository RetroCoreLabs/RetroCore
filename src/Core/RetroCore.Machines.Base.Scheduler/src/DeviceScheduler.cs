//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Scheduler
{
    /// <summary>
    /// Clock-based device scheduler for efficient timing of emulated hardware devices
    /// Uses PAL video standard (50Hz) and provides zero-overhead when no devices are registered
    /// </summary>
    /// <remarks>
    /// <para><b>Sleeping devices</b></para>
    /// A device that implements <see cref="IWakeableDevice"/> is asked after every clock how
    /// many of its next clocks have nothing to do, and is not called for them: a floppy
    /// controller with no seek running is registered at 24 MHz and is then not called at all.
    /// The call that ends a sleep stands for every clock skipped, counted on the device's exact
    /// clock grid. A wake hands over the clocks slept through at once and puts the device back
    /// on its next clock. Every other device is clocked on its interval as before.
    /// <para><b>Which devices a tick looks at</b></para>
    /// The devices are kept sorted by the tick they are next due on: a heap ordered by next tick
    /// and then by place in the list, and beside it the devices that fire together on the soonest tick, in list
    /// order (a device clocked on every tick stays there and costs no heap work). A tick on which
    /// something is due takes out only the devices due then and clocks them in the order they were
    /// registered, as the scan of every device did before 2026-12-03; a device woken during the
    /// pass whose place in the list has not come yet joins it in that place. So a machine with 50
    /// devices and one of them due on every tick no longer looks at all 50 on every tick, and the
    /// devices are called on the same ticks, in the same order, with the same clocks as before
    /// (DeviceSchedulerOrderTests holds a long recorded run of every kind of scheduling).
    /// <para><b>Devices on one clock</b></para>
    /// Devices that never sleep and always fire on the same ticks (the picture and sound chips of a
    /// home computer) form a group with one due time (<see cref="ClockGroup"/>). They are in no queue:
    /// a pass walks through them and moves one time on. Their order among the other devices of
    /// the tick is the same as without the group.
    /// <para><b>Running behind</b></para>
    /// A device with a processor of its own (<see cref="IRunBehindDevice"/>) may be allowed to run
    /// behind the machine by up to <see cref="RunBehindNanoseconds"/> (0 by default: exact). See
    /// that property for what can be seen differently.
    /// </remarks>
    public class DeviceScheduler
    {
        /// <summary>
        /// Diagnostic counter: total number of <see cref="ProcessTick"/> invocations
        /// across all schedulers. Incremented on every call, including when no
        /// devices are registered. Process-wide, not per-scheduler; used by tests
        /// and perf probes only.
        /// </summary>
        public static int DebugProcessTickCallCount = 0;  // DEBUG

        /// <summary>
        /// Diagnostic counter: total number of device <see cref="ISchedulableDevice.Clock"/>
        /// invocations across all schedulers. Incremented each time a due device
        /// fires. Process-wide, not per-scheduler; used by tests and perf probes only.
        /// </summary>
        public static int DebugDeviceExecutionCount = 0;  // DEBUG

        /// <summary>
        /// List of devices registered for clock-based scheduling
        /// Zero-overhead when null (no devices registered)
        /// </summary>
        private List<TickScheduledDevice>? _scheduledDevices = null;

        /// <summary>
        /// Current CPU tick counter (resets on CPU reset).
        /// MUST be 64-bit. It free-runs (one increment per <see cref="ProcessTick"/>,
        /// i.e. per instruction) and only ever resets on a CPU reset, so a 32-bit int
        /// would overflow at multi-MHz rates: a 6 MHz AT reaches int.MaxValue in
        /// ~6 minutes, a 16 MHz 386 in ~2 minutes. On overflow the tick wraps negative,
        /// the "nothing due yet" fast-path in <see cref="ProcessTick"/> becomes
        /// permanently true, no device ever fires again (IRQ0/RTC/FDC all stop) and the
        /// machine freezes. A long counter lasts ~48,000 years at 6 MHz.
        /// </summary>
        private long _currentCpuTick = 0;

        /// <summary>
        /// Emulated time at <see cref="_timeTick"/>, in whole nanoseconds, rounded down.
        /// </summary>
        /// <remarks>
        /// Worked out from the tick count when something asks for it (<see cref="NanosecondsNow"/>),
        /// not on every tick: the time at a tick is
        /// <c>_baseNanoseconds + (tick - _baseTick) x 1e12 / _clockMilliHz</c>, rounded down, so
        /// it neither runs slow for a clock whose period is not a whole nanosecond nor drifts.
        /// </remarks>
        private EmuTime _currentTime = EmuTime.Zero;

        // The tick _currentTime was worked out for, and what was rounded off it: the time from
        // the base to _timeTick is exactly (_currentTime - _baseNanoseconds) + _timeRemainder /
        // _clockMilliHz nanoseconds.
        private long _timeTick;
        private long _timeRemainder;

        // The tick and time the current clock rate counts from: 0 and 0 after a reset, the
        // tick and time of the change after a clock-speed change.
        private long _baseTick;
        private long _baseNanoseconds;

        // The CPU clock in thousandths of a hertz, so a clock such as 4.772727 MHz is exact
        // enough to count with in whole numbers.
        private long _clockMilliHz;

        /// <summary>
        /// Nanoseconds per CPU tick, rounded down: for display and log lines only, never to
        /// count time with (<see cref="NanosecondsAtTick"/> does that).
        /// </summary>
        private long _nanosecondsPerTick;

        /// <summary>
        /// Tick counter for periodic resync (bounds drift accumulation)
        /// </summary>
        private int _ticksSinceResync = 0;

        /// <summary>
        /// The soonest <see cref="TickScheduledDevice.NextTick"/> across all
        /// registered devices. <see cref="ProcessTick"/> compares against this once
        /// and skips the per-device scan entirely until a device is actually due —
        /// so most ticks cost a single comparison instead of looping every device.
        /// </summary>
        private long _nextDueTick = long.MaxValue;

        // Devices a host thread woke (IWakeableDevice.AttachHostWake), waiting for the machine
        // thread, and how many: the count is what every tick looks at, one plain load.
        private readonly System.Collections.Concurrent.ConcurrentQueue<TickScheduledDevice> _hostWakes = new System.Collections.Concurrent.ConcurrentQueue<TickScheduledDevice>();
        private int _hostWakesQueued;

        // While FireDueDevices runs: the list position of the device it is clocking; -1 when
        // no pass is running. A wake for a device further down the list than this has to leave
        // that device's clock of this tick to the pass (see WakeEntry).
        private int _passPosition = -1;

        // The devices not in the pass and not in the next-tick list, as a binary min-heap ordered
        // by NextTick and then by Position (TickScheduledDevice.HeapIndex is each one's place).
        private TickScheduledDevice?[] _heap = new TickScheduledDevice?[8];
        private int _heapCount;

        // The devices due on tick _nextListTick exactly, in list order: the soonest of those that have
        // fired. Devices that run together (a chip on every tick, or three chips on every second one)
        // move from here to the pass and back with no heap work.
        private TickScheduledDevice?[] _nextList = new TickScheduledDevice?[8];
        private int _nextListCount;
        private long _nextListTick;

        // The groups of devices on one clock. A few at most: each pass looks at all of them.
        private const int MaximumGroups = 4;
        private ClockGroup[] _groups = Array.Empty<ClockGroup>();

        // Set by a registration: the new device may belong in a group. The queues are right without
        // it, so unlike _queuesStale it can wait until the running pass is over.
        private bool _regroup;

        // True from the moment the due groups have been moved on until the end of the pass.
        private bool _groupsFiring;
        private long _groupsFiringTick;

        // The soonest due tick of everything outside the first group, which has the fastest clock. While
        // it lies ahead a pass is that group alone and no queue is looked at. 0 = not known: a wake
        // or a change of the queues; the end of the next full pass works it out again.
        private long _othersDue;

        // The tick of a pass that FireFirstGroup hands over: a device may have set the scheduler's time back since.
        private SchedulerTick _handedOver;

        // The devices of the pass that runs now that are not in its first group, in list order, and the index of the one being
        // clocked (-1 while the pass is being put together).
        private TickScheduledDevice?[] _pass = new TickScheduledDevice?[8];
        private int _passCount;
        private int _passIndex = -1;

        // Set when the queues no longer match the list (a registration, a removal, a reset, a
        // clock change, a device that threw): they are built again from the list before the next
        // pass. A wake while it is set changes nothing in the queues, as the rebuild reads every
        // device's next tick.
        private bool _queuesStale = true;

        // The machine's run-behind time for IRunBehindDevice devices, in nanoseconds; 0 = exact.
        private long _runBehindNanoseconds;

        /// <summary>
        /// Resync interval in ticks (default: every 1 million ticks, ~200ms at 5MHz)
        /// </summary>
        private const int ResyncInterval = 1_000_000;

        // One second in nanoseconds times a thousand: ticks x this / clock in millihertz is
        // nanoseconds.
        private const long NanosecondsPerSecondMilli = 1_000_000_000_000L;

        /// <summary>
        /// CPU clock frequency in Hz
        /// </summary>
        public double CpuClockSpeed { get; private set; }

        /// <summary>
        /// Gets the machine's wake bell. A device's host wake rings it; the machine also rings it for
        /// a stop request, and a host for a command that waits for the machine. A machine thread
        /// asleep in an idle wait sleeps on it (see <see cref="HostWakeBell"/>).
        /// </summary>
        public HostWakeBell Bell { get; } = new HostWakeBell();


        /// <summary>
        /// Create a new device scheduler
        /// </summary>
        /// <param name="cpuClockSpeed">CPU clock frequency in Hz</param>
        public DeviceScheduler(double cpuClockSpeed)
        {
            if (cpuClockSpeed <= 0)
                throw new ArgumentException("CPU clock speed must be positive", nameof(cpuClockSpeed));

            CpuClockSpeed = cpuClockSpeed;

            // Nanoseconds per tick rounded down, for the log line; time is counted exactly.
            _nanosecondsPerTick = EmuTime.NanosecondsPerTick(cpuClockSpeed);
            _clockMilliHz = ToMilliHz(cpuClockSpeed);

            Logger.Log($"[DEVICE SCHEDULER] Initialized with CPU {cpuClockSpeed:F0}Hz ({_nanosecondsPerTick}ns/tick), PAL standard",
                      Logger.LogLevel.Device);
        }

        /// <summary>
        /// Register a device to be called at a specific frequency (Hz)
        /// Device will be called approximately every (CPU_FREQUENCY / deviceFrequency) CPU clock ticks
        ///
        /// Example: CPU at 1MHz PAL, device at 50Hz → device called every 20,000 CPU ticks
        /// WARNING: Precision depends on CPU frequency vs device frequency ratio
        /// </summary>
        /// <param name="device">Device implementing ISchedulableDevice</param>
        /// <param name="frequencyHz">Target frequency in Hz (e.g., 50.0 for 50Hz)</param>
        /// <param name="deviceName">Optional name for debugging (defaults to device type name)</param>
        public void RegisterDeviceByFrequency(ISchedulableDevice device, double frequencyHz,
                                            string? deviceName = null)
        {
            Logger.Log($"[DEVICE SCHEDULER] RegisterDeviceByFrequency called: device={device?.GetType().Name}, freq={frequencyHz}Hz", Logger.LogLevel.Device);

            if (device == null) throw new ArgumentNullException(nameof(device));
            if (frequencyHz <= 0) throw new ArgumentException("Frequency must be positive", nameof(frequencyHz));

            // Calculate tick interval: CPU_FREQUENCY / DEVICE_FREQUENCY. The fraction is kept
            // (see TickScheduledDevice), so the only loss is for a device faster than the tick.
            double tickInterval = CpuClockSpeed / frequencyHz;

            Logger.Log($"[DEVICE SCHEDULER]   - Calculated tick interval: {tickInterval:F4} ticks", Logger.LogLevel.Device);

            string name = deviceName ?? device.GetType().Name;
            if (tickInterval < 1.0)
            {
                Logger.Log($"[DEVICE SCHEDULER] WARNING: {name} frequency {frequencyHz:F2}Hz is faster than the scheduler tick " +
                          $"({CpuClockSpeed:F2}Hz); it fires once per tick, at {CpuClockSpeed:F2}Hz", Logger.LogLevel.Warning);
            }

            Register(device, tickInterval, name, frequencyHz);
        }

        /// <summary>
        /// Register a device to be called every N CPU clock ticks
        /// This provides exact timing control without frequency conversion
        ///
        /// Example: tickInterval=1000 means device called every 1000 CPU clock cycles
        /// </summary>
        /// <param name="device">Device implementing ISchedulableDevice</param>
        /// <param name="tickInterval">Number of CPU clock ticks between device calls (must be positive)</param>
        /// <param name="deviceName">Optional name for debugging (defaults to device type name)</param>
        /// <param name="sourceFrequency">Original frequency for debugging (calculated if not provided)</param>
        public void RegisterDeviceByInterval(ISchedulableDevice device, int tickInterval,
                                           string? deviceName = null, double? sourceFrequency = null)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            if (tickInterval <= 0) throw new ArgumentException("Tick interval must be positive", nameof(tickInterval));

            string name = deviceName ?? device.GetType().Name;
            double calculatedFrequency = sourceFrequency ?? (CpuClockSpeed / tickInterval);
            Register(device, tickInterval, name, calculatedFrequency);
        }

        // The one place a device enters the list, with its exact (possibly fractional) interval.
        private void Register(ISchedulableDevice device, double tickInterval, string name, double sourceFrequency)
        {
            // Lazy initialization for zero overhead when no devices registered
            _scheduledDevices ??= new List<TickScheduledDevice>();

            var scheduledDevice = new TickScheduledDevice(this, device, tickInterval, sourceFrequency, name);

            // Registering the SAME device twice used to append a second entry, so the chip was
            // clocked twice on every due tick — silently, at double rate, with nothing to show
            // for it but wrong timing. That is easy to do by accident: the MachineBuilder
            // auto-schedules any chip whose [Chip] attribute declares a Frequency, so a machine
            // that also registers it explicitly ends up asking twice.
            //
            // The LAST registration wins, because it is the more specific one — a machine
            // stating a rate in its own code outranks the chip's generic attribute default —
            // and the replacement is logged as a warning so the duplicate is visible rather
            // than merely tolerated.
            TickScheduledDevice? replaced = null;
            int existing = -1;
            for (int i = 0; i < _scheduledDevices.Count; i++)
            {
                if (ReferenceEquals(_scheduledDevices[i].Device, device)) { existing = i; break; }
            }

            if (existing >= 0)
            {
                Logger.Log($"[DEVICE SCHEDULER] {name} was already scheduled at " +
                           $"{_scheduledDevices[existing].TickInterval} ticks; replacing with {tickInterval:F4} " +
                           "ticks. A device registered twice would otherwise be clocked twice per tick.",
                           Logger.LogLevel.Warning);
                replaced = _scheduledDevices[existing];
                replaced.MarkRemoved();
                _scheduledDevices[existing] = scheduledDevice;
                scheduledDevice.Position = existing;
            }
            else
            {
                _scheduledDevices.Add(scheduledDevice);
                scheduledDevice.Position = _scheduledDevices.Count - 1;
            }

            // A sleeping device gets its wake now; the entry's own method is the delegate, so a
            // wake reaches this entry and no other.
            AttachWake(scheduledDevice);
            SetRunBehindClocks(scheduledDevice);

            // Into the queues. A device registered from inside a pass, further down the list than
            // the device being clocked, is looked at in this pass too, as the scan of the whole
            // list did. The entry it replaces leaves its queue (in the pass it is skipped).
            EnsureQueueCapacity(_scheduledDevices.Count);
            if (!_queuesStale)
            {
                if (replaced != null)
                {
                    if (replaced.Queue == TickScheduledDevice.InHeap) RemoveFromHeap(replaced);
                    else if (replaced.Queue == TickScheduledDevice.InNextTick) RemoveFromNextList(replaced);
                }
                if (_passPosition >= 0 && scheduledDevice.Position > _passPosition) InsertInPass(scheduledDevice);
                else PushHeap(scheduledDevice);
            }
            _regroup = true;
            _othersDue = 0;
            _nextDueTick = 0;   // force a rescan on the next ProcessTick

            Logger.Log($"[DEVICE SCHEDULER] Registered {name} with {tickInterval:F4} tick interval " +
                      $"(~{sourceFrequency:F2}Hz at CPU {CpuClockSpeed:F0}Hz)",
                      Logger.LogLevel.Device);
        }

        /// <summary>
        /// Register a video device with PAL frequency selection
        /// Automatically chooses appropriate PAL frequencies based on device type
        /// </summary>
        /// <param name="device">Video device implementing ISchedulableDevice</param>
        /// <param name="deviceType">Type of video device (for appropriate frequency selection)</param>
        /// <param name="deviceName">Optional name for debugging</param>
        public void RegisterVideoDevice(ISchedulableDevice device, VideoDeviceType deviceType,
                                      string? deviceName = null)
        {
            double frequency = GetVideoDeviceFrequency(deviceType);
            string name = deviceName ?? $"{device.GetType().Name}_{deviceType}";

            RegisterDeviceByFrequency(device, frequency, name);
        }

        /// <summary>
        /// Get appropriate frequency for video device types (PAL standard)
        /// </summary>
        private double GetVideoDeviceFrequency(VideoDeviceType deviceType)
        {
            return deviceType switch
            {
                VideoDeviceType.VerticalSync => VideoTiming.RefreshRate,
                VideoDeviceType.HorizontalSync => VideoTiming.RefreshRate * VideoTiming.ScanLines,
                VideoDeviceType.PixelClock => VideoTiming.PixelClockFrequency,
                VideoDeviceType.AudioSample => VideoTiming.AudioSampleRate,
                _ => 50.0 // Default PAL refresh rate
            };
        }

        /// <summary>
        /// Unregister a device from clock-based scheduling
        /// </summary>
        /// <param name="device">Device to unregister</param>
        /// <returns>True if device was found and removed</returns>
        public bool UnregisterDevice(ISchedulableDevice device)
        {
            if (_scheduledDevices == null || device == null) return false;

            for (int i = _scheduledDevices.Count - 1; i >= 0; i--)
            {
                if (_scheduledDevices[i].Device == device)
                {
                    Logger.Log($"[DEVICE SCHEDULER] Unregistered {_scheduledDevices[i].Name}", Logger.LogLevel.Device);
                    _scheduledDevices[i].MarkRemoved();
                    _scheduledDevices.RemoveAt(i);
                    for (int j = i; j < _scheduledDevices.Count; j++)
                    {
                        _scheduledDevices[j].Position = j;
                    }
                    _queuesStale = true;
                    _nextDueTick = 0;   // force a rescan on the next ProcessTick
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Execute scheduled devices based on current CPU tick count.
        /// Called by the machine's Run loop once per CPU cycle — zero overhead when
        /// no devices are registered (single null-or-empty check and an early return).
        /// </summary>
        public void ProcessTick()
        {
            DebugProcessTickCallCount++;

            // Zero-overhead: if no devices registered, return immediately
            if (_scheduledDevices == null || _scheduledDevices.Count == 0) return;
            if (System.Threading.Volatile.Read(ref _hostWakesQueued) != 0) TakeHostWakes();

            _currentCpuTick++;

            // Fast path: nothing is due yet — skip the per-device scan and the
            // SchedulerTick construction entirely. This is the common case once the
            // shortest device interval is > 1 tick.
            if (_currentCpuTick < _nextDueTick)
            {
                _ticksSinceResync++;
                if (_ticksSinceResync >= ResyncInterval)
                {
                    ResyncTime();
                    _ticksSinceResync = 0;
                }
                return;
            }

            if (_currentCpuTick < _othersDue) FireFirstGroup();
            else FireDueDevices(null, 0);

            // Periodic resync to bound drift
            _ticksSinceResync++;
            if (_ticksSinceResync >= ResyncInterval)
            {
                ResyncTime();
                _ticksSinceResync = 0;
            }
        }

        // Fire every device whose NextTick has been reached at the current CPU tick, in list
        // order, and recompute _nextDueTick (the soonest NextTick across all devices). Shared by
        // the per-cycle ProcessTick and the batch ProcessTicks. Caller guarantees the device
        // list is non-empty.
        //
        // Only the devices due now are looked at: the ones in the next-tick list (already in list
        // order) and the ones taken off the top of the heap, put in list order. Each device's next
        // tick is read again when its turn comes, as a wake from a device earlier in the pass may
        // have changed it, and a device woken by an earlier one joins the pass in its place.
        //
        // A device woken while the loop runs (WakeEntry) lowers _nextDueTick itself, so the
        // field starts at "nothing due" and the soonest of the queues is folded in at the end
        // rather than written over a wake.
        //
        // members is null for a whole pass. FireFirstGroup hands over the rest of its pass here: the group's
        // devices, of which those before member have been clocked.
        //
        // On a C64 or a BBC Micro this runs on every tick, so the small methods it uses once are built into it.
        private void FireDueDevices(TickScheduledDevice[]? members, int member)
        {
            if (members == null && (_queuesStale || _regroup)) RebuildQueues();

            SchedulerTick tick = members == null ? new SchedulerTick(NanosecondsNow(), _currentCpuTick) : _handedOver;
            long now = tick.CpuTick;
            if (members == null)
            {
                _nextDueTick = long.MaxValue;

                // Put the pass together: the next-tick list when its tick has come, then the heap's due.
                _passIndex = -1;
                _passCount = 0;
                if (_nextListCount > 0 && _nextListTick <= now)
                {
                    for (int i = 0; i < _nextListCount; i++)
                    {
                        TickScheduledDevice entry = _nextList[i]!;
                        entry.Queue = TickScheduledDevice.InPass;
                        _pass[_passCount++] = entry;
                        _nextList[i] = null;
                    }
                    _nextListCount = 0;
                }
                while (_heapCount > 0 && _heap[0]!.NextTick <= now)
                {
                    InsertInPass(PopHeap());
                }
                members = TakeDueGroups(now);
            }
            bool completed = false;
            try
            {
                while (true)
                {
                    // The next device in list order: of the group, or of the pass list. A wake may put
                    // a device in the pass list at any time.
                    TickScheduledDevice device;
                    int following = _passIndex + 1;
                    if (member < members.Length && (following >= _passCount || members[member].Position < _pass[following]!.Position))
                    {
                        device = members[member++];
                    }
                    else if (following < _passCount)
                    {
                        _passIndex = following;
                        device = _pass[following]!;
                        _pass[following] = null;
                    }
                    else
                    {
                        break;
                    }

                    if (device.Removed)
                    {
                        // Taken off the scheduler by a device clocked earlier in this pass.
                        device.Queue = TickScheduledDevice.InNoQueue;
                        continue;
                    }

                    _passPosition = device.Position;

                    if (device.Group != null)
                    {
                        DebugDeviceExecutionCount++;
                        device.ClockCall(in tick);
                        if (device.Group != null) continue;

                        // The group was ended from inside the call (a new clock speed, a reset).
                        device.Advance(now);
                        PlaceAfterPass(device);
                        continue;
                    }

                    // Read now, not when the pass was put together: a wake from a device earlier
                    // in this pass may have changed it.
                    long next = device.NextTick;
                    if (now >= next)
                    {
                        DebugDeviceExecutionCount++;

                        IWakeableDevice? wakeable = device.Wakeable;
                        if (wakeable == null)
                        {
                            // Execute device
                            device.ClockCall(in tick);

                            // Schedule next execution (an interval of at least one tick guarantees forward progress)
                            device.Advance(now);
                        }
                        else
                        {
                            // A sleeping device's call stands for the clocks it skipped as well; then
                            // it may skip more, up to its next work or until it is woken.
                            long clocks = device.TakeClocks();
                            SchedulerTick sleeperTick = clocks == 1
                                ? tick
                                : new SchedulerTick(_currentTime.Nanoseconds, now, clocks);
                            device.ClockCall(in sleeperTick);
                            device.Advance(now);
                            long idle = wakeable.ClocksUntilWork();

                            // A device allowed to run behind sleeps at least the run-behind time
                            // when the work it has may be seen late (see RunBehindNanoseconds).
                            // NoWorkUntilWoken is long.MaxValue, never below it.
                            long behind = device.RunBehindClocks;
                            if (idle < behind && device.RunBehind!.CanRunBehindNow) idle = behind;
                            if (idle > 0) device.Sleep(idle);
                        }
                    }

                    PlaceAfterPass(device);
                }
                completed = true;
            }
            finally
            {
                EndPass(completed);
            }

            // A registration or removal from inside the pass: build the queues again now.
            if (_queuesStale) RebuildQueues();
            long soonest = SoonestOutsideFirstGroup();
            if (_groups.Length > 0)
            {
                _othersDue = soonest;
                if (_groups[0].NextTick < soonest) soonest = _groups[0].NextTick;
            }
            if (soonest < _nextDueTick) _nextDueTick = soonest;
        }

        // A pass of the first group alone. What a device does to the scheduler from inside its call (a
        // wake, a removal, a new clock speed) hands the rest of the pass to FireDueDevices. Called
        // when _othersDue lies ahead.
        private void FireFirstGroup()
        {
            long now = _currentCpuTick;
            if (_queuesStale || _regroup || _groups[0].NextTick > now)
            {
                FireDueDevices(null, 0);
                return;
            }

            SchedulerTick tick = new SchedulerTick(NanosecondsNow(), now);
            _nextDueTick = long.MaxValue;
            ClockGroup group = _groups[0];
            group.BeginPass(now);
            _groupsFiring = true;
            _groupsFiringTick = now;
            TickScheduledDevice[] members = group.Members;
            int member = 0;
            bool completed = false;
            try
            {
                while (member < members.Length)
                {
                    TickScheduledDevice device = members[member++];
                    _passPosition = device.Position;
                    DebugDeviceExecutionCount++;
                    device.ClockCall(in tick);
                    if (_othersDue != 0 && !_queuesStale) continue;

                    if (device.Group == null)
                    {
                        device.Advance(now);
                        PlaceAfterPass(device);
                    }
                    break;
                }
                completed = true;
            }
            finally
            {
                if (!completed) EndPass(false);
            }

            if (_othersDue == 0 || _queuesStale)
            {
                _handedOver = tick;
                FireDueDevices(members, member);
                return;
            }
            EndPass(true);
            _nextDueTick = Math.Min(_othersDue, group.NextTick);
        }

        // No pass is running any more; not completed: a device threw.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EndPass(bool completed)
        {
            if (!completed) DissolveGroups();
            _groupsFiring = false;
            _passPosition = -1;
            _passIndex = -1;
            if (!completed)
            {
                // The rest of this pass is in no queue. Build them again from the list and look at
                // every device on the next tick.
                for (int i = 0; i < _passCount; i++) _pass[i] = null;
                _queuesStale = true;
                _nextDueTick = 0;
            }
            _passCount = 0;
        }

        /// <summary>
        /// A sleeping device's wake: the clocks it slept through are handed over in one call
        /// now, and it is due again on its next clock.
        /// </summary>
        /// <param name="entry">
        /// The device's entry.
        /// </param>
        /// <remarks>
        /// A wake that comes from a device clocked earlier in the same pass (the timer's output
        /// changing the speaker's input, say) reaches a device whose clock of this tick has not
        /// run yet: clocked on every clock, that device would take this tick's clock after the
        /// change, as the pass goes on down the list. So only the clocks before this tick count
        /// as slept through, and this tick's clock is left to the pass. A wake from outside a
        /// pass (the CPU reading a register), or for a device already clocked in this pass,
        /// counts this tick's clock as passed: it ran, or would have run, before the wake.
        /// </remarks>
        internal void WakeEntry(TickScheduledDevice entry)
        {
            long upTo = _passPosition >= 0 && entry.Position > _passPosition ? _currentCpuTick - 1 : _currentCpuTick;
            long passed = entry.WakeAt(upTo);

            // Its place in the queues first: should its clock throw, the queues are still right.
            if (!_queuesStale && !entry.Removed) Requeue(entry);
            long next = entry.NextTick;
            if (next < _nextDueTick) _nextDueTick = next;
            if (passed > 0)
            {
                // Not asked again here: the device is about to take the outside work that woke
                // it. It is asked after its next clock.
                SchedulerTick tick = new SchedulerTick(NanosecondsNow(), _currentCpuTick, passed);
                entry.ClockCall(in tick);
            }
        }

        // The entry's next tick changed (a wake): keep it in the right queue. A device woken from
        // inside a pass, further down the list than the device being clocked, and due now, joins
        // the pass in its place (WakeEntry left this tick's clock to the pass).
        private void Requeue(TickScheduledDevice entry)
        {
            _othersDue = 0;
            switch (entry.Queue)
            {
                case TickScheduledDevice.InHeap:
                    if (_passPosition >= 0 && entry.Position > _passPosition && entry.NextTick <= _currentCpuTick)
                    {
                        RemoveFromHeap(entry);
                        InsertInPass(entry);
                    }
                    else
                    {
                        UpdateInHeap(entry);
                    }
                    break;
                case TickScheduledDevice.InNextTick:
                    if (entry.NextTick != _nextListTick)
                    {
                        RemoveFromNextList(entry);
                        // The list may be for a later tick than the pass that runs now.
                        if (_passPosition >= 0 && entry.Position > _passPosition && entry.NextTick <= _currentCpuTick) InsertInPass(entry);
                        else PushHeap(entry);
                    }
                    break;
                default:
                    // In the pass: its next tick is read again when its turn comes.
                    break;
            }
        }

        // After its turn in a pass: into the next-tick list when it is due on the list's tick, or sooner
        // (the list then starts again with this device), else into the heap. The pass goes in list order;
        // a list kept from an earlier pass may already hold a device that comes later in that order.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void PlaceAfterPass(TickScheduledDevice entry)
        {
            long next = entry.NextTick;
            if (_nextListCount > 0 && next < _nextListTick)
            {
                for (int i = 0; i < _nextListCount; i++)
                {
                    PushHeap(_nextList[i]!);
                    _nextList[i] = null;
                }
                _nextListCount = 0;
            }
            if (_nextListCount == 0) _nextListTick = next;
            else if (next != _nextListTick || _nextList[_nextListCount - 1]!.Position > entry.Position)
            {
                PushHeap(entry);
                return;
            }
            entry.Queue = TickScheduledDevice.InNextTick;
            _nextList[_nextListCount++] = entry;
        }

        // Put an entry in the pass list at its place in list order, never before the entry being
        // clocked.
        private void InsertInPass(TickScheduledDevice entry)
        {
            int k = _passCount++;
            while (k > 0 && k - 1 > _passIndex && _pass[k - 1]!.Position > entry.Position)
            {
                _pass[k] = _pass[k - 1];
                k--;
            }
            _pass[k] = entry;
            entry.Queue = TickScheduledDevice.InPass;
        }

        // The groups due now, moved on to their next time. The first one is given back to be walked
        // through; the members of another (rare: two clocks that meet) go in the pass list.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private TickScheduledDevice[] TakeDueGroups(long now)
        {
            TickScheduledDevice[]? first = null;
            for (int i = 0; i < _groups.Length; i++)
            {
                ClockGroup group = _groups[i];
                if (group.NextTick > now) continue;
                group.BeginPass(now);
                if (first == null)
                {
                    first = group.Members;
                    continue;
                }
                for (int j = 0; j < group.Members.Length; j++) InsertInPass(group.Members[j]);
            }
            _groupsFiring = first != null;
            _groupsFiringTick = now;
            return first ?? Array.Empty<TickScheduledDevice>();
        }

        // Every member has its own due time again. To be called before anything reads or changes the
        // due time or interval of single devices; the groups are made again with the queues.
        private void DissolveGroups()
        {
            _othersDue = 0;
            if (_groups.Length == 0) return;
            // Said first: the caller may be cut short by a device that throws, and the members are in no
            // queue until the next pass has made the groups again.
            _regroup = true;
            for (int i = 0; i < _groups.Length; i++) _groups[i].Dissolve(_groupsFiring && _groups[i].FiredOn == _groupsFiringTick, _passPosition);
            _groups = Array.Empty<ClockGroup>();
        }

        // Puts the devices that never sleep and share a clock in groups, the fastest clocks first when
        // there are more than MaximumGroups. A device alone on its clock stays in the queues.
        private void MakeGroups(List<TickScheduledDevice> devices)
        {
            List<ClockGroup>? groups = null;
            List<TickScheduledDevice> members = new List<TickScheduledDevice>();
            while (groups == null || groups.Count < MaximumGroups)
            {
                TickScheduledDevice? fastest = null;
                for (int i = 0; i < devices.Count; i++)
                {
                    TickScheduledDevice device = devices[i];
                    if (device.Wakeable != null || device.Group != null) continue;
                    if (fastest != null && device.ExactInterval >= fastest.ExactInterval) continue;
                    for (int j = i + 1; j < devices.Count; j++)
                    {
                        if (devices[j].Wakeable != null || devices[j].Group != null || !devices[j].SameClock(device)) continue;
                        fastest = device;
                        break;
                    }
                }
                if (fastest == null) break;

                members.Clear();
                for (int i = 0; i < devices.Count; i++)
                {
                    if (devices[i].Wakeable == null && devices[i].Group == null && devices[i].SameClock(fastest)) members.Add(devices[i]);
                }
                groups ??= new List<ClockGroup>();
                groups.Add(new ClockGroup(members.ToArray()));
            }
            if (groups != null) _groups = groups.ToArray();
        }

        // Every device into its group or into the heap again, from the list.
        private void RebuildQueues()
        {
            DissolveGroups();
            _queuesStale = false;
            _regroup = false;
            for (int i = 0; i < _heapCount; i++) _heap[i] = null;
            for (int i = 0; i < _nextListCount; i++) _nextList[i] = null;
            _heapCount = 0;
            _nextListCount = 0;
            if (_scheduledDevices == null) return;
            EnsureQueueCapacity(_scheduledDevices.Count);
            MakeGroups(_scheduledDevices);
            for (int i = 0; i < _scheduledDevices.Count; i++)
            {
                if (_scheduledDevices[i].Group == null) PushHeap(_scheduledDevices[i]);
            }
        }

        // The soonest next tick of the devices in the queues and in every group but the first.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private long SoonestOutsideFirstGroup()
        {
            long soonest = _heapCount > 0 ? _heap[0]!.NextTick : long.MaxValue;
            if (_nextListCount > 0 && _nextListTick < soonest) soonest = _nextListTick;
            for (int i = 1; i < _groups.Length; i++)
            {
                if (_groups[i].NextTick < soonest) soonest = _groups[i].NextTick;
            }
            return soonest;
        }

        // Room in every queue for this many devices (and one more joining a pass).
        private void EnsureQueueCapacity(int devices)
        {
            int needed = devices + 1;
            if (_heap.Length >= needed) return;
            int size = _heap.Length;
            while (size < needed) size *= 2;
            Array.Resize(ref _heap, size);
            Array.Resize(ref _nextList, size);
            Array.Resize(ref _pass, size);
        }

        // Whether a comes before b in the heap: sooner next tick, then earlier in the list.
        private static bool Before(TickScheduledDevice a, TickScheduledDevice b)
        {
            long x = a.NextTick;
            long y = b.NextTick;
            return x < y || (x == y && a.Position < b.Position);
        }

        private void PushHeap(TickScheduledDevice entry)
        {
            entry.Queue = TickScheduledDevice.InHeap;
            SiftUp(entry, _heapCount++);
        }

        private TickScheduledDevice PopHeap()
        {
            TickScheduledDevice top = _heap[0]!;
            int last = --_heapCount;
            TickScheduledDevice moved = _heap[last]!;
            _heap[last] = null;
            if (last > 0) SiftDown(moved, 0);
            top.HeapIndex = -1;
            return top;
        }

        private void RemoveFromHeap(TickScheduledDevice entry)
        {
            int i = entry.HeapIndex;
            int last = --_heapCount;
            TickScheduledDevice moved = _heap[last]!;
            _heap[last] = null;
            if (i < last)
            {
                if (i > 0 && Before(moved, _heap[(i - 1) >> 1]!)) SiftUp(moved, i);
                else SiftDown(moved, i);
            }
            entry.HeapIndex = -1;
        }

        private void UpdateInHeap(TickScheduledDevice entry)
        {
            int i = entry.HeapIndex;
            if (i > 0 && Before(entry, _heap[(i - 1) >> 1]!)) SiftUp(entry, i);
            else SiftDown(entry, i);
        }

        private void SiftUp(TickScheduledDevice entry, int i)
        {
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                TickScheduledDevice p = _heap[parent]!;
                if (!Before(entry, p)) break;
                _heap[i] = p;
                p.HeapIndex = i;
                i = parent;
            }
            _heap[i] = entry;
            entry.HeapIndex = i;
        }

        private void SiftDown(TickScheduledDevice entry, int i)
        {
            int count = _heapCount;
            while (true)
            {
                int child = (2 * i) + 1;
                if (child >= count) break;
                TickScheduledDevice c = _heap[child]!;
                int right = child + 1;
                if (right < count && Before(_heap[right]!, c))
                {
                    child = right;
                    c = _heap[right]!;
                }
                if (!Before(c, entry)) break;
                _heap[i] = c;
                c.HeapIndex = i;
                i = child;
            }
            _heap[i] = entry;
            entry.HeapIndex = i;
        }

        private void RemoveFromNextList(TickScheduledDevice entry)
        {
            int i = 0;
            while (i < _nextListCount && !ReferenceEquals(_nextList[i], entry)) i++;
            if (i == _nextListCount) return;
            for (int j = i + 1; j < _nextListCount; j++) _nextList[j - 1] = _nextList[j];
            _nextList[--_nextListCount] = null;
        }

        // Hand a sleeping device its wake and the rate it is clocked at: its registered rate,
        // or the scheduler tick when it asked for more than one clock per tick.
        private void AttachWake(TickScheduledDevice entry)
        {
            if (entry.Wakeable == null) return;
            entry.Wakeable.AttachWake(entry.Wake, CpuClockSpeed / entry.ExactInterval);
            entry.Wakeable.AttachHostWake(entry.HostWake);
        }

        /// <summary>
        /// A device's host wake, from any thread: the device is noted for the machine thread and
        /// the bell rung. Nothing of the scheduler is touched here.
        /// </summary>
        /// <param name="entry">The device's entry.</param>
        internal void QueueHostWake(TickScheduledDevice entry)
        {
            _hostWakes.Enqueue(entry);
            System.Threading.Interlocked.Increment(ref _hostWakesQueued);
            Bell.Ring();
        }

        /// <summary>
        /// Wake, on the machine thread, every device a host thread woke since the last call: each
        /// is handed the clocks it slept through and clocked again on its next clock, as a wake
        /// from the CPU would. <see cref="ProcessTick"/> and <see cref="ProcessTicks"/> call it
        /// first, so the work is taken at the tick the machine thread sees it on.
        /// </summary>
        public void TakeHostWakes()
        {
            while (_hostWakes.TryDequeue(out TickScheduledDevice? entry))
            {
                System.Threading.Interlocked.Decrement(ref _hostWakesQueued);
                entry.TakeHostWake();
            }
        }

        /// <summary>
        /// Advance the scheduler by <paramref name="cpuCycles"/> CPU clock cycles in a single
        /// call — the batch form of <see cref="ProcessTick"/>. Rather than loop cycle by
        /// cycle, it jumps straight to the next tick at which a device is due, so a long run
        /// of idle cycles costs O(device firings), not O(cycles). The machine's Run loop calls
        /// this once per instruction with the instruction's cycle count, keeping every device
        /// at the correct ratio to the CPU clock regardless of how many cycles an instruction
        /// takes.
        /// </summary>
        /// <remarks>
        /// Most instructions end before the next device is due. Then only the tick count moves, and that
        /// much is built into the caller; the rest is <see cref="FireUpTo"/>. With no devices, or when the
        /// queues must be looked at again, <see cref="NextDueTick"/> says what it always said: never due, or
        /// due at tick 0.
        /// </remarks>
        /// <param name="cpuCycles">CPU clock cycles consumed by the instruction (must be &gt;= 1; &lt;= 0 is ignored).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ProcessTicks(int cpuCycles)
        {
            if (cpuCycles <= 0) return;
            DebugProcessTickCallCount += cpuCycles;
            long target = _currentCpuTick + cpuCycles;
            if (target < _nextDueTick && System.Threading.Volatile.Read(ref _hostWakesQueued) == 0)
            {
                _currentCpuTick = target;
                return;
            }
            FireUpTo(target);
        }

        // The part of ProcessTicks for when a device is due before the target or on it, or a host thread
        // has woken one. On an Amiga that is nearly every call, so it asks nothing twice: that no
        // device is registered can only be found while _nextDueTick is 0 (the last one was taken off, or the
        // counts were reset) or with a host wake left over from a device taken off.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void FireUpTo(long target)
        {
            if (_nextDueTick == 0 || System.Threading.Volatile.Read(ref _hostWakesQueued) != 0)
            {
                // Nothing registered: still advance the logical clock.
                if (_scheduledDevices == null || _scheduledDevices.Count == 0)
                {
                    _currentCpuTick = target;
                    return;
                }
                if (System.Threading.Volatile.Read(ref _hostWakesQueued) != 0) TakeHostWakes();
            }

            do
            {
                if (_nextDueTick <= target)
                {
                    // Jump to the next device-due tick (never backwards) and fire. The time
                    // is recomputed exactly from the tick count, so there is no drift.
                    if (_nextDueTick > _currentCpuTick)
                        _currentCpuTick = _nextDueTick;
                    // Both advance _nextDueTick past _currentCpuTick.
                    if (_currentCpuTick < _othersDue) FireFirstGroup();
                    else FireDueDevices(null, 0);
                }
                else
                {
                    // No device due before the target — advance straight to it. The time is
                    // worked out when something asks for it.
                    _currentCpuTick = target;
                }
            }
            while (_currentCpuTick < target);
        }

        /// <summary>
        /// Reset all device scheduling counters (call on CPU reset)
        /// </summary>
        public void ResetScheduling()
        {
            DissolveGroups();
            _currentCpuTick = 0;
            _currentTime = EmuTime.Zero;
            _timeTick = 0;
            _timeRemainder = 0;
            _baseTick = 0;
            _baseNanoseconds = 0;
            _ticksSinceResync = 0;
            _queuesStale = true;
            _nextDueTick = 0;   // force a rescan on the next ProcessTick

            if (_scheduledDevices != null)
            {
                for (int i = 0; i < _scheduledDevices.Count; i++)
                {
                    _scheduledDevices[i].ResetSchedule();
                }
            }
            Logger.Log("[DEVICE SCHEDULER] Reset scheduling counters", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Update CPU clock speed (recalculates all device intervals if needed)
        /// </summary>
        /// <param name="newClockSpeed">New CPU clock speed in Hz</param>
        public void UpdateCpuClockSpeed(double newClockSpeed)
        {
            if (newClockSpeed <= 0)
                throw new ArgumentException("CPU clock speed must be positive", nameof(newClockSpeed));

            if (Math.Abs(CpuClockSpeed - newClockSpeed) < 0.1) return; // No significant change

            Logger.Log($"[DEVICE SCHEDULER] Updating CPU clock speed from {CpuClockSpeed:F0}Hz to {newClockSpeed:F0}Hz",
                      Logger.LogLevel.Device);

            // The time so far was counted at the old rate; the new rate counts on from here.
            // Recomputing it from tick 0 at the new rate would move it in one step.
            _baseNanoseconds = NanosecondsNow();
            _baseTick = _currentCpuTick;
            _timeRemainder = 0;

            CpuClockSpeed = newClockSpeed;
            _nanosecondsPerTick = EmuTime.NanosecondsPerTick(newClockSpeed);
            _clockMilliHz = ToMilliHz(newClockSpeed);

            // Recalculate intervals for frequency-based devices
            DissolveGroups();
            if (_scheduledDevices != null)
            {
                for (int i = 0; i < _scheduledDevices.Count; i++)
                {
                    TickScheduledDevice device = _scheduledDevices[i];

                    // A sleeping device's skipped clocks were counted with the old tick length:
                    // hand over the ones that passed, on the old grid, before the grid changes.
                    if (device.Wakeable != null) WakeEntry(device);

                    if (device.SourceFrequency > 0)
                    {
                        double newTickInterval = CpuClockSpeed / device.SourceFrequency;
                        int before = device.TickInterval;
                        device.SetInterval(newTickInterval);
                        if (device.TickInterval != before)
                        {
                            Logger.Log($"[DEVICE SCHEDULER] Updated {device.Name} interval from {before} to {newTickInterval:F4} ticks",
                                      Logger.LogLevel.Device);
                        }
                    }

                    // The device's clock rate is CPU clock / interval, so it changed either way.
                    AttachWake(device);
                    SetRunBehindClocks(device);
                }
                _queuesStale = true;
                _nextDueTick = 0;   // intervals changed — force a rescan
            }
        }

        /// <summary>
        /// Get debugging information about scheduled devices
        /// </summary>
        /// <returns>List of device scheduling info for debugging</returns>
        public List<string> GetScheduledDeviceInfo()
        {
            var info = new List<string>();
            if (_scheduledDevices == null || _scheduledDevices.Count == 0)
            {
                info.Add("No devices scheduled");
                return info;
            }

            info.Add($"Current CPU Tick: {_currentCpuTick:N0}");
            info.Add($"Current Time: {CurrentTime}");
            info.Add($"CPU Clock Speed: {CpuClockSpeed:F0}Hz ({_nanosecondsPerTick}ns/tick)");
            info.Add($"Video Standard: PAL (50Hz)");
            info.Add("");

            for (int i = 0; i < _scheduledDevices.Count; i++)
            {
                TickScheduledDevice device = _scheduledDevices[i];
                long next = device.Group?.NextTick ?? device.NextTick;
                long ticksUntilNext = next - _currentCpuTick;
                info.Add($"{device.Name}:");
                info.Add($"  Interval: {device.TickInterval:N0} ticks (~{device.SourceFrequency:F2}Hz)");
                info.Add($"  Next: {next:N0} (in {ticksUntilNext:N0} ticks)");
                info.Add("");
            }

            return info;
        }

        /// <summary>
        /// Gives the devices on the clock.
        /// </summary>
        /// <returns>
        /// A new list, in the order the devices were registered.
        /// </returns>
        public List<ISchedulableDevice> GetDevices()
        {
            List<ISchedulableDevice> devices = new List<ISchedulableDevice>(DeviceCount);
            for (int i = 0; i < DeviceCount; i++) devices.Add(_scheduledDevices![i].Device);
            return devices;
        }

        /// <summary>
        /// Get count of currently scheduled devices
        /// </summary>
        public int DeviceCount => _scheduledDevices?.Count ?? 0;

        /// <summary>
        /// Check if scheduler has any devices registered
        /// </summary>
        public bool HasDevices => _scheduledDevices != null && _scheduledDevices.Count > 0;

        /// <summary>
        /// Get current emulated time (nanosecond precision)
        /// </summary>
        public EmuTime CurrentTime => new EmuTime(NanosecondsNow());

        /// <summary>
        /// Get current CPU tick count
        /// </summary>
        public long CurrentTick => _currentCpuTick;

        /// <summary>
        /// Gets the CPU tick at which the next device is due: at the current tick or before it
        /// when the devices have to be looked at again (after a registration or a reset), and
        /// <see cref="long.MaxValue"/> when no device is due until one is woken. A machine whose
        /// CPU is idle may go straight there with <see cref="ProcessTicks"/>.
        /// </summary>
        public long NextDueTick => _nextDueTick;

        /// <summary>
        /// Gets or sets how far, in nanoseconds of machine time, a device with a processor of its
        /// own (<see cref="IRunBehindDevice"/>) may run behind the machine before it must be brought
        /// up to date. 0, the default, is exact: every device is clocked as it asks.
        /// </summary>
        /// <remarks>
        /// <para>Each device gets the smaller of this and its own
        /// <see cref="IRunBehindDevice.MaximumRunBehindNanoseconds"/>, counted in whole clocks of
        /// the device and rounded down. When such a device answers
        /// <see cref="IWakeableDevice.ClocksUntilWork"/> with fewer clocks than that and
        /// <see cref="IRunBehindDevice.CanRunBehindNow"/> is true, it sleeps for that many clocks
        /// instead, exactly as if it had answered so.</para>
        /// <para><b>What stays exact.</b> The device's own timing: the call that ends the sleep stands
        /// for every clock skipped, so the device runs each of its own cycles on its own grid up to
        /// the machine time of the call, and counts none twice or not at all. Anything the host
        /// does to the device wakes it first (its <see cref="DeviceWake"/>), so the host never sees
        /// an old state, and a wake hands over exactly the clocks that passed. Steps the device
        /// counts in scheduler clocks keep their length (it says so with
        /// <see cref="IRunBehindDevice.CanRunBehindNow"/>). The other devices and their order are not
        /// changed.</para>
        /// <para><b>What can be seen differently.</b> What the device starts by itself: a request to
        /// the host (a channel request, an interruption), and the moment the host side sees a
        /// cycle steal or a line event happen, may come up to this time later than the machine time
        /// the device did it at. A program in the host machine that measures how soon such an
        /// event follows its cause can measure up to this much more. The host machine's own
        /// instructions and timers are not changed.</para>
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">A negative time.</exception>
        public long RunBehindNanoseconds
        {
            get => _runBehindNanoseconds;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), "The run-behind time cannot be negative.");
                _runBehindNanoseconds = value;
                if (_scheduledDevices == null) return;
                for (int i = 0; i < _scheduledDevices.Count; i++) SetRunBehindClocks(_scheduledDevices[i]);
            }
        }

        // The entry's run-behind clocks: the machine's time, no more than the device allows, in
        // whole clocks of the device (rounded down, so never later than the time).
        private void SetRunBehindClocks(TickScheduledDevice entry)
        {
            IRunBehindDevice? device = entry.RunBehind;
            long nanoseconds = device == null ? 0 : Math.Min(_runBehindNanoseconds, device.MaximumRunBehindNanoseconds);
            if (nanoseconds <= 0)
            {
                entry.RunBehindClocks = 0;
                return;
            }
            double clockHz = CpuClockSpeed / entry.ExactInterval;
            entry.RunBehindClocks = (long)Math.Floor(nanoseconds * clockHz / 1e9);
        }

        /// <summary>
        /// Convert CPU ticks to EmuTime at current CPU frequency
        /// </summary>
        /// <param name="ticks">Number of CPU ticks</param>
        /// <returns>Equivalent EmuTime</returns>
        public EmuTime TicksToTime(int ticks)
        {
            return new EmuTime((long)((Int128)ticks * NanosecondsPerSecondMilli / _clockMilliHz));
        }

        /// <summary>
        /// Convert EmuTime to CPU ticks at current CPU frequency
        /// </summary>
        /// <param name="time">EmuTime to convert</param>
        /// <returns>Equivalent number of CPU ticks</returns>
        public int TimeToTicks(EmuTime time)
        {
            return (int)((Int128)time.Nanoseconds * _clockMilliHz / NanosecondsPerSecondMilli);
        }

        /// <summary>
        /// Resync time counters to bound accumulated drift.
        /// Called periodically (every ~1M ticks) or manually.
        /// Recalculates time from tick count to eliminate accumulated error.
        /// </summary>
        public void ResyncTime()
        {
            // Time is worked out exactly from the tick count, so there is no drift to remove;
            // this only brings the kept time up to the current tick.
            NanosecondsNow();
            _ticksSinceResync = 0;

            // No log line here: this runs every million ticks (several times a second, hundreds
            // of times on a fast machine), and a line per resync drowned the Trace log.
        }

        /// <summary>
        /// Nanoseconds per CPU tick, rounded down. For display only: a clock whose period is
        /// not a whole nanosecond makes it short, so count time with
        /// <see cref="NanosecondsAtTick"/>.
        /// </summary>
        public long NanosecondsPerTick => _nanosecondsPerTick;

        /// <summary>
        /// The emulated time at a CPU tick, in whole nanoseconds rounded down.
        /// </summary>
        /// <remarks>
        /// The same time the scheduler hands devices when it reaches that tick. A tick ahead of
        /// the current one gives the time it will be then at the current clock rate.
        /// </remarks>
        /// <param name="tick">
        /// A CPU tick at or after the last reset or clock-speed change.
        /// </param>
        /// <returns>
        /// Nanoseconds of emulated time.
        /// </returns>
        public long NanosecondsAtTick(long tick)
        {
            Int128 elapsed = (Int128)(tick - _baseTick) * NanosecondsPerSecondMilli / _clockMilliHz;
            return _baseNanoseconds + (long)elapsed;
        }

        /// <summary>
        /// Brings the kept time up to the current tick and returns it.
        /// </summary>
        /// <remarks>
        /// Moves on from the last tick worked out, one 64-bit division for the usual short
        /// step; a step too long for 64 bits is done in 128.
        /// </remarks>
        /// <returns>
        /// Nanoseconds of emulated time at the current tick.
        /// </returns>
        private long NanosecondsNow()
        {
            long ticks = _currentCpuTick - _timeTick;
            if (ticks == 0)
            {
                return _currentTime.Nanoseconds;
            }
            long whole;
            if (ticks > 0 && ticks < 9_000_000)
            {
                long numerator = _timeRemainder + ticks * NanosecondsPerSecondMilli;
                whole = numerator / _clockMilliHz;
                _timeRemainder = numerator - whole * _clockMilliHz;
            }
            else
            {
                Int128 numerator = (Int128)_timeRemainder + (Int128)ticks * NanosecondsPerSecondMilli;
                Int128 q = numerator / _clockMilliHz;
                whole = (long)q;
                _timeRemainder = (long)(numerator - q * _clockMilliHz);
            }
            _currentTime = new EmuTime(_currentTime.Nanoseconds + whole);
            _timeTick = _currentCpuTick;
            return _currentTime.Nanoseconds;
        }

        /// <summary>
        /// A clock rate in thousandths of a hertz.
        /// </summary>
        /// <param name="hz">
        /// The rate in hertz.
        /// </param>
        /// <returns>
        /// The rate in millihertz, at least 1.
        /// </returns>
        private static long ToMilliHz(double hz)
        {
            long milli = (long)Math.Round(hz * 1000.0);
            return milli < 1 ? 1 : milli;
        }
    }
}
