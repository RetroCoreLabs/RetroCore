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
 * In sync with the git SHA 25066795caded65502be102dd9f181ccae41748b (June 28 2024)
 * 
 * license:BSD-3-Clause
 * copyright-holders:Ryan Holtz
 */
#define DEBUG_DETAIL
#define DEBUG_DETAIL_STATE // Log State changes

// Uncomment to disable SCSI timing delays for fast emulation (operations complete in 1-2 Clock calls)
// Comment out to use MAME-accurate cycle-perfect timing (requires thousands of Clock calls per operation)
#define NO_SCSI_DELAY

using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; using RetroCore.Buses.NDBus.SCSI;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


// FreeBSD NCR driver - http://fxr.watson.org/fxr/source/pci/ncr.c?v=FREEBSD-8-STABLE
// https://docs.freebsd.org/en/books/arch-handbook/scsi/

/*

                            _____   _____
                    D2   1 |*    \_/     | 48  VCC
                    D1   2 |             | 47  D3
                    D0   3 |             | 46  D4
                 RESET   4 |             | 45  D5
                   ATN   5 |             | 44  D6
                   IGS   6 |             | 43  D7
                   I/O   7 |             | 42  BSYOUT
                   C/D   8 |             | 41  SB7
                   MSG   9 |             | 40  SB6
                   ACK  10 |             | 39  SB5
                   REQ  11 |             | 38  SB4
                  /ID2  12 |  NCR 5386   | 37  SB3
                  /ID1  13 |             | 36  SB2
                  /ID0  14 |             | 35  SB1
                   ARB  15 |             | 34  SB9
                   CLK  16 |             | 33  SBP
                BSY IN  17 |             | 32  SELOUT
                SEL IN  18 |             | 31  /RD
                   INT  19 |             | 30  /WR
                 /SBEN  20 |             | 29  DREQ
                   /CS  21 |             | 28  TGS
                    A0  22 |             | 27  /DACK
                    A1  23 |             | 26  A3
                   GND  24 |_____________| 25  A2



*/

namespace RetroCore.Chips.Ncr.SCSI.NCR5386
{
    public partial class NCR5386SCSI : SCSIDevice
    {

        // timout constants (in nanoseconds)
        const int SCSI_ARB_DELAY = 2_400;
        const int SCSI_BUS_CLEAR = 800;
        const int SCSI_BUS_FREE = 800;
        const int SCSI_BUS_SETTLE = 400;
        const int SCSI_BUS_SKEW = 10;
        const int SCSI_RST_HOLD = 25_000;
        const int SCSI_SEL_TIMEOUT = 250_000_000;


        // Event handler for Interrupts
        public delegate void InterruptEvent(byte intr);
        public event InterruptEvent? OnInterrupt;
        public event InterruptEvent? OnDataRequest;

        Registers regs;
        bool m_int_state = false;
        bool m_dreq_state = false;



        public NCR5386SCSI(SCSIBus bus, byte controller_id, int clockspeed) : base(bus, controller_id, clockspeed)
        {
            base.device_name = "NCR5386";

            SetLogFilter(LogMask.LOG_COMMAND);

            regs = new Registers();

            // Reset the chip
            CommandChipReset();

            regs.diag_status_reg = DiagnosticStatusFlags.SelfDiagnosticComplete;
        }

        /// <summary>
        /// Return true if the Chip is currently disabled
        /// </summary>
        /// <returns></returns>
        public bool ChipDisabled()
        {
            return (regs.ChipState == ChipState.ChipDisabled);
        }


        private void GenerateInterrupt(byte intr)
        {
            if (OnInterrupt != null)
            {
                Log($"Generating interrupt 0x{intr:X2}");
                OnInterrupt(intr);
            }
        }

        private void GenerateDataRequest(bool state)
        {
            if (OnDataRequest != null)
            {
                OnDataRequest((byte)(state ? 1 : 0));
            }
        }


