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
    // The receive unit: its control commands, the address check, the frame descriptors and the buffers.
    public sealed partial class Intel82586
    {
        // Shorter frames are thrown away without a word (RM 3.2, Min-Frame-Length).
        private const int ShortestFrame = 6;

        // As many buffer descriptors of ten bytes as the 64K segment holds. A list that is longer is a ring.
        private const int MaxReceiveDescriptors = 0x10000 / 10;

        // Error bits in the status of a frame descriptor (DS page 1-26).
        private const ushort FrameCrcError = 0x0800;
        private const ushort FrameOutOfBuffers = 0x0200;
        private const ushort FrameTooShort = 0x0080;

        private ushort _receiveUnit;
        private ushort _currentFrameDescriptor;
        private ushort _nextBufferDescriptor;
        private bool _buffersUsedUp;
        private byte[] _received = new byte[1536];

        // RM 2.3.3 and 2.5.4; DS page 1-13. Gives the events that follow.
        private ushort AcceptReceiveUnitControl(ushort control)
        {
            bool wasReady = _receiveUnit == R.RUS_READY;
            switch (control)
            {
                case R.RUC_START:
                    _currentFrameDescriptor = ReadWord(Scb + R.SCB_RFA_OFFSET);
                    // The first frame descriptor has the head of the list of free buffers (RM 2.5.2).
                    _nextBufferDescriptor = ReadWord(Address(_currentFrameDescriptor) + R.FD_RBD_OFFSET);
                    _buffersUsedUp = false;
                    SetUpFrameDescriptor();
                    return 0;
                case R.RUC_RESUME:
                    if (_receiveUnit == R.RUS_SUSPENDED) SetUpFrameDescriptor();
                    return 0;
                case R.RUC_SUSPEND:
                    if (!wasReady) return 0;
                    _receiveUnit = R.RUS_SUSPENDED;
                    return R.SCB_RNR;
                case R.RUC_ABORT:
                    _receiveUnit = R.RUS_IDLE;
                    return wasReady ? R.SCB_RNR : (ushort)0;
                default:
                    // 5 to 7 do the same as NOP (RM 2.3).
                    return 0;
            }
        }

        // B is set when the descriptor is made ready for a frame (RM 2.5.2).
        private void SetUpFrameDescriptor()
        {
            WriteWord(Address(_currentFrameDescriptor) + R.FD_STATUS, R.FD_B);
            _receiveUnit = R.RUS_READY;
        }

        // A frame with its check sequence. True when it is put in memory.
        private bool ReceiveFrame(ReadOnlySpan<byte> frame)
        {
            if (!_initialized || BusInhibited || frame.Length < ShortestFrame) return false;
            if (!AddressIsForUs(frame)) return false;
            int fields = FieldsInBuffers ? 0 : (2 * AddressLength) + 2;
            int dataLength = frame.Length - CheckSequenceLength - fields;
            if (dataLength < 0) return false;

            _receiveCrc = Intel82586Crc.Compute(frame, ShortCrc);
            bool crcIsGood = Intel82586Crc.IsGood(_receiveCrc, ShortCrc);
            bool tooShort = frame.Length < _configuration[ConfigMinFrameLength];
            ushort errors = (ushort)((crcIsGood ? 0 : FrameCrcError) | (tooShort ? FrameTooShort : 0));
            _receiveStatus = errors;

            // The counters take frames that are for this station and long enough, in every state (DS page 1-11,
            // RM 2.3). Frames here are whole bytes, so there is no alignment error.
            if (!crcIsGood && !tooShort) CountError(R.SCB_CRCERRS);
            if (_receiveUnit != R.RUS_READY)
            {
                if (_receiveUnit == R.RUS_NO_RESOURCES && errors == 0) CountError(R.SCB_RSCERRS);
                return false;
            }

            // The descriptor and the buffers of a bad frame are used again (RM 3.2, Save-Bad Frame).
            if (errors != 0 && !SaveBadFrames) return false;
            return StoreFrame(frame, fields, dataLength, errors);
        }

        // RM 7.2.2, DS page 1-18.
        private bool AddressIsForUs(ReadOnlySpan<byte> frame)
        {
            ReadOnlySpan<byte> address = frame[..AddressLength];
            if (Promiscuous) return true;
            _receiveCrc = Intel82586Crc.Compute(address, ShortCrc);
            if (address.Length != 0 && address.IndexOfAnyExcept((byte)0xFF) < 0)
            {
                return (_configuration[ConfigFilter] & ConfigBroadcastDisable) == 0;
            }

            if (address.SequenceEqual(_individualAddress.AsSpan(0, address.Length))) return true;
            return (address[0] & 1) != 0 && ((_multicastFilter >> HashBit(_receiveCrc)) & 1) != 0;
        }

        private bool StoreFrame(ReadOnlySpan<byte> frame, int fields, int dataLength, ushort errors)
        {
            uint descriptor = Address(_currentFrameDescriptor);
            if (!BuffersHold(dataLength))
            {
                if (!SaveBadFrames)
                {
                    // The frame is lost for want of buffers, and the descriptor stays unused.
                    CountError(R.SCB_RSCERRS);
                    WriteWord(descriptor + R.FD_STATUS, 0);
                    _receiveUnit = R.RUS_NO_RESOURCES;
                    Report(R.SCB_RNR);
                    return false;
                }

                errors |= FrameOutOfBuffers;
            }

            // The addresses and the length field stand in the descriptor without gaps (RM 2.5.2, note 2).
            WriteBytes(descriptor + FrameFieldsOffset, frame[..fields]);
            ushort firstBuffer = dataLength > 0 ? _nextBufferDescriptor : R.OFFSET_NONE;
            if (firstBuffer != R.OFFSET_NONE) FillBuffers(frame.Slice(fields, dataLength));
            WriteWord(descriptor + R.FD_RBD_OFFSET, firstBuffer);
            WriteWord(descriptor + R.FD_STATUS, (ushort)(R.FD_C | (errors == 0 ? R.FD_OK : errors)));
            EndOfFrame(descriptor);
            return !BusInhibited;
        }

        // Looks ahead in the list of free buffers.
        private bool BuffersHold(int length)
        {
            ushort descriptor = _nextBufferDescriptor;
            for (int i = 0; length > 0 && i < MaxReceiveDescriptors; i++)
            {
                if (descriptor == R.OFFSET_NONE) return false;
                uint address = Address(descriptor);
                ushort size = ReadWord(address + R.RBD_EL_SIZE);
                length -= size & R.RBD_SIZE_MASK;
                descriptor = (size & R.RBD_EL) != 0 ? R.OFFSET_NONE : ReadWord(address + R.RBD_NEXT_BD_OFFSET);
            }

            return length <= 0;
        }

        // RM 2.5.3. What does not fit in the last buffer is lost.
        private void FillBuffers(ReadOnlySpan<byte> data)
        {
            bool last = false;
            for (int i = 0; !last && i < MaxReceiveDescriptors; i++)
            {
                _usedBufferDescriptor = _nextBufferDescriptor;
                uint address = Address(_usedBufferDescriptor);
                _usedBufferSize = ReadWord(address + R.RBD_EL_SIZE);
                int count = Math.Min(_usedBufferSize & R.RBD_SIZE_MASK, data.Length);
                WriteBytes(ReadAddress(address + R.RBD_BUFFER_ADDRESS), data[..count]);
                data = data[count..];
                _buffersUsedUp = (_usedBufferSize & R.RBD_EL) != 0;
                _nextBufferDescriptor = _buffersUsedUp ? R.OFFSET_NONE : ReadWord(address + R.RBD_NEXT_BD_OFFSET);
                last = data.Length == 0 || _nextBufferDescriptor == R.OFFSET_NONE;
                _usedBufferCount = (ushort)count;
                WriteWord(address + R.RBD_STATUS, (ushort)((last ? R.RBD_EOF : 0) | R.RBD_F | count));
            }
        }

        // RM table 2.2 and DS page 1-11: the end of either list counts before S.
        private void EndOfFrame(uint descriptor)
        {
            ushort command = ReadWord(descriptor + R.FD_COMMAND);
            _currentFrameDescriptor = ReadWord(descriptor + R.FD_LINK_OFFSET);
            int events = R.SCB_FR;
            if ((command & R.FD_EL) != 0 || _buffersUsedUp)
            {
                _receiveUnit = R.RUS_NO_RESOURCES;
                events |= R.SCB_RNR;
            }
            else
            {
                // The next frame descriptor gets the head of the free buffers.
                WriteWord(Address(_currentFrameDescriptor) + R.FD_RBD_OFFSET, _nextBufferDescriptor);
                if ((command & R.FD_S) != 0)
                {
                    _receiveUnit = R.RUS_SUSPENDED;
                    events |= R.SCB_RNR;
                }
                else
                {
                    SetUpFrameDescriptor();
                }
            }

            Report(events);
        }
    }
}
