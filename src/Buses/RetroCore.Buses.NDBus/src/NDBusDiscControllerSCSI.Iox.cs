//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL_PLUS_DESCRIPTION

using System;
using System.Diagnostics;
using System.Runtime.InteropServices.Marshalling;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; using RetroCore.Buses.NDBus.SCSI;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Chips.Ncr.SCSI.NCR5386;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // What the ND-100 reads and writes with IOX.
    public partial class NDBusDiscControllerSCSI
    {
        /// <summary>
        /// IOX Read from SCSI controller
        /// </summary>
        /// <param name="address">Register offset</param>
        /// <returns></returns>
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
            Register r = (Register)address;
            ushort rval = 0;

            switch (r)
            {
                case Register.RLMAR:
                    rval = regs.MemoryAddressLSB;

                    if (regs.testMode && !peek)
                        TestModeCycle();

                    break;

                case Register.REDAT:
                    // Read Data.
                    // Alignment 2026-07-17 (matches nd100x deviceSCSI.c and the ND doc):
                    // REDAT/WRDAT back a SINGLE 16-bit Data Register, not a ring buffer.
                    // The "count address registers" test operation reads back here the word
                    // that test-mode DMA latched from ND memory (WCONT test + read direction).
                    // The old 1KW ring (DataBuffer[readbufferPointer]) was never fed by the
                    // test-mode DMA path and diverged from the documented behaviour.
                    rval = regs.ReadWriteData;
#if DEBUG_DATATRANSFER
					if (!peek) Log($"{base.MemoryName}: Read REDAT value = {rval:X4}");
#endif


                    break;


                case Register.RSTAU:
                    /*
					Bits
					0	Enabled Interrupt (from control word bit 0)
					1	not used
					2	Busy (Active)
					3	Ready for transfer
					4	Or of errors (only bit 11)
					5	Reset on SCSI bus					(*)
					6	NCR 5386 disabled
					7	Single ended SCSI driver selected
					8	Data request from NCR 5386
					9	Interrupt from NCR 5386			(*)
					10	Data acknowledge to NCR 5386
					11	BERROR (ND-100 Bus DMA error)	(*)
					12	BSY from the SCSI bus.
					13	REQ from the SCSI bus
					14	ACK from the SCSI bus
					15	Differential SCSI receivers selected


					Unused bits are set to zero.
					(*) Gives Interrupt to ND-100 if bit O (Enable Interrupt) is set.

					*/
                    if (regs.interruptEnabled) rval |= 1 << 0;
                    if (regs.active) rval |= 1 << 2;
                    if (regs.readyForTransfer) rval |= 1 << 3;
                    if (regs.dmaError) rval |= 1 << 4 | 1 << 11;
                    if (regs.resetOnSCSIBus) rval |= 1 << 5;

                    if (ncr5386.ChipDisabled()) rval |= 1 << 6;

                    // 7- single ended driver??
                    if (regs.DataRequestFromNCR5386) rval |= 1 << 8;
                    if (regs.InterruptFromNCR5386) rval |= 1 << 9;
                    if (regs.DataAcknowledgeToNCR5386) rval |= 1 << 10;

                    // 11 - BERROR: set together with bit 4 above
                    if (ncr5386.SCSI_BSY()) rval |= 1 << 12;
                    if (ncr5386.SCSI_REQ()) rval |= 1 << 13;
                    if (ncr5386.SCSI_ACK()) rval |= 1 << 14;
                    // 15- differential SCSI ??


                    // HARDWARE-CORRECT (aligned with nd100x deviceSCSI.c): reading RSTAU does
                    // NOT acknowledge the NCR interrupt. The NCR INT latch is cleared only by
                    // reading the chip Interrupt Register (RITRG), below. Clearing it here (an
                    // earlier "A/B-TEST" edit) dropped the completion edge on the RSTAU-polled
                    // multi-phase WRITE path, so SINTRAN's driver lost the "operation done"
                    // interrupt and re-issued the same SCSICommands.Write6 forever.
                    // (Do NOT clear InterruptFromNCR5386 on RSTAU read.)

                    // DIAG: log which SINTRAN routine (runtime PC/PIL) is polling RSTAU, so the
                    // driver's runtime address can be located (carved octal addrs don't map 1:1).
                    if (ScsiTrace && !peek)
                        Log($"[SCSI-TRACE] RSTAU read val=0x{rval:X4} by ND-100 PC=0x{RetroCore.CPU.ND100.CpuND100.DiagCurrentPC:X4} PIL={RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL}");

#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    string statusDescription = "";

                    if ((rval & 1 << 0) != 0) statusDescription += "[Interrupt Enabled] ";
                    if ((rval & 1 << 2) != 0) statusDescription += "[Active] ";
                    if ((rval & 1 << 3) != 0) statusDescription += "[Ready For Transfer] ";
                    if ((rval & 1 << 4) != 0) statusDescription += "[Hardware Error] "; // DMA ERROR
                    if ((rval & 1 << 5) != 0) statusDescription += "[Reset on SCSI bus *] ";
                    if ((rval & 1 << 6) != 0) statusDescription += "[NCR 5386 disabled] ";
                    if ((rval & 1 << 7) != 0) statusDescription += "[Single ended SCSI driver selected] ";
                    if ((rval & 1 << 8) != 0) statusDescription += "[Data request from NCR 5386] ";
                    if ((rval & 1 << 9) != 0) statusDescription += "[Interrupt from NCR 5386 *] ";
                    if ((rval & 1 << 10) != 0) statusDescription += "[Data acknowledge to NCR 5386] ";
                    if ((rval & 1 << 11) != 0) statusDescription += "[BERROR (ND-100 Bus DMA error) *]";
                    if ((rval & 1 << 12) != 0) statusDescription += "[BSY from the SCSI bus] ";
                    if ((rval & 1 << 13) != 0) statusDescription += "[REQ from the SCSI bus] ";
                    if ((rval & 1 << 14) != 0) statusDescription += "[ACK from the SCSI bus] ";
                    if ((rval & 1 << 15) != 0) statusDescription += "[Differential SCSI receivers selected] ";

                    if (!peek) Log($"Reading StatusRegister = {statusDescription}");
#endif
                    break;


                case Register.RHMAR:
                    // Read Memory Address Register bits 16-23
                    rval = regs.MemoryAddressMSB;
                    break;

                case Register.RXWC_HI:
                    // This IOX is only used with the ND-3204 controller.
                    // The External Wordcount consists of 24 bits, so it has to be read in two operations.
                    rval = regs.ExternalWordcountMSB;
                    break;

                case Register.RXWC:
                    rval = regs.ExternalWordcountLSB;

                    break;
                case Register.RNDAT: // Read NCR Data Register
                    rval = ReadNcr((byte)SCSIRegisters.DataRegister, peek);

                    // TODO: FIX ??
                    //regs.bufferPointer = (regs.bufferPointer - 1) & BUdisFFER_MAX;
                    // value = regs.DataBuffer[regs.bufferPointer];
#if DEBUG_DATATRANSFER
					//Log($"{base.MemoryName}: Read offset {regs.bufferPointer} value = {value:X2}");
#endif

                    break;

                case Register.RNCOM: // Read NCR Command Register
                    rval = ReadNcr((byte)SCSIRegisters.CommandRegister, peek);
                    break;

                case Register.RNCNT: // Read NCR Control Register
                    rval = ReadNcr((byte)SCSIRegisters.ControlRegister, peek);
                    break;

                case Register.RDESI: // Read Destination ID 
                    rval = ReadNcr((byte)SCSIRegisters.DestinationID, peek);
                    break;

                case Register.RAUXS: // Read Auxilary Status register
                    rval = ReadNcr((byte)SCSIRegisters.AuxilaryStatus, peek);
                    break;

                case Register.ROIDN: // Read OWN ID register
                    rval = ReadNcr((byte)SCSIRegisters.IDRegister, peek);
                    break;

                case Register.RITRG: // Read Interrupt Register
                    rval = ReadNcr((byte)SCSIRegisters.InterruptRegister, peek);
                    // HARDWARE-CORRECT (aligned with nd100x deviceSCSI.c): reading the NCR
                    // Interrupt Register acknowledges/clears the NCR INT latch. This is the ONLY
                    // place the controller-level NCR-interrupt flag is cleared. (The chip's own
                    // int_reg is also cleared inside ncr5386.Read(InterruptRegister).)
                    if (peek) break;
                    regs.InterruptFromNCR5386 = false;
                    if (ScsiTrace) Log($"[SCSI-TRACE] RITRG read (acks NCR int) (NCR intreg=0x{rval:X4})");
                    break;

                case Register.RSOUI:  // Read Source ID 
                    rval = ReadNcr((byte)SCSIRegisters.SourceID, peek);
                    break;
                case Register.RDIST: // Read Diagnostic Status
                    rval = ReadNcr((byte)SCSIRegisters.DiagnosticStatus, peek);
                    break;

                case Register.RTCM:
                    rval = ReadNcr((byte)SCSIRegisters.TransferCounterMSB, peek);
                    break;

                case Register.RTC2:
                    rval = ReadNcr((byte)SCSIRegisters.TransferCounterMiddleByte, peek);
                    break;

                case Register.RTCL:
                    rval = ReadNcr((byte)SCSIRegisters.TransferCounterLSB, peek);
                    break;

                default:
                    break;
            }

#if DEBUG_DETAIL
			if (!peek) Logger.Log($"{base.MemoryName}: Read from {r} value {Numeric.Num2Str(rval)}", Logger.LogLevel.Device);
#endif
            if (ScsiTrace && !peek) Log($"[SCSI-TRACE] IOX R reg={r} val=0x{rval:X4} active={regs.active} intFromNCR={regs.InterruptFromNCR5386} rft={regs.readyForTransfer}");
            return rval;
        }



        /// <summary>
        /// A register of the NCR 5386, read or only looked at.
        /// </summary>
        /// <param name="register">
        /// The chip's register number.
        /// </param>
        /// <param name="peek">
        /// True for a look.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        private byte ReadNcr(byte register, bool peek) => peek ? ncr5386.Peek(register) : ncr5386.Read(register);

        /// <summary>
        /// What a read of the address register does in test mode: the address counts up by one, and
        /// with DMA enabled one memory cycle is done first, at the address just read, from or into
        /// the data register (ND-12.048 sections 4.1 and 4.2).
        /// </summary>
        /// <remarks>
        /// SINTRAN uses it in normal work. After an odd number of bytes into memory the last byte is
        /// still in the high half of the data register; the driver writes control word 150 (test, DMA,
        /// to memory) and reads the address register, "FORCE LAST BYTE TO MEMORY".
        /// </remarks>
        private void TestModeCycle()
        {
            bool answered = true;
            if (regs.DMAEnable)
            {
                uint address = regs.MAR;
                if (regs.WriteNDMemory)
                {
                    answered = TryDMAWrite(address, regs.ReadWriteData);
                    Log($"DMA Write to {Numeric.Num2Str(address)} value {Numeric.Num2Str(regs.ReadWriteData)}");
                }
                else
                {
                    answered = TryDMARead(address, out ushort data);
                    if (answered) regs.ReadWriteData = data;
                    Log($"DMA Read from {Numeric.Num2Str(address)} value {Numeric.Num2Str(data)}");
                }
            }
            regs.IncrementMarRegister();
            if (!answered) DmaFailed();
        }

        /// <summary>
        /// IOX Write to SCSC controller
        /// </summary>
        /// <param name="address">Register offset</param>
        /// <param name="value">Value to write to register</param>
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
#if DEBUG_DETAIL
			Logger.Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif
            if (ScsiTrace) Log($"[SCSI-TRACE] IOX W reg={r} val=0x{value:X4} active={regs.active} intFromNCR={regs.InterruptFromNCR5386} rft={regs.readyForTransfer}");

            switch (r)
            {
                case Register.WLMAR:
                    regs.MemoryAddressLSB = value;
                    break;

                case Register.WRDAT: // Write Data

#if DEBUG_DATATRANSFER
					Logger.Log($"{base.MemoryName}: Write WRDAT value = {value:X4}", Logger.LogLevel.Device);
#endif
                    // Alignment 2026-07-17 (matches nd100x deviceSCSI.c and the ND doc):
                    // WRDAT loads the single Data Register that test-mode DMA writes to ND
                    // memory ("data is taken from the Data Register"). The old ring buffer
                    // (DataBuffer[bufferPointer]) was never read by the test-mode DMA path,
                    // so a WRDAT + WCONT(test,write) sequence wrote a stale/zero word.
                    regs.ReadWriteData = value;
                    break;

                case Register.WCONT:  // Write CONTROL WORD (on 3201 controller) 
                    /*
					Bits
						O Enable Interrupt (to control word bit 0)
						1 not used
						2 Activate
						3 Test
						4 Clear Device
						5 ND-100 DMA enable
						6 Write ND-100 Memory
						7 not used
						8 not used, must be zero
						9 not used, must be zero
						10 Reset SCSI to bus
						11-15 not used
					*/


#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    string controlDescription = "";

                    if ((value & 1 << 0) != 0) controlDescription += "[Enabled Interrupt] ";
                    if ((value & 1 << 2) != 0) controlDescription += $"[Active] "; // (command: {regs.CommandCode})] ";
                    if ((value & 1 << 3) != 0) controlDescription += "[Test mode] ";

                    if ((value & 1 << 4) != 0) controlDescription += "[Device clear] ";
                    if ((value & 1 << 5) != 0) controlDescription += "[ND-100 DMA enable] ";
                    if ((value & 1 << 6) != 0) controlDescription += "[Write ND-100 Memory] ";
                    if ((value & 1 << 10) != 0) controlDescription += "[Reset SCSI to bus] ";


                    Log($"Writing ControlWord 0x{value:X4}=> {controlDescription}");

#endif
                    regs.interruptEnabled = (value & 1 << 0) != 0; //1
                                                                   //SetInterruptStatus(regs.interruptEnabled && regs.InterruptFromNCR5386);

                    regs.active = (value & 1 << 2) != 0; // 2
                    regs.testMode = (value & 1 << 3) != 0; // 3
                    regs.DMAEnable = (value & 1 << 5) != 0; // 5
                    regs.WriteNDMemory = (value & 1 << 6) != 0; // 6


                    // A control-word write leaves the controller ready for transfer. The bit
                    // describes the controller's registers, and an idle controller's registers
                    // are always available; the activate branch below clears it again for the
                    // duration of a transfer.
                    //
                    // Evidence, not a port: TPE CONFIGURATION D05 writes control word 1
                    // (enable interrupt set, activate clear) and then polls RSTAU bit 3, and
                    // reports "Device never ready for transfer / Expected identcode 140440B"
                    // when it never sets. nd100x device_smd.c does exactly this on every
                    // control-word write (statusRegister.bits.readyForTransfer = true) and
                    // passes the same generic TPE routine that produces that message.
                    // nd100x device_scsi.c now does the same and TPE CONFIGURATION D05
                    // reports NO ERRORS DETECTED.
                    regs.readyForTransfer = true;
                    regs.dmaError = false;

                    // The memory cycle of the test mode is done by the read of the address
                    // register, not here: see TestModeCycle.

                    // Clear device
                    if ((value & 1 << 4) != 0)
                    {
                        //Setting this bit clears the registers in the controller.The SCSI bus signal Reset is not affected.
                        //
                        // I am guessing "Controller" means ND Controller, not SCSI controller.
                        //regs.Clear();
                        regs.MemoryAddressLSB = 0;
                        regs.MemoryAddressMSB = 0;

                        //regs.ControlRegisterWritten = false;
                        //regs.Aux_TransferCounterZero = true;

                        //regs.readyForTransfer = true;

                        ncr5386.DeviceReset();
                        // Re-assert the strapped own ID after the chip reset (a strap cannot be
                        // reset) - both ID Register (ROIDN) and SourceID (arbitration).
                        // Matches nd100x deviceSCSI.c Clear Device. See SetSCSIIdNumber for details.
                        ncr5386.Write((byte)SCSIRegisters.IDRegister, (byte)regs.TW1);
                        ncr5386.Write((byte)SCSIRegisters.SourceID, (byte)regs.TW1);

                        // The chip's reset takes its interrupt away.
                        regs.InterruptFromNCR5386 = false;

                        regs.readyForTransfer = true;
                    }

                    // Reset SCSI bus ?
                    regs.resetOnSCSIBus = ((value & 1 << 10) != 0);

                    if (regs.resetOnSCSIBus)
                    {
                        ncr5386.InitiateResetSCSIBus();
                        regs.readyForTransfer = true;
                    }


                    // Execute command ?
                    if (regs.active)
                    {
                        regs.readyForTransfer = false;
                        ExecuteGo();
                        //regs.CommandCodeLoaded = false;
                    }
                    UpdateInterrupt();
                    break;

                case Register.WHMAR: // Write Memory Address Register bits 16-23 
                    regs.MemoryAddressMSB = ((ushort)(value & 0xFF));
                    break;

                case Register.WNDAT: // Write NCR Data register
#if DEBUG_DATATRANSFER
					//Log($"Write offset {regs.bufferPointer} value = {value:X2}");
#endif
                    ncr5386.Write((byte)SCSIRegisters.DataRegister, (byte)value);
                    break;

                case Register.WNCOM: // Write NCR Command Register					
                    ncr5386.Write((byte)SCSIRegisters.CommandRegister, (byte)value);
                    break;

                case Register.WNCNT: // Write NCR Control Register
                    ncr5386.Write((byte)SCSIRegisters.ControlRegister, (byte)value);
                    break;

                case Register.WDESI: // Write NCR Destination ID
                    ncr5386.Write(((byte)(SCSIRegisters.DestinationID)), (byte)value);
                    break;

                case Register.WAUXS: // Write NCR Auxilary Status register					
                    ncr5386.Write(((byte)(SCSIRegisters.AuxilaryStatus)), (byte)value);
                    break;

                case Register.WOIDN: // Write NCR Own ID register
                    ncr5386.Write(((byte)(SCSIRegisters.IDRegister)), (byte)value);
                    break;

                case Register.WTCM: // Write NCR Transfer Counter MSB
                    ncr5386.Write(((byte)(SCSIRegisters.TransferCounterMSB)), (byte)value);
                    break;

                case Register.WTC2: // Write NCR Transfer Counter 2ND byte
                    ncr5386.Write(((byte)(SCSIRegisters.TransferCounterMiddleByte)), (byte)value);
                    break;

                case Register.WTCL: // Write NCR Transfer Counter LSB
                    ncr5386.Write(((byte)(SCSIRegisters.TransferCounterLSB)), (byte)value);
                    break;

                default:
                    break;
            }
        }
    }
}