        internal override void Clock()
        {
            if (regs.timerEnabled)
            {
                if (regs.timerTicks <= 0)
                {
                    regs.timerEnabled = false;
                    // step state machine
                    int delay = StepState();

                    // check for data stall
                    if (delay < 0)
                    {
                        return;
                    }


                    // Coonvert NanoSecond's to Clock ticks
                    delay = CalcTimeToTicks(delay, TimeScale.NanoSecond);

                    // repeat until idle
                    if (regs.CurrentState != State.IDLE)
                        //regs.AdjustTimer(CalcTimeToTicks(delay, TimeScale.MicroSecond));
                        regs.AdjustTimer(delay);
                }
                else
                    regs.timerTicks--;
            }
        }



        /// <summary>
        /// Base class override to Reset the device
        /// </summary>
        public override void DeviceReset()
        {
            CommandChipReset();
            if (scsi_bus != null)
            {

                // monitor all control lines (device has no RST line)
                SCSIControl p = SCSIControl.S_ALL & ~SCSIControl.S_RST;
                scsi_bus.ControlWait(scsi_refid, p, p);
            }
            UpdateInt();
        }



        /// <summary>
        /// Base class override to Start the device
        /// </summary>
        public override void DeviceStart()
        {
        }

        /// <summary>
        /// Base class override to inform me that SCSI control lines has changed
        /// </summary>
        public override void scsi_ctrl_changed()
        {
            if (scsi_bus is null) return;

            SCSIControl ctrl = (SCSIControl)(scsi_bus.ControlRead());

            if ((ctrl.HasFlag(SCSIControl.S_BSY)) && !(ctrl.HasFlag(SCSIControl.S_SEL)))
            {

#if DEBUG_DETAIL_STATE
                string busflags = "";
                if (ctrl.HasFlag(SCSIControl.S_REQ))
                    busflags += " REQ";

                if (ctrl.HasFlag(SCSIControl.S_ACK))
                    busflags += " ACK";


                LogMasked(LogMask.LOG_CONTROL, $"scsi_ctrl_changed [{ctrl}] phase {base.ScsiPhaseDescription[(byte)(ctrl & SCSIControl.S_PHASE_MASK)]}{busflags}");
#endif

                if (regs.CurrentState != State.IDLE)
                    regs.AdjustTimer(0);
            }
            else if (ctrl.HasFlag(SCSIControl.S_BSY))
            {
#if DEBUG_DETAIL_STATE
                LogMasked(LogMask.LOG_CONTROL, $"scsi_ctrl_changed [{ctrl}] arbitration/selection");
#endif
            }
            else
            {
#if DEBUG_DETAIL_STATE
                LogMasked(LogMask.LOG_CONTROL, $"scsi_ctrl_changed [{ctrl}] BUS FREE");
#endif
                if (regs.ChipState == ChipState.Initiator)
                {
                    regs.ChipState = ChipState.Disconnected;
                    regs.int_reg |= InterruptRegisterFlags.Disconnected;
                    UpdateInt();
                }
            }
        }


        #region External Chip Interface

        /// <summary>
        /// Write to NCR 5386 registers
        /// </summary>
        /// <param name="address"></param>
        /// <param name="value"></param>
        public void Write(byte address, byte value)
        {
            SCSIRegisters r = (SCSIRegisters)(address & 0x0F);

#if DEBUG_DETAIL
            Log($"Write to {r} value {Numeric.Num2Str(value)}");
#endif

            switch (r)
            {
                case SCSIRegisters.DataRegister:
                    WriteDataRegister(value);
                    break;
                case SCSIRegisters.CommandRegister:
                    WriteCommandRegister(value);
                    break;
                case SCSIRegisters.ControlRegister:
                    WriteControlRegister(value);
                    break;

                case SCSIRegisters.DestinationID:
                    regs.destinationID = (byte)(value & 0x07);
                    break;

                case SCSIRegisters.AuxilaryStatus:
                    Log("Unexpected - Write to AuxilaryStatus");
                    // Readonly register ?
                    break;

                case SCSIRegisters.IDRegister: // its normally readonly, and set by pins on the chip..
                    WriteIDRegister(value); ;
                    break;

                case SCSIRegisters.InterruptRegister:
                    Log("Unexpected - Write to InterruptRegister");
                    break;


                case SCSIRegisters.SourceID:
                    regs.sourceID = (SourceIDFlags)value;
                    break;

                case SCSIRegisters.DataRegisterII:
                    WriteDataRegisterII(value);
                    break;

                case SCSIRegisters.DiagnosticStatus:

                    break;
                case SCSIRegisters.TransferCounterMSB:
                    regs.SetTransferCounterMSB(value);
                    break;

                case SCSIRegisters.TransferCounterMiddleByte:
                    regs.SetTransferCounterMIB(value);
                    break;

                case SCSIRegisters.TransferCounterLSB:
                    regs.SetTransferCounterLSB(value);

                    break;
                case SCSIRegisters.Reserved:
                    Log("Reserved / invalid cmd");
                    regs.int_reg |= InterruptRegisterFlags.InvalidCommand;
                    UpdateInt();
                    break;

                default:
                    break;
            }
        }



