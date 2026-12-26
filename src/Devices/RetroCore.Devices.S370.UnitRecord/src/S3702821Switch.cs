//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// Tells whether the processing unit a channel belongs to is in the wait or stopped state
    /// (GA24-3312-9 page 66: a partitioning switch put to inactive takes effect only after "The
    /// processing unit has entered either the wait or stopped state").
    /// </summary>
    /// <returns>True when that processing unit is in the wait or stopped state.</returns>
    public delegate bool S3702821ProcessingUnitStopped();

    /// <summary>
    /// The two-channel switch special feature of an IBM 2821 Control Unit (GA24-3312-9 pages
    /// 65-69; page 70 from A24-3312-7): the 2821 and its 2540 and 1403 units on two channels, A
    /// (path 0) and B (path 1) of each device, which is an <see cref="IS370MultiPathDevice"/> the
    /// machine attaches once per channel.
    /// </summary>
    /// <remarks>
    /// <para>
    /// States (page 66): the 2821 is neutral, or switched to one channel. It "can accept commands,
    /// transfer data, and initiate status presentation only to the channel to which it is
    /// switched"; the other channel gets control-unit busy (busy and status modifier) "whenever it
    /// addresses a device controlled by the 2821".
    /// </para>
    /// <para>
    /// Connections (pages 67-69): implicit, from the start of a command "until all the
    /// data-transfer requirements for that command have been handled, and no outstanding
    /// channel-end exists" (INTERPRETATION: until the command's channel end is given - from
    /// initial selection when it carries channel end, else when the transfer ends; the channel
    /// package takes status as soon as it is given); contingent, after unit check "until the 2821
    /// has accepted a command other than a Test I/O or No-op for each device that presented
    /// unit-check status", and during command chaining "from device-end until the succeeding
    /// channel-end, or until command chaining is terminated"; reserved, by a special sense
    /// command, until released by the reserving channel or a reset from it.
    /// </para>
    /// <para>
    /// Special sense commands (page 67), bit 3 on: X'14' release/release, X'34' release/reserve,
    /// X'54' reserve/release, X'74' reserve/reserve, X'94' unchanged/release, X'B4'
    /// unchanged/reserve, X'D4' release/unchanged, X'F4' reserve/unchanged (2821, device). Each
    /// also performs a normal sense; not the first of its chain, it is rejected (command reject in
    /// the sense byte). INTERPRETATION: "release" acts only for the channel the 2821 or device is
    /// reserved to (page 68: before channel B can reserve, "the 2821 must first accept a special
    /// sense command from channel-A to release the 2821").
    /// </para>
    /// <para>
    /// Status to the other channel (Figure 22): 1, busy and status modifier while reserved to or
    /// connected with the first channel; 2, status modifier, control unit end and busy when B
    /// addresses a unit while a control unit end the 2821 owes it is not yet taken; 3, control
    /// unit end alone, at the address of printer 1 (unit address 000) whatever unit was addressed;
    /// 4, busy alone for a unit reserved to A or still completing an operation with A; 5, busy and
    /// device end (from the device end held for B: the channel answers it); 6, device end alone,
    /// sent by the 2821 once the unit's device end for A is accepted (page 69).
    /// </para>
    /// <para>
    /// Reset (A24-3312-7 page 70, Figure 23, general reset): the resetting channel's 2821 and
    /// device allegiance and status go, the other channel's stay; "If a general reset is given
    /// while any device is executing an I/O operation, the 2821 is control-unit busy ... to both
    /// channels for about 250 milliseconds" then control unit end to each channel that got it.
    /// CHOSEN: 250 ms exactly. Selective reset (the other columns of Figure 23) is not given by the
    /// channel package.
    /// </para>
    /// <para>
    /// Partitioning (page 66): see <see cref="SetPartitioningSwitch"/>, <see
    /// cref="SetRemotePartitioning"/> and <see cref="ConnectProcessingUnit"/>.
    /// </para>
    /// </remarks>
    public sealed class S3702821Switch
    {
        // Partitioning (page 66). Per interface: the position of the 2821's partitioning toggle
        // switch (true = active), the position the 2167 remote configuration console sets
        // (true = active), and whether the 2821 is now partitioned from that channel.
        private readonly bool[] _localActive = new bool[] { true, true };
        private readonly bool[] _remoteActive = new bool[] { true, true };
        private readonly bool[] _partitioned = new bool[2];

        // Per interface: tells whether the processing unit on that channel is in the wait or
        // stopped state (page 66, partitioning step 2), or null when the machine gave none.
        private readonly S3702821ProcessingUnitStopped?[] _processingUnitStopped = new S3702821ProcessingUnitStopped?[2];

        // A customer engineer has modified the 2821 for diagnostic purposes (page 66).
        private bool _ceDiagnostic;

        /// <summary>The sense command code a special sense command performs (page 67).</summary>
        internal const byte SenseCommand = 0x04;

        /// <summary>CHOSEN from "about 250 milliseconds" (A24-3312-7 page 70).</summary>
        public const long ResetBusyNanoseconds = 250_000_000;

        private const int UnitAddresses = 5;
        private const S370UnitStatus ControlUnitBusy = S370UnitStatus.Busy | S370UnitStatus.StatusModifier;

        private readonly S370UnitRecordClock _clock;

        // Devices by their unit address, the low three bits (page 66): 000 printer 1, 001
        // reader, 010 punch, 011 printer 2, 100 printer 3.
        private readonly S370UnitRecordDevice?[] _units = new S370UnitRecordDevice?[UnitAddresses];

        // Per interface: commands whose channel end has not been given (implicit connection).
        private readonly int[] _implicit = new int[2];

        // Per interface and unit: unit check presented, no command other than TIO/NOP accepted since.
        private readonly bool[,] _contingent = new bool[2, UnitAddresses];

        // Per interface and unit: device end came during command chaining; held until the next
        // command's channel end or the end of the chain.
        private readonly bool[,] _chainHold = new bool[2, UnitAddresses];

        // Per interface: control-unit busy was given to it; a control unit end is owed.
        private readonly bool[] _controlUnitEndOwed = new bool[2];

        // Per interface: a control unit end has been presented and not yet taken.
        private readonly bool[] _controlUnitEndOut = new bool[2];

        // Per interface and unit: busy alone (combination 4b) was given; device end is owed.
        private readonly bool[,] _deviceEndOwed = new bool[2, UnitAddresses];

        // Control-unit busy to both channels after a general reset, until this time.
        private long _resetBusyUntil = long.MinValue;

        /// <summary>Creates a 2821 two-channel switch with the partitioning toggle switches in control (page 65).</summary>
        /// <param name="clock">Reads the machine time.</param>
        public S3702821Switch(S370UnitRecordClock clock)
            : this(clock, remoteConfigurationConsole: false)
        {
        }

        /// <summary>Creates a 2821 two-channel switch.</summary>
        /// <param name="clock">Reads the machine time.</param>
        /// <param name="remoteConfigurationConsole">
        /// True when partitioning is the remote-control feature, worked from an IBM 2167
        /// Configuration Unit (page 66): the 2821's own toggle switches then do not control
        /// partitioning (<see cref="SetRemotePartitioning"/> does).
        /// </param>
        public S3702821Switch(S370UnitRecordClock clock, bool remoteConfigurationConsole)
        {
            ArgumentNullException.ThrowIfNull(clock);
            _clock = clock;
            ReservedTo = -1;
            RemoteConfigurationConsole = remoteConfigurationConsole;
        }

        /// <summary>Gets the interface the 2821 is reserved to (0 or 1), or -1 (page 67).</summary>
        public int ReservedTo { get; private set; }

        /// <summary>Gets the interface the 2821 is switched to now, or -1 when neutral (page 66).</summary>
        public int SwitchedTo => Holds(0) ? 0 : Holds(1) ? 1 : -1;

        /// <summary>Gets a value indicating whether partitioning is worked from a 2167 remote configuration console (page 66).</summary>
        public bool RemoteConfigurationConsole { get; }

        /// <summary>
        /// Gets or sets a value indicating whether a customer engineer has modified the 2821 for
        /// diagnostic purposes: with the remote configuration console, the 2821's own toggle
        /// switches then control partitioning again (page 66: "these switches do not control
        /// partitioning, except when the 2821 is modified for diagnostic purposes by a customer
        /// engineer").
        /// </summary>
        public bool CustomerEngineerDiagnosticMode
        {
            get => _ceDiagnostic;
            set
            {
                WakeUnits();
                _ceDiagnostic = value;
                UpdatePartitioning();
            }
        }

        /// <summary>Gets the position of the 2821's partitioning toggle switch for a channel (true = active).</summary>
        /// <param name="iface">The interface, 0 (A) or 1 (B).</param>
        /// <returns>True when the toggle is in the active position.</returns>
        public bool PartitioningSwitch(int iface) => _localActive[CheckInterface(iface)];

        /// <summary>
        /// Gets a value indicating whether the 2821 is partitioned from a channel now: it "cannot
        /// communicate with the channel associated with that switch" (page 66), so it does not
        /// answer to its addresses there (the channel gets "not operational", GA22-7000-4 page
        /// 193: "the control unit has been logically switched off the I/O interface").
        /// </summary>
        /// <param name="iface">The interface, 0 (A) or 1 (B).</param>
        /// <returns>True when partitioned.</returns>
        public bool IsPartitioned(int iface) => _partitioned[CheckInterface(iface)];

        /// <summary>
        /// Puts a 2821 unit on the switch at its fixed unit address (page 66): a 1403 as printer
        /// 1, 2 or 3, the 2540 reader at 001, the 2540 punch at 010.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <param name="unitAddress">The low three address bits, 0 to 4.</param>
        /// <exception cref="ArgumentException">Not a 2821 unit, the wrong address for it, or the address is taken.</exception>
        public void Attach(S370UnitRecordDevice device, int unitAddress)
        {
            ArgumentNullException.ThrowIfNull(device);
            if (unitAddress < 0 || unitAddress >= UnitAddresses || _units[unitAddress] != null)
            {
                throw new ArgumentException("Unit address " + unitAddress + " is not free on the 2821 (0 to 4, GA24-3312-9 page 66).", nameof(unitAddress));
            }

            bool fits = device is S370CardReader2540 ? unitAddress == 1
                : device is S370CardPunch2540 ? unitAddress == 2
                : device is S370Printer1403 && (unitAddress == 0 || unitAddress == 3 || unitAddress == 4);
            if (!fits)
            {
                throw new ArgumentException("GA24-3312-9 page 66 fixes the unit addresses: printer 1 000, reader 001, punch 010, printer 2 011, printer 3 100.", nameof(device));
            }

            if (device.Switch != null) throw new ArgumentException("The device is already on a switch.", nameof(device));
            device.Switch = this;
            _units[unitAddress] = device;
        }

        /// <summary>
        /// Sets the 2821's partitioning toggle switch for one channel (page 65, Figure 21: "Each
        /// switch controls the logical connection of the 2821 to a specific channel"). With the
        /// remote configuration console the toggle only counts in
        /// <see cref="CustomerEngineerDiagnosticMode"/> (page 66).
        /// </summary>
        /// <remarks>
        /// Active: the 2821 can communicate with that channel at once. Inactive: the 2821 becomes
        /// partitioned from that channel only after "1. Any operation in progress between the
        /// affected channel and any 2821-controlled I/O unit is completed (that is, the devices
        /// are no longer busy with the channel), and 2. The processing unit has entered either the
        /// wait or stopped state" (page 66); the switch checks both on every device tick. Being
        /// partitioned from the channel a reservation belongs to ends it (page 69, "Removal of a
        /// Device from the Reserved Condition", 1a; page 68, item 3).
        /// </remarks>
        /// <param name="iface">The interface, 0 (A) or 1 (B).</param>
        /// <param name="active">True for the active position.</param>
        /// <exception cref="InvalidOperationException">Inactive, and no processing-unit state was connected for that channel (<see cref="ConnectProcessingUnit"/>).</exception>
        public void SetPartitioningSwitch(int iface, bool active)
        {
            WakeUnits();
            _localActive[CheckInterface(iface)] = active;
            UpdatePartitioning();
        }

        /// <summary>
        /// Sets partitioning for one channel from the IBM 2167 Configuration Unit, the remote
        /// configuration console (page 66: "The partitioning function is then centrally controlled
        /// by a remote configuration console"). It has the same effect as the toggle switch has
        /// without the feature. What the 2167 itself shows or does beyond this is not in
        /// GA24-3312-9.
        /// </summary>
        /// <param name="iface">The interface, 0 (A) or 1 (B).</param>
        /// <param name="active">True to connect the 2821 to that channel, false to partition it off.</param>
        /// <exception cref="InvalidOperationException">The 2821 has no remote configuration console, or inactive without a connected processing-unit state.</exception>
        public void SetRemotePartitioning(int iface, bool active)
        {
            if (!RemoteConfigurationConsole)
            {
                throw new InvalidOperationException("This 2821 has no remote configuration console (GA24-3312-9 page 66); use SetPartitioningSwitch.");
            }

            WakeUnits();
            _remoteActive[CheckInterface(iface)] = active;
            UpdatePartitioning();
        }

        /// <summary>
        /// Tells the switch how to see whether the processing unit a channel belongs to is in the
        /// wait or stopped state (page 66, partitioning step 2). The machine that owns that channel
        /// gives it.
        /// </summary>
        /// <param name="iface">The interface, 0 (A) or 1 (B).</param>
        /// <param name="stopped">True while that processing unit is in the wait or stopped state.</param>
        public void ConnectProcessingUnit(int iface, S3702821ProcessingUnitStopped stopped)
        {
            ArgumentNullException.ThrowIfNull(stopped);
            _processingUnitStopped[CheckInterface(iface)] = stopped;
            UpdatePartitioning();
        }

        /// <summary>True for a special sense command (page 67: bit 3 on, X'x4').</summary>
        /// <param name="command">The command.</param>
        /// <returns>True for one of the eight codes.</returns>
        internal static bool IsSpecialSense(byte command) => (command & 0x1F) == 0x14;

        /// <summary>
        /// Initial selection of <paramref name="device"/> on <paramref name="iface"/>: the status
        /// that refuses it (Figure 22 combinations 1, 2 and 4), or none.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command.</param>
        /// <returns>The refusing status, or none.</returns>
        internal S370UnitStatus RefuseSelection(S370UnitRecordDevice device, int iface, byte command)
        {
            int other = 1 - iface;
            if (_clock() < _resetBusyUntil)
            {
                // Page 70: control-unit busy to both channels after a general reset.
                _controlUnitEndOwed[iface] = true;
                return ControlUnitBusy;
            }

            if (Holds(other))
            {
                // Combination 1.
                _controlUnitEndOwed[iface] = true;
                return ControlUnitBusy;
            }

            if (_controlUnitEndOut[iface])
            {
                // Combination 2: the control unit end not yet taken goes with this answer, and the
                // channel "must reissue a command" (page 68).
                _controlUnitEndOut[iface] = false;
                LowestUnit().WithdrawControlUnitEnd(iface);
                return ControlUnitBusy | S370UnitStatus.ControlUnitEnd;
            }

            int unit = UnitOf(device);
            if (device.ReservedTo == other)
            {
                // Combination 4a.
                return S370UnitStatus.Busy;
            }

            if ((device.OperationRunning && device.OperationInterface == other) || (device.PendingOn(other) & S370UnitStatus.DeviceEnd) != 0)
            {
                // Combination 4b: still completing the operation with the other channel (page 68:
                // until "device-end is accepted by channel-A"); device end follows (combination 6).
                _deviceEndOwed[iface, unit] = true;
                return S370UnitStatus.Busy;
            }

            return S370UnitStatus.None;
        }

        /// <summary>A command was taken at initial selection (not refused with busy).</summary>
        /// <param name="device">The device.</param>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command.</param>
        /// <param name="status">Its initial status.</param>
        /// <param name="firstOfChain">True when no command of the chain was taken before.</param>
        internal void CommandSelected(S370UnitRecordDevice device, int iface, byte command, S370UnitStatus status, bool firstOfChain)
        {
            if ((status & S370UnitStatus.Busy) != 0) return;
            int unit = UnitOf(device);

            // Page 69: the chaining connection lasts until the succeeding channel end.
            _chainHold[iface, unit] = false;

            // Page 68: contingent connection until "any command (except a Test I/O or No-op) is
            // accepted by the 2821 for each device causing a unit-check".
            if (command != 0x03) _contingent[iface, unit] = false;

            if (status == S370UnitStatus.None)
            {
                // A data transfer follows: implicit connection until its channel end.
                _implicit[iface]++;
            }

            if ((status & S370UnitStatus.UnitCheck) != 0) _contingent[iface, unit] = true;
            PresentOwed();
        }

        /// <summary>A command's data transfer ended with channel end.</summary>
        /// <param name="device">The device.</param>
        /// <param name="iface">The interface.</param>
        /// <param name="status">The ending status.</param>
        internal void CommandEnded(S370UnitRecordDevice device, int iface, S370UnitStatus status)
        {
            if (_implicit[iface] > 0) _implicit[iface]--;
            if ((status & S370UnitStatus.UnitCheck) != 0) _contingent[iface, UnitOf(device)] = true;
            PresentOwed();
        }

        /// <summary>The device's device end comes.</summary>
        /// <param name="device">The device.</param>
        /// <param name="iface">The interface that started the operation.</param>
        /// <param name="chaining">True when a channel program still runs there.</param>
        internal void DeviceEndInChain(S370UnitRecordDevice device, int iface, bool chaining)
        {
            if (chaining) _chainHold[iface, UnitOf(device)] = true;
        }

        /// <summary>The channel on <paramref name="iface"/> took status of <paramref name="device"/>.</summary>
        /// <param name="device">The device.</param>
        /// <param name="iface">The interface.</param>
        /// <param name="status">The status taken.</param>
        internal void StatusTaken(S370UnitRecordDevice device, int iface, S370UnitStatus status)
        {
            int unit = UnitOf(device);
            if ((status & S370UnitStatus.ControlUnitEnd) != 0) _controlUnitEndOut[iface] = false;
            if ((status & S370UnitStatus.UnitCheck) != 0) _contingent[iface, unit] = true;
            PresentOwed();
        }

        /// <summary>The channel program on <paramref name="iface"/> for the device ended.</summary>
        /// <param name="device">The device.</param>
        /// <param name="iface">The interface.</param>
        internal void ChainEnded(S370UnitRecordDevice device, int iface)
        {
            _chainHold[iface, UnitOf(device)] = false;
            PresentOwed();
        }

        /// <summary>Applies an accepted special sense command (page 67).</summary>
        /// <param name="device">The device.</param>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command.</param>
        internal void ApplySpecialSense(S370UnitRecordDevice device, int iface, byte command)
        {
            switch (command >> 5)
            {
                case 0: Release2821(iface); ReleaseDevice(device, iface); break;   // 0001 0100
                case 1: Release2821(iface); device.ReservedTo = iface; break;      // 0011 0100
                case 2: ReservedTo = iface; ReleaseDevice(device, iface); break;   // 0101 0100
                case 3: ReservedTo = iface; device.ReservedTo = iface; break;      // 0111 0100
                case 4: ReleaseDevice(device, iface); break;                       // 1001 0100
                case 5: device.ReservedTo = iface; break;                          // 1011 0100
                case 6: Release2821(iface); break;                                 // 1101 0100
                case 7: ReservedTo = iface; break;                                 // 1111 0100
            }
        }

        /// <summary>
        /// A general reset from <paramref name="iface"/> reached <paramref name="device"/>
        /// (Figure 23, page 70).
        /// </summary>
        /// <param name="device">The device.</param>
        /// <param name="iface">The interface.</param>
        internal void InterfaceReset(S370UnitRecordDevice device, int iface)
        {
            int unit = UnitOf(device);
            if (ReservedTo == iface) ReservedTo = -1;
            if (device.ReservedTo == iface) device.ReservedTo = -1;
            _implicit[iface] = 0;
            _contingent[iface, unit] = false;
            _chainHold[iface, unit] = false;
            _deviceEndOwed[iface, unit] = false;
            _controlUnitEndOwed[iface] = false;
            _controlUnitEndOut[iface] = false;

            // Page 70: a general reset while any device executes an I/O operation (one for
            // this channel that is in mechanical motion goes on to its device end).
            for (int i = 0; i < UnitAddresses; i++)
            {
                S370UnitRecordDevice? d = _units[i];
                if (d != null && d.OperationRunning)
                {
                    WakeUnits();
                    _resetBusyUntil = _clock() + ResetBusyNanoseconds;
                    break;
                }
            }

            PresentOwed();
        }

        /// <summary>Gets a value indicating whether the 2821 answers on a channel (not partitioned from it, page 66).</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True when it can communicate with that channel.</returns>
        internal bool Operational(int iface) => !_partitioned[iface];

        /// <summary>
        /// Gets a value indicating whether a control unit end the 2821 started is out on
        /// <paramref name="iface"/> and not yet taken there (page 68): the next selection from that
        /// channel gets Figure 22 combination 2, at any unit.
        /// </summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True while it waits.</returns>
        internal bool ControlUnitEndOutstanding(int iface) => _controlUnitEndOut[iface];

        /// <summary>Called on each device's scheduler tick: ends the reset busy time, carries out partitioning.</summary>
        internal void Tick()
        {
            UpdatePartitioning();
            if (_resetBusyUntil != long.MinValue && _clock() >= _resetBusyUntil)
            {
                _resetBusyUntil = long.MinValue;
                PresentOwed();
            }
        }

        /// <summary>
        /// Machine time of the switch's next work on a device's tick: the end of the reset busy
        /// time, or the next tick while an inactive channel is not partitioned off yet (the
        /// processing unit's state is looked at on every tick).
        /// </summary>
        /// <returns>The time; <see cref="long.MinValue"/> for the next tick; <see cref="long.MaxValue"/> for none.</returns>
        internal long NextWork()
        {
            bool remote = RemoteConfigurationConsole && !_ceDiagnostic;
            for (int iface = 0; iface < 2; iface++)
            {
                bool active = remote ? _remoteActive[iface] : _localActive[iface];
                if (active == _partitioned[iface]) return long.MinValue;
            }

            return _resetBusyUntil == long.MinValue ? long.MaxValue : _resetBusyUntil;
        }

        /// <summary>Wake every unit: the switch has work for their next tick.</summary>
        private void WakeUnits()
        {
            for (int i = 0; i < UnitAddresses; i++) _units[i]?.WakeForWork();
        }

        private static int CheckInterface(int iface)
        {
            if ((uint)iface > 1) throw new ArgumentOutOfRangeException(nameof(iface), "The 2821 two-channel switch has channels 0 (A) and 1 (B).");
            return iface;
        }

        /// <summary>
        /// Carries out the partitioning settings (page 66): an active channel is connected at once;
        /// an inactive one is partitioned off once no operation with it is in progress and its
        /// processing unit is in the wait or stopped state.
        /// </summary>
        private void UpdatePartitioning()
        {
            bool remote = RemoteConfigurationConsole && !_ceDiagnostic;
            for (int iface = 0; iface < 2; iface++)
            {
                bool active = remote ? _remoteActive[iface] : _localActive[iface];
                if (active)
                {
                    if (!_partitioned[iface]) continue;
                    _partitioned[iface] = false;

                    // The 2821 can communicate with the channel again: status it holds for it can
                    // now be offered (the channel took none while the 2821 was off its interface).
                    for (int i = 0; i < UnitAddresses; i++) _units[i]?.SignalHeldStatus(iface);
                    PresentOwed();
                    continue;
                }

                if (_partitioned[iface]) continue;

                // Step 1: no operation in progress between this channel and any unit.
                if (_implicit[iface] > 0) continue;
                bool busy = false;
                for (int i = 0; i < UnitAddresses; i++)
                {
                    S370UnitRecordDevice? d = _units[i];
                    if (d != null && d.OperationRunning && d.OperationInterface == iface) busy = true;
                }

                if (busy) continue;

                // Step 2: the processing unit is in the wait or stopped state.
                S3702821ProcessingUnitStopped? stopped = _processingUnitStopped[iface];
                if (stopped == null)
                {
                    throw new InvalidOperationException("The 2821 partitioning switch for channel " + iface
                        + " is inactive, but no processing-unit state was connected (ConnectProcessingUnit): GA24-3312-9 page 66 partitions only once the processing unit is in the wait or stopped state.");
                }

                if (!stopped()) continue;
                _partitioned[iface] = true;

                // Page 68 item 3 and page 69 item 1a: partitioning ends a reservation to that channel.
                if (ReservedTo == iface) ReservedTo = -1;
                for (int i = 0; i < UnitAddresses; i++)
                {
                    S370UnitRecordDevice? d = _units[i];
                    if (d != null && d.ReservedTo == iface) d.ReservedTo = -1;
                }

                PresentOwed();
            }
        }

        private void Release2821(int iface)
        {
            if (ReservedTo == iface) ReservedTo = -1;
        }

        private static void ReleaseDevice(S370UnitRecordDevice device, int iface)
        {
            if (device.ReservedTo == iface) device.ReservedTo = -1;
        }

        private int UnitOf(S370UnitRecordDevice device)
        {
            for (int i = 0; i < UnitAddresses; i++)
            {
                if (_units[i] == device) return i;
            }

            throw new InvalidOperationException("The device is not attached to this 2821 switch.");
        }

        /// <summary>
        /// True when <paramref name="iface"/> holds the 2821: reserved, an implicit connection,
        /// a contingent connection, or a chaining connection (pages 67-69).
        /// </summary>
        private bool Holds(int iface)
        {
            // INTERPRETATION: a channel the 2821 is partitioned from holds nothing; the 2821
            // "cannot communicate" with it (page 66).
            if (_partitioned[iface]) return false;
            if (ReservedTo == iface || _implicit[iface] > 0) return true;
            for (int i = 0; i < UnitAddresses; i++)
            {
                if (_contingent[iface, i] || _chainHold[iface, i]) return true;
                S370UnitRecordDevice? d = _units[i];
                if (d != null && d.OperationInterface == iface && d.HoldsConnection) return true;
            }

            return false;
        }

        /// <summary>The attached device with the lowest unit address: printer 1 when there is one.</summary>
        /// <returns>The device (a device always calls this, so one is attached).</returns>
        private S370UnitRecordDevice LowestUnit()
        {
            int unit = 0;
            while (_units[unit] == null) unit++;
            return _units[unit]!;
        }

        /// <summary>Presents the control unit ends and device ends the 2821 owes and can now give.</summary>
        private void PresentOwed()
        {
            for (int iface = 0; iface < 2; iface++)
            {
                // Nothing goes to a channel the 2821 is partitioned from; it stays owed.
                if (_partitioned[iface]) continue;
                int other = 1 - iface;
                if (_controlUnitEndOwed[iface] && _resetBusyUntil == long.MinValue && !Holds(other))
                {
                    // Figure 22 combination 3: at the address of printer 1. CHOSEN: on a 2821 with
                    // no printer 1 attached, at the lowest unit address that has a device (the
                    // manual names only printer 1).
                    S370UnitRecordDevice presenter = LowestUnit();

                    _controlUnitEndOwed[iface] = false;
                    _controlUnitEndOut[iface] = true;
                    presenter.PresentOn(iface, S370UnitStatus.ControlUnitEnd);
                }

                for (int unit = 0; unit < UnitAddresses; unit++)
                {
                    if (!_deviceEndOwed[iface, unit]) continue;
                    S370UnitRecordDevice d = _units[unit]!;
                    if (d.OperationRunning || (d.PendingOn(other) & S370UnitStatus.DeviceEnd) != 0) continue;

                    // Combination 6: the unsolicited device end once the device end for the other
                    // channel has been accepted (page 69).
                    _deviceEndOwed[iface, unit] = false;
                    d.PresentOn(iface, S370UnitStatus.DeviceEnd);
                }
            }
        }
    }
}
