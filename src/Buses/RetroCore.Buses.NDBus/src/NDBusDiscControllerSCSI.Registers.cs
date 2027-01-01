//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
    // The card's registers and the bits in them.
    public partial class NDBusDiscControllerSCSI
    {
        #region SCSI controller register block
        /// <summary>
        /// SCSI Controller Register
        /// </summary>
        class Registers
        {
            /// <summary>
            /// Identifying the specific controller type
            /// </summary>
            public SCSIControllerType ControllerType { get; internal set; }
            public ushort GoStateTimeout { get; internal set; }


            #region Device config (internal)
            internal byte TW1 = 0;
            #endregion



            #region Read/Write Memory Address Register bits 0-15 (READ=IOX+0, WRITE=IOX+1)
            public ushort MemoryAddressLSB = 0;
            #endregion

            #region Read/Write Memory Address Register bits 16-24 (READ=IOX+6, WRITE=IOX+7)
            public ushort MemoryAddressMSB = 0;


            public uint MAR { get { return (uint)MemoryAddressMSB << 16 | MemoryAddressLSB; } }

            internal void IncrementMarRegister()
            {
                uint m = MAR + 1;
                MemoryAddressLSB = (ushort)(m & 0xFFFF);
                MemoryAddressMSB = (ushort)(m >> 16 & 0xFF);

            }

            #endregion

            #region Read/Write Data (READ=IOX+1, WRITE=IOX+3)

            internal ushort ReadWriteData;
            #endregion

            #region Write Control (WRITE=IOX+5) Read Status (READ=IOX+4) (Not to be confused with Read/Write Control Register 44/45)
            /// <summary>
            /// Enable Interrupt
            /// If this bit is set, the cotroller gives interrupt to level 11 as soon as the controller is reay (not busy ).
            /// </summary>
            internal bool interruptEnabled = false;

            /// <summary>
            /// This bit must be set to start the specified operation.
            /// The operation to be performed must be specified by writing the command register befare writing the control register.
            /// </summary>
            internal bool active;

            /// <summary>
            /// Test
            ///
            /// This means that the operation is a test operation.The only existing test operation is “count address registers" (see 4.1).
            /// 
            /// If the test bit is set, MAR (Memory Address Register) is incremented each time the IOX read MAR 15-0 is executed.
            /// 
            /// If the ND-100 DMA bit is also set, a write to or read from the ND-100 memory is also performed, depending on bit 6 ("Write ND-100 Memory).
            /// The data is taken from the Data Register or from memory to the Data Register. (see 4.2).
            /// </summary>
            internal bool testMode;


            /// <summary>
            /// Ready is the busy flip-flop's other output (3207 drawing sheet 23, 14C): a clear, the
            /// chip's interrupt, a DMA error and a SCSI bus reset all make the card ready.
            /// </summary>
            internal bool readyForTransfer;

            /// <summary>
            /// The ND-100 gave no answer to a memory cycle of the card (BERROR). Status bits 4 and 11.
            /// A clear and every control word take it away (3207 drawing sheet 23, STRERR).
            /// </summary>
            internal bool dmaError;

            internal bool resetOnSCSIBus;

            /// <summary>
            /// Do we have a data request from the NCR ?
            /// </summary>
            internal bool DataRequestFromNCR5386;

            /// <summary>
            /// Do we have an active interrupt from the NCR chip?
            /// </summary>
            ///

            internal bool InterruptFromNCR5386;
            internal bool DataAcknowledgeToNCR5386;

            /// <summary>
            /// ND-100 DMA Enable
            /// 
            /// Setting this bit allows DMA transfers to/from ND-100 memory.
            /// </summary>
            internal bool DMAEnable;

            /// <summary>
            /// Write ND-100 Memory
            ///
            /// Setting this bit allows data to be written into ND-100 memory during DMA.
            /// </summary>
            internal bool WriteNDMemory;

            #endregion

            #region RXWC (READ=IOX+10) RXWX_HI = (READ=IOX+12)
            internal ushort ExternalWordcountMSB;
            internal ushort ExternalWordcountLSB;
            #endregion




            #region Own ID Register (READ=IOX+52, WRITE=IOX+53)

            /// <summary>
            /// The ID Register operates in two configurations,the "strapped ID" mode or the "programmed ID" mode.
            /// 
            /// If the ID Register is written before the Control Register is written, the NCR 5386 assumes the "programmed ID" mode.
            /// In the “programmed ID" mode, pin 14 becomes the data parity signal D(P) and pins 12 and 13 are not used.
            ///
            /// If the Control Register is initialized and the ID register has not been written previously, then the device will assume the "strapped ID" mode which is identical to the NCR 5385E operation.
            /// Before ID register or Control Register is written, the chip will be in an unknown mode.
            /// </summary>
            internal bool ProgrammedIDMode;

            internal byte OwnIDDestinationID;
            /// <summary>
            /// Bit 7 indicates whether pass parity feature is enabled.
            /// In the “programmed ID" mode, pin 14 become parity signal for the databus interface (DP) only if bit 7 is one, and pins 12 and 13 are not used.
            /// </summary>
            internal bool PassParityOption;

            internal bool OwnIDRegisterWritten;
            #endregion




            #region SCSI BUS Signals (emulating the bus)
            internal bool SCSI_ATN;
            internal bool SCSI_BSY;
            internal bool SCSI_REQ;
            internal bool SCSI_ACK;
            #endregion
            public Registers()
            {


                Clear();
            }


            internal void Clear()
            {



                // Memory Address Register
                MemoryAddressLSB = 0;
                MemoryAddressMSB = 0;

                // Data
                ReadWriteData = 0;


                // Control
                interruptEnabled = false;
                active = false;
                testMode = false;
                readyForTransfer = true;
                dmaError = false;
                DMAEnable = false;
                WriteNDMemory = false;

                InterruptFromNCR5386 = false;
                DataRequestFromNCR5386 = false;

                // resetOnSCSIBus = false; // The SCSI bus signal Reset is not affected on a "Clear Device"



                // External Word Count
                ExternalWordcountLSB = 0;
                ExternalWordcountMSB = 0;


                // Own ID Register
                OwnIDDestinationID = 0;
                ProgrammedIDMode = false;
                PassParityOption = false;
                OwnIDRegisterWritten = false;

            }
        }
        #endregion SCSI controller register block

        #region SCSI Controller register definitions
        internal enum Register
        {

            /// <summary>
            /// READ MEMORY ADDRESS REGISTER BITS 0-15
            /// </summary>
            RLMAR = 00,

            /// <summary>
            ///  WRITE MEMORY ADDRESS REGISTER BITS 0-15
            /// </summary>
            WLMAR = 01,

            /// <summary>
            /// READ DATA 
            /// These commands are only used in IOX modus, not in DMA modus. 16 bits are used.
            /// </summary>
            REDAT = 02,

            /// <summary>
            /// WRITE DATA 
            /// These commands are only used in IOX modus, not in DMA modus. 16 bits are used.
            /// </summary>
            WRDAT = 03,

            /// <summary>
            /// READ STATUS
            /// </summary>
            RSTAU = 04,

            /// <summary>
            /// WRITE CONTROL
            /// </summary>
            WCONT = 05,

            /// <summary>
            /// READ MEMORY ADDRESS REGISTER BITS 16-23
            /// </summary>
            RHMAR = 06,

            /// <summary>
            /// WRITE MEMORY ADDRESS REGISTER BITS 16-23
            /// </summary>
            WHMAR = 07,

            /// <summary>
            /// Read extemal wordcount bits 16-23
            /// 
            /// This IOX is only used with the ND-3204 controller.
            /// The External Wordcount consists of 24 bits, so it has to be read in two operations.
            /// </summary>
            RXWC_HI = 0x08,


            // 0x9 - NOT USED - WRITE
            NOT_USED_09 = 0x09,

            /// <summary>
            /// Read extemal wordcount bits 0-15
            /// 
            /// This IOX is only used with the ND-3204 controller.
            /// </summary>
            RXWC = 0x0A,

            // 0xB-0x1F - NOT USED

            /// <summary>
            /// READ NCR DATA REGISTER o40
            ///
            /// The Data Register is used to transfer SCSI commands, data, status and message bytes between ND-100 and the SCSI bus.
            /// This is an 8-bit register, which is doubly buffered in order to support maximum throughput.
            /// </summary>
            RNDAT = 0x20,

            /// <summary>
            ///  WRITE NCR DATA REGISTER  041
            /// </summary>
            WNDAT = 0x21,

            /// <summary>
            /// READ NCR COMMAND REGISTER o42
            ///
            /// The Command Register is an 8 bit register used to give commands to then SCSI chip. These commands are described in section 3.3.
            /// Writing to the Command Register causes the chip to execute the comand that is written.
            /// The Command Register can be read, but the chip resets the Command Register when it sets an interrupt
            /// Therefore, you cannot quarentee that the data in the register will be correct after loading an interrupting command or enabling Selection or Reselection.
            /// </summary>
            RNCOM = 0x22,

            /// <summary>
            /// WRITE NCR COMMAND REGISTER o43
            /// </summary>
            WNCOM = 0x23,

            /// <summary>
            ///  READ NCR CONTROL REGISTER o44
            ///
            /// This 8-bit register is used to enable certain modes of operation for the SCSI Protocol Controller.
            /// Bits
            ///		0 - Select enable
            ///		1 - Reselect enable
            ///	  	2 - Parity enable
            ///  	3-7 - Not used
            ///
            /// After being Reset and completing selfdiagnostics, the control register will contain all zeros
            /// </summary>
            RNCNT = 0x24,

            /// <summary>
            ///  WRITE NCR CONTROL REGISTER o45
            /// </summary>
            WNCNT = 0x25,

            /// <summary>
            ///  READ DESTINATION ID REGISTER o46
            /// </summary>
            RDESI = 0x26,

            /// <summary>
            /// WRITE DESTINATION ID REGISTER o47
            /// </summary>
            WDESI = 0x27,

            /// <summary>
            /// READ AUXILIARY STATUS o50
            /// </summary>
            RAUXS = 0x28,

            /// <summary>
            /// WRITE AUXILIARY STATUS o51 
            /// </summary> 
            WAUXS = 0x29,

            /// <summary>
            /// READ OWN ID NUMBER o52
            /// </summary>
            ROIDN = 0x2A,

            /// <summary>
            /// WRITE OWN ID NUMBER o53
            ///
            /// The ID Register operates in two configurations, the "strapped ID" mode or the "programmed ID" mode.
            ///
            /// If the ID Register is written before the Control Register is written, the NCR 5386 assumes the "programmed ID" mode.
            ///
            /// In the “progranmed ID" mode, pin 14 becomes the data parity signal D(P) and pins 12 and 13 are not used.
            /// If the Control Register is initialized and the ID register has not been written previously,
            /// then the device will assume the "strapped ID" mode which is identical to the NCR 5385E operation.
            ///
            /// Before ID register or Control Register is written, the chip will be in an unknown mode.
            /// </summary>
            WOIDN = 0x2B,

            /// <summary>
            /// READ INTERRUPT REGISTER o54
            /// </summary> 
            RITRG = 0x2c,

            //o55  0x2D - NOT USED
            NOT_USED_2D = 0x2D,

            /// <summary>
            /// READ SOURCE ID o56
            /// </summary>
            RSOUI = 0x2E,


            // 057-61 0x2F-0x31 NOT USED


            /// <summary>
            /// READ DIAGNOSTIC STATUS o62
            /// </summary>
            RDIST = 0x32,

            /// <summary>
            /// READ TRANSFER COUNTER MSB o70
            /// </summary>
            RTCM = 0x38,

            /// <summary>
            /// WRITE TRANSFER COUNTER MSB o71
            /// </summary>
            WTCM = 0x39,

            /// <summary>
            /// READ TRANSFER COUNTER 2ND. o72
            /// </summary>
            RTC2 = 0x3A,

            /// <summary>
            /// WRITE TRANSFER COUNTER 2ND. o73
            /// </summary>
            WTC2 = 0x3B,

            /// <summary>
            /// READ TRANSFER COUNTER LEAST o74
            /// </summary>
            RTCL = 0x3C,

            /// <summary>
            /// WRITE TRANSFER COUNTER LEAST o75
            /// </summary>
            WTCL = 0x3D,


            // o76-077 0x3E-0x3F NOT USED
        }

        // Unused IOXs do not give IOX error, instead they give connect error. Unused IOXs also result in undefined data.
        #endregion SCSI Controller register definitions
    }
}
