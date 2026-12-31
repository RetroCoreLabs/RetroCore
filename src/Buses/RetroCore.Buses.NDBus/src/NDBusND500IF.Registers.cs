//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The registers of the ND-500 interface card (3022) and the bits in them.
    public partial class NDBusND500IF
    {
        internal enum Register
        {
            /// <summary>
            /// Read MAR x2
            ///
            /// IOX +0 (060)
            /// </summary>
            ReadMarX2,


            /// <summary>
            /// Write MAR x2
            ///
            /// IOX +1 (061)
            /// </summary>
            LoadMarX2,

            /// <summary>
            /// Read status register
            ///
            /// IOX +2 (062)
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// Load status register (only in Not locked &amp; Test mode)
            ///
            /// IOX +3 (063)
            /// </summary>
            LoadStatusRegister,

            /// <summary>
            /// Read Control register
            ///
            /// IOX +4 (064)
            /// </summary>
            ReadControlRegister,


            /// <summary>
            /// Load Control register
            ///
            /// IOX +5 (065)
            /// </summary>
            LoadControlRegister,

            /// <summary>
            /// Master Clear
            /// (in 'Not locked' and 'TEST' its READ DATA)
            ///
            /// IOX +6 (066)
            /// </summary>
            MasterClear,

            /// <summary>
            /// Terminate
            ///
            /// (in 'Not locked' and 'TEST' its LOAD DATA)
            ///
            /// IOX +7 (067)
            /// </summary>
            Terminate,


            /// <summary>
            /// Read TAG-IN
            /// (only in 'not test')
            ///
            /// (in 'Not locked' and 'TEST' its READ UPPER-LIM)
            ///
            /// IOX +10 (070)
            /// </summary>
            ReadTagIn,

            /// <summary>
            /// Write TAG-OUT
            /// (only in 'not test')
            ///
            /// (in 'Not locked' and 'TEST' its LOAD UPPER-LIM)
            ///
            /// IOX +11 (071)
            /// </summary>
            WriteTagOut,

            /// <summary>
            /// Read LOWER-LIM
            /// (only in 'Not locked' and 'TEST')
            ///
            /// IOX +12 (072)
            /// </summary>
            ReadLowerLimit,

            /// <summary>
            /// Write DATAX
            ///
            /// (in 'Not locked' and 'TEST' its LOAD LOWER-LIM)
            /// IOX +13 (073)
            /// </summary>
            WriteDataX,

            /// <summary>
            /// SLOC5 - Set lock strobe (sets STATUS bit 5, interface locked).
            /// Byte-verified in the carve (register map + SINTRAN enable sequence
            /// step 4, carve sections 3.2 / 5.3). The PDF was unclear here
            /// ("Read Locked??") - the carve wins.
            ///
            /// IOX +12 dec (014 oct)
            /// </summary>
            SetLock,

            /// <summary>
            /// CLKD5 - Clock DATA (locked + not-test). Used by the carved
            /// low-level data-transfer helpers (WRDAT step 3, carve section on
            /// ND500-3022-IOX-DRIVER).
            ///
            /// IOX +13 dec (015 oct)
            /// </summary>
            WriteData,
            /// <summary>
            /// UNLC5 - Release lock strobe (clears STATUS bit 5).
            /// Byte-verified in the carve (register map + 5MCST step 1,
            /// carve sections 3.2 / 9.1). The PDF was unclear here
            /// ("Read Locked??") - the carve wins.
            ///
            /// IOX +14 dec (016 oct)
            /// </summary>
            ReleaseLock,

            /// <summary>
            /// RETG5 - Return Gate / Microclock Control
            /// Used by SINTRAN 5MCST routine to stop ND-500 microcode execution.
            ///
            /// Value 0x02 (bit 1) = Stop microclock command
            /// - Sets 5CLOST (bit 9) in status register
            /// - Forces ND-500 CPU to halt
            /// - Used during boot/restart for clean initialization
            /// - Used as forced stop after terminate timeout
            ///
            /// IOX +17 (077)
            /// </summary>
            ReturnGate
        }


        [Flags]
        public enum ControlWordBits : ushort
        {
            [System.ComponentModel.Browsable(false)]
            None = 0,
            /// <summary>
            /// Bit 0 - Enable Interrupt From ND500
            /// </summary>
            [System.ComponentModel.Description("Bit 0: enable interrupt from the ND-500")]
            EnableInterruptFromND500 = 1 << 0,

            /// <summary>
            /// Bit 1 - not used (Reserved, should remain unset)
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            NotUsed1 = 1 << 1,

            /// <summary>
            /// Bit 2 - Activate ND-500 operation (and lock the communication)
            /// </summary>
            [System.ComponentModel.Description("Bit 2: activate the ND-500 operation, and lock the interface")]
            ActivateND500Operation = 1 << 2,

            /// <summary>
            /// Bit 3 - Test mode
            /// </summary>
            [System.ComponentModel.Description("Bit 3: test mode")]
            TestMode = 1 << 3, // Bit 3

            /// <summary>
            /// Bit 4 - ND~500 programmed clear
            /// </summary>
            [System.ComponentModel.Description("Bit 4: ND-500 programmed clear")]
            ND500ProgrammedClear = 1 << 4, // Bit 4

            /// <summary>
            /// Bit 5 - Disable TAG-IN decoding when locked
            /// </summary>
            [System.ComponentModel.Description("Bit 5: disable TAG-IN decoding when locked")]
            DisableTagInDecodingWhenLocked = 1 << 5,

            /// <summary>
            /// But 6 - DMA Error
            /// </summary>
            [System.ComponentModel.Description("Bit 6: DMA error")]
            DMAError = 1 << 6,

            /// <summary>
            /// Bit 7 - Command chaining
            /// </summary>
            [System.ComponentModel.Description("Bit 7: command chaining")]
            CommandChaining = 1 << 7,

            /// <summary>
            /// Bits 8-14: ND-500 operation (multi-bit field)
            /// </summary>
            [System.ComponentModel.Description("Bits 8 to 14: ND-500 operation")]
            ND500Operation = 0x7F << 8, // Bits 8-14 (7 bits mask)

            // Bit 15 - Not used (Reserved, should remain unset)
            [System.ComponentModel.Browsable(false)]
            NotUsed15 = 1 << 15
        }


        [Flags]
        public enum StatusRegisterBits : ushort
        {
            [System.ComponentModel.Browsable(false)]
            None = 0,

            /// <summary>
            /// Bit 0 - Interrupt enabled
            /// </summary>
            [System.ComponentModel.Description("Bit 0: interrupt enabled")]
            InterruptEnabled = 1 << 0,

            /// <summary>
            /// Bit 1 - Not used (Reserved, should remain unset)
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            NotUsed1 = 1 << 1,

            /// <summary>
            /// Bit 2 - ND-500 busy
            /// </summary>
            [System.ComponentModel.Description("Bit 2: ND-500 busy")]
            ND500Busy = 1 << 2,

            /// <summary>
            /// Bit 3 - ND-500 finished
            /// </summary>
            [System.ComponentModel.Description("Bit 3: ND-500 finished")]
            ND500Finished = 1 << 3,

            /// <summary>
            /// Bit 4 - Error
            /// </summary>
            [System.ComponentModel.Description("Bit 4: error")]
            Error = 1 << 4,

            /// <summary>
            /// Bit 5 - Interface locked (ND500 running)
            /// </summary>
            [System.ComponentModel.Description("Bit 5: interface locked, the ND-500 is running")]
            InterfaceLocked = 1 << 5,

            /// <summary>
            /// Bit 6 - DMA error
            /// </summary>
            [System.ComponentModel.Description("Bit 6: DMA error")]
            DMAError = 1 << 6,

            /// <summary>
            /// Bit 7 - ND-500 power fault (set by micro program). The stop bit is set.
            /// </summary>
            [System.ComponentModel.Description("Bit 7: ND-500 power fault, set by the microprogram")]
            ND500PowerFault = 1 << 7,

            /// <summary>
            /// Bit 8 - ND-500 power is/has been off
            /// </summary>
            [System.ComponentModel.Description("Bit 8: ND-500 power is or has been off")]
            ND500PowerOff = 1 << 8,

            /// <summary>
            /// Bit 9 - ND-500 micro clock has stopped
            /// </summary>
            [System.ComponentModel.Description("Bit 9: the ND-500 micro clock has stopped")]
            ND500MicroClockStopped = 1 << 9,

            /// <summary>
            /// Bits 10-14 - ND-500 stop reason (multi-bit field)
            /// </summary>
            [System.ComponentModel.Description("Bits 10 to 14: ND-500 stop reason")]
            ND500StopReason = 0x1F << 10,

            /// <summary>
            /// Bit 15 - CONTROL register bit 15
            /// </summary>
            [System.ComponentModel.Description("Bit 15: bit 15 of the CONTROL register")]
            ControlRegisterBit15 = 1 << 15
        }

        /// <summary>
        /// TAG-OUT Codes - Defines code values for TAG-OUT Register (Bits 0-2).
        /// Direction per the byte-verified carve (section 10.2): 5015 -> 3022,
        /// driven by the ND-500 MICROCODE. The codes operate on the 3022's own
        /// registers; codes 6/7 are the microcode's DMA against ND-100 memory
        /// (message fetch / answer write-back).
        /// </summary>
        public enum TagOutCodes : byte
        {
            /// <summary>
            /// 0 - Read memory address register
            /// </summary>
            ReadMemoryAddressRegister = 0,

            /// <summary>
            /// 1 - Write memory address register
            /// </summary>
            WriteMemoryAddressRegister = 1,

            /// <summary>
            /// 2 - Read status register
            /// </summary>
            ReadStatusRegister = 2,

            /// <summary>
            /// 3 - Write status register
            /// </summary>
            WriteStatusRegister = 3,

            /// <summary>
            /// 4 - Read control register
            /// </summary>
            ReadControlRegister = 4,

            /// <summary>
            /// 5 - Reset activate
            /// </summary>
            ResetActivate = 5,

            /// <summary>
            /// 6 - Read data register (and NORD-100 memory)
            /// </summary>
            ReadDataRegister = 6,

            /// <summary>
            /// 7 - Write data register (and then into NORD-100 memory)
            /// </summary>
            WriteDataRegister = 7
        }

        [Flags]
        public enum TagOutRegisterBits : ushort
        {
            None = 0,

            /// <summary>
            /// Bits 0-2: 3 bit Code (ref enum TagOutCodes above)
            /// </summary>
            TagOutCode = 0b111 << 0,

            /// <summary>
            /// Bit 3: Boolean flag indicating IsNord100.
            /// </summary>
            IsNord100 = 1 << 3,

            /// <summary>
            /// Bits 4-6: Reserved (not used).
            /// </summary>


            /// Bit 7: The most significant bit(MSB), indicating special functionality.
            IsSpecialFunction = 1 << 7
        }

        /// <summary>
        /// TAG-IN Codes - Defines code values for TAG-IN Register (Bits 0-3).
        /// Direction per the byte-verified carve (section 10.1): ND-100 -> 5015,
        /// written by the ND-100 via LTAG5 (IOX offset 11). The 16 codes are
        /// register strobes that clock/enable 5015-side registers (also the
        /// control-store load path: WACLK + BRKCLK + CNTCLK).
        /// The strobes act on the ND-500 side card; they will be routed to the
        /// ND500ControlII (5015) object in Phase 3 of ND500-BUS-INTERFACE-DESIGN.md.
        /// </summary>
        public enum TagInCodes : byte
        {
            /// <summary>
            /// 0 - Not Used
            /// </summary>
            NotUsed = 0,

            /// <summary>
            /// 1 - Clock data-in-1 register
            /// </summary>
            DICLK1 = 1,

            /// <summary>
            /// 2 - Clock data-in-2 register
            /// </summary>
            DICLK2 = 2,

            /// <summary>
            /// 3 - Clock data-out register (both)
            /// </summary>
            DUCLK = 3,

            /// <summary>
            /// 4 - Clock write-address register
            /// </summary>
            WACLK = 4,

            /// <summary>
            /// 5 - Clock break register
            /// </summary>
            BRKCLK = 5,

            /// <summary>
            /// 6 - Clock tag-out register
            /// </summary>
            TGUCLOCK = 6,

            /// <summary>
            /// 7 - Clock CSCNT register
            /// </summary>
            CNTCLK = 7,

            /// <summary>
            /// 8 - Enable data-in register to bus (CDB)
            /// </summary>
            DIEN = 8,

            /// <summary>
            /// 9 - Enable data-out register (least significant)
            /// </summary>
            DUEN = 9,

            /// <summary>
            /// 10 - Read write-address register
            /// </summary>
            WAR = 10,

            /// <summary>
            /// 11 - Read break register
            /// </summary>
            BRKR = 11,

            /// <summary>
            /// 12 - Read CSCNT register
            /// </summary>
            CNTR = 12,

            /// <summary>
            /// 13 - Reset break
            /// </summary>
            RESBRK = 13,

            /// <summary>
            /// 14 - Unlock
            /// </summary>
            DUNL = 14,

            /// <summary>
            /// 15 - Enable data line driver (from NORD-500)
            /// </summary>
            EDUTEN = 15
        }

        [Flags]
        public enum TagInRegisterBits : ushort
        {
            None = 0,

            /// <summary>
            /// Bits 0-3: 4 bit Code (ref enum TagInCodes above)
            /// </summary>
            TagInCode = 0b1111 << 0,

            /// <summary>
            /// Bit 4: Reserved (not used).
            /// </summary>
            NotUsed4 = 1 << 4,

            /// <summary>
            /// Bits 5: Used to return tag in bits 0-3
            /// </summary>
            IsReturnTag = 1 << 5
        }

        /// <summary>
        /// RETG5 (Return Gate) Register Bits - IOX offset +17 (077)
        /// Controls ND-500 microclock and execution state.
        /// Used by SINTRAN 5MCST routine for forced CPU halt.
        /// </summary>
        [Flags]
        public enum ReturnGateBits : ushort
        {
            [System.ComponentModel.Browsable(false)]
            None = 0,

            /// <summary>
            /// Bit 0 - Reserved / Unknown function
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            Reserved0 = 1 << 0,

            /// <summary>
            /// Bit 1 - Microclock Stop command
            /// When set: Halts ND-500 microcode execution
            /// Effect: Sets 5CLOST (bit 9) in status register
            /// Used by: 5MCST routine during boot and forced termination
            /// </summary>
            [System.ComponentModel.Description("Bit 1: stop the micro clock of the ND-500; status bit 9 is set")]
            MicroclockStop = 1 << 1,

            /// <summary>
            /// Bit 2 - Reserved / Unknown function
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            Reserved2 = 1 << 2,

            /// <summary>
            /// Bit 3 - Reserved / Unknown function
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            Reserved3 = 1 << 3

            // Bits 4-15: Unknown / Undocumented
            // Add more bits here as they are discovered from hardware documentation
        }
    }
}
