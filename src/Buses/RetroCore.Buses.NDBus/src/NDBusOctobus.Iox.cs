//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // What the ND-100 reads and writes with IOX.
    public partial class NDBusOctobus
    {
        #region IOX Read

        /// <summary>
        /// Read from Octobus interface register
        /// </summary>
        /// <param name="address">Register offset (0-7)</param>
        /// <returns>Register value</returns>
        public override ushort Read(int address) => ReadRegister(address, peek: false);

        /// <inheritdoc/>
        public override ushort Peek(int address) => ReadRegister(address, peek: true);

        /// <summary>
        /// The one place where a register number is turned into a word, for a read and for a look.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <param name="peek">
        /// True for a look: nothing in the card changes and nothing is logged.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        private ushort ReadRegister(int address, bool peek)
        {
            if (address < 0 || address > 7)
            {
#if DEBUG_DETAIL
                if (!peek) Log($"Read: Invalid register offset {address}");
#endif
                return 0;
            }

            Register reg = (Register)address;
            ushort value = 0;
            bool isOutputController = address >= OutputControllerOffset;
            string strRegisterDescription = "";

            switch (reg)
            {
                // INPUT CONTROLLER READ REGISTERS (even addresses)
                case Register.InputReadData:
                    // +0 (100400) - Read received data from FIFO
                    // Reading pops data from the receive FIFO
                    if (peek && _receiveFifo.Count > 0)
                    {
                        value = _receiveFifo.Peek();
                    }
                    else if (_receiveFifo.Count > 0)
                    {
                        value = _receiveFifo.Dequeue();
                        _inputDataRegister = value;

                        // Update FIFO status bits after read
                        UpdateReceiveFifoStatus();

                        // The freed FIFO slot lets a busy-retried frame land
                        // (models the sender's hardware retry after Ack=10)
                        PumpBusyRetryQueue();

                        // LEVEL-SENSITIVE input interrupt: as long as the receive
                        // FIFO still holds unread data, the input controller keeps
                        // requesting the level-13 interrupt. Re-latch the request FF
                        // here so a driver that reads ONE frame per interrupt (TPE's
                        // octobus receive ISR) is re-entered for the next frame and
                        // drains the whole multibyte reply. Without this, a burst of
                        // reply frames that all arrive before the CPU services the
                        // interrupt collapses onto the single latched FF (IDENT
                        // clears it once), so only the first frame is ever read and
                        // the reply is lost -> "No answer from Octobus station 10"
                        // (TPE OCTOBUS B00 test 4/5). This is timing-robust: it does
                        // not depend on how the frame arrivals are spaced in time.
                        if (_receiveFifo.Count > 0)
                            RaiseInputEvent();
                    }
                    else
                    {
                        // FIFO empty - return last value read (or 0)
                        value = (ushort)(_inputDataRegister & 0xFFFF);
                    }
                    break;

                case Register.InputReadStatus:
                    // +2 (100402) - Read input status
                    // CRITICAL: Used by OCSTART for presence detection (T:=HDEV+2)
                    // If interface present, IOX succeeds (A=0)
                    value = (ushort)_inputStatus;

                    // Bits 13:8 are the card's OWN station number - a STATIC hardware
                    // thumbwheel readback (PCB 3096 TH3/TH4), NOT the source of a
                    // received frame. Byte-verified from the TPE OCTOBUS B00 carve
                    // [CARVE-ANSWER-OCTOBUS-STATION-NUMBER-2026-07-18 Q1/Q3, ram:d704
                    // = read +2, AND 0x3F00, SHR 8]: TPE reads its own station here
                    // (stored to ctx[6], printed as LIST-HARDWARE-CONFIGURATION
                    // "STATION NO."), requires the field correct right after an input
                    // master-clear with the FIFO EMPTY (the Clear-Device check
                    // demands +2 == station<<8 | speed<<4 | 0x04), and cross-checks
                    // it against the SOURCE station of a self-loopback frame (which
                    // lives in +0's bits 13:8, not here). So force the own station
                    // statically, frame-independent. The per-frame source lives in
                    // the +0 data word.
                    value = (ushort)((value & ~0x3F00) | ((_stationAddress & 0x3F) << 8));

                    strRegisterDescription = ((ReceiveStatusBits)value).ToString();
                    break;

                // OUTPUT CONTROLLER READ REGISTERS (even addresses)
                case Register.OutputReadData:
                    // +4 (100404) - Read output data
                    value = (ushort)(_outputDataRegister & 0xFFFF);
                    break;

                case Register.OutputReadStatus:
                    // +6 (100406) - Read output status
                    // CRITICAL: Used by CH5CPUPRESENT for SAMSON detection
                    // Bit 3 = ReadyForTransfer (wait in loop: WHILE A NBIT 3)
                    // A read is just a read - does not change state
                    value = (ushort)_outputStatus;
                    strRegisterDescription = _outputStatus.ToString();
                    break;
            }

#if DEBUG_DETAIL
            string controller = isOutputController ? "Output" : "Input";
            if (!peek) Log($"Read [{reg}] ({controller}) = {Numeric.Num2Str(value)} {strRegisterDescription}");
#endif

            return value;
        }

        #endregion

        #region IOX Write

        /// <summary>
        /// Write to Octobus interface register
        /// </summary>
        /// <param name="address">Register offset (0-7)</param>
        /// <param name="value">Value to write</param>
        public override void Write(int address, ushort value)
        {
            if (address < 0 || address > 7)
            {
#if DEBUG_DETAIL
                Log($"Write: Invalid register offset {address}");
#endif
                return;
            }

            Register reg = (Register)address;
            bool isOutputController = address >= OutputControllerOffset;
            string writeTxt;
            string writeDetail = "";

#if DEBUG_DETAIL
            string controller = isOutputController ? "Output" : "Input";
            writeTxt = $"Write [{reg}] ({controller}) = {Numeric.Num2Str(value)}";
#endif

            switch (reg)
            {
                // INPUT CONTROLLER WRITE REGISTERS (odd addresses)
                case Register.InputWriteData:
                    // +1 (100401) - Write data to input controller
                    _inputDataRegister = (_inputDataRegister & 0xFFFF0000) | value;
                    break;

                case Register.InputWriteControl:
                    // +3 (100403) - Write control register (DCONT)
                    // OCSTART: T:=HDEV+DCONT; 20; *IOXT (clear interface with value 020 octal)
                    _inputControl = (ControlWordBits)value;
                    writeDetail = _inputControl.ToString();

                    ProcessControlChange(_inputControl, isInput: true);
                    break;

                // OUTPUT CONTROLLER WRITE REGISTERS (odd addresses)
                case Register.OutputWriteCommand:
                    // +5 (100405) - Write command (CMMACLE, CMACONT)
                    // CH5CPUPRESENT: T:=100405; A\/CMMACLE; *IOXT
                    ProcessCommand(value, isInput: false);
                    break;

                case Register.OutputWriteControl:
                    // +7 (100407) - Write control register for output controller
                    // This is DCONT (+3) relative to output controller base (100404)
                    // Same as InputWriteControl but for output side
                    // Handles: InterruptEnable, Reset, MasterClear, etc.
                    // Does NOT trigger data transmission - that's done via +5 (OutputWriteCommand)
                    _outputControl = (ControlWordBits)value;
                    writeDetail = _outputControl.ToString();

                    // Process control bits (interrupt enable, reset, etc.) for OUTPUT
                    ProcessControlChange(_outputControl, isInput: false);
                    break;
            }

#if DEBUG_DETAIL
            Log($"{writeTxt} {writeDetail}");
#endif
        }

        #endregion
    }
}