        /// <summary>
        /// Read from NCR 5386 registers
        /// </summary>
        /// <param name="address"></param>
        /// <returns></returns>
        public byte Read(byte address) => ReadRegister(address, peek: false);

        /// <summary>
        /// The byte a read of a register would give, with nothing in the chip changed.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte Peek(byte address) => ReadRegister(address, peek: true);

        /// <summary>
        /// The one place where a register number is turned into a byte, for a read and for a look.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <param name="peek">
        /// True for a look: nothing in the chip changes and nothing is logged.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        private byte ReadRegister(byte address, bool peek)
        {
            byte value = 0;
            SCSIRegisters r = (SCSIRegisters)(address & 0x0F);

            switch (r)
            {
                case SCSIRegisters.DataRegister:
                    if (peek)
                    {
                        value = scsi_bus != null ? regs.m_dat : (byte)0;
                    }
                    else if (scsi_bus != null)
                    {
                        if (regs.aux_status_reg.HasFlag(AuxilaryStatusRegisterFlags.DataRegisterFull))
                        {
                            regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;

                            if (regs.CurrentState != State.IDLE)
                                regs.AdjustTimer(0);
                        }
                        else
                            Log("ERROR: data register empty");

                        value = regs.m_dat;
                    }
                    break;
                case SCSIRegisters.CommandRegister:
                    value = peek ? (byte)regs.command_reg_flags : ReadCommandRegister();
                    break;

                case SCSIRegisters.ControlRegister:
                    value = peek ? (byte)regs.ctrl_reg : ReadControlRegister();

                    break;

                case SCSIRegisters.DestinationID:
                    value = regs.destinationID;
#if DEBUG_DETAIL // DEBUG_DETAIL_PLUS_DESCRIPTION					
                    if (!peek) Log($"Read Destination ID 0x{value:X4}");
#endif
                    break;

                case SCSIRegisters.AuxilaryStatus:

                    AuxilaryStatusRegisterFlags aux = regs.aux_status_reg;

                    // Ronny 22.03.2024
                    // MUST be updated always, if not ND SINTRAN and tools doesnt work
                    if (!peek || scsi_bus != null)
                    //if (regs.int_reg != 0)
                    {
                        // latch current phase
                        SCSIControl ctrl = (SCSIControl)scsi_bus.ControlRead();

                        if (ctrl.HasFlag(SCSIControl.S_MSG))
                            aux |= AuxilaryStatusRegisterFlags.MSG;
                        if (ctrl.HasFlag(SCSIControl.S_CTL))
                            aux |= AuxilaryStatusRegisterFlags.CD;
                        if (ctrl.HasFlag(SCSIControl.S_INP))
                            aux |= AuxilaryStatusRegisterFlags.IO;
                    }
                    value = (byte)aux;

#if DEBUG_DETAIL // DEBUG_DETAIL_PLUS_DESCRIPTION
                    string rauxDescription = "";

                    if ((value & 1 << 1) != 0) rauxDescription += "[Transfer Counter Zero] ";
                    if ((value & 1 << 2) != 0) rauxDescription += "[Paused ] ";
                    if ((value & 1 << 3) != 0)
                        rauxDescription += "[I/o=In] ";
                    else
                        rauxDescription += "[i/O=Out] ";

                    if ((value & 1 << 4) != 0)
                        rauxDescription += "[C/d=Command] ";
                    else
                        rauxDescription += "[c/D=Data] ";

                    if ((value & 1 << 5) != 0) rauxDescription += "[MSG] ";

                    Phase p = regs.GetCurrentPhase();
                    rauxDescription += $"[Phase: {(int)p}-{p}]";

                    if ((value & 1 << 6) != 0) rauxDescription += "[Parity Error] ";
                    if ((value & 1 << 7) != 0) rauxDescription += "[Data Register Full] ";

                    if (!peek && !string.IsNullOrEmpty(rauxDescription))
                        Log($"Read Axuilary Status 0x{value:X2}=> {rauxDescription}");
#endif
                    break;


                case SCSIRegisters.IDRegister:
                    value = ReadIDRegister();

                    break;

                case SCSIRegisters.InterruptRegister:
                    value = peek ? (byte)regs.int_reg : ReadInterruptRegister();
                    break;

                case SCSIRegisters.SourceID:
                    value = (byte)regs.sourceID;
                    break;
                case SCSIRegisters.DataRegisterII:
                    break;
                case SCSIRegisters.DiagnosticStatus:
                    value = (byte)regs.diag_status_reg;
                    break;
                case SCSIRegisters.TransferCounterMSB:
                    value = regs.GetTransferCounterMSB();
                    break;
                case SCSIRegisters.TransferCounterMiddleByte:
                    value = regs.GetTransferCounterMIB();
                    break;
                case SCSIRegisters.TransferCounterLSB:
                    value = regs.GetTransferCounterLSB();
                    break;
                case SCSIRegisters.Reserved:
                    break;
                default:
                    break;
            }



#if DEBUG_DETAIL
            if (!peek) Log($"Read from {r} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }



        public byte dma_read()
        {

            byte data = regs.m_dat;

            regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;
            set_dreq(false);

            regs.AdjustTimer(0);
            return data;
        }


        public void dma_write(byte data)
        {
            regs.m_dat = data;
            regs.aux_status_reg |= AuxilaryStatusRegisterFlags.DataRegisterFull;
            set_dreq(false);

            regs.AdjustTimer(0);
        }

        #endregion External Chip Interface

        #region DataRegister #0


        /// <summary>
        /// Write to the data register
        /// </summary>
        /// <param name="value"></param>
        private void WriteDataRegister(byte value)
        {

            Log($"Write Data: {value:X2}");

            if (regs.aux_status_reg.HasFlag(AuxilaryStatusRegisterFlags.DataRegisterFull))
            {
                Log("Data register full");
            }
            else
            {
                regs.m_dat = value;

                regs.aux_status_reg |= AuxilaryStatusRegisterFlags.DataRegisterFull;
                if (regs.CurrentState != State.IDLE)
                    regs.AdjustTimer(0);
            }


            switch (regs.CurrentState)
            {
                case State.DIAGNOSTIC:
                    regs.m_dat = value;


                    DiagnosticStatusFlags diag_command = (DiagnosticStatusFlags)((byte)regs.command_reg_flags & (byte)DiagnosticStatusFlags.DIAGNOSTIC_COMMAND_STATUS_MASK);
                    switch (diag_command)
                    {
                        case DiagnosticStatusFlags.TurnaroundMiscompareInitial:
                            regs.aux_status_reg |= AuxilaryStatusRegisterFlags.DataRegisterFull;

                            regs.diag_status_reg = DiagnosticStatusFlags.SelfDiagnosticComplete;

                            if (Parity.IsOddParity(value))
                                regs.diag_status_reg |= DiagnosticStatusFlags.TurnaroundGoodParity;

                            Log($"Diagnostic w/Compare Initial Data 0x{value:X2}");

                            break;
                        case DiagnosticStatusFlags.TurnaroundMiscompareFinal:
                            regs.diag_status_reg = DiagnosticStatusFlags.SelfDiagnosticComplete;
                            regs.aux_status_reg |= AuxilaryStatusRegisterFlags.DataRegisterFull;
                            Log($"Diagnostic w/Compare finale Data 0x{value:X2}");

                            break;
                        case DiagnosticStatusFlags.TurnaroundGoodParity:
                            regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.ParityError;
                            regs.aux_status_reg |= AuxilaryStatusRegisterFlags.DataRegisterFull;

                            regs.diag_status_reg = (DiagnosticStatusFlags.SelfDiagnosticComplete | DiagnosticStatusFlags.TurnaroundGoodParity);
                            Log($"Diagnostic w/good parity Data 0x{value:X2}");
                            break;
                        case DiagnosticStatusFlags.TurnaroundBadParity:
                            regs.aux_status_reg |= AuxilaryStatusRegisterFlags.ParityError | AuxilaryStatusRegisterFlags.DataRegisterFull;

                            regs.diag_status_reg = (DiagnosticStatusFlags.SelfDiagnosticComplete | DiagnosticStatusFlags.TurnaroundBadParity);
                            Log($"Diagnostic w/bad parity Data 0x{value:X2}");
                            break;
                        default:
                            break;
                    }

                    regs.CurrentState = State.IDLE;
                    regs.int_reg |= InterruptRegisterFlags.FunctionComplete;

                    UpdateInt();
                    break;

                default:
                    break;
            }
        }



        private void WriteDataRegisterII(byte value)
        {

        }

        #endregion DataRegister


        #region Command Register - #1


        private byte ReadCommandRegister()
        {

            // The Command Register can be read , but the chip resets the Command Register when it sets an interrupt.
            // Therefore, you cannot guarentee that the data in the register will be correct after loading an
            // Interrupting command or enabling Selection or Reselection.
            //
            // To be safe, a copy of the last command issued must be stored in the ND-100 memory.Immediate commands are not stored.
            byte value = (byte)regs.command_reg_flags;

#if DEBUG_DETAIL // DEBUG_DETAIL_PLUS_DESCRIPTION

            CommandCode cc = (CommandCode)(value & (byte)(CommandRegisterFlags.COMMAND_CODE_MASK));
            string rncomDescription = $"[Command Code : {cc}] ";

            if ((value & 1 << 6) != 0) rncomDescription += "[Single Byte Transfer] ";
            if ((value & 1 << 7) != 0) rncomDescription += "[DMAMode ] ";


            if (!string.IsNullOrEmpty(rncomDescription))
                Log($"Read Command Register 0x{value:X4}=> {rncomDescription}");

#endif

            return value;
        }

        private void WriteCommandRegister(byte value)
        {

            regs.command_reg_flags = (CommandRegisterFlags)value;
            regs.command_code = (CommandCode)((byte)CommandRegisterFlags.COMMAND_CODE_MASK & value);


#if DEBUG_DETAIL // or ?  DEBUG_DETAIL_PLUS_DESCRIPTION
            //Log($"Received command '{command_code.ToString()}' with flags '0x{(byte)command_flags:X2}'");

            string wndatDescription = "";

            wndatDescription += $"[CommandCode {regs.command_code})] ";
            if (regs.command_reg_flags.HasFlag(CommandRegisterFlags.SingleByteTransfer)) wndatDescription += "[Single-byte transfer] ";
            if (regs.command_reg_flags.HasFlag(CommandRegisterFlags.DMAMode)) wndatDescription += "[DMA Mode] ";

            Log($"Writing Command Register 0x{value:X4}=> {wndatDescription}");
#endif

            //// Is it an interrupting command ?
            if (regs.command_code >= CommandCode.SelectWithATN)
            {
                regs.aux_status_reg &= AuxilaryStatusRegisterFlags.Paused;
                regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;
            }

            // Immediate commands, except for Pause, generate results within three clock cycles from the time the Command Register is loaded.
            if ((regs.command_code < CommandCode.SelectWithATN) || (regs.command_code == CommandCode.Diagnostic))
            {
                ExecuteLoadedCommand(true); //Immediate execution

            }
            else
            {

                regs.CommandCodeLoaded = true;
                regs.AdjustTimer(2); // triger "MoveState" after 2 clock ticks
            }
        }


        #endregion


        #region Control Register - #2

        /// <summary>
        /// Write Control register
        /// </summary>
        /// <param name="value"></param>
        private void WriteControlRegister(byte value)
        {
            regs.ctrl_reg = (ControlRegisterFlags)(value & (byte)ControlRegisterFlags.CONTROL_REGISTER_MASK);
            regs.ControlRegisterWritten = true;

#if DEBUG_DETAIL // or DEBUG_DETAIL_PLUS_DESCRIPTION
            string wncntDescription = "";

            if ((value & 1 << 0) != 0) wncntDescription += "[Select Enable] ";
            if ((value & 1 << 1) != 0) wncntDescription += "[Reselect Enable] ";
            if ((value & 1 << 2) != 0) wncntDescription += "[Parity Enable] ";
            if ((value & 1 << 3) != 0) wncntDescription += "[Phase valid on REQ] ";
            if ((value & 1 << 4) != 0) wncntDescription += "[Reserved for synchronized Operation] ";

            if (!string.IsNullOrEmpty(wncntDescription))
                Log($"Writing Control Register 0x{value:X4}=> {wncntDescription}");

#endif
        }

        /// <summary>
        /// Read Control Register		
        /// </summary>
        /// <returns></returns>
        private byte ReadControlRegister()
        {
            byte value = (byte)regs.ctrl_reg;

#if DEBUG_DETAIL // DEBUG_DETAIL_PLUS_DESCRIPTION
            string rncntDescription = "";

            if ((value & 1 << 0) != 0) rncntDescription += "[Select Enable] ";
            if ((value & 1 << 1) != 0) rncntDescription += "[Reselect Enable] ";
            if ((value & 1 << 2) != 0) rncntDescription += "[Parity Enable] ";
            if ((value & 1 << 3) != 0) rncntDescription += "[Phase valid on REQ] ";
            if ((value & 1 << 4) != 0) rncntDescription += "[Reserved for synchronized Operation] ";

            if (!string.IsNullOrEmpty(rncntDescription))
                Log($"Read Controller Register 0x{value:X4}=> {rncntDescription}");

#endif
            return value;
        }

        #endregion Control register


        #region Destination ID Register - #3
        private byte ReadDestinationIDRegister()
        {
            byte value = regs.destinationID;

            return value;
        }
        #endregion Destination ID Register #3


        #region Auxilary Status Register - #4

        #endregion Auxilary Status Register #4

        #region ID Register #5
        private void WriteIDRegister(byte value)
        {
            regs.id_register = value;
        }

        private byte ReadIDRegister()
        {
            return regs.id_register;
        }
        #endregion ID Register #5


        #region Interrupt Register #6
        private byte ReadInterruptRegister()
        {

            byte value = (byte)regs.int_reg;


#if DEBUG_DETAIL // or DEBUG_DETAIL_PLUS_DESCRIPTION
            string ritrgDescription = "";

            if ((value & 1 << 0) != 0) ritrgDescription += "[Function Complete] ";
            if ((value & 1 << 1) != 0) ritrgDescription += "[Bus Service] ";
            if ((value & 1 << 2) != 0) ritrgDescription += "[Disconnected ] ";
            if ((value & 1 << 3) != 0) ritrgDescription += "[Selected] ";
            if ((value & 1 << 4) != 0) ritrgDescription += "[Reselected] ";
            if ((value & 1 << 5) != 0) ritrgDescription += "[Testability] ";
            if ((value & 1 << 6) != 0) ritrgDescription += "[Invalid Command] ";
            if ((value & 1 << 7) != 0) ritrgDescription += "[Not used] ";

            if (!string.IsNullOrEmpty(ritrgDescription))
                Log($"Read Interrupt Register 0x{value:X2}=> {ritrgDescription}");
#endif
            // Clear parity error
            regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.ParityError;

            // Clear after read
            regs.int_reg = 0;

            UpdateInt();

            if (regs.CurrentState != State.IDLE)
                regs.AdjustTimer(0);

            return value;
        }

        internal void InitiateResetSCSIBus()
        {
            if (scsi_bus is null) return;
            scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL); // clear all
            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_RST, SCSIControl.S_RST);
            scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL); // clear all


        }

        internal bool SCSI_BSY()
        {
            if (scsi_bus is null) return false;
            SCSIControl ctrl = (SCSIControl)(scsi_bus.ControlRead());
            return ctrl.HasFlag(SCSIControl.S_BSY);
        }

        internal bool SCSI_REQ()
        {
            if (scsi_bus is null) return false;
            SCSIControl ctrl = (SCSIControl)(scsi_bus.ControlRead());
            return ctrl.HasFlag(SCSIControl.S_REQ);

        }

        internal bool SCSI_ACK()
        {
            if (scsi_bus is null) return false;
            SCSIControl ctrl = (SCSIControl)(scsi_bus.ControlRead());
            return ctrl.HasFlag(SCSIControl.S_ACK);
        }
        #endregion Interrupt Register
    }
}
