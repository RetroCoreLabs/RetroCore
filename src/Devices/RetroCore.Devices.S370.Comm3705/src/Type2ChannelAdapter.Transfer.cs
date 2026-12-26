//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.S370Channel;
using RetroCore.CPU.IBM3705;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>The control words and the data cycle steals (GC30-3004-6 pages 10-5 to 10-7; SY27-0107-6 pages 9-270 to 9-430).</summary>
    public sealed partial class Type2ChannelAdapter
    {
        /// <summary>The inbound control word address register; 10000 hex after the last word below 64K.</summary>
        private uint _inCwar;

        /// <summary>The outbound control word address register; 10000 hex after the last word below 64K.</summary>
        private uint _outCwar;

        /// <summary>The INCWAR valid latch.</summary>
        private bool _inValid;

        /// <summary>The OUTCWAR valid latch.</summary>
        private bool _outValid;

        /// <summary>The data address.</summary>
        private uint _csar;

        /// <summary>Bytes left of the control word.</summary>
        private int _count;

        /// <summary>The kind of the control word: 0 Out, 1 Out Stop, 2 In, 3 TIC.</summary>
        private int _kind;

        /// <summary>The control word chains.</summary>
        private bool _controlWordChains;

        /// <summary>The zero count override latch.</summary>
        private bool _zeroCountOverride;

        /// <summary>Waiting for the program after a zero count override.</summary>
        private bool _zeroCountHold;

        /// <summary>A control word of this command has been fetched and is being worked on.</summary>
        private bool _controlWordLoaded;

        /// <summary>
        /// Write IPL's first control word is due: set when the program resets level 3 for the
        /// command. SY27-0107-6 page 9-340: the fetch is set by "X'05' Write IPL CMD" and "End L3
        /// Intrpt", without "CWAR Valid", which only gates Read and Write (page 9-440).
        /// </summary>
        private bool _writeIplFetch;

        /// <summary>The protect key user number of CA-1 (GC30-3004-6 page 5-4).</summary>
        private const int ProtectKeyUser = 1;

        /// <summary>Gets a value indicating whether a cycle steal is due: a control word or data to move.</summary>
        internal bool NeedsService => _transfer && !_zeroCountHold && _ending == S370UnitStatus.None
            && (_controlWordLoaded || _writeIplFetch || (IsInbound ? _inValid : _outValid));

        /// <summary>Gets a value indicating whether this is a model J to L: long control words, byte X of CSAR in X'53'.</summary>
        private bool LongAddresses => _cpu.Profile.Model == Ibm3705Model.Ibm3705IIModelsJToL;

        /// <summary>Gets a value indicating whether the running command moves data to the 3705.</summary>
        private bool IsInbound => (_commandRegister & Type2CommandRegister.Read) == 0;

        /// <summary>One turn of the channel and storage: a control word, or a halfword of data.</summary>
        /// <returns>The storage cycles taken.</returns>
        internal int Service()
        {
            if (!_controlWordLoaded) return FetchControlWord();
            return IsInbound ? MoveIn() : MoveOut();
        }

        /// <summary>Fetch a control word with two cycle steals.</summary>
        private int FetchControlWord()
        {
            _writeIplFetch = false;
            bool inbound = IsInbound;
            uint address = inbound ? _inCwar : _outCwar;
            if (address > 0xFFFF)
            {
                Fail(Type2Check.InvalidCwar);
                return 0;
            }

            if (_cpu.CycleStealRead(address, out ushort first) != Ibm3705CycleStealResult.Ok
                || _cpu.CycleStealRead(address + 2, out ushort second) != Ibm3705CycleStealResult.Ok)
            {
                Fail(Type2Check.CycleStealAddress);
                return 2;
            }

            uint word = ((uint)first << 16) | second;
            SetCwar(inbound, address + 4);
            bool zeroCountOverride;
            uint data;
            if (LongAddresses)
            {
                _count = (int)(word >> 24);
                _kind = (int)(word >> 22) & 3;
                zeroCountOverride = (word & 0x00200000) != 0;
                _controlWordChains = (word & 0x00100000) != 0;
                data = word & 0xFFFFF;

                // In IPL mode the adapter forces two high-order count bits on (figure 10-2).
                if (_cpu.IplPhase == 3) _count |= 0x300;
            }
            else
            {
                _kind = (int)(word >> 30);
                zeroCountOverride = (word & 0x20000000) != 0;
                _controlWordChains = (word & 0x10000000) != 0;
                _count = (int)(word >> 18) & 0x3FF;
                data = word & 0x3FFFF;
            }

            _commandRegister = (ushort)((_commandRegister & ~Type2CommandRegister.ControlWordKinds) | (Type2CommandRegister.Out >> _kind));
            if (_kind == 3)
            {
                _count = 0;
                TransferInChannel(inbound, data);
                return 2;
            }

            if (inbound) _inValid = _controlWordChains;
            else _outValid = _controlWordChains;
            _zeroCountOverride = zeroCountOverride;
            _csar = data;
            if ((_kind == 2) != inbound || _count == 0)
            {
                Fail(Type2Check.InvalidControlWord);
                return 2;
            }

            _controlWordLoaded = true;
            return 2;
        }

        /// <summary>A transfer in channel control word (page 10-7): the next control word is at its address.</summary>
        private void TransferInChannel(bool inbound, uint address)
        {
            if (!_controlWordChains || (address & 1) != 0)
            {
                _cpu.NotBuilt("a TIC control word without the chain flag or with an odd address (the manuals do not say what happens)");
            }

            SetCwar(inbound, address);
            if (address > 0xFFFF) Fail(Type2Check.InvalidCwar);
        }

        /// <summary>Set a control word address register.</summary>
        private void SetCwar(bool inbound, uint address)
        {
            if (inbound) _inCwar = address;
            else _outCwar = address;
        }

        /// <summary>A halfword (or the odd byte at an end) to the channel.</summary>
        private int MoveOut()
        {
            if (_cpu.CycleStealRead(_csar & ~1u, out _dataBuffer) != Ibm3705CycleStealResult.Ok)
            {
                Fail(Type2Check.CycleStealAddress);
                return 1;
            }

            if ((_csar & 1) == 0)
            {
                if (!PutByte((byte)(_dataBuffer >> 8))) return 1;
                if (_count == 0)
                {
                    EndOfControlWord();
                    return 1;
                }
            }

            if (!PutByte((byte)_dataBuffer)) return 1;
            if (_count == 0) EndOfControlWord();
            return 1;
        }

        /// <summary>A byte to the channel; false when the channel stopped.</summary>
        private bool PutByte(byte value)
        {
            if (!_path!.TryPutByte(value))
            {
                ChannelStop();
                return false;
            }

            _count--;
            _csar++;
            return true;
        }

        /// <summary>A halfword (or the odd byte at an end) from the channel.</summary>
        private int MoveIn()
        {
            byte value;
            uint address = _csar;
            if ((address & 1) == 0 && _count > 1)
            {
                if (!_path!.TryTakeByte(out value))
                {
                    ChannelStop();
                    return 0;
                }

                _dataBuffer = (ushort)((value << 8) | (_dataBuffer & 0xFF));
                _count--;
                _csar++;
                if (!_path.TryTakeByte(out value))
                {
                    // The channel stopped after the first byte: only that one is stored.
                    if (Store(_cpu.CycleStealWriteByte(address, (byte)(_dataBuffer >> 8), ProtectKeyUser))) ChannelStop();
                    return 1;
                }

                _dataBuffer = (ushort)((_dataBuffer & 0xFF00) | value);
                _count--;
                _csar++;
                if (!Store(_cpu.CycleStealWrite(address, _dataBuffer, ProtectKeyUser))) return 1;
            }
            else
            {
                if (!_path!.TryTakeByte(out value))
                {
                    ChannelStop();
                    return 0;
                }

                _dataBuffer = (address & 1) == 0 ? (ushort)((value << 8) | (_dataBuffer & 0xFF)) : (ushort)((_dataBuffer & 0xFF00) | value);
                _count--;
                _csar++;
                if (!Store(_cpu.CycleStealWriteByte(address, value, ProtectKeyUser))) return 1;
            }

            if (_count == 0) EndOfControlWord();
            return 1;
        }

        /// <summary>Look at a store's result.</summary>
        private bool Store(Ibm3705CycleStealResult result)
        {
            if (result == Ibm3705CycleStealResult.Ok) return true;
            Fail(Type2Check.CycleStealAddress);
            return false;
        }

        /// <summary>The count is exhausted (GC30-3004-6 page 10-7; SY27-0107-6 pages 9-270 and 9-290).</summary>
        private void EndOfControlWord()
        {
            _controlWordLoaded = false;
            if (_zeroCountOverride)
            {
                // Level 3 without status; the transfer goes on when the program resets it.
                _zeroCountHold = true;
                RequestLevel3();
            }
            else if (!_controlWordChains)
            {
                End(S370UnitStatus.ChannelEnd);
            }
            else if (_kind == 1)
            {
                End(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd);
            }
        }

        /// <summary>The channel takes or has no more data: channel end, then level 3.</summary>
        private void ChannelStop()
        {
            _channelStop = true;
            End(S370UnitStatus.ChannelEnd);
        }

        /// <summary>The adapter found an error: sense, level 1 and unit check (pages 10-10 and B-26).</summary>
        private void Fail(ushort check)
        {
            _check |= check;
            SetSense(Type2Sense.InterventionRequired);
            RequestLevel1();
            End(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck);
        }
    }
}
