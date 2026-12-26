//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// Reads the machine time in nanoseconds.
    /// </summary>
    /// <returns>
    /// The current machine time, nanoseconds.
    /// </returns>
    public delegate long S370UnitRecordClock();

    /// <summary>
    /// Tells a listener that a unit-record device has set status on its own (device end at the
    /// end of a mechanical cycle, device end on becoming ready).
    /// </summary>
    /// <param name="device">
    /// The device.
    /// </param>
    /// <param name="status">
    /// The status the device now holds for the program.
    /// </param>
    public delegate void S370UnitRecordStatusRaised(S370UnitRecordDevice device, S370UnitStatus status);

    /// <summary>
    /// What the 2540, 1403 and 3211 have in common on the channel: channel end when the data
    /// transfer is over, device end later when the mechanical cycle (card feed, punching,
    /// printing and carriage motion) ends, and device end when the unit becomes ready.
    /// </summary>
    /// <remarks>
    /// <para>GA24-3312-9 (2821) page 22 "Bit 5 - Device-End": "either the reader or the punch has
    /// either completed the previous command or has just been placed in ready state"; page 34
    /// for the 1403: "At the mechanical end of the print cycle ... the control unit sends the
    /// status information of the printer along with device-end to the channel". GA24-3543-0
    /// (3211) page 17 says the same.</para>
    /// <para>A device ends an operation in one of two ways:</para>
    ///  - channel end and device end together, from <see cref="IS370Device.Execute"/> (no
    ///    mechanical motion, a sense or a read without feed).
    ///  - channel end now and device end at a later machine time, by calling
    ///    <see cref="ScheduleDeviceEnd"/>; the device stays <see cref="Busy"/> and
    ///    <see cref="Clock"/> presents the device end when the time has come.
    /// <para>The machine must clock this device on its scheduler (it is an
    /// <see cref="ISchedulableDevice"/>) or a scheduled device end never comes.</para>
    /// </remarks>
    public abstract partial class S370UnitRecordDevice : IS370Device, IS370SignalingDevice, IS370ResettableDevice, IS370ChainAwareDevice, IS370OperationalDevice,
        IS370StatusSelectingDevice, IS370MultiPathDevice, IWakeableDevice
    {
        private readonly S370UnitRecordClock _clock;

        // Per channel interface (0 = A, 1 = B through a 2821 two-channel switch; the channel
        // paths of IS370MultiPathDevice): the channel's signals, the status held for it, and
        // whether a channel program runs there.
        private readonly IS370DeviceSignals?[] _signals = new IS370DeviceSignals?[2];
        private readonly S370UnitStatus[] _pending = new S370UnitStatus[2];
        private readonly bool[] _chainOpen = new bool[2];

        // The interface the running or last command came on: its device end goes there.
        private int _opIface;

        // A not-ready-to-ready device end held for both interfaces; taking it on one clears the
        // other (GA24-3312-9 page 69).
        private bool _readyDeviceEndShared;

        // The 2821 two-channel switch this device is on, or null.
        private S3702821Switch? _switch;

        // The scheduler's wake and this device's scheduler clock (null and 0 until registered).
        private DeviceWake? _wake;
        private double _clockHz;

        // The scheduler's host wake: any thread, after it queued work for the device (null until registered).
        private DeviceWake? _hostWake;


        // True from the command's acceptance until its device end has been raised.
        private bool _operationRunning;

        // Machine time at which the running operation's device end is due.
        private long _deviceEndAt;

        // Status that goes with that device end (device end plus unit check, unit exception).
        private S370UnitStatus _deviceEndStatus;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370UnitRecordDevice"/> class.
        /// </summary>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="clock"/> is null.
        /// </exception>
        protected S370UnitRecordDevice(S370UnitRecordClock clock)
        {
            ArgumentNullException.ThrowIfNull(clock);
            _clock = clock;
        }

        /// <summary>
        /// Raised when the device sets status on its own, before the channel is told.
        /// </summary>
        public event S370UnitRecordStatusRaised? StatusRaised;

        /// <inheritdoc/>
        public abstract ushort DeviceType { get; }

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _pending[0];

        /// <inheritdoc/>
        /// <remarks>
        /// True while a mechanical cycle runs between channel end and device end (GA24-3312-9
        /// page 22 "Bit 3 - Busy": "An operation is being executed from the time that status (at
        /// initial selection) is accepted until device-end is accepted").
        /// </remarks>
        public bool Busy => BusyOn(0);

        /// <summary>
        /// Gets the number of channel paths: 2 on a 2821 two-channel switch (GA24-3312-9 pages
        /// 65-70), else 1. The machine attaches path 1 at the device's address on the second
        /// channel with <see cref="S370ChannelSubsystem.Attach(ushort, IS370MultiPathDevice, int)"/>.
        /// </summary>
        public int PathCount => _switch == null ? 1 : 2;

        /// <inheritdoc/>
        /// <remarks>False while a 2821 two-channel switch is partitioned from channel A (GA24-3312-9 page 66).</remarks>
        public bool Operational => OperationalOn(0);

        /// <summary>
        /// Gets the interface (0 = A, 1 = B) a 2821 two-channel switch has this device reserved
        /// to by a special sense command, or -1 (GA24-3312-9 page 67).
        /// </summary>
        public int ReservedTo { get; internal set; } = -1;

        /// <summary>Gets a value indicating whether a mechanical cycle runs (from either interface).</summary>
        internal bool OperationRunning => _operationRunning;

        /// <summary>Gets the interface the running or last command came on.</summary>
        internal int OperationInterface => _opIface;

        /// <summary>Gets or sets the 2821 two-channel switch the device is on.</summary>
        internal S3702821Switch? Switch
        {
            get => _switch;
            set => _switch = value;
        }

        /// <summary>
        /// Gets the machine time at which the running operation's device end is due, or 0 when
        /// none runs.
        /// </summary>
        public long DeviceEndDueAt => _operationRunning ? _deviceEndAt : 0;

        /// <summary>
        /// Gets the current machine time, nanoseconds.
        /// </summary>
        protected long Now => _clock();

        /// <summary>
        /// Gets the status bits a system reset leaves pending; the rest are dropped. None by
        /// default (GA22-7000-4 page 195, "Status information in the device and control unit is
        /// reset"); a device whose manual keeps a bit says so by overriding this.
        /// </summary>
        protected virtual S370UnitStatus StatusKeptOnSystemReset => S370UnitStatus.None;

        /// <summary>
        /// Gets a value indicating whether a 2821 two-channel switch stays connected to the channel
        /// this device works for, beyond the rules of <see cref="S3702821Switch"/> itself. Only the
        /// 2540 reader's compatibility read does that.
        /// </summary>
        internal virtual bool HoldsConnection => false;

        /// <inheritdoc/>
        public void ClearPendingStatus() => ClearPendingOn(0);

        /// <summary>The channel program on interface A ended.</summary>
        public void ChainEnded() => ChainEndedOn(0);

        /// <summary>
        /// The channel signals system reset (I/O system reset, GA22-7000-4 page 195): the pending
        /// status is dropped except the bits <see cref="StatusKeptOnSystemReset"/> names. A
        /// mechanical cycle that is running goes on to its normal stopping point and its device
        /// end.
        /// </summary>
        /// <remarks>
        /// The 3505 and 3525 manual says so (GA21-9124-5 page 86, quoted at those devices). The
        /// 2821 manual calls the result of a system reset in mechanical motion "unpredictable"
        /// (GA24-3312-9 page 9) and the 3211 manual does not speak of motion (GA24-3543-0 page 17).
        /// CHOSEN for both: the rule the 2821 manual prints for its other reset (pages 10-11,
        /// malfunction reset): "all sense and status information except busy are reset. When the
        /// device has arrived at a normal stopping point, device-end is turned on".
        /// </remarks>
        public void SystemReset() => SystemResetOn(0);

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals) => ConnectOn(0, signals);

        /// <inheritdoc/>
        public S370UnitStatus Select(byte command) => LoggedSelectOn(0, command);

        /// <inheritdoc/>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds) => LoggedExecuteOn(0, command, data, out nanoseconds);

        /// <inheritdoc/>
        /// <remarks>Channel A's answer; see <see cref="IS370MultiPathDevice.SelectsWithPendingStatusOn"/>.</remarks>
        public bool SelectsWithPendingStatus(byte command) => ((IS370MultiPathDevice)this).SelectsWithPendingStatusOn(0, command);

        /// <inheritdoc/>
        S370UnitStatus IS370MultiPathDevice.PendingStatusOn(int path) => PendingOn(path);

        /// <inheritdoc/>
        bool IS370MultiPathDevice.BusyOn(int path) => BusyOn(path);

        /// <inheritdoc/>
        bool IS370MultiPathDevice.OperationalOn(int path) => OperationalOn(path);

        /// <inheritdoc/>
        void IS370MultiPathDevice.ClearPendingStatusOn(int path) => ClearPendingOn(path);

        /// <inheritdoc/>
        S370UnitStatus IS370MultiPathDevice.SelectOn(int path, byte command) => LoggedSelectOn(path, command);

        /// <inheritdoc/>
        S370UnitStatus IS370MultiPathDevice.ExecuteOn(int path, byte command, IS370DataPath data, out long nanoseconds) => LoggedExecuteOn(path, command, data, out nanoseconds);

        /// <inheritdoc/>
        void IS370MultiPathDevice.ConnectOn(int path, IS370DeviceSignals signals) => ConnectOn(path, signals);

        /// <inheritdoc/>
        void IS370MultiPathDevice.ChainEndedOn(int path) => ChainEndedOn(path);

        /// <inheritdoc/>
        void IS370MultiPathDevice.SystemResetOn(int path) => SystemResetOn(path);

        /// <inheritdoc/>
        /// <remarks>
        /// True only for Figure 22 combination 2 (GA24-3312-9 page 68): a control unit end the
        /// 2821 started is out on this channel and not taken, and this device holds nothing else
        /// for it. The 2821 then answers the selection itself with status modifier, control unit
        /// end and busy, "and the channel must reissue a command" - at any unit address, the
        /// printer 1 address that holds the control unit end included. Otherwise the channel gives
        /// busy with the held status, as on the interface (page 22, Busy).
        /// </remarks>
        bool IS370MultiPathDevice.SelectsWithPendingStatusOn(int path, byte command) =>
            _switch != null && _switch.ControlUnitEndOutstanding(path) && _pending[path] == S370UnitStatus.ControlUnitEnd;

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing to do: the channel refuses with busy only while this device runs an operation
        /// for that same channel (busy "from the time that status (at initial selection) is
        /// accepted until device-end is accepted", GA24-3312-9 page 22), and that operation's
        /// device end goes to that channel anyway. Busy for the other channel is the 2821's own
        /// answer (Figure 22 combination 4), which owes its device end itself.
        /// </remarks>
        void IS370MultiPathDevice.SelectionRefusedOn(int path, S370UnitStatus answer)
        {
        }

        /// <summary>
        /// Scheduler tick: present the device end of the running operation when its time has come.
        /// </summary>
        /// <param name="tick">
        /// The tick (the time is read from the device's clock).
        /// </param>
        public void Clock(in SchedulerTick tick)
        {
            OnClock();
            if (_operationRunning && _clock() >= _deviceEndAt)
            {
                _operationRunning = false;
                S370UnitStatus status = _deviceEndStatus;
                _deviceEndStatus = S370UnitStatus.None;
                OnDeviceEnd();

                // GA24-3312-9 page 69: during command chaining the connection is held "from
                // device-end until the succeeding channel-end".
                _switch?.DeviceEndInChain(this, _opIface, _chainOpen[_opIface]);
                RaisePending(status);
            }

            _switch?.Tick();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// Ticks with nothing to do: until the running operation's device end, the 2821's next
        /// work, or the device's own (<see cref="NextOwnWork"/>).
        /// </summary>
        /// <returns>The clocks to skip.</returns>
        public long ClocksUntilWork()
        {
            long now = _clock();
            long due = NextOwnWork(now);
            if (_operationRunning && _deviceEndAt < due) due = _deviceEndAt;
            if (_switch != null)
            {
                long next = _switch.NextWork();
                if (next < due) due = next;
            }

            return WakeClocks.Until(now, due, _clockHz);
        }

        /// <inheritdoc/>
        public void AttachHostWake(DeviceWake hostWake)
        {
            _hostWake = hostWake;
        }

        /// <summary>The device has new work: clock it again from the next tick on.</summary>
        internal void WakeForWork() => _wake?.Invoke();

        /// <summary>
        /// A host thread queued work for the device (a deck from the host): the machine thread
        /// wakes the device at its next tick and <see cref="OnClock"/> takes the work. Any thread.
        /// </summary>
        protected void WakeFromHost() => _hostWake?.Invoke();

        /// <summary>Stacked status for one interface.</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>The status.</returns>
        internal S370UnitStatus PendingOn(int iface) => _pending[iface];

        /// <summary>
        /// Busy as the channel on <paramref name="iface"/> sees it before selection: a cycle runs
        /// for a command that interface started. A cycle for the other interface answers at
        /// selection instead (GA24-3312-9 Figure 22, combination 4).
        /// </summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True when busy.</returns>
        internal bool BusyOn(int iface) => _operationRunning && (_switch == null || _opIface == iface);

        /// <summary>Whether the device answers on one interface: not when its 2821 is partitioned from that channel (page 66).</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True when operational there.</returns>
        internal bool OperationalOn(int iface) => _switch == null || _switch.Operational(iface);

        /// <summary>
        /// Tell the channel on <paramref name="iface"/> again about status held for it (the 2821 is
        /// connected to that channel again after partitioning; the channel accepted nothing while
        /// it was not operational).
        /// </summary>
        /// <param name="iface">The interface.</param>
        internal void SignalHeldStatus(int iface)
        {
            if (_pending[iface] != S370UnitStatus.None) _signals[iface]?.StatusPending();
        }

        /// <summary>Keeps the channel's signals for one interface.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="signals">The signals.</param>
        internal void ConnectOn(int iface, IS370DeviceSignals signals)
        {
            ArgumentNullException.ThrowIfNull(signals);
            _signals[iface] = signals;
        }

        /// <summary>Initial selection from one interface.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command.</param>
        /// <returns>The initial status.</returns>
        internal S370UnitStatus SelectOn(int iface, byte command)
        {
            if (_switch == null) return SelectCommand(command);

            S370UnitStatus refused = _switch.RefuseSelection(this, iface, command);
            if (refused != S370UnitStatus.None) return refused;

            S370UnitStatus status;
            if (S3702821Switch.IsSpecialSense(command))
            {
                // Page 67: "Any of the special sense commands must be the first command of a
                // chain, if chaining is used ... it is rejected"; when accepted "a normal sense
                // operation also occurs".
                if (_chainOpen[iface])
                {
                    status = RejectCommand();
                }
                else
                {
                    status = SelectCommand(S3702821Switch.SenseCommand);
                    if (status == S370UnitStatus.None) _switch.ApplySpecialSense(this, iface, command);
                }
            }
            else
            {
                status = SelectCommand(command);
            }

            _opIface = iface;
            _switch.CommandSelected(this, iface, command, status, !_chainOpen[iface]);
            if ((status & S370UnitStatus.Busy) == 0) _chainOpen[iface] = true;
            return status;
        }

        /// <summary>Executes an accepted command for one interface.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command.</param>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The transfer time.</param>
        /// <returns>The ending status.</returns>
        internal S370UnitStatus ExecuteOn(int iface, byte command, IS370DataPath data, out long nanoseconds)
        {
            if (_switch == null) return ExecuteCommand(command, data, out nanoseconds);
            byte run = S3702821Switch.IsSpecialSense(command) ? S3702821Switch.SenseCommand : command;
            S370UnitStatus status = ExecuteCommand(run, data, out nanoseconds);
            _switch.CommandEnded(this, iface, status);
            return status;
        }

        /// <summary>The channel on one interface took or cleared the device's stacked status.</summary>
        /// <param name="iface">The interface.</param>
        internal void ClearPendingOn(int iface)
        {
            S370UnitStatus taken = _pending[iface];
            _pending[iface] = S370UnitStatus.None;
            if (_readyDeviceEndShared && (taken & S370UnitStatus.DeviceEnd) != 0)
            {
                // GA24-3312-9 page 69: "As soon as this device-end is accepted by either channel,
                // the status to both channels is cleared at the 2821."
                _readyDeviceEndShared = false;
                _pending[1 - iface] &= ~S370UnitStatus.DeviceEnd;
            }

            _switch?.StatusTaken(this, iface, taken);
        }

        /// <summary>The channel program on one interface ended.</summary>
        /// <param name="iface">The interface.</param>
        internal void ChainEndedOn(int iface)
        {
            if (!_chainOpen[iface]) return;
            _chainOpen[iface] = false;
            _switch?.ChainEnded(this, iface);
        }

        /// <summary>
        /// System reset (a general reset) from one interface. Without a switch, as
        /// <see cref="SystemReset"/>. On a 2821 two-channel switch, GA24-3312-9 Figure 23 (page
        /// 70): the status for the resetting channel goes, the status for the other channel
        /// stays, and an operation running for the other channel is not reset.
        /// </summary>
        /// <param name="iface">The interface.</param>
        internal void SystemResetOn(int iface)
        {
            _pending[iface] &= StatusKeptOnSystemReset;
            _chainOpen[iface] = false;
            _switch?.InterfaceReset(this, iface);
        }

        /// <summary>
        /// Present status the 2821 starts at this device's address on one interface (a control
        /// unit end or an unsolicited device end, GA24-3312-9 Figure 22 combinations 3 and 6).
        /// </summary>
        /// <param name="iface">The interface.</param>
        /// <param name="status">The status.</param>
        internal void PresentOn(int iface, S370UnitStatus status)
        {
            _pending[iface] |= status;
            StatusRaised?.Invoke(this, _pending[iface]);
            _signals[iface]?.StatusPending();
        }

        /// <summary>Withdraw a control unit end not yet taken (Figure 22 combination 2).</summary>
        /// <param name="iface">The interface.</param>
        internal void WithdrawControlUnitEnd(int iface) => _pending[iface] &= ~S370UnitStatus.ControlUnitEnd;

        /// <summary>
        /// Takes the command at initial selection (the device's own rules).
        /// </summary>
        /// <param name="command">The command code.</param>
        /// <returns>The initial status.</returns>
        protected abstract S370UnitStatus SelectCommand(byte command);

        /// <summary>
        /// Runs an accepted command (the device's own rules).
        /// </summary>
        /// <param name="command">The command code.</param>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The transfer time.</param>
        /// <returns>The ending status.</returns>
        protected abstract S370UnitStatus ExecuteCommand(byte command, IS370DataPath data, out long nanoseconds);

        /// <summary>
        /// Command reject at initial selection: the device sets its command-reject sense bit and
        /// answers unit check. Used for a 2821 special sense command that is not the first of
        /// its chain (GA24-3312-9 page 67).
        /// </summary>
        /// <returns>The status.</returns>
        /// <exception cref="InvalidOperationException">The device is not one the 2821 controls; <see cref="S3702821Switch.Attach"/> takes no such device, so no channel program gets here.</exception>
        protected virtual S370UnitStatus RejectCommand()
        {
            throw new InvalidOperationException("A 2821 command reject is not defined for device type " + DeviceType.ToString("X4") + ".");
        }

        /// <summary>
        /// Device end for a not-ready-to-ready change. On a 2821 two-channel switch it goes to
        /// both channels and is cleared at both when either takes it (GA24-3312-9 page 69).
        /// </summary>
        protected void RaiseReadyDeviceEnd()
        {
            if (_switch == null)
            {
                RaisePending(S370UnitStatus.DeviceEnd);
                return;
            }

            _readyDeviceEndShared = true;
            PresentOn(0, S370UnitStatus.DeviceEnd);
            PresentOn(1, S370UnitStatus.DeviceEnd);
        }

        /// <summary>
        /// Start a mechanical cycle whose device end comes at <paramref name="at"/>. The device is
        /// busy until then.
        /// </summary>
        /// <param name="at">
        /// Machine time of the device end, nanoseconds.
        /// </param>
        /// <param name="extra">
        /// Status that goes with the device end (unit check, unit exception), or none.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when an operation is already running or the device is not attached.
        /// </exception>
        protected void ScheduleDeviceEnd(long at, S370UnitStatus extra)
        {
            if (_operationRunning)
            {
                throw new InvalidOperationException("A unit-record operation is already running.");
            }

            if (_signals[_opIface] == null)
            {
                throw new InvalidOperationException("The device is not attached to a channel (Connect was not called).");
            }

            WakeForWork();
            _operationRunning = true;
            _deviceEndAt = at;
            _deviceEndStatus = S370UnitStatus.DeviceEnd | extra;
        }

        /// <summary>
        /// Machine time of the next work <see cref="OnClock"/> has for the device.
        /// </summary>
        /// <param name="now">Machine time now, nanoseconds.</param>
        /// <returns>The time; now or before for work at the next tick; <see cref="long.MaxValue"/> for none.</returns>
        protected virtual long NextOwnWork(long now) => long.MaxValue;

        /// <summary>
        /// Called when the scheduled device end is reached, before the status is raised, so the
        /// device can finish its mechanical state (the next card is now in the buffer, for example).
        /// </summary>
        protected virtual void OnDeviceEnd()
        {
        }

        /// <summary>
        /// Called at the start of every scheduler tick on the machine thread, before a due device
        /// end is presented (a reader takes decks that arrived from the host here).
        /// </summary>
        protected virtual void OnClock()
        {
        }

        /// <summary>
        /// Add status for the program and tell whoever listens, then the channel.
        /// </summary>
        /// <param name="status">
        /// The status to add.
        /// </param>
        protected void RaisePending(S370UnitStatus status)
        {
            // The status of an operation goes to the interface that started it.
            _pending[_opIface] |= status;

            // Listeners first: the channel may take and clear the status inside StatusPending.
            StatusRaised?.Invoke(this, _pending[_opIface]);
            _signals[_opIface]?.StatusPending();
        }
    }
}
