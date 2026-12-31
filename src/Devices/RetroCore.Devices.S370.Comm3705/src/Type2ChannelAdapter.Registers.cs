//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>The external registers X'50' to X'5F' (GC30-3004-6 pages B-26 to B-35).</summary>
    public sealed partial class Type2ChannelAdapter
    {
        /// <summary>CA-1 is selected (Output X'57' 1.4).</summary>
        private bool _selected;

        /// <summary>Diagnostic wrap mode (Output X'57' 1.7): off the interface.</summary>
        private bool _wrap;

        /// <summary>The check register.</summary>
        private ushort _check;

        /// <summary>The command register.</summary>
        private ushort _commandRegister;

        /// <summary>The data buffer.</summary>
        private ushort _dataBuffer;

        /// <summary>The sense unit exception latch (Output X'57' 0.0).</summary>
        private bool _senseUnitException;

        /// <summary>The IPL unit exception latch (Output X'57' 0.6).</summary>
        private bool _iplUnitException;

        /// <summary>Gets the sense byte with the not-initialized condition in it.</summary>
        private byte SenseByte => (byte)(_sense | (NotInitialized ? Type2Sense.NotInitialized : 0));

        /// <inheritdoc/>
        public bool TryInput(int externalRegister, out ushort value)
        {
            value = 0;
            if (externalRegister < 0x50 || externalRegister > 0x5F) return false;

            // Without a request or the wrap state the registers are not recognized (SY27-0107-6
            // pages 9-090 and 9-100; GC30-3004-6 page 10-3 says the same for input).
            if (!_selected || !(_level1 || _level3 || _wrap)) return false;
            if (_wrap && externalRegister == 0x58) _cpu.NotBuilt("Input X'58' (channel bus out in diagnostic wrap mode)");
            if (_wrap && externalRegister == 0x5B) _cpu.NotBuilt("Input X'5B' (channel adapter tags in diagnostic wrap mode)");
            value = RegisterValue(externalRegister);
            return true;
        }

        /// <summary>
        /// Gives a register as the program would read it, whether or not the adapter would answer the program now. Nothing
        /// is taken and nothing moves on.
        /// </summary>
        /// <param name="channel">
        /// Not used, there is one set.
        /// </param>
        /// <param name="registerIndex">
        /// The number of the external register.
        /// </param>
        /// <returns>
        /// The register, or 0 for a number that is not one.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex) => RegisterValue(registerIndex);

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>What a register holds. Changes nothing.</summary>
        private ushort RegisterValue(int externalRegister)
        {
            switch (externalRegister)
            {
                case 0x50:
                    return (ushort)_inCwar;
                case 0x51:
                    return (ushort)_outCwar;
                case 0x52:
                    return (ushort)_count;
                case 0x53:
                    int sense = _active || _wrap ? SenseByte << 8 : 0;
                    if (LongAddresses) sense |= (int)((_csar >> 16) & 0xF);
                    return (ushort)sense;
                case 0x54:
                    return (ushort)((int)_status << 8);
                case 0x55:
                    return ControlRegister();
                case 0x56:
                    return _check;
                case 0x58:
                    return BusOutRegister();
                case 0x59:
                    return (ushort)_csar;
                case 0x5A:
                    return _dataBuffer;
                case 0x5C:
                    return _commandRegister;
                default:
                    // X'57', X'5B' and X'5D' to X'5F': zeros (SY27-0107-6 page 9-100).
                    return 0;
            }
        }

        /// <inheritdoc/>
        public bool TryOutput(int externalRegister, ushort value)
        {
            if (externalRegister < 0x50 || externalRegister > 0x5F) return false;
            if (externalRegister == 0x57)
            {
                OutputMode(value);
                return true;
            }

            if (!_selected) return false;

            // Selected without a request or the wrap state: ignored (SY27-0107-6 page 9-100).
            if (!(_level1 || _level3 || _wrap)) return true;
            switch (externalRegister)
            {
                case 0x50:
                    _inCwar = value;
                    break;
                case 0x51:
                    _outCwar = value;
                    break;
                case 0x53:
                    OutputSense((byte)(value >> 8));
                    break;
                case 0x54:
                    OutputStatus((byte)(value >> 8));
                    break;
                case 0x55:
                    if ((value & 0x2000) != 0) _inValid = true;
                    if ((value & 0x1000) != 0) _outValid = true;
                    if ((value & 0x0200) != 0) _programAttention = true;
                    break;
                case 0x56:
                    if ((value & 0x2000) != 0) _inValid = false;
                    if ((value & 0x1000) != 0) _outValid = false;
                    if ((value & 0x0002) != 0) _controlCommandsEnabled = false;
                    if ((value & 0x0001) != 0) _controlCommandsEnabled = true;
                    break;
                case 0x58:
                    OutputBusOut(value);
                    break;
                case 0x5A:
                    _dataBuffer = value;
                    break;
                case 0x5B:
                    if (_wrap) _cpu.NotBuilt("Output X'5B' (channel adapter tags in diagnostic wrap mode)");
                    break;
                default:
                    // X'52', X'59', X'5C' to X'5F' are ignored (SY27-0107-6 page 9-100).
                    break;
            }

            return true;
        }

        /// <inheritdoc/>
        public void ResetNotInitialized()
        {
            _sense = (byte)(_sense & ~Type2Sense.NotInitialized);
            RaiseLevel3Causes();
        }

        /// <summary>Phase 1 of an IPL does not change the adapter (GC30-3004-6 page 5-7); its requests stay.</summary>
        public void GeneralReset()
        {
            // "Resets automatically if the 3705 enters the not initialized state" (page B-34).
            _senseUnitException = false;
            ShowRequests();
        }

        /// <summary>Input X'55' (pages B-27 and B-28).</summary>
        private ushort ControlRegister()
        {
            int value = 0x0001;
            if (_wrap) value |= 0x8000;
            if (_zeroCountOverride) value |= 0x4000;
            if (_inValid) value |= 0x2000;
            if (_outValid) value |= 0x1000;
            if (_programLevel3) value |= 0x0800;
            if (_programAbort) value |= 0x0400;
            if (_programAttention) value |= 0x0200;
            if (_active) value |= 0x0100;
            if (_chaining) value |= 0x0080;
            if (_writeBreakRemember) value |= 0x0040;
            if (_channelStop) value |= 0x0020;
            if (_systemReset) value |= 0x0010;
            if (_readRemember) value |= 0x0004;
            return (ushort)value;
        }

        /// <summary>Input X'58' byte 1 (page B-29). A halfword moves in one step here, so "transfer byte 1" and "2" are never seen on.</summary>
        private ushort BusOutRegister()
        {
            int value = _enabled ? 0x0008 : 0;
            if (!LongAddresses) value |= (int)((_csar >> 16) & 3);
            return (ushort)value;
        }

        /// <summary>Output X'53' (page B-32): ignored unless active or in the wrap state.</summary>
        private void OutputSense(byte value)
        {
            byte bits = (byte)(value & Type2Sense.ProgramMay);
            if (bits == 0 || !(_active || _wrap)) return;
            SetSense(bits);
            if (!_operation) return;

            // A sense bit set during a data command ends it with unit check and level 1 (page 10-10).
            RequestLevel1();
            End(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck);
        }

        /// <summary>Output X'54' (pages B-32 and B-33): ignored unless active or in the wrap state.</summary>
        private void OutputStatus(byte value)
        {
            if (!(_active || _wrap)) return;
            S370UnitStatus bits = (S370UnitStatus)value & (S370UnitStatus.Attention | S370UnitStatus.StatusModifier
                | S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitException);
            if (_channelEndGiven) bits &= ~S370UnitStatus.ChannelEnd;
            _status |= bits;
        }

        /// <summary>Output X'58' (page B-35).</summary>
        private void OutputBusOut(ushort value)
        {
            if (_wrap && (value & 0xFF80) != 0) _cpu.NotBuilt("Output X'58' (channel bus out in diagnostic wrap mode)");
            if ((value & 0x0001) == 0) return;
            if (_operation || _ending != S370UnitStatus.None) _cpu.NotBuilt("Output X'58' 1.7 (reset the channel adapter) while the channel waits for it");
            DropCommand();
            _level1 = false;
            _level3 = false;
            _check = 0;
            _sense &= Type2Sense.NotInitialized;
            _inValid = false;
            _outValid = false;
            _channelStop = false;
            _systemReset = false;
            _programLevel3 = false;
            _programAbort = false;
            _controlCommandsEnabled = false;
            ShowRequests();
        }

        /// <summary>Output X'57' (pages B-33 to B-35).</summary>
        private void OutputMode(ushort value)
        {
            // A 0 in 1.4 selects CA-2, which is not installed: nothing else of this is for CA-1.
            _selected = (value & 0x0008) != 0;
            if (!_selected) return;
            bool wrap = (value & 0x0001) != 0;
            if (wrap && !_wrap)
            {
                if (_active) _cpu.NotBuilt("Output X'57' 1.7 (diagnostic wrap mode) while a channel command is active");
                _sense |= Type2Sense.NotInitialized;
            }

            _wrap = wrap;
            bool ipl = wrap || _cpu.IplPhase == 3;

            // 0.0 as on a machine with engineering change 318882 and on models J to L.
            if ((value & 0x8000) != 0 && !NotInitialized) _senseUnitException = true;
            if ((value & 0x4000) != 0 && ipl && !_channelEndGiven) _status |= S370UnitStatus.ChannelEnd;
            if ((value & 0x1000) != 0) _status |= S370UnitStatus.DeviceEnd;
            if ((value & 0x0800) != 0 && ipl) _status |= S370UnitStatus.UnitCheck;
            if ((value & 0x0400) != 0 && wrap) _senseUnitException = false;
            if ((value & 0x0200) == 0) _iplUnitException = false;
            else if (ipl) _iplUnitException = true;
            if ((value & 0x0100) != 0 && ipl) _sense |= Type2Sense.NotInitialized;
            if ((value & 0x0080) != 0) _programLevel3 = true;
            if ((value & 0x0040) != 0) Abort();
            if ((value & 0x0004) != 0) _systemReset = false;
            if ((value & 0x0002) != 0) _channelStop = false;
            if ((value & 0x0020) != 0)
            {
                _level1 = false;
                _check = 0;
                ShowRequests();
            }

            if ((value & 0x0010) != 0 && _level3) ResetLevel3((value & 0x0080) != 0);
            RaiseLevel3Causes();
            Present();
        }

        /// <summary>Program abort (page B-34): a data command ends with the abort sense bit; then, or with none, level 3.</summary>
        private void Abort()
        {
            _programAbort = true;
            if (!_operation) return;
            SetSense(Type2Sense.Abort);
            End(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck);
        }

        /// <summary>
        /// Output X'57' 1.3: the interrupt is done; a held transfer goes on. The program's level 3
        /// request "is reset at the end of the first level 3 interrupt to occur after it has been
        /// set" (page B-34), so one made by this same Output stays.
        /// </summary>
        private void ResetLevel3(bool requestAgain)
        {
            _level3 = false;
            _programLevel3 = requestAgain;
            _programAbort = false;
            _chaining = false;
            _commandRegister = (ushort)(_commandRegister & ~Type2CommandRegister.Nonstandard);
            ShowRequests();
            if (!_operation || (_status & (S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd)) != 0) return;

            // Write IPL's first control word, or the next one after a zero count override.
            if (_transfer && !_zeroCountHold) return;
            if (!_transfer && (_commandRegister & Type2CommandRegister.WriteIpl) != 0) _writeIplFetch = true;
            _zeroCountHold = false;
            _transfer = true;
            _controller.StartService();
        }

        /// <summary>Ask for level 1.</summary>
        private void RequestLevel1()
        {
            _level1 = true;
            ShowRequests();
        }
    }
}
