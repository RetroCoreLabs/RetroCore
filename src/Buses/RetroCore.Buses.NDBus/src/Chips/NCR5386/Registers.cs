//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5385.cpp
//   license:BSD-3-Clause, copyright-holders:Ryan Holtz
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/* This is a port of the C++ class ncr5385.cpp from MAME
 * https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5385.cpp
 * 
 * license:BSD-3-Clause
 * copyright-holders:Ryan Holtz
 */

using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; using RetroCore.Buses.NDBus.SCSI;

namespace RetroCore.Chips.Ncr.SCSI.NCR5386
{
    public class Registers
    {

        //internal Timer state_timer;
        public bool timerEnabled;
        public int timerTicks;


        public byte m_dat;

        /// <summary>
        /// ENable timer ticks to trigger State Machine Handling
        /// </summary>
        /// <param name="ticks"></param>
        public void AdjustTimer(int ticks)
        {
            timerEnabled = true;
            timerTicks = ticks;
            //timerTicks = 100;
        }

        /// <summary>
        /// Current ChipState
        /// </summary>
        internal ChipState ChipState;


        /// <summary>
        /// StateMachine State
        /// </summary>
        public State CurrentState;


        internal Phase GetCurrentPhase()
        {
            byte state = 0;
            if (aux_status_reg.HasFlag(AuxilaryStatusRegisterFlags.IO)) state = (byte)(state | 1 << 0);
            if (aux_status_reg.HasFlag(AuxilaryStatusRegisterFlags.CD)) state = (byte)(state | 1 << 1);
            if (aux_status_reg.HasFlag(AuxilaryStatusRegisterFlags.MSG)) state = (byte)(state | 1 << 2);

            return (Phase)state;
        }

        internal void SetCurrentPhase(Phase newP)
        {
            byte state = (byte)(newP);


            // IO
            if ((state & 1 << 0) != 0)
            {
                aux_status_reg |= AuxilaryStatusRegisterFlags.IO;
            }
            else
            {
                aux_status_reg &= ~AuxilaryStatusRegisterFlags.IO;
            }

            //CD
            if ((state & 1 << 1) != 0)
            {
                aux_status_reg |= AuxilaryStatusRegisterFlags.CD;
            }
            else
            {
                aux_status_reg &= ~AuxilaryStatusRegisterFlags.CD;
            }

            // MSG
            if ((state & 1 << 2) != 0)
            {
                aux_status_reg |= AuxilaryStatusRegisterFlags.MSG;
            }
            else
            {
                aux_status_reg &= ~AuxilaryStatusRegisterFlags.MSG;
            }

        }



        /// <summary>
        /// Register #0 - Data Register
        /// The Data Register is used to transfer SCSI commands, data, status and message bytes between ND-100 and the SCSI bus.
        /// This is an 8-bit register, which is doubly buffered in order to support maximum throughput.
        ///
        /// In the non-DMA mode, ND~100 reads from(writes to) the Data Register.
        /// One bit has been included in the Auxiliary Status Register to indicate when the Data Register is full.
        ///
        /// In the DMA mode, the DMA logic reads from (writes to) the Data Register.
        /// The SCSI bus reads from or writes to the Data Register when the chip is connected as an initiator or
        /// target and the bus is in one of the information-transfer phases.
        /// </summary>
        internal byte[] DataBuffer; //Its an 8 bit register
        internal int bufferPointer = 0;

        /// <summary>
        /// Register #1 - Command Register
        /// 
        /// This 8 - bit register is used to enable certain modes of operation for the SCSI Protocol Controller.
        /// </summary>
        public CommandRegisterFlags command_reg_flags;

        /// <summary>
        /// The loaded command code
        /// </summary>
        internal CommandCode command_code;

        /// <summary>
        /// Set
        /// </summary>
        internal bool CommandCodeLoaded;

        /// <summary>
        /// Register #2 - Control Register
        /// </summary>
        public ControlRegisterFlags ctrl_reg;

        /// <summary>
        /// Set when the control register is written, cleared on DeviceClear
        /// </summary>
        internal bool ControlRegisterWritten;

        /// <summary>
        /// Register #3 - DestinationID
        /// </summary>
        public byte destinationID;


        /// <summary>
        /// Register #4 - Auxilary Status Register
        /// </summary>
        public AuxilaryStatusRegisterFlags aux_status_reg;


