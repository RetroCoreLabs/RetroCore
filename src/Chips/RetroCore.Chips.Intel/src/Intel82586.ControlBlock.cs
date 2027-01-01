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
    // Initialization, the system control block (SCB) and the interrupt.
    public sealed partial class Intel82586
    {
        private bool _channelAttention;
        private bool _initialized;
        private bool _working;
        private uint _base;
        private ushort _scbOffset;
        private ushort _events;

        private uint Scb => Address(_scbOffset);

        // The chip looks for a channel attention before each command block (RM 2.7.1).
        private void Work()
        {
            if (_working || _resetPin || DmaRead == null || DmaWrite == null) return;
            _working = true;
            try
            {
                StartRound();
                while (!BusInhibited)
                {
                    if (_channelAttention)
                    {
                        _channelAttention = false;
                        if (_initialized) AnswerChannelAttention();
                        else Initialize();
                    }
                    else if (_commandUnit != R.CUS_ACTIVE || !ExecuteNextCommand())
                    {
                        break;
                    }
                }
            }
            finally
            {
                _working = false;
            }
        }

        // The first channel attention after a reset (RM 3.1.3).
        private void Initialize()
        {
            // SYSBUS is read as a byte; the width it gives holds from the next access on.
            _byteBus = (ReadByteFromMemory(R.SCP_ADDRESS + R.SCP_SYSBUS) & R.SYSBUS_8_BITS) != 0;
            uint iscp = ReadAddress(R.SCP_ADDRESS + R.SCP_ISCP_ADDRESS);
            _scbOffset = ReadWord(iscp + R.ISCP_SCB_OFFSET);
            _base = ReadAddress(iscp + R.ISCP_SCB_BASE);
            // Only the byte BUSY is cleared, the other half of the word stays (RM 3.1.2).
            WriteByteToMemory(iscp + R.ISCP_BUSY, 0);
            WriteWord(Scb + R.SCB_COMMAND, 0);
            if (BusInhibited) return;
            _initialized = true;
            Report(R.SCB_CX | R.SCB_CNA);
        }

        // The steps of RM 2.6.3, and the software reset of RM 2.3.2.
        private void AnswerChannelAttention()
        {
            ushort command = ReadWord(Scb + R.SCB_COMMAND);
            if (BusInhibited) return;
            if ((command & R.SCB_RESET) != 0)
            {
                // All else in the word is ignored, and there is no interrupt.
                WriteWord(Scb + R.SCB_COMMAND, 0);
                ResetChip();
                return;
            }

            // An acknowledge bit stands at the same place as its event.
            _events &= (ushort)~(command & R.SCB_EVENTS);
            int events = AcceptCommandUnitControl((ushort)(command & R.CUC_MASK));
            events |= AcceptReceiveUnitControl((ushort)(command & R.RUC_MASK));
            WriteWord(Scb + R.SCB_COMMAND, 0);
            Report(events);
        }

        // INT goes low, the status word is written, INT goes high. So a new event gives a new edge, and events
        // that are not acknowledged ask again (RM 2.3, 2.6.1, 2.6.3).
        private void Report(int newEvents)
        {
            if (BusInhibited) return;
            SetInterruptPin(false);
            _events |= (ushort)newEvents;
            WriteWord(Scb + R.SCB_STATUS, (ushort)(_events | _commandUnit | _receiveUnit));
            if (_events != 0) SetInterruptPin(true);
        }

        // The chip reads the counter, adds one and writes it back; FFFFH stays (RM 2.3.1).
        private void CountError(int counter)
        {
            ushort count = ReadWord(Scb + (uint)counter);
            if (count != ushort.MaxValue) WriteWord(Scb + (uint)counter, (ushort)(count + 1));
        }
    }
}
