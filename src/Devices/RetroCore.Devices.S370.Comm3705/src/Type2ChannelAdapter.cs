//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.IBM3705;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>
    /// The type 2 channel adapter (GC30-3004-6 chapter 10 and pages B-26 to B-35; SY27-0107-6
    /// chapter 9): the native subchannel of the 3705. This file is the side the channel sees; the
    /// external registers and the control word and data cycle steals are in the other two.
    /// </summary>
    /// <remarks>
    /// <para>The adapter ends a data command with channel end and asks for level 3; the 3705's
    /// program sets device end with Output X'54' and resets level 3, and only then is it
    /// presented (pages 10-9 and 10-10). No device end is made up here.</para>
    /// <para>All calls come on the machine thread.</para>
    /// </remarks>
    [Chip(0,
        Name = "IBM 3705 type 2 channel adapter",
        Description = "External registers X'50' to X'5C' of the 3705: the control words, the status and the data of the host channel",
        Manufacturer = "IBM")]
    [ChipIndirectRegisterMap(typeof(Type2ChannelAdapterRegister), RegisterWidthBytes = 2)]
    public sealed partial class Type2ChannelAdapter : IIndirectRegisterFile, IIbm3705Adapters, IS370Device, IS370SignalingDevice, IS370HaltableDevice,
        IS370ResettableDevice, IS370OperationalDevice, IS370CommandChainingDevice, IS370SelectionRefusedDevice
    {
        /// <summary>The controller.</summary>
        private readonly Ibm3705Controller _controller;

        /// <summary>The processor.</summary>
        private readonly Ibm3705Cpu _cpu;

        /// <summary>Where to report to the channel.</summary>
        private IS370DeviceSignals? _signals;

        /// <summary>The data path of the running command.</summary>
        private IS370DataPath? _path;

        /// <summary>A nonzero initial status the channel has not taken yet.</summary>
        private S370UnitStatus _initial;

        /// <summary>Status offered on its own (device end, attention), not accepted yet.</summary>
        private S370UnitStatus _pending;

        /// <summary>Status offered as the ending of the running command, not accepted yet; None when there is none.</summary>
        private S370UnitStatus _ending;

        /// <summary>The status register, X'54'.</summary>
        private S370UnitStatus _status;

        /// <summary>The sense byte.</summary>
        private byte _sense;

        /// <summary>A data command is with the channel and has not ended.</summary>
        private bool _operation;

        /// <summary>Control words and data are moving (false while level 3 holds a Write IPL back).</summary>
        private bool _transfer;

        /// <summary>The channel accepted channel end for the running command.</summary>
        private bool _channelEndGiven;

        /// <summary>The adapter is active, X'55' 0.7.</summary>
        private bool _active;

        /// <summary>The level 1 request latch.</summary>
        private bool _level1;

        /// <summary>The level 3 request latch.</summary>
        private bool _level3;

        /// <summary>The command chaining latch, X'55' 1.0.</summary>
        private bool _chaining;

        /// <summary>Write Break remember, X'55' 1.1.</summary>
        private bool _writeBreakRemember;

        /// <summary>Read remember, X'55' 1.5.</summary>
        private bool _readRemember;

        /// <summary>Channel stop or interface disconnect, X'55' 1.2.</summary>
        private bool _channelStop;

        /// <summary>System or selective reset, X'55' 1.3.</summary>
        private bool _systemReset;

        /// <summary>The program asked for level 3, X'55' 0.4.</summary>
        private bool _programLevel3;

        /// <summary>The program asked for an abort, X'55' 0.5.</summary>
        private bool _programAbort;

        /// <summary>The program asked for attention, X'55' 0.6.</summary>
        private bool _programAttention;

        /// <summary>A busy answer caused by an interrupt owes device end.</summary>
        private bool _busyOwesDeviceEnd;

        /// <summary>Nonstandard commands are accepted.</summary>
        private bool _controlCommandsEnabled;

        /// <summary>The command being offered has command chaining.</summary>
        private bool _chainIndicated;

        /// <summary>The processor had a hard stop; offline as soon as no status is outstanding.</summary>
        private bool _stopping;

        /// <summary>Off the interface after a hard stop.</summary>
        private bool _offline;

        /// <summary>The panel's enable switch has taken effect.</summary>
        private bool _enabled = true;

        /// <summary>The panel's enable switch.</summary>
        private bool _enableSwitch = true;

        /// <summary>Calls of <see cref="EndOfTick"/> until level 3 may be asked for after a device end that a chain was waiting for.</summary>
        private int _quietTicks;

        /// <summary>Calls of <see cref="EndOfTick"/> an ending has waited for the channel.</summary>
        private int _endingTicks;

        /// <summary>The device type number.</summary>
        public const ushort TypeNumber = 0x3705;

        /// <summary>Make the adapter. It is CA-1.</summary>
        /// <param name="controller">The controller.</param>
        /// <param name="cpu">Its processor.</param>
        internal Type2ChannelAdapter(Ibm3705Controller controller, Ibm3705Cpu cpu)
        {
            _controller = controller;
            _cpu = cpu;
            _sense = Type2Sense.NotInitialized;
        }

        /// <inheritdoc/>
        public ushort DeviceType => TypeNumber;

        /// <inheritdoc/>
        /// <remarks>The channel reads it: the controller is brought up to date first (it may run behind).</remarks>
        public S370UnitStatus PendingStatus
        {
            get
            {
                _controller.CatchUp();
                return _pending;
            }
        }

        /// <summary>Gets a value indicating whether a command is active or a level 1 or level 3 request is set (GC30-3004-6 page 10-10, busy).</summary>
        /// <remarks>The channel reads it: the controller is brought up to date first (it may run behind).</remarks>
        public bool Busy
        {
            get
            {
                _controller.CatchUp();
                return _active || _level1 || _level3;
            }
        }

        /// <inheritdoc/>
        /// <remarks>The channel reads it: the controller is brought up to date first (it may run behind).</remarks>
        public bool Operational
        {
            get
            {
                _controller.CatchUp();
                return OperationalNow;
            }
        }

        /// <summary>Gets a value indicating whether the adapter is active.</summary>
        public bool Active => _active;

        /// <summary>Gets a value indicating whether the adapter is on the interface, as it stands (no catching up).</summary>
        private bool OperationalNow => _enabled && !_offline && !_wrap;

        /// <summary>Gets a value indicating whether the not-initialized condition is on.</summary>
        public bool NotInitialized => (_sense & Type2Sense.NotInitialized) != 0 || _cpu.IplPhase != 0;

        /// <summary>
        /// Gets or sets a value indicating whether the panel's channel interface switch is at
        /// ENABLE. DISABLE takes effect when no command is active, none is chained and no status
        /// is held (pages 10-11 and 10-12).
        /// </summary>
        public bool EnableSwitch
        {
            get => _enableSwitch;
            set
            {
                _controller.CatchUp();
                _enableSwitch = value;
                FollowEnableSwitch();
            }
        }

        /// <summary>Gets a value indicating whether the adapter has something to do at the next clock.</summary>
        internal bool HasTickWork => _quietTicks != 0 || _ending != S370UnitStatus.None
            || (_stopping && !_offline) || _enabled != _enableSwitch;

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals) => _signals = signals;

        /// <inheritdoc/>
        public void CommandStarting(byte command, bool commandChaining)
        {
            _controller.CatchUp();
            _chainIndicated = commandChaining;
        }

        /// <inheritdoc/>
        public S370UnitStatus Select(byte command)
        {
            _controller.CatchUp();
            _quietTicks = 0;
            _initial = InitialStatus(command);
            return _initial;
        }

        /// <inheritdoc/>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);

            // Zero initial status is accepted: the adapter is active.
            _active = true;
            _channelEndGiven = false;
            _status = S370UnitStatus.None;
            if (command == Type2Command.Sense)
            {
                data.TryPutByte(SenseByte);
                nanoseconds = 0;
                _ending = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                if (_senseUnitException) _ending |= S370UnitStatus.UnitException;
                _status = _ending;
                _endingTicks = 0;
                return _ending;
            }

            _path = data;
            _operation = true;
            _controlWordLoaded = false;
            _writeIplFetch = false;
            _transfer = command != Type2Command.WriteIpl;
            nanoseconds = IS370SignalingDevice.NoEndYet;
            if (_transfer)
            {
                _controller.StartService();
                return S370UnitStatus.None;
            }

            // Write IPL: level 3, and the controller loads itself if it is initialized; the first
            // control word is fetched when the program resets level 3 (page 10-8).
            _controlCommandsEnabled = false;
            RequestLevel3();
            if (_cpu.IplPhase == 0) _controller.BeginIpl();
            return S370UnitStatus.None;
        }

        /// <inheritdoc/>
        public void StatusTaken(S370UnitStatus status, bool commandChaining)
        {
            _controller.CatchUp();
            _chaining = commandChaining;
            if (_initial != S370UnitStatus.None)
            {
                _initial = S370UnitStatus.None;
                if (status == S370UnitStatus.ChannelEnd)
                {
                    // A nonstandard command: active, with level 3 (page 10-9).
                    _active = true;
                    _status = S370UnitStatus.None;
                    _channelEndGiven = true;
                    RequestLevel3();
                }

                return;
            }

            if (_ending == S370UnitStatus.None) return;
            S370UnitStatus taken = _ending;
            _ending = S370UnitStatus.None;
            Accepted(taken);
        }

        /// <inheritdoc/>
        public void ClearPendingStatus()
        {
            _controller.CatchUp();
            S370UnitStatus taken = _pending;
            _pending = S370UnitStatus.None;

            // A chain that waited for this device end tells the adapter a tick later whether it
            // goes on; until then level 3 must not be asked for (it is asked for only with no
            // chaining indicated).
            if (_active && _chainIndicated && (taken & S370UnitStatus.DeviceEnd) != 0) _quietTicks = 3;
            Accepted(taken);
        }

        /// <inheritdoc/>
        public void SelectionRefused(S370UnitStatus answer)
        {
            _controller.CatchUp();
            if (!_active && (_level1 || _level3) && (answer & S370UnitStatus.Busy) != 0) _busyOwesDeviceEnd = true;
        }

        /// <inheritdoc/>
        public bool Halt(bool operationTimed, out S370UnitStatus ending, out long nanoseconds)
        {
            _controller.CatchUp();
            nanoseconds = 0;
            ending = S370UnitStatus.None;
            _channelStop = true;
            if (!operationTimed || !_operation)
            {
                RaiseLevel3Causes();
                return false;
            }

            // Channel end, then level 3 (page 10-9, "Read").
            PrepareEnding(S370UnitStatus.ChannelEnd);
            ending = _ending;
            return true;
        }

        /// <inheritdoc/>
        public void SystemReset()
        {
            _controller.CatchUp();
            DropCommand();
            _systemReset = true;
            RaiseLevel3Causes();
        }

        /// <summary>The LOAD button turns off nonstandard commands (GC30-3004-6 page 10-9); the hard stop is over.</summary>
        internal void LoadPressed()
        {
            _controlCommandsEnabled = false;
            _offline = false;
            _stopping = false;
        }

        /// <summary>
        /// The processor has a hard stop: the running command ends with unit check and intervention
        /// required, then the adapter goes off the interface (GC30-3004-6 pages 10-10 and B-26).
        /// </summary>
        internal void HardStop()
        {
            if (_stopping) return;
            _stopping = true;
            if (_operation)
            {
                SetSense(Type2Sense.InterventionRequired);
                End(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck);
            }
            else if (_active && _channelEndGiven && _pending == S370UnitStatus.None)
            {
                SetSense(Type2Sense.InterventionRequired);
                _status |= S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
                Offer(_status);
            }

            GoOfflineWhenStopped();
        }

        /// <summary>Once each scheduler clock: what waits for the channel.</summary>
        internal void EndOfTick()
        {
            if (_quietTicks != 0 && --_quietTicks == 0)
            {
                RaiseLevel3Causes();
                Present();
            }

            if (_ending != S370UnitStatus.None && ++_endingTicks > 2)
            {
                // CLEAR I/O let the operation go: the channel took the ending without a chain.
                S370UnitStatus taken = _ending;
                _ending = S370UnitStatus.None;
                _chaining = false;
                Accepted(taken);
            }

            GoOfflineWhenStopped();
            FollowEnableSwitch();
        }

        /// <summary>The initial status, and what decoding the command sets (pages 10-8 to 10-10).</summary>
        private S370UnitStatus InitialStatus(byte command)
        {
            ushort decoded;
            bool valid;
            switch (command)
            {
                case Type2Command.NoOp:
                    _commandRegister = Type2CommandRegister.NoOp;
                    _chaining = false;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case Type2Command.Sense:
                    if (_iplUnitException) return S370UnitStatus.UnitException;
                    _commandRegister = Type2CommandRegister.Sense;
                    _chaining = false;
                    return S370UnitStatus.None;
                case Type2Command.Write:
                    decoded = Type2CommandRegister.Write;
                    valid = _inValid;
                    break;
                case Type2Command.WriteBreak:
                    decoded = Type2CommandRegister.WriteBreak;
                    valid = _inValid;
                    break;
                case Type2Command.Read:
                    decoded = Type2CommandRegister.Read;
                    valid = _outValid;
                    break;
                case Type2Command.WriteIpl:
                    decoded = Type2CommandRegister.WriteIpl;
                    valid = true;
                    break;
                default:
                    return Nonstandard(command);
            }

            if (command != Type2Command.WriteIpl)
            {
                // SY27-0107-6 page 9-080 gives unit exception with the unit check; GC30-3004-6
                // page 10-10 names unit check only.
                if (NotInitialized) return S370UnitStatus.UnitCheck | S370UnitStatus.UnitException;
                if (!valid) return S370UnitStatus.UnitException;
            }

            AcceptCommand(decoded);
            _writeBreakRemember = command == Type2Command.WriteBreak;
            _readRemember = command == Type2Command.Read;
            return S370UnitStatus.None;
        }

        /// <summary>A command that is none of the six (page 10-9).</summary>
        private S370UnitStatus Nonstandard(byte command)
        {
            if (!_controlCommandsEnabled || NotInitialized)
            {
                _sense |= Type2Sense.CommandReject;
                return S370UnitStatus.UnitCheck;
            }

            AcceptCommand(Type2CommandRegister.Nonstandard);
            _dataBuffer = (ushort)((command << 8) | (_dataBuffer & 0xFF));
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>A command other than Sense, No-Op and Test I/O is accepted: the sense byte is reset, but not bit 6.</summary>
        private void AcceptCommand(ushort decoded)
        {
            _commandRegister = decoded;
            _sense &= Type2Sense.NotInitialized;
            _chaining = false;
        }

        /// <summary>The channel accepted status.</summary>
        private void Accepted(S370UnitStatus taken)
        {
            _status &= ~taken;
            if ((taken & S370UnitStatus.Attention) != 0) _programAttention = false;
            if ((taken & S370UnitStatus.DeviceEnd) != 0)
            {
                _active = false;
                _channelEndGiven = false;
                _writeBreakRemember = false;
                _readRemember = false;
            }
            else if ((taken & S370UnitStatus.ChannelEnd) != 0)
            {
                _channelEndGiven = true;
                RequestLevel3();
            }

            GoOfflineWhenStopped();
            RaiseLevel3Causes();
            Present();
        }

        /// <summary>End the running command.</summary>
        private void End(S370UnitStatus status)
        {
            PrepareEnding(status);
            _signals!.EndOperation(_ending);
        }

        /// <summary>Put the running command's ending in the status register and stop the transfer.</summary>
        private void PrepareEnding(S370UnitStatus status)
        {
            _operation = false;
            _transfer = false;
            _writeIplFetch = false;
            _zeroCountHold = false;
            _zeroCountOverride = false;
            _path = null;
            _status |= status;
            _ending = _status;
            _endingTicks = 0;
        }

        /// <summary>Offer status on the adapter's own accord.</summary>
        private void Offer(S370UnitStatus status)
        {
            _pending = status;
            _signals?.StatusPending();
        }

        /// <summary>Present what the status register holds, if level 3 is not set (pages 10-10 and 10-11).</summary>
        private void Present()
        {
            if (_level3 || _pending != S370UnitStatus.None || _ending != S370UnitStatus.None || !OperationalNow) return;
            if (_active)
            {
                if (_operation)
                {
                    if ((_status & (S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd)) != 0) End(S370UnitStatus.None);
                }
                else if (_channelEndGiven && _status != S370UnitStatus.None)
                {
                    Offer(_status);
                }

                return;
            }

            // Not between a device end and the next command of a chain (suppress out holds it back).
            if (_level1 || _chaining || _quietTicks != 0) return;
            if (_programAttention) _status |= S370UnitStatus.Attention;
            if (_busyOwesDeviceEnd) _status |= S370UnitStatus.DeviceEnd;
            _busyOwesDeviceEnd = false;
            if (_status != S370UnitStatus.None) Offer(_status);
        }

        /// <summary>Set a sense bit; with a command active that sets unit check (page B-32).</summary>
        private void SetSense(byte bits)
        {
            _sense |= bits;
            if (_active) _status |= S370UnitStatus.UnitCheck;
        }

        /// <summary>Ask for level 3.</summary>
        private void RequestLevel3()
        {
            _level3 = true;
            ShowRequests();
        }

        /// <summary>The level 3 causes that wait until the adapter is free (page 10-8, 4 and 5).</summary>
        private void RaiseLevel3Causes()
        {
            if (_level3 || _quietTicks != 0 || _pending != S370UnitStatus.None || _ending != S370UnitStatus.None) return;
            if (_active)
            {
                if (_programLevel3 && NotInitialized && _status == S370UnitStatus.None) RequestLevel3();
                return;
            }

            if (_chaining) return;
            if (_programLevel3 || _programAbort || _systemReset || _channelStop) RequestLevel3();
        }

        /// <summary>Show the request latches to the processor (GC30-3004-6 page B-39: Input X'76' 0.5 and X'77' 1.4).</summary>
        private void ShowRequests() => _controller.SetAdapterRequests(_level1 ? (ushort)0x0400 : (ushort)0, _level3 ? (ushort)0x0008 : (ushort)0);

        /// <summary>The command is gone from the channel without an ending (system reset).</summary>
        private void DropCommand()
        {
            _operation = false;
            _transfer = false;
            _writeIplFetch = false;
            _zeroCountHold = false;
            _zeroCountOverride = false;
            _path = null;
            _initial = S370UnitStatus.None;
            _pending = S370UnitStatus.None;
            _ending = S370UnitStatus.None;
            _status = S370UnitStatus.None;
            _active = false;
            _channelEndGiven = false;
            _chaining = false;
            _writeBreakRemember = false;
            _readRemember = false;
            _programAttention = false;
            _busyOwesDeviceEnd = false;
            _quietTicks = 0;
        }

        /// <summary>Off the interface after a hard stop, once no status is outstanding; that sets not initialized (page B-27).</summary>
        private void GoOfflineWhenStopped()
        {
            if (!_stopping || _offline || _pending != S370UnitStatus.None || _ending != S370UnitStatus.None) return;
            _offline = true;
            _sense |= Type2Sense.NotInitialized;
        }

        /// <summary>Follow the enable switch when the adapter is free.</summary>
        private void FollowEnableSwitch()
        {
            if (_enableSwitch == _enabled) return;
            if (!_enableSwitch)
            {
                if (_active || _chaining || _pending != S370UnitStatus.None || _ending != S370UnitStatus.None) return;
                _sense |= Type2Sense.NotInitialized;
            }

            _enabled = _enableSwitch;
        }
    }
}