        /// <summary>
        /// Set when the non-interrupting command has requested a pause, will set Aux_Paused to true if able to stop the ongoing interruping command
        /// </summary>
        internal bool PauseRequested;


        /// <summary>
        /// Register #5  - IDRegister
        /// </summary>
        internal byte id_register;

        /// <summary>
        /// Register #6 - Interrupt Register
        /// </summary>
        public InterruptRegisterFlags int_reg;


        /// <summary>
        /// Register #7 - SourceID
        /// 
        /// The Source ID Register is an 8-hit read-only register containing the 3-bit emooded ID of the last device that selected or reselected the chip.
        /// </summary>
        internal SourceIDFlags sourceID;


        /// <summary>
        /// Register #9 - Diagnostic Status
        ///
        /// The Diagnostic Status Register is an 68-bit readonly register indicating the result of self-diagnostics and the last diagnostic command issued to the chip.
        /// </summary>
        public DiagnosticStatusFlags diag_status_reg;

        #region Transfer Counter

        /// <summary>
        /// Transfer Counter
        /// 
        /// Register 12,13 and 14
        ///
        ///
        /// An even number of bytes to be transfered is loaded in the register. The register is decremented by two for each word that is taken from or sent to the nd-100
        ///
        /// The transfer counter consists of three 8-bit register/counters.It is used by the chip for Send, Receive and Transfer commands that require more than a single byte of data to be transferred.
        /// It can also be used with Select and Reselect commands to set a timeout for no response.
        ///
        /// For Send, Receive and Transfer commands where single-byte transfers have not been specified, the transfer counter specifies the maximum mumber of bytes to be sent or received before interrupting.
        /// The transfer counter must be loaded prior to issuing the command.
        ///
        /// When single-byte transfer is specified, the chip neither uses nor alters the transfer counter.
        /// To facilitate servicing interrupts for commands that use the transfer counter, a bit is provided in the Auxiliary Status Register to indicate when the transfer counter is zero.
        ///
        /// For Select and Reselect commands, the transfer counter specifies the number of time intervals (1024 CLK periods) that the chip waits before automatically aborting the command
        /// due to no response (BSY) from the destination device.
        /// The transfer counter must be loaded prior to issuing the command. If the transfer counter  is loaded with all zeros, the timeout logic in the chip is disabled, and the chip will not automatically
        /// abort the command due to no response
        /// </summary>
        public uint TransferCounter;
        internal SCSIControl phase;
        internal bool sbx;





        // --- WRITE ---

        /// <summary>
        /// Set TransfercCounter MSB
        /// </summary>
        /// <param name="b"></param>
        public void SetTransferCounterMSB(byte b)
        {
            uint part = (uint)b;
            TransferCounter = TransferCounter & 0x00_FFFF | (part << 16);
            UpdateTCAux();
        }

        /// <summary>
        /// Set TransferCounter Middle Byte
        /// </summary>
        /// <param name="b"></param>
        public void SetTransferCounterMIB(byte b)
        {
            uint part = (uint)b;
            TransferCounter = TransferCounter & 0xFF_00_FF | (part << 8);
            UpdateTCAux();
        }
        /// <summary>
        /// Set TransferCounter LSB
        /// </summary>
        /// <param name="b"></param>
        public void SetTransferCounterLSB(byte b)
        {
            uint part = (uint)b;
            TransferCounter = TransferCounter & 0xFF_FF_00 | part;
            UpdateTCAux();
        }

        /// <summary>
        /// Update AUX register bits for transfercounter
        /// </summary>
        void UpdateTCAux()
        {
            if (TransferCounter == 0)
            {
                aux_status_reg |= AuxilaryStatusRegisterFlags.TransferCounterZero;
            }
            else
            {
                aux_status_reg &= ~AuxilaryStatusRegisterFlags.TransferCounterZero;
            }
        }

        // --- READ ---

        /// <summary>
        /// Get TransferCounter MSB
        /// </summary>
        public byte GetTransferCounterMSB()
        {
            return (byte)((TransferCounter >> 16) & 0xFF);
        }

        /// <summary>
        /// Get TransferCounter Middle Byte
        /// </summary>
        public byte GetTransferCounterMIB()
        {
            return (byte)((TransferCounter >> 8) & 0xFF);
        }
        /// <summary>
        /// Get TransferCounter LSB
        /// </summary>
        public byte GetTransferCounterLSB()
        {
            return (byte)(TransferCounter & 0xFF);
        }
        #endregion Transfer Counter		
    }
}
