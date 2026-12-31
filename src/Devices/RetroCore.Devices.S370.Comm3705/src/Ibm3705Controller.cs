//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;
using RetroCore.SystemBus;
using RetroCore.CPU.IBM3705;
using RetroCore.Devices.S370.CommLines;
using SystemBusType = RetroCore.SystemBus.SystemBus;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>The controller cannot go on, in plain words.</summary>
    /// <param name="message">What and why.</param>
    public delegate void Ibm3705Problem(string message);

    /// <summary>
    /// A 3705: its storage, processor, panel and type 2 channel adapter, and
    /// with lines its type 2 scanner, run on the machine thread in machine time (GC30-3004-6).
    /// </summary>
    /// <remarks>
    /// <para>The processor runs at its own cycle time (<see cref="Ibm3705ModelProfile.CycleNanoseconds"/>);
    /// each call of <see cref="Clock"/> brings it up to the machine's time. While it waits (no level
    /// active) the controller sleeps until its interval timer; stopped, it sleeps until woken.</para>
    /// <para>Without a read-only storage image the load stops in phase 2 with the Load light on,
    /// the adapter is off the interface, and <see cref="LastProblem"/> says so.</para>
    /// <para>It may run behind the host machine by up to <see cref="MaximumRunBehindNanoseconds"/>
    /// when the machine's coprocessor-run-behind setting allows it (<see cref="IRunBehindDevice"/>):
    /// its processor still runs every cycle at its own cycle time, but what it starts by itself
    /// (a level 1 or 3 request through the adapter to the channel, attention or status to the host,
    /// the moment a cycle steal moves data, a line event) may reach the host up to that time late.
    /// Every call from the channel side brings it up to date first.</para>
    /// </remarks>
    public sealed class Ibm3705Controller : IRunBehindDevice, IChipHost
    {
        /// <summary>The processor's cycle.</summary>
        private readonly int _cycleNanoseconds;

        /// <summary>Wakes the controller in the scheduler.</summary>
        private DeviceWake? _wake;

        /// <summary>The scheduler clock.</summary>
        private double _clockHz;

        /// <summary>Machine time the processor has reached.</summary>
        private long _time;

        /// <summary>Machine time of the last call.</summary>
        private long _now;

        /// <summary>When the adapter takes its next cycle steal.</summary>
        private long _nextService;

        /// <summary>What to add to machine time for the line time, which never goes back.</summary>
        private long _lineOffset;

        /// <summary>The channel adapter's level 1 requests, Input X'76'.</summary>
        private ushort _adapterRequests76;

        /// <summary>The channel adapter's level 3 requests, Input X'77'.</summary>
        private ushort _adapterRequests77;

        /// <summary>
        /// Nanoseconds for a halfword through the channel: 276 KB a second, the fastest of the type 2
        /// adapter's rates (GC30-3004-6 page 10-1; a jumper also gives 166, 92 and 49, SY27-0107-6
        /// page 9-000). A chosen value.
        /// </summary>
        private const long HalfwordNanoseconds = 7246;

        /// <summary>
        /// The most the controller may run behind the host machine: 32 microseconds. The type 2
        /// channel adapter's interface with the channel is interlocked (GA22-6974-4 page 8: every
        /// step waits for the other side's answer), and a control unit may take up to 32
        /// microseconds in its part of a signal sequence (GA22-6974-4 page 28), so the channel
        /// already allows a control unit that long to answer.
        /// </summary>
        public const long RunBehindLimitNanoseconds = 32_000;

        /// <summary>Make and power on a controller.</summary>
        /// <param name="model">The model. A 3704 has only the type 1 adapter (GC30-3004-6 chapter 1).</param>
        /// <param name="storageSize">Storage in bytes.</param>
        /// <param name="readOnlyStorage">The read-only storage image, <see cref="Ibm3705Cpu.BootstrapSize"/> bytes, or empty.</param>
        /// <param name="lines">The communication lines, which give it a type 2 scanner; or null for none.</param>
        /// <exception cref="ArgumentException">A model without this adapter, a storage size IBM did not make, or an image of another size.</exception>
        public Ibm3705Controller(Ibm3705Model model, uint storageSize, ReadOnlySpan<byte> readOnlyStorage, CommLineFile? lines = null)
        {
            if (model == Ibm3705Model.Ibm3704) throw new ArgumentException("A 3704 has no type 2 channel adapter.", nameof(model));
            Ibm3705ModelProfile profile = Ibm3705ModelProfile.Create(model, storageSize);
            Storage = new byte[storageSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, storageSize - 1, Storage, "3705 storage").Build();
            Cpu = new Ibm3705Cpu(bus, model, storageSize);
            if (!readOnlyStorage.IsEmpty) Cpu.InstallBootstrap(readOnlyStorage);
            _cycleNanoseconds = profile.CycleNanoseconds;
            Adapter = new Type2ChannelAdapter(this, Cpu);
            if (lines == null)
            {
                Cpu.Adapters = Adapter;
            }
            else
            {
                Scanner = new Type2Scanner(this, Cpu, model, lines);
                Cpu.Adapters = new AdapterRouter(Adapter, Scanner);
            }

            BeginIpl();
        }

        /// <summary>Raised when the controller cannot go on.</summary>
        public event Ibm3705Problem? Problem;

        /// <summary>Gets the storage.</summary>
        public byte[] Storage { get; }

        /// <summary>Gets the processor.</summary>
        public Ibm3705Cpu Cpu { get; }

        /// <summary>Gets the channel adapter.</summary>
        public Type2ChannelAdapter Adapter { get; }

        /// <summary>Gets the scanner, or null without lines.</summary>
        public Type2Scanner? Scanner { get; }

        /// <summary>
        /// The chips the tools list for the controller: the channel adapter, and the scanner when there are lines.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => Scanner != null ? new object[] { Adapter, Scanner } : new object[] { Adapter };

        /// <summary>Gets the last problem since the last load began, or an empty text.</summary>
        public string LastProblem { get; private set; } = string.Empty;

        /// <summary>Gets a value indicating whether the LOAD light is on.</summary>
        public bool LoadLight => Cpu.Registers.State.Load;

        /// <summary>Gets a value indicating whether the TEST light is on.</summary>
        public bool TestLight => Cpu.Registers.State.TestMode;

        /// <summary>Gets a value indicating whether the processor has a hard stop.</summary>
        public bool HardStopLight => Cpu.StopMode != StopMode.NONE;

        /// <summary>Gets a value indicating whether the processor waits: no program level active.</summary>
        public bool WaitLight => Cpu.StopMode == StopMode.NONE && Cpu.IplPhase != 2 && Cpu.Registers.State.Level == 0;

        /// <summary>Gets the time of the lines: machine time that goes on over a reset of the machine.</summary>
        internal long LineTime => _time + _lineOffset;

        /// <summary>The LOAD button: start an IPL.</summary>
        public void PressLoad()
        {
            CatchUp();
            Adapter.LoadPressed();
            BeginIpl();
        }

        /// <summary>The INTERRUPT button: a panel level 3 request.</summary>
        public void PressInterrupt()
        {
            CatchUp();
            Cpu.PressInterrupt();
        }

        /// <inheritdoc/>
        public long MaximumRunBehindNanoseconds => RunBehindLimitNanoseconds;

        /// <inheritdoc/>
        /// <remarks>
        /// Not while the adapter has work counted in scheduler clocks (an ending waiting for the
        /// channel, the ticks after a device end a chain waited for, going offline): those steps
        /// keep their exact length.
        /// </remarks>
        public bool CanRunBehindNow => !Adapter.HasTickWork;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            if (Adapter.HasTickWork) return 0;
            if (Cpu.StopMode != StopMode.NONE) return IWakeableDevice.NoWorkUntilWoken;
            long due = _time + (Cpu.IdleCycles * _cycleNanoseconds);
            if (Adapter.NeedsService && _nextService < due) due = _nextService;
            if (Scanner != null && Scanner.NextEvent - _lineOffset < due) due = Scanner.NextEvent - _lineOffset;
            return WakeClocks.Until(_now, due, _clockHz);
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            long now = tick.EmulatedNanoseconds;
            if (now < _now)
            {
                // The machine was reset and its time began again.
                _nextService -= _time - now;
                _lineOffset += _time - now;
                _time = now;
            }

            _now = now;
            if (Cpu.StopMode == StopMode.NONE)
            {
                try
                {
                    Run(now);
                }
                catch (NotSupportedException ex)
                {
                    // Something of the 3705 that is not built, or that the manuals leave open: the
                    // 3705 stops and says so; the host machine goes on.
                    Report(ex.Message);
                }
            }

            if (Cpu.StopMode != StopMode.NONE)
            {
                _time = now;
                if (LastProblem.Length == 0) Report(Cpu.LastStopReason ?? "IBM 3705: hard stop");
                Adapter.HardStop();
            }

            Adapter.EndOfTick();
        }

        /// <summary>Bring the controller up to now: waking a sleeping device clocks it first.</summary>
        internal void CatchUp() => _wake?.Invoke();

        /// <summary>The adapter's first cycle steal of a transfer.</summary>
        internal void StartService() => _nextService = _time;

        /// <summary>The channel adapter's requests changed.</summary>
        /// <param name="levelOne76">Its part of Input X'76'.</param>
        /// <param name="levelThree77">Its part of Input X'77'.</param>
        internal void SetAdapterRequests(ushort levelOne76, ushort levelThree77)
        {
            _adapterRequests76 = levelOne76;
            _adapterRequests77 = levelThree77;
            ShowRequests();
        }

        /// <summary>Give the processor the requests of the adapter and the scanner.</summary>
        internal void ShowRequests()
            => Cpu.SetAdapterRequests(_adapterRequests76, Scanner == null ? _adapterRequests77 : (ushort)(_adapterRequests77 | Scanner.Requests77));

        /// <summary>Start an IPL; without read-only storage it stops and reports.</summary>
        internal void BeginIpl()
        {
            LastProblem = string.Empty;
            try
            {
                Cpu.BeginIpl();
            }
            catch (NotSupportedException ex)
            {
                Report(ex.Message);
                Adapter.HardStop();
            }
        }

        /// <summary>Run the processor and the adapter's cycle steals up to a time.</summary>
        private void Run(long until)
        {
            while (_time < until && Cpu.StopMode == StopMode.NONE)
            {
                if (Scanner != null && Scanner.NextEvent <= LineTime)
                {
                    Scanner.Advance(LineTime);

                    // The time below steps to the scanner's next event; one still due here would
                    // be a step of nothing, forever. A scanner that does not do its work is a fault
                    // of this program: the 3705 stops and says so instead of hanging the machine.
                    if (Scanner.NextEvent <= LineTime)
                    {
                        const string Stuck = "IBM 3705: the type 2 scanner did not do the work that was due; the controller stops instead of standing still.";
                        Cpu.EnterStopMode(StopMode.CRASHED, Stuck);
                        Report(Stuck);
                        return;
                    }
                }

                bool service = Adapter.NeedsService;
                if (service && _nextService <= _time)
                {
                    _time += (long)Adapter.Service() * _cycleNanoseconds;
                    _nextService = Math.Max(_nextService + HalfwordNanoseconds, _time);
                    continue;
                }

                long idle = Cpu.IdleCycles;
                if (idle == 0)
                {
                    _time += (long)Cpu.ExecuteOne() * _cycleNanoseconds;
                    continue;
                }

                long limit = service && _nextService < until ? _nextService : until;
                if (Scanner != null && Scanner.NextEvent - _lineOffset < limit) limit = Scanner.NextEvent - _lineOffset;
                long cycles = Math.Min(idle, ((limit - _time) + _cycleNanoseconds - 1) / _cycleNanoseconds);
                Cpu.SkipIdleCycles(cycles);
                _time += cycles * _cycleNanoseconds;
            }
        }

        /// <summary>Keep and raise a problem.</summary>
        private void Report(string message)
        {
            LastProblem = message;
            Problem?.Invoke(message);
        }
    }
}
