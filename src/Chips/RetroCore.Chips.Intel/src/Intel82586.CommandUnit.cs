//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   DS = Intel 82586 IEEE 802.3 Ethernet LAN Coprocessor, data sheet, order number 231246-007
//   RM = Intel 82586 Reference Manual, Advance Information, order number 210891-002
//

using R = RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Intel
{
    // The command unit: its control commands, the command list and the eight commands.
    public sealed partial class Intel82586
    {
        // TDR result: LNK-OK with a time of all ones, no echo (RM 4.6).
        private const ushort TdrNoFault = 0x87FF;

        // External loopback takes a frame of up to 18 bytes with its check sequence (RM 3.2).
        private const int ExternalLoopbackLimit = 18;

        // As many buffer descriptors of eight bytes as the 64K segment holds. A list that is longer is a ring.
        private const int MaxTransmitDescriptors = 0x10000 / 8;
        private const int MaxFrameLength = 0x10000;

        private ushort _commandUnit;
        private ushort _nextCommandBlock;
        private int _roundMark;
        private int _roundSteps;
        private int _roundLimit;
        private byte[] _sent = new byte[1536];
        private int _sentLength;

        // RM 2.3.3 and 2.4.4; DS page 1-13. Gives the events that follow.
        private ushort AcceptCommandUnitControl(ushort control)
        {
            bool wasActive = _commandUnit == R.CUS_ACTIVE;
            switch (control)
            {
                case R.CUC_START:
                    _nextCommandBlock = ReadWord(Scb + R.SCB_CBL_OFFSET);
                    _commandUnit = R.CUS_ACTIVE;
                    StartRound();
                    return 0;
                case R.CUC_RESUME:
                    if (_commandUnit == R.CUS_SUSPENDED) _commandUnit = R.CUS_ACTIVE;
                    return 0;
                case R.CUC_SUSPEND:
                    if (!wasActive) return 0;
                    _commandUnit = R.CUS_SUSPENDED;
                    return R.SCB_CNA;
                case R.CUC_ABORT:
                    _commandUnit = R.CUS_IDLE;
                    return wasActive ? R.SCB_CNA : (ushort)0;
                default:
                    // 5 to 7 do the same as NOP (RM 2.3).
                    return 0;
            }
        }

        // One command block (RM 2.4.2). False when the list is a ring and has had its turn.
        private bool ExecuteNextCommand()
        {
            if (RoundIsOver(_nextCommandBlock)) return false;
            _currentCommandBlock = _nextCommandBlock;
            uint block = Address(_currentCommandBlock);
            ushort command = ReadWord(block + R.CB_COMMAND);
            WriteWord(block + R.CB_STATUS, R.CB_B);
            ushort result = ExecuteCommand(command, block);
            // C and B change in one write (RM 2.4.2).
            WriteWord(block + R.CB_STATUS, (ushort)(R.CB_C | result));
            _nextCommandBlock = ReadWord(block + R.CB_LINK_OFFSET);
            if (BusInhibited) return false;
            if ((command & R.CB_CMD_MASK) == R.CMD_TRANSMIT) _lastTransmitStatus = result;

            // RM table 2.1: EL counts before S.
            int events = (command & R.CB_I) != 0 ? R.SCB_CX : 0;
            if ((command & R.CB_EL) != 0)
            {
                _commandUnit = R.CUS_IDLE;
                events |= R.SCB_CNA;
            }
            else if ((command & R.CB_S) != 0)
            {
                _commandUnit = R.CUS_SUSPENDED;
                events |= R.SCB_CNA;
            }

            if (events != 0) Report(events);
            return true;
        }

        private ushort ExecuteCommand(ushort command, uint block)
        {
            switch (command & R.CB_CMD_MASK)
            {
                case R.CMD_IA_SETUP:
                    ReadBytes(block + R.CB_PARAMETERS, _individualAddress.AsSpan(0, AddressLength));
                    return R.CB_OK;
                case R.CMD_CONFIGURE:
                    Configure(block + R.CB_PARAMETERS);
                    return R.CB_OK;
                case R.CMD_MC_SETUP:
                    SetUpMulticast(block + R.CB_PARAMETERS);
                    return R.CB_OK;
                case R.CMD_TRANSMIT:
                    return Transmit(block);
                case R.CMD_TDR:
                    _tdrResult = TdrNoFault;
                    WriteWord(block + R.CB_PARAMETERS, TdrNoFault);
                    return R.CB_OK;
                case R.CMD_DUMP:
                    Dump(command, block);
                    return R.CB_OK;
                default:
                    // NOP does nothing. DIAGNOSE tests counters for the waiting time after a collision (RM 4.8);
                    // they are not here, and nothing in them can fail.
                    return R.CB_OK;
            }
        }

        // The list of addresses becomes 64 bits; bits 2 to 7 of the CRC of an address point to its bit
        // (DS page 1-18).
        private void SetUpMulticast(uint parameters)
        {
            int count = ReadWord(parameters) & MulticastCountMask;
            int length = AddressLength;
            Span<byte> address = stackalloc byte[MaxAddressLength];
            address = address[..length];
            _multicastFilter = 0;
            if (length == 0) return;
            uint entry = parameters + 2;
            for (int left = count; left >= length; left -= length)
            {
                ReadBytes(entry, address);
                _transmitCrc = Intel82586Crc.Compute(address, ShortCrc);
                _multicastFilter |= 1UL << HashBit(_transmitCrc);
                entry += (uint)length;
            }
        }

        // RM 4.5; DS pages 1-9 and 1-19. Gives the status bits.
        private ushort Transmit(uint block)
        {
            _sentLength = 0;
            int addressLength = AddressLength;
            if (!FieldsInBuffers)
            {
                uint fields = block + R.TRANSMIT_DESTINATION_ADDRESS;
                AppendFromMemory(fields, addressLength);
                _individualAddress.AsSpan(0, addressLength).CopyTo(_sent.AsSpan(_sentLength));
                _sentLength += addressLength;
                // The length field follows the address without a gap (RM 4.5, note 1).
                AppendFromMemory(fields + (uint)addressLength, 2);
            }

            if (!AppendBuffers(ReadWord(block + R.TRANSMIT_TBD_OFFSET)) || BusInhibited)
            {
                return R.TRANSMIT_DMA_UNDERRUN;
            }

            Send();
            return R.CB_OK;
        }

        // The data of a frame, buffer by buffer (RM 2.4.3). False when the list does not hold a frame.
        private bool AppendBuffers(ushort descriptor)
        {
            // No descriptor is a frame without data, but not when the addresses should be in the data.
            if (descriptor == R.OFFSET_NONE) return !FieldsInBuffers;
            for (int i = 0; i < MaxTransmitDescriptors && descriptor != R.OFFSET_NONE; i++)
            {
                uint address = Address(descriptor);
                _transmitCount = ReadWord(address + R.TBD_EOF_ACT_COUNT);
                _transmitDescriptor = descriptor;
                _transmitNext = ReadWord(address + R.TBD_NEXT_BD_OFFSET);
                _transmitBuffer = ReadAddress(address + R.TBD_BUFFER_ADDRESS);
                int count = _transmitCount & R.TBD_ACT_COUNT_MASK;
                // A first buffer shorter than an address ends in an underrun (RM 4.5, note 3).
                if (i == 0 && FieldsInBuffers && count < AddressLength) return false;
                if (_sentLength + count > MaxFrameLength) return false;
                AppendFromMemory(_transmitBuffer, count);
                if ((_transmitCount & R.TBD_EOF) != 0) return true;
                descriptor = _transmitNext;
            }

            return false;
        }

        // The way out: back to the receiver, to the cable, or both (RM 3.2, loopback).
        private void Send()
        {
            if (!NoCrcInsertion)
            {
                GrowSent(CheckSequenceLength);
                Intel82586Crc.Append(_sent.AsSpan(0, _sentLength + CheckSequenceLength), _sentLength, ShortCrc);
                _sentLength += CheckSequenceLength;
            }

            _transmitCrc = 0;
            ReadOnlySpan<byte> frame = _sent.AsSpan(0, _sentLength);
            bool internalLoopback = (_configuration[ConfigFormat] & ConfigInternalLoopback) != 0;
            bool externalLoopback = (_configuration[ConfigFormat] & ConfigExternalLoopback) != 0;
            if (!internalLoopback && !FrontEndLoopback) SendToCable(frame);
            if (internalLoopback || (externalLoopback && frame.Length <= ExternalLoopbackLimit)) ReceiveFrame(frame);
        }

        // Every other station throws away a frame whose check sequence, made by the software, is wrong.
        private void SendToCable(ReadOnlySpan<byte> frame)
        {
            if (!Intel82586Crc.IsGood(Intel82586Crc.Compute(frame, ShortCrc), ShortCrc)) return;
            byte[] packet = frame[..^CheckSequenceLength].ToArray();
            OnPacketTransmit?.Invoke(packet, packet.Length);
        }

        private void AppendFromMemory(uint address, int count)
        {
            GrowSent(count + MaxAddressLength);
            ReadBytes(address, _sent.AsSpan(_sentLength, count));
            _sentLength += count;
        }

        private void GrowSent(int room)
        {
            if (_sentLength + room > _sent.Length) Array.Resize(ref _sent, Math.Max(_sent.Length * 2, _sentLength + room));
        }

        // A list may be a ring (RM 2.4.2), which the chip follows until the CPU ends it. One round ends at a block
        // marked earlier in it; the mark moves on after 1, 2, 4, ... blocks, so it gets into any ring.
        private void StartRound()
        {
            _roundMark = -1;
            _roundSteps = 0;
            _roundLimit = 1;
        }

        private bool RoundIsOver(ushort block)
        {
            if (block == _roundMark) return true;
            if (_roundSteps == _roundLimit)
            {
                _roundMark = block;
                _roundSteps = 0;
                _roundLimit *= 2;
            }

            _roundSteps++;
            return false;
        }
    }
}
