//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL
#define DEBUG_MPM_ACCESS
#define SIMULATED_ND500

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// PCB 3022
    /// ND-500 INTERFACE
    /// </summary>

    /*
		You may connect a maximum of 5 ND-500 computers to one ND-100.
		Each ND-500 computer requires a ND-500 interface in the ND-100.
		If you for example have 3 ND-500 computers connected to the ND-100, the first interface must have the thumbwheel set to 0,
		the second interface thumbwheel is set to 1 and the third interface thumbwheel is set to 2.

		https://www.ndwiki.org/wiki/3022
		http://www.norsk-data.com/hardware/nd-100/nd-322622.html

	    Training manual
		http://norsk-data.com/library/libsw/ND-NEC-01-EN.pdf

		Connectors
			(A) ND-500 interface
			(B) Not present
			(C) Standard ND-100 system bus

	    3022/5015 Interface Card System:

	    ND-100 Side                   ND-500 Side
		+- 3022 Bus Interface     <-> 5015 Control Board (N-500 Control II)
		+- Multiport Memory (MPM5)<-> Direct Memory Access
		+- SINTRAN Monitor        <-> ND-500 Microcode


		Designer for ND-500: Kaare Loechsen, Hoenefoss


	    Communicates with the N-500 PCB 5015 (N-500 Control II)
	    * http://sintran.com/sintran/hardware/nd-500/nd-322515.html

	    AUTHORITY: register semantics below come from the byte-verified SINTRAN carve:
	      E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md  (sections 3, 10)
	    Design spec + phased plan for this emulation:
	      ND500-BUS-INTERFACE-DESIGN.md  (this folder)
	    The training-manual PDF is a reference only and MAY HAVE BUGS - where they
	    disagree (especially TAG-OUT) the carve wins.

	    IOX offsets (four-mode decode: unlocked/locked x not-test/test), carve section 3.1:

	    | off | sym         | not-test (unlocked)                         | test-mode re-decode          |
	    |-----|-------------|---------------------------------------------|------------------------------|
	    | 0/1 | RMAR5/LMAR5 | read/load 24-bit MAR (two-step flip-flop)   | same                         |
	    | 2   | RSTA5       | read STATUS (always)                        | read STATUS                  |
	    | 3   | LSTA5       | -                                           | load STATUS (unlocked+test)  |
	    | 4/5 | RCON5/LCON5 | read/load CONTROL                           | same                         |
	    | 6   | MCLR5       | master-clear strobe (restart microcode CS 0)| load DATA                    |
	    | 7   | TERM5       | terminate                                   | load DATA                    |
	    | 10  | RTAG5       | read TAG-IN                                 | load upper-limit             |
	    | 11  | LTAG5       | write TAG-IN code -> lands on the 5015      | load upper-limit             |
	    | 12  | RLOW5       | read DATAX + lower-limit                    | limit loads                  |
	    | 13  | LLOW5(WDAT) | write DATAX + lower-limit                   | limit loads                  |
	    | 14  | SLOC5       | set lock                                    | -                            |
	    | 15  | CLKD5       | clock DATA                                  | -                            |
	    | 16  | UNLC5       | release lock                                | -                            |
	    | 17  | RETG5       | return-gate: bit0 reverse tag bus, bit1 = micro STOP bit | -               |

	    TAG-IN / TAG-OUT - what they REALLY are (carve section 10):

	    The TAG registers are the register-level control channel between the 3022 and the
	    5015, used by the ND-500 microcode, the microcode loader and the test programs.
	    SINTRAN never uses them in normal operation. They are NOT a message protocol and
	    carry NO "monitor call" or "page fault" codes.

	    The Naming Convention (CORRECTED per carve 10.1/10.2 - the previous version of
	    this block had both directions swapped):

	    The names are from the 5015 card's viewpoint (ND-500 side), NOT the 3022's:

	                      3022 Card (in ND-100)
	                      ┌─────────────────────┐
	                      │                     │
	     ND-500 ◄─────────│ TAG-IN              │  "IN" = strobe codes going INTO the
	     (5015)           │ (ND-100 writes via  │         5015: DICLK1/2, DUCLK, WACLK,
	                      │  LTAG5, offset 11)  │         BRKCLK, TGCLK, CNTCLK, ...
	                      │                     │
	                      │ TAG-OUT             │  "OUT" = codes coming OUT of the 5015,
	     ND-500 ─────────►│ (ND-500 microcode   │          driven BY the ND-500 microcode:
	     (5015)           │  drives this)       │          r/w MAR, STATUS, DATA (DMA 6/7)
	                      └─────────────────────┘

	    So to be absolutely clear:
	    ┌──────────┬─────────────────┬────────────────┬───────────────┬──────────────────────────────────────────────┐
	    │ Register │    Direction    │   Written By   │    Read By    │                   Purpose                    │
	    ├──────────┼─────────────────┼────────────────┼───────────────┼──────────────────────────────────────────────┤
	    │ TAG-IN   │ ND-100 → 5015   │ ND-100 (LTAG5) │ 5015 hardware │ 16 strobe codes: clock/enable 5015 registers │
	    │          │                 │                │               │ + the control-store (microcode) load path    │
	    ├──────────┼─────────────────┼────────────────┼───────────────┼──────────────────────────────────────────────┤
	    │ TAG-OUT  │ 5015 → 3022     │ ND-500         │ 3022 hardware │ 8 codes operating the 3022's own registers:  │
	    │          │                 │ microcode      │               │ r/w MAR, STATUS, CONTROL, reset-activate,    │
	    │          │                 │                │               │ r/w DATA + ND-100 memory (DMA, codes 6/7)    │
	    └──────────┴─────────────────┴────────────────┴───────────────┴──────────────────────────────────────────────┘

	    IOX Commands (from ND-100)
	    ┌─────────┬───────────┬─────────────────────────────────────────────────────┐
	    │ Command │  Offset   │                    What It Does                     │
	    ├─────────┼───────────┼─────────────────────────────────────────────────────┤
	    │ RTAG5   │ +8 (010)  │ Read TAG register back (bit 5 = return TAG-IN bits) │
	    ├─────────┼───────────┼─────────────────────────────────────────────────────┤
	    │ LTAG5   │ +9 (011)  │ Write TAG-IN strobe code to the 5015                │
	    └─────────┴───────────┴─────────────────────────────────────────────────────┘

	    Visual Communication Flow

	    ┌─────────────────────────────────────────────────────────────────────────┐
	    │                              ND-500                                     │
	    │                                                                         │
	    │   Microcode drives TAG-OUT (r/w 3022 regs, DMA 6/7) ────┐               │
	    │                                                         │               │
	    │   5015 registers clocked by TAG-IN strobes ◄────────────┼────┐          │
	    │   (DATA-IN/OUT, WA, BREAK, CSCNT)                       │    │          │
	    └─────────────────────────────────────────────────────────┼────┼──────────┘
	                                                              │    │
	                          MPM5 Shared Memory                  │    │
	                          ┌────────────┐                      │    │
	                          │ message    │  MICFU/N5STA/STOPR   │    │
	                          │ block      │  (the REAL protocol) │    │
	                          └────────────┘                      │    │
	                                                              │    │
	                      Interface cable (DBU + TAG lines)       │    │
	                      ════════════════════════════════════════╪════╪═════════
	                                                              │    │
	                                                              ▼    │
	    ┌─────────────────────────────────────────────────────────────────────────┐
	    │                          3022 Interface Card                            │
	    │                          (sits in ND-100)                               │
	    │                                                                         │
	    │   ┌──────────────┐                      ┌──────────────┐                │
	    │   │   TAG-OUT    │◄─────────────────────│  from ND-500 │                │
	    │   │   (arrives)  │   ND-500 microcode   │  microcode   │                │
	    │   └──────────────┘   drives this        └──────────────┘                │
	    │          │                                                              │
	    │          │ operates the 3022's own registers                            │
	    │          ▼ (MAR / STATUS / CONTROL / DATA + ND-100 memory DMA)          │
	    │                                                                         │
	    │   ┌──────────────┐                      ┌──────────────┐                │
	    │   │   TAG-IN     │─────────────────────►│  to 5015     │────────────────┼──►
	    │   │   Register   │   ND-100 writes      │  (strobes)   │                │
	    │   └──────────────┘   this register      └──────────────┘                │
	    │          ▲                                                              │
	    │          │ LTAG5 (IOX +9 / 011)                                         │
	    │          │ ND-100 writes this (RTAG5 +8 reads it back)                  │
	    │                                                                         │
	    └─────────────────────────────────────────────────────────────────────────┘

	    NOTE: SINTRAN does NOT use the TAG channel in normal operation - only the
	    microcode loader and test programs do. Requests, answers and completion travel
	    in the MPM5 message block + STATUS/CONTROL + the level-12 interrupt:

	    Typical MON 60B Communication Sequence (the REAL one, carve sections 5-6)

	    Step 1: ND-100 activates the ND-500
	      1. SINTRAN builds the message block in MPM5 (MICFU command, parameters)
	      2. Loads 3022 MAR with the message address (two writes via LMAR5)
	      3. Writes CONTROL activate (bit 2) via LCON5 -> STATUS: locked+busy, finished clear

	    Step 2: ND-500 fetches and executes
	      ND-500 Microcode:
	        1. Fetches the message from MPM5 / ND-100 memory (TAG-OUT code 6 = DMA read)
	        2. Executes the MICFU command
	        3. Writes the answer status into N5STA + result fields (TAG-OUT code 7 = DMA write)

	    Step 3: Completion
	      3022 sets STATUS finished, clears busy+lock; if CONTROL bit 0 (int-enable)
	      was set, raises LEVEL 12 with the thumbwheel ident.

	    Step 4: ND-100 services the interrupt
	      Level-12 ISR (5STDRIV) reads STATUS, walks the mailbox queue, dispatches on
	      N5STA / STOPR (DECOMESS -> MCHANDLE for monitor calls).

	    Summary Table
	    ┌───────────────────────────────────┬──────────────────┬─────────────────────┬──────────────┐
	    │        What You Want To Do        │   Who Does It    │   Which Mechanism   │ IOX Command  │
	    ├───────────────────────────────────┼──────────────────┼─────────────────────┼──────────────┤
	    │ ND-100 starts an ND-500 operation │ ND-100 writes    │ MPM5 message + MAR  │ LMAR5, LCON5 │
	    │                                   │                  │ + CONTROL activate  │              │
	    ├───────────────────────────────────┼──────────────────┼─────────────────────┼──────────────┤
	    │ ND-500 fetches request / writes   │ ND-500 microcode │ TAG-OUT codes 6/7   │ (hardware)   │
	    │ answer                            │                  │ (DMA on ND-100 mem) │              │
	    ├───────────────────────────────────┼──────────────────┼─────────────────────┼──────────────┤
	    │ ND-500 signals completion         │ 3022 hardware    │ STATUS finished     │ RSTA5 to see │
	    │                                   │                  │ + level-12 int      │              │
	    ├───────────────────────────────────┼──────────────────┼─────────────────────┼──────────────┤
	    │ ND-100 strobes 5015 registers /   │ ND-100 writes    │ TAG-IN codes        │ LTAG5 (+9)   │
	    │ loads control store               │                  │ (WACLK/BRKCLK/...)  │              │
	    └───────────────────────────────────┴──────────────────┴─────────────────────┴──────────────┘

	    - TAG-IN  = what goes IN to the 5015  = FROM ND-100 (register strobes)
	    - TAG-OUT = what comes OUT of the 5015 = FROM the ND-500 microcode

	    - TAG-IN  (ND-100 -> 5015): written by the ND-100 via LTAG5 (offset 11).
	      Bits 0-3 = 16 strobe codes that clock/enable 5015 registers (DICLK1, DICLK2,
	      DUCLK, WACLK, BRKCLK, TGCLK, CNTCLK, DIEN, DUEN, WAR, BRKR, CNTR, RESBRK, DUNL,
	      EOUTEN). Bit 5 (octal 040) returns the TAG-IN bits. See enum TagInCodes.
	      This is also the control-store (microcode) load path: WA + BREAK + CSCNT.

	    - TAG-OUT (5015 -> 3022): driven by the ND-500 MICROCODE. Bits 0-2 = 8 codes
	      operating on the 3022's own registers: read/write MAR, read/write STATUS,
	      read CONTROL, reset-activate, read/write DATA (+ ND-100 memory). Codes 6/7 are
	      how the microcode performs DMA against ND-100 memory - fetching the message
	      block and writing answers. Bit 3 = "ND-100 if 0", bit 7 = MOST half select.
	      See enum TagOutCodes.

	    Monitor calls, page faults and completion do NOT travel in TAG codes. They travel
	    in the 5MPM message block (MICFU/N5STA/STOPR fields); completion raises the
	    level-12 interrupt through the activate/finish protocol (STATUS busy/finished +
	    CONTROL int-enable). A previous version of this file documented a fabricated
	    "high-level TAG code" protocol (8=MonitorCall / 9=PageFault / 16=OperationComplete);
	    it exists in neither the hardware nor SINTRAN and has been removed (carve 10.3).
	 */

    public class NDBusND500IF : NDBusDeviceBase, IServicerHost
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
            None = 0,
            /// <summary>
            /// Bit 0 - Enable Interrupt From ND500
            /// </summary>
            EnableInterruptFromND500 = 1 << 0,

            /// <summary>
            /// Bit 1 - not used (Reserved, should remain unset)
            /// </summary>
            NotUsed1 = 1 << 1,

            /// <summary>
            /// Bit 2 - Activate ND-500 operation (and lock the communication)
            /// </summary>
            ActivateND500Operation = 1 << 2,

            /// <summary>
            /// Bit 3 - Test mode
            /// </summary>
            TestMode = 1 << 3, // Bit 3

            /// <summary>
            /// Bit 4 - ND~500 programmed clear
            /// </summary>
            ND500ProgrammedClear = 1 << 4, // Bit 4

            /// <summary>
            /// Bit 5 - Disable TAG-IN decoding when locked
            /// </summary>
            DisableTagInDecodingWhenLocked = 1 << 5,

            /// <summary>
            /// But 6 - DMA Error
            /// </summary>
            DMAError = 1 << 6,

            /// <summary>
            /// Bit 7 - Command chaining
            /// </summary>
            CommandChaining = 1 << 7,

            /// <summary>
            /// Bits 8-14: ND-500 operation (multi-bit field)
            /// </summary>
            ND500Operation = 0x7F << 8, // Bits 8-14 (7 bits mask)

            // Bit 15 - Not used (Reserved, should remain unset)
            NotUsed15 = 1 << 15
        }


        [Flags]
        public enum StatusRegisterBits : ushort
        {
            None = 0,

            /// <summary>
            /// Bit 0 - Interrupt enabled
            /// </summary>
            InterruptEnabled = 1 << 0,

            /// <summary>
            /// Bit 1 - Not used (Reserved, should remain unset)
            /// </summary>
            NotUsed1 = 1 << 1,

            /// <summary>
            /// Bit 2 - ND-500 busy
            /// </summary>
            ND500Busy = 1 << 2,

            /// <summary>
            /// Bit 3 - ND-500 finished
            /// </summary>
            ND500Finished = 1 << 3,

            /// <summary>
            /// Bit 4 - Error
            /// </summary>
            Error = 1 << 4,

            /// <summary>
            /// Bit 5 - Interface locked (ND500 running)
            /// </summary>
            InterfaceLocked = 1 << 5,

            /// <summary>
            /// Bit 6 - DMA error
            /// </summary>
            DMAError = 1 << 6,

            /// <summary>
            /// Bit 7 - ND-500 power fault (set by micro program). The stop bit is set.
            /// </summary>
            ND500PowerFault = 1 << 7,

            /// <summary>
            /// Bit 8 - ND-500 power is/has been off
            /// </summary>
            ND500PowerOff = 1 << 8,

            /// <summary>
            /// Bit 9 - ND-500 micro clock has stopped
            /// </summary>
            ND500MicroClockStopped = 1 << 9,

            /// <summary>
            /// Bits 10-14 - ND-500 stop reason (multi-bit field)
            /// </summary>
            ND500StopReason = 0x1F << 10,

            /// <summary>
            /// Bit 15 - CONTROL register bit 15
            /// </summary>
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
            None = 0,

            /// <summary>
            /// Bit 0 - Reserved / Unknown function
            /// </summary>
            Reserved0 = 1 << 0,

            /// <summary>
            /// Bit 1 - Microclock Stop command
            /// When set: Halts ND-500 microcode execution
            /// Effect: Sets 5CLOST (bit 9) in status register
            /// Used by: 5MCST routine during boot and forced termination
            /// </summary>
            MicroclockStop = 1 << 1,

            /// <summary>
            /// Bit 2 - Reserved / Unknown function
            /// </summary>
            Reserved2 = 1 << 2,

            /// <summary>
            /// Bit 3 - Reserved / Unknown function
            /// </summary>
            Reserved3 = 1 << 3

            // Bits 4-15: Unknown / Undocumented
            // Add more bits here as they are discovered from hardware documentation
        }

        // The fabricated "high-level TAG code" protocol (TagInHighLevelCodes 8=MonitorCall /
        // 9=PageFault / 16=OperationComplete, TagOutHighLevelCodes, TagRegisterFormat with a
        // 5-bit code field + process number in bits 8-11) has been DELETED. It exists in
        // neither the hardware nor SINTRAN: the TAG-IN code field is 4 bits (16 is
        // unrepresentable), code 8 is DIEN and code 9 is DUEN. Monitor calls travel in the
        // 5MPM message block, not in TAG codes. Authority: carve section 10.3 of
        // E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md

        // The 5MPM mailbox protocol vocabulary (N5MessageStatus, N5MicroFunction -
        // formerly nested MicroFunction - and N5MessageOffsets) moved VERBATIM to
        // Emulated.HW\ND\CPU\ND500\Servicer\N5MailboxProtocol.cs in the S0 servicer
        // extraction: the message format belongs to the microcode/SINTRAN protocol,
        // shared by both doorbell generations, not to this bus card.

        // ND500Register enum is now nested inside IND500Cpu interface
        // Use IND500Cpu.ND500Register to access it

        private NDSharedMemory sharedMemory;
        private IND500Cpu nd500Cpu;

        /// <summary>
        /// The shared mailbox servicer (S0 extraction) — the engine formerly inlined
        /// here as ProcessMailboxMessage, now consumed via IServicerHost so the same
        /// engine drives the ND-5000 Octobus station. This 3022 instance defaults to
        /// ND500 generation semantics (§7.3 of the architecture doc); override via
        /// Servicer.Generation (the live oracle runs a 5800 image behind a 3022).
        /// </summary>
        private readonly Nd500MicrocodeServicer servicer;

        // Phase 3: the 5015 CONTROL II card and the interface cable (design doc
        // section 2). Created in the constructor; the CPU attaches to the 5015.
        private ND500ControlII controlII = null!;
        private ND500InterfaceLink link = null!;

        /// <summary>The 5015 CONTROL II card on the other end of the cable.</summary>
        public ND500ControlII ControlII => controlII;

        /// <summary>The interface cable coupling this 3022 to its 5015.</summary>
        public ND500InterfaceLink Link => link;

        /// <summary>Servicer access for tests / generation override / MessageProcessed wiring.</summary>
        public Nd500MicrocodeServicer Servicer => servicer;

        /// <summary>
        /// MPM (Multiport Memory) RAM - dual-ported shared memory between ND-100 and ND-500.
        ///
        /// This is the same physical memory accessible via two ports:
        /// - Port A (ND-100): Physical addresses 0x00420000-0x0043FFFF via DeviceRAM property
        /// - Port B (ND-500): Via bit 31 address convention (0x80000000+ → offset 0+)
        ///
        /// When an ND-500 CPU is attached via AttachCpu(), this RAM is passed to the CPU's
        /// SetMpmMemory() method to enable Port B access.
        /// </summary>
        private RAM _deviceRam;

        // MPM5 access ring buffer. The shared RAM is created as a TracingRam that
        // funnels every ND-100 (SINTRAN, Port A), ND-500 (Port B) and harness-helper
        // byte access into this trace. Disabled by default (zero cost); the harness
        // flips it on (optionally with an address window) to see exactly what SINTRAN
        // reads/writes in the shared memory - e.g. the SWMSG block at byte 0x420E30.
        private readonly MpmAccessTrace _mpmTrace = new MpmAccessTrace(128, "raw-mpm");

        /// <summary>
        /// Circular buffer of the most-recent MPM5 shared-memory byte accesses
        /// (last 128), tagged with the calling thread id so ND-100/SINTRAN traffic
        /// is distinguishable from ND-500 traffic. Enable it (optionally windowed)
        /// before a run, then <c>MpmTrace.Dump()</c> afterwards.
        /// </summary>
        public MpmAccessTrace MpmTrace => _mpmTrace;

        #region Shared Memory Configuration

        /// <summary>
        /// Default shared memory start address in ND-100 physical address space.
        /// MPM5 memory window base address as seen by ND-100.
        /// Address 0x00420000 = physical page 0x420 (page 1056 decimal).
        ///
        /// IMPORTANT: ND-100 uses 16-bit WORD addressing. Every memory access is 16 bits.
        /// There is no byte addressing on ND-100 - the data bus is always 16 bits wide.
        /// </summary>
        public const uint DEFAULT_SHARED_MEMORY_START = 0x00420000;

        /// <summary>
        /// Default shared memory size in bytes (for emulator array allocation).
        /// 8MB shared memory for ND-500 MPM.
        ///
        /// NOTE: This is expressed in bytes for C# array allocation purposes.
        /// ND-100 sees this as 4M words (16-bit word addressing).
        /// ND-500 sees this as 8MB (byte addressing with bit 31 for MPM access).
        /// </summary>
        public const uint DEFAULT_SHARED_MEMORY_SIZE = 8 * 1024 * 1024; // 8MB = 4M words

        /// <summary>
        /// Current shared memory (MPM) start address in ND-100 physical address space.
        /// This is the Port A base address for ND-100 word access.
        /// Default: 0x00420000.
        ///
        /// ND-100 accesses MPM using 16-bit word addresses from this base.
        /// Every read/write is a full 16-bit word - no byte access.
        /// </summary>
        public uint SharedMemoryStart { get; private set; }

        /// <summary>
        /// Current shared memory (MPM) size in bytes (for emulator purposes).
        /// Default: 8MB.
        ///
        /// ND-100 (Port A): Word addresses 0 to (SharedMemorySize/2 - 1), 16-bit access only.
        /// ND-500 (Port B): Byte offsets 0 to (SharedMemorySize - 1) via bit 31 addressing.
        /// </summary>
        public uint SharedMemorySize { get; private set; }

        #endregion

        // Internal state registers
        UInt32 mar;         // Memory Address Register (24-bit)
        bool mar_read_ff;   // MAR read flip flop.
        bool mar_write_ff;  // MAR Write flip flop.

        private StatusRegisterBits statusRegister;       // Status register - MUTATE ONLY via the Set/Clear/WriteStatus helpers below

        /// <summary>
        /// R2 review flag R2-1 (bus session 2026-07-17): statusRegister is
        /// mutated from TWO threads - every IOX strobe (TERM5/SLOC5/UNLC5/
        /// LSTA5/...) on the ND-100 thread, and SetOperationComplete on the
        /// CPU run thread (the M1 async stop completion). Read-modify-writes
        /// from both sides can lose bits (e.g. TERM5's unlock overwritten by
        /// a concurrent finished-set). All mutations therefore go through
        /// these locked helpers; READS stay lock-free (16-bit enum read is
        /// atomic, SINTRAN's RSTA5 polls are never delayed).
        /// </summary>
        private readonly object _statusLock = new object();

        private void SetStatusBits(StatusRegisterBits bits)
        {
            lock (_statusLock) { statusRegister |= bits; }
        }

        private void ClearStatusBits(StatusRegisterBits bits)
        {
            lock (_statusLock) { statusRegister &= ~bits; }
        }

        private void WriteStatus(StatusRegisterBits value)
        {
            lock (_statusLock) { statusRegister = value; }
        }

        /// <summary>Set and clear in ONE atomic step (for strobe sequences that do both).</summary>
        private void UpdateStatusBits(StatusRegisterBits set, StatusRegisterBits clear)
        {
            lock (_statusLock) { statusRegister = (statusRegister & ~clear) | set; }
        }
        private ControlWordBits controlRegister;      // Control register
        private uint dataRegister;           // 32-bit data register (for DATA-IN/OUT)
        private uint ioxRegister;            //32 bit IOX register ??
        private ushort tagInRegister;        // TAG-IN register
        private ushort tagOutRegister;       // TAG-OUT register



        /// <summary>
        /// Create ND-500 interface with default shared memory configuration
        /// </summary>
        /// <param name="thumbwheel">Interface number (0-4)</param>
        /// <param name="maxunits">Maximum number of units</param>
        public NDBusND500IF(byte thumbwheel, byte maxunits = 1)
            : this(thumbwheel, DEFAULT_SHARED_MEMORY_START, DEFAULT_SHARED_MEMORY_SIZE, maxunits)
        {
        }

        /// <summary>
        /// Create ND-500 interface with custom shared memory configuration
        /// </summary>
        /// <param name="thumbwheel">Interface number (0-4)</param>
        /// <param name="sharedMemoryStart">Start address of shared memory in ND-100 physical address space</param>
        /// <param name="sharedMemorySize">Size of shared memory in bytes</param>
        /// <param name="maxunits">Maximum number of units</param>
        public NDBusND500IF(byte thumbwheel, uint sharedMemoryStart, uint sharedMemorySize, byte maxunits = 1)
            : base("ND-500", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o60"); // 60-77
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o16");
                    break;

                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("o1060"); // 1060-1077
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o116");
                    break;
                case 2:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o660"); // 660-677
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o36");
                    break;
                case 3:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o760"); // 760-777
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o114");
                    break;
                case 4:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o560"); // 560-577
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o76");
                    break;

            }

            base.SetMemoryName($"ND-500 {Numeric.Num2Str(thumbwheel, trim: true)}");

            base.InterruptLevel = 12; // Connected to interrupt 12
            base.NDBusAddressLength = 16;

            // Initialize shared memory
            SharedMemoryStart = sharedMemoryStart;
            SharedMemorySize = sharedMemorySize;
            InitializeSharedMemory(sharedMemoryStart, sharedMemorySize);

            // Initialize state
            mar = 0;
            mar_read_ff = false;
            mar_write_ff = false;
            WriteStatus(0);
            controlRegister = 0;
            dataRegister = 0;
            tagInRegister = 0;
            tagOutRegister = 0;

            sharedMemory = new NDSharedMemory();

            // S0: the mailbox engine lives in the shared servicer; this card is its
            // ND500-generation host (memory access + completion signalling stay here).
            servicer = new Nd500MicrocodeServicer(this, Nd500Generation.ND500);

            // Phase 3 (design doc section 2): the 5015 CONTROL II card and the
            // interface cable. The 3022 and 5015 talk only through the link;
            // the ND-500 CPU attaches to the 5015 (AttachCpu delegates there).
            controlII = new ND500ControlII();
            link = new ND500InterfaceLink { Nd3022 = this, ControlII = controlII };
            controlII.Link = link;

#if SIMULATED_ND500
            // Use AttachCpu to properly subscribe to TagWritten event
            AttachCpu(new SimulatedND500(sharedMemory));
#endif

        }

        #region Shared Memory Initialization

        /// <summary>
        /// Initialize shared memory RAM accessible by both ND-100 and ND-500
        /// </summary>
        /// <param name="startAddress">Physical start address in ND-100 address space</param>
        /// <param name="size">Size in bytes</param>
        /// <summary>
        /// The ND-100 context to stamp on a traced shared-memory access: the currently executing
        /// program counter in the low half, the interrupt level in the high half.
        /// </summary>
        /// <remarks>
        /// The PIL matters as much as the PC here. SINTRAN runs its drivers and its swapper on
        /// DIFFERENT interrupt levels, so the level alone separates "the program did this" from
        /// "a driver did this" even when the PC lands in shared code.
        ///
        /// Both values are plain statics updated by the ND-100 instruction loop. A read from
        /// another thread can therefore be torn or one instruction stale - acceptable for a
        /// diagnostic that answers "which routine is doing this", and NOT to be relied on for
        /// exact instruction attribution.
        /// </remarks>
        private static uint Nd100ExecutingPc()
        {
            // AN ND-500 PORT B ACCESS GETS NO PC AT ALL. It reaches the same RAM, so the trace
            // would otherwise stamp it with whatever the ND-100 happened to be executing -
            // which is the parked wait loop while the ND-500 runs, and is not evidence about
            // anything. Recording 0 makes the dump print no pc, so a MISSING pc reads as "this
            // did not come from the ND-100" rather than as a real instruction address.
            if (RetroCore.CPU.ND500.CpuND500.Nd500PortBDepth > 0) return 0u;

            return (uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPC
                 | ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL << 16);
        }

        /// <summary>
        /// Register snapshot for the MPM trace: X/B and A/L of the ND-100 at the access.
        /// </summary>
        /// <remarks>
        /// Same Port-B rule as <see cref="Nd100ExecutingPc"/> - an ND-500 Port B access is not
        /// the ND-100 executing anything, so stamping it with the parked wait loop's registers
        /// would be inventing evidence. Zeros there, and the dump prints no registers.
        /// The registers themselves only move while
        /// <c>CpuND100.DiagCaptureRegs</c> is set, so this reports whatever the gate allowed.
        /// </remarks>
        private static void Nd100TraceRegs(out uint xb, out uint al)
        {
            if (RetroCore.CPU.ND500.CpuND500.Nd500PortBDepth > 0)
            {
                xb = 0;
                al = 0;
                return;
            }

            xb = (uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentX
               | ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentB << 16);
            al = (uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentA
               | ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentL << 16);
        }

        /// <summary>
        /// Non-zero while an ND-100-side HELPER is writing shared memory directly (the
        /// WriteSharedMemory* / LoadSharedMemory family, used by the servicer's block copies).
        /// </summary>
        /// <remarks>
        /// These bypass BOTH the CPU store path and DMAWrite - they poke the device RAM object
        /// straight - so without this marker their writes land in the trace as `unattributed`
        /// and look like something mysterious. MEASURED 2026-09-23: with CPU, Port B and DMA all
        /// identified, 3120 of 6970 writes were still unattributed.
        /// </remarks>
        public static int SharedMemHelperDepth;

        /// <summary>
        /// Non-zero while the SERVICER / mailbox engine is writing shared memory on the ND-500
        /// side (the WriteNd100Word answer and block-copy path).
        /// </summary>
        public static int ServicerWriteDepth;

        /// <summary>
        /// WHO is performing the current MPM access, where it can be PROVEN.
        /// </summary>
        /// <remarks>
        /// Only paths that mark themselves are named; nothing is inferred. Anything else stays
        /// <c>WriterUnattributed</c> - deliberately, because "not the things I can detect" is not
        /// a proof of who did it. Reporting an unproven write as a CPU store is the exact mistake
        /// this exists to prevent (2026-09-23: 1064 writes attributed to a five-word ND-100 wait
        /// loop that contains no memory reference at all).
        /// </remarks>
        private static byte Nd100WriterId()
        {
            if (RetroCore.CPU.ND500.CpuND500.Nd500PortBDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterNd500PortB;
            if (NDBusDeviceBase.DeviceDmaDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterDeviceDma;
            if (RetroCore.CPU.ND500.CpuND500.Nd500CpuStoreDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterNd500Cpu;
            if (ServicerWriteDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterServicer;
            if (SharedMemHelperDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterSharedMemHelper;
            if (RetroCore.CPU.ND100.CpuND100.Nd100CpuStoreDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterNd100Cpu;
            return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterUnattributed;
        }

        private void InitializeSharedMemory(uint startAddress, uint size)
        {
            // TracingRam (not plain RAM) so the MPM5 access ring buffer can observe
            // every ND-100/ND-500 access through this one backing store.
            _deviceRam = new TracingRam(startAddress, size, $"ND500_SharedRAM_{MemoryName}", _mpmTrace);
            // STAMP EVERY TRACED ACCESS WITH THE ND-100 CONTEXT. A managed thread id can show
            // that two different writers touched a page frame, but it cannot name either of
            // them, and guessing has already been wrong once here. CpuND100.DiagCurrentPC is
            // updated every instruction and is read the same way by the SCSI controller and the
            // octobus station, so this is the established route rather than a new mechanism.
            ((TracingRam)_deviceRam).Nd100ExecutingPcSource = Nd100ExecutingPc;
            // ...and the register snapshot, on the TRACE rather than the RAM so direct
            // Record calls are stamped too. Costs nothing until CpuND100.DiagCaptureRegs is set.
            _mpmTrace.Nd100RegsSource = Nd100TraceRegs;
            _mpmTrace.WriterSource = Nd100WriterId;
            _mpmTrace.Nd500ExecutingPSource = () => RetroCore.CPU.ND500.CpuND500.Nd500StoreP;
            _mpmTrace.Nd500MnemonicSource = () => RetroCore.CPU.ND500.CpuND500.Nd500StoreMnemonic;
            _mpmTrace.Nd500BitSource = (out byte bn, out byte bv, out byte br) =>
            {
                bn = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitNo;
                bv = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitValue;
                br = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitReg;
            };
            _mpmTrace.Nd500RegsSource = (out uint a, out uint b, out uint c, out uint d) =>
            {
                a = RetroCore.CPU.ND500.CpuND500.Nd500StoreI1;
                b = RetroCore.CPU.ND500.CpuND500.Nd500StoreI2;
                c = RetroCore.CPU.ND500.CpuND500.Nd500StoreI3;
                d = RetroCore.CPU.ND500.CpuND500.Nd500StoreI4;
            };
            _deviceRam.MemoryType = 0x04; // KMPM5 - MPM5 memory (ND-500 interface)

            // Expose to ND-100 memory system via base class property
            base.DeviceRAM = _deviceRam;

#if DEBUG_DETAIL
            Log($"Shared memory initialized: Start=0x{startAddress:X8}, Size={size / 1024}KB");
#endif
        }

        /// <summary>
        /// Reconfigure shared memory at runtime (e.g., based on thumbwheel settings discovered later)
        /// </summary>
        /// <param name="startAddress">New physical start address</param>
        /// <param name="size">New size in bytes</param>
        public void ReconfigureSharedMemory(uint startAddress, uint size)
        {
            SharedMemoryStart = startAddress;
            SharedMemorySize = size;

            // Recreate the RAM object (TracingRam so the access ring buffer survives
            // a reconfigure and keeps observing the new backing store).
            _deviceRam = new TracingRam(startAddress, size, $"ND500_SharedRAM_{MemoryName}", _mpmTrace);
            // STAMP EVERY TRACED ACCESS WITH THE ND-100 CONTEXT. A managed thread id can show
            // that two different writers touched a page frame, but it cannot name either of
            // them, and guessing has already been wrong once here. CpuND100.DiagCurrentPC is
            // updated every instruction and is read the same way by the SCSI controller and the
            // octobus station, so this is the established route rather than a new mechanism.
            ((TracingRam)_deviceRam).Nd100ExecutingPcSource = Nd100ExecutingPc;
            // ...and the register snapshot, on the TRACE rather than the RAM so direct
            // Record calls are stamped too. Costs nothing until CpuND100.DiagCaptureRegs is set.
            _mpmTrace.Nd100RegsSource = Nd100TraceRegs;
            _mpmTrace.WriterSource = Nd100WriterId;
            _mpmTrace.Nd500ExecutingPSource = () => RetroCore.CPU.ND500.CpuND500.Nd500StoreP;
            _mpmTrace.Nd500MnemonicSource = () => RetroCore.CPU.ND500.CpuND500.Nd500StoreMnemonic;
            _mpmTrace.Nd500BitSource = (out byte bn, out byte bv, out byte br) =>
            {
                bn = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitNo;
                bv = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitValue;
                br = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitReg;
            };
            _mpmTrace.Nd500RegsSource = (out uint a, out uint b, out uint c, out uint d) =>
            {
                a = RetroCore.CPU.ND500.CpuND500.Nd500StoreI1;
                b = RetroCore.CPU.ND500.CpuND500.Nd500StoreI2;
                c = RetroCore.CPU.ND500.CpuND500.Nd500StoreI3;
                d = RetroCore.CPU.ND500.CpuND500.Nd500StoreI4;
            };
            _deviceRam.MemoryType = 0x04; // KMPM5 - MPM5 memory (ND-500 interface)
            base.DeviceRAM = _deviceRam;

            // Re-hand the NEW RAM to an attached ND-500 CPU - without this, Port B
            // keeps pointing at the OLD RAM object and the two sides stop seeing each
            // other's writes after a reconfiguration.
            if (nd500Cpu != null)
            {
                nd500Cpu.SetMpmMemory(_deviceRam, SharedMemorySize);
            }

#if DEBUG_DETAIL
            Log($"Shared memory reconfigured: Start=0x{startAddress:X8}, Size={size / 1024}KB");
#endif
        }

        /// <summary>
        /// Read byte from shared memory (zero-based offset).
        /// Uses physical address access to avoid ReadZ masking issues with large memory.
        /// </summary>
        /// <param name="offset">Offset from start of shared memory</param>
        /// <returns>Byte value at offset</returns>
        public byte ReadSharedMemoryByte(uint offset)
        {
            if (_deviceRam == null || offset >= SharedMemorySize)
                return 0xFF;

            return _deviceRam.Read(SharedMemoryStart + offset);
        }

        /// <summary>
        /// Write byte to shared memory (zero-based offset).
        /// Uses physical address access to avoid WriteZ masking issues with large memory.
        /// </summary>
        /// <param name="offset">Offset from start of shared memory</param>
        /// <param name="value">Value to write</param>
        public void WriteSharedMemoryByte(uint offset, byte value)
        {
            if (_deviceRam == null || offset >= SharedMemorySize)
                return;

            // Marked so the MPM trace can name this writer - see SharedMemHelperDepth.
            SharedMemHelperDepth++;
            try { _deviceRam.Write(SharedMemoryStart + offset, value); }
            finally { SharedMemHelperDepth--; }
        }

        /// <summary>
        /// Read 16-bit word from shared memory (big-endian, ND-100 native format).
        /// This is the NATURAL access method for ND-100 which always reads/writes 16-bit words.
        /// ND-100 has no byte addressing - every memory access is 16 bits.
        ///
        /// NOTE: The offset parameter is a BYTE offset for C# array access.
        /// To convert ND-100 word address to byte offset: byteOffset = wordAddress * 2
        /// </summary>
        /// <param name="offset">Byte offset from start of shared memory (must be even for word alignment)</param>
        /// <returns>16-bit word value</returns>
        public ushort ReadSharedMemoryWord(uint offset)
        {
            if (_deviceRam == null || offset + 1 >= SharedMemorySize)
                return 0xFFFF;

            // Big-endian: high byte at lower address
            byte hi = _deviceRam.Read(SharedMemoryStart + offset);
            byte lo = _deviceRam.Read(SharedMemoryStart + offset + 1);
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>
        /// Write 16-bit word to shared memory (big-endian, ND-100 native format).
        /// This is the NATURAL access method for ND-100 which always reads/writes 16-bit words.
        /// ND-100 has no byte addressing - every memory access is 16 bits.
        ///
        /// NOTE: The offset parameter is a BYTE offset for C# array access.
        /// To convert ND-100 word address to byte offset: byteOffset = wordAddress * 2
        /// </summary>
        /// <param name="offset">Byte offset from start of shared memory (must be even for word alignment)</param>
        /// <param name="value">16-bit word to write</param>
        public void WriteSharedMemoryWord(uint offset, ushort value)
        {
            if (_deviceRam == null || offset + 1 >= SharedMemorySize)
                return;

            // Big-endian: high byte at lower address
            SharedMemHelperDepth++;
            try
            {
                _deviceRam.Write(SharedMemoryStart + offset, (byte)(value >> 8));
                _deviceRam.Write(SharedMemoryStart + offset + 1, (byte)(value & 0xFF));
            }
            finally { SharedMemHelperDepth--; }
        }

        /// <summary>
        /// Read 32-bit value from shared memory (big-endian, ND-500 format)
        /// </summary>
        /// <param name="offset">Offset from start of shared memory (must be word-aligned)</param>
        /// <returns>32-bit value</returns>
        public uint ReadSharedMemoryDWord(uint offset)
        {
            if (_deviceRam == null || offset + 3 >= SharedMemorySize)
                return 0xFFFFFFFF;

            // Big-endian: MSB at lowest address
            byte b0 = _deviceRam.Read(SharedMemoryStart + offset);
            byte b1 = _deviceRam.Read(SharedMemoryStart + offset + 1);
            byte b2 = _deviceRam.Read(SharedMemoryStart + offset + 2);
            byte b3 = _deviceRam.Read(SharedMemoryStart + offset + 3);
            return (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);
        }

        /// <summary>
        /// Write 32-bit value to shared memory (big-endian, ND-500 format)
        /// </summary>
        /// <param name="offset">Offset from start of shared memory (must be word-aligned)</param>
        /// <param name="value">32-bit value to write</param>
        public void WriteSharedMemoryDWord(uint offset, uint value)
        {
            if (_deviceRam == null || offset + 3 >= SharedMemorySize)
                return;

            // Big-endian: MSB at lowest address
            SharedMemHelperDepth++;
            try
            {
                _deviceRam.Write(SharedMemoryStart + offset, (byte)(value >> 24));
                _deviceRam.Write(SharedMemoryStart + offset + 1, (byte)((value >> 16) & 0xFF));
                _deviceRam.Write(SharedMemoryStart + offset + 2, (byte)((value >> 8) & 0xFF));
                _deviceRam.Write(SharedMemoryStart + offset + 3, (byte)(value & 0xFF));
            }
            finally { SharedMemHelperDepth--; }
        }

        /// <summary>
        /// Load byte array into shared memory.
        /// Uses WriteSharedMemoryByte for consistent physical address access.
        /// </summary>
        /// <param name="offset">Start offset in shared memory</param>
        /// <param name="data">Byte array to load</param>
        /// <returns>True if all data was loaded</returns>
        public bool LoadSharedMemory(uint offset, byte[] data)
        {
            if (_deviceRam == null)
                return false;

            if (offset + data.Length > SharedMemorySize)
                return false;

            SharedMemHelperDepth++;
            try
            {
                for (int i = 0; i < data.Length; i++)
                {
                    _deviceRam.Write(SharedMemoryStart + offset + (uint)i, data[i]);
                }
            }
            finally { SharedMemHelperDepth--; }
            return true;
        }

        /// <summary>
        /// Clear shared memory to specified value
        /// </summary>
        /// <param name="value">Value to fill memory with (default 0)</param>
        public void ClearSharedMemory(byte value = 0)
        {
            if (_deviceRam == null)
                return;

            _deviceRam.ClearMemory(value);
        }

        #endregion

        /// <summary>
        /// Attach ND-500 CPU to this bus interface (PCB 3022).
        /// Accepts both real CpuND500 and SimulatedND500 implementations via IND500Cpu interface.
        ///
        /// This method performs two critical setup operations:
        ///
        /// 1. TAG Communication: Subscribes to the CPU's TagWritten event so that when
        ///    the ND-500 writes to its TAG register (e.g., for monitor calls or page faults),
        ///    the interface receives the value and can trigger Level 12 interrupt on ND-100.
        ///
        /// 2. MPM Configuration: Configures the CPU's MPM Port B access by calling
        ///    SetMpmMemory() with the shared DeviceRAM. This enables the ND-500 to access
        ///    the Multiport Memory when bit 31 is set in DATA memory addresses:
        ///    - ND-500 address 0x80000000+ → MPM offset (address &amp; 0x7FFFFFFF)
        ///    - Port A (ND-100): Physical addresses 0x00420000-0x0043FFFF
        ///    - Port B (ND-500): Via bit 31 address convention
        /// </summary>
        /// <param name="cpu">ND-500 CPU implementation (CpuND500 or SimulatedND500)</param>
        public void AttachCpu(IND500Cpu cpu)
        {
            nd500Cpu = cpu;

            // Phase 3: the CPU attaches to the 5015 CONTROL II (design doc
            // section 2) - its TAG writes now travel 5015 -> link -> 3022
            // (OnND500WritesTag) instead of a direct event subscription here.
            controlII.AttachCpu(cpu);

            if (nd500Cpu != null)
            {
                // Configure MPM Port B access for the CPU
                // The ND-500 accesses MPM (Multiport Memory) when bit 31 is set in DATA addresses.
                // This is the same physical memory as DeviceRAM (Port A access by ND-100).
                if (_deviceRam != null)
                {
                    nd500Cpu.SetMpmMemory(_deviceRam, SharedMemorySize);
#if DEBUG_DETAIL
                    Log($"MPM Port B configured for CPU: Size={SharedMemorySize / 1024}KB");
#endif
                }
            }

#if DEBUG_DETAIL
            Log($"ND-500 CPU attached: {cpu?.GetType().Name ?? "null"}");
#endif
        }

        /// <summary>The macro CpuND500 bridge from <see cref="AttachRealCpu"/>, kept so the ND-100
        /// STATUS-register poll (Read -&gt; ReadStatusRegister) can drive the page-in coupling's
        /// poll-based demand-zero fallback while a parked process waits on an unbacked page and the
        /// swapper spins (OnStationPollTick). Null until a real CPU is attached; the call is a no-op
        /// unless the coupling env gates are on and a wait is held.</summary>
        private RetroCore.CPU.ND500.Servicer.Nd500CpuProcessBridge? _realCpuBridge;

        /// <summary>
        /// R2: ONE-CALL production wiring for a REAL CpuND500 behind this 3022.
        /// Wires AttachCpu (TAG-OUT + MPM Port B, one backing array) and the
        /// Nd500CpuProcessBridge (start / MON / restart / trap seams - attaching
        /// it disables the emulated SINTRAN MON layer outright), then optionally
        /// starts the CPU's run thread PARKED (StopMode.WAIT = the idle state;
        /// a taken 3START clears it and wakes the thread).
        ///
        /// ND500 THREADING SHAPE (differs from the octobus station): there is
        /// no doorbell ring - the ACT50 activate runs the servicer SYNCHRONOUSLY
        /// on the ND-100 (IOX) thread, exactly like the live traces (finished
        /// visible in RSTA5 right after the activate for engine-only MICFUs).
        /// Cross-thread safety is the servicer's _engineLock (one microengine)
        /// plus the host's completion thread-identity (validation fix 1a):
        /// stop answers on the CPU thread complete asynchronously.
        /// </summary>
        /// <param name="cpu">The real ND-500 CPU instance.</param>
        /// <param name="startRunThread">false = deterministic single-threaded mode:
        /// no thread, the caller drives RunUntilStop itself (tests).</param>
        /// <returns>The bridge (caller keeps it for Detach on teardown).</returns>
        public RetroCore.CPU.ND500.Servicer.Nd500CpuProcessBridge AttachRealCpu(
            RetroCore.CPU.ND500.CpuND500 cpu, bool startRunThread = true)
        {
            if (cpu == null)
                throw new ArgumentNullException(nameof(cpu));

            AttachCpu(cpu);
            var bridge = new RetroCore.CPU.ND500.Servicer.Nd500CpuProcessBridge(cpu, servicer);

            // The CPU plays the MICROCODE's role for the monitor calls the microcode
            // screens itself, and those differ per generation - so it has to know which
            // machine it is. Copied from the servicer rather than decided here, so there
            // is one authority and the two cannot drift apart.
            cpu.Generation = servicer.Generation;

            if (startRunThread)
            {
                if (cpu.StopMode == RetroCore.CPU.Base.StopMode.NONE)
                    cpu.SetStopMode(RetroCore.CPU.Base.StopMode.WAIT);
                // Thread name keyed by the IOX base = unique per thumbwheel/interface
                cpu.StartRunThread($"ND500-CPU-{NDBusAddressBase:X}");
            }

            _realCpuBridge = bridge;   // kept so ReadStatusRegister can drive the coupling poll fallback
            return bridge;
        }

        // ── Milestone 4: the MICROWORD engine behind this 3022 ──────────────
        // When a CpuND500UCAdapter is attached, the ND-100 activate drives the
        // REAL CONT-STORE-10611 microcode instead of the C# servicer: the
        // adapter implements the UC package's ITagOutSink against the seams
        // below, and ExecuteND500Operation delegates to it. The servicer and
        // the SimulatedND500 stay constructed but inert (nothing routes
        // activates to them while the adapter is attached).
        private RetroCore.Buses.NDBus.CpuND500UCAdapter microwordAdapter;

        /// <summary>The attached microword adapter, or null (servicer mode).</summary>
        public RetroCore.Buses.NDBus.CpuND500UCAdapter MicrowordAdapter => microwordAdapter;

        /// <summary>
        /// ONE-CALL wiring for the MICROWORD engine (milestone 4): attach a
        /// <c>CpuND500UC</c> (loaded with its control-store image) behind this
        /// 3022. The adapter implements the engine's TAG-OUT dataway against
        /// this card's real MAR/STATUS/CONTROL + ND-100 memory path, and the
        /// activate (LCON5 bit 2) runs the real microcode SYNCHRONOUSLY on the
        /// IOX thread - the ND500 shape (see AttachRealCpu's remarks).
        /// MCLR5 / programmed clear / RETG5 micro-start rerun the init path.
        /// </summary>
        /// <param name="cpu">The microword engine (control store loaded).</param>
        /// <param name="runInitToIdle">
        /// True (default) = run the real power-on init path to IDLE now (61
        /// ticks on CONT-STORE-10611); false = leave the engine at CS 0 and let
        /// the caller clock it.
        /// </param>
        /// <returns>The adapter (trace hook, engine access, diagnostics).</returns>
        public RetroCore.Buses.NDBus.CpuND500UCAdapter AttachMicrowordCpu(
            RetroCore.CPU.Microcode.ND500UC.CpuND500UC cpu, bool runInitToIdle = true)
        {
            microwordAdapter = new RetroCore.Buses.NDBus.CpuND500UCAdapter(cpu, this);
            // An EMPTY control store attaches with STATUS = 0, NOT with 5CLOST
            // (bit 9) set. MEASURED (milestone 16, 2026-08-17): booting the
            // SINTRAN-L BIGDISK0 image with bit 9 up at power-on makes @ND-500
            // answer NO SUCH FILE NAME - SINTRAN treats it as "no usable
            // ND-500" before ever reaching the ECSLOAD path. The servicer
            // world always presented 0 here and SINTRAN performs its CS load
            // on first monitor contact regardless (A1 rung, mon-ladder
            // captures), so 0 is the boot-compatible truth; 5CLOST keeps its
            // documented role on the RETG5 stop/start path only. The MicroStart
            // guard below simply skips running an unloaded store.
            if (microwordAdapter.ControlStoreLoaded && runInitToIdle)
            {
                microwordAdapter.MicroStart();
            }
            return microwordAdapter;
        }

        // ── milestone 16 gate 1: make SINTRAN's own CS load reach the engine ──
        // The 5015 (ND500ControlII) accumulates SINTRAN's WA/BREAK/CNTCLK load
        // strobes in its part store; a MICRO-START (MCLR5, programmed clear, or
        // RETG5 restart) is the hardware edge where the freshly written store
        // takes effect. Track the 5015's load counter so the sync only runs
        // when SINTRAN actually wrote new content (a plain master-clear during
        // boot must NOT wipe a preloaded engine image with the empty part store).
        private long microwordCsSyncedLoadCount;

        /// <summary>
        /// Micro-start an attached microword engine, first making the 5015's
        /// control-store content live in the engine when SINTRAN has (re)loaded
        /// it since the last start. Part order MEASURED off a real SINTRAN load
        /// (P6v3, 2026-08-18): part index == CS index, so part 0 = CS0 = bits 15-0
        /// (the microcode version halfword 2973B) ... part 8 = CS8 = bits 143-128.
        /// This is the REVERSE of the file's PACKED18 byte order, which is CS8
        /// first - the loader walks the 9 halfwords from the low end. When the engine still
        /// has no microcode after the sync, 5CLOST is re-asserted - a clock
        /// "running" on an empty store is meaningless and SINTRAN's ECSLOAD gate
        /// keys off that bit.
        /// </summary>
        /// <summary>
        /// The guest's Physical Segment Table base, read out of the SINTRAN-PATCHED
        /// control store (<see cref="IServicerHost.TryGetPhysicalSegmentTableBase"/>
        /// carries the full evidence).
        /// <para>Word <c>007771B</c>'s LARG field is bits 31-0 of the 144-bit
        /// microword, which in this store's part layout is part 1 (bits 31-16)
        /// and part 0 (bits 15-0) - the same composition
        /// <see cref="MicrowordMicroStart"/> uses to build <c>mid</c>/<c>arg</c>.
        /// Verified against a measured dump: mid low halfword 0x0003, arg 0x5000,
        /// giving 0x00035000.</para>
        /// <para>Returns false until SINTRAN has actually downloaded a store, so
        /// a caller cannot mistake "not loaded yet" for "the table is at 0".</para>
        /// </summary>
        public bool TryGetPhysicalSegmentTableBase(out uint byteBase)
        {
            return TryReadPatchedLarg(0xFF9, out byteBase);     // 007771B = 4089
        }

        /// <summary>
        /// The ND-500 register block base, patched by SINTRAN into control-store
        /// word <c>007773B</c> (see
        /// <see cref="IServicerHost.TryGetContextBlockAreaBase"/>).
        /// </summary>
        public bool TryGetContextBlockAreaBase(out uint byteBase)
        {
            return TryReadPatchedLarg(0xFFB, out byteBase);     // 007773B = 4091
        }

        /// <summary>
        /// Reads the LARG literal (bits 31-0 = parts 1 and 0) out of one loaded
        /// control-store word. Returns false when no store has been downloaded or
        /// the word is still unpatched, so a caller can never mistake "not ready"
        /// for "the answer is 0".
        /// </summary>
        private bool TryReadPatchedLarg(int word, out uint larg)
        {
            larg = 0;
            if (controlII == null || controlII.ControlStoreLoadCount == 0)
            {
                return false;
            }

            uint value = ((uint)controlII.ReadControlStorePart(word, 1) << 16)
                       | controlII.ReadControlStorePart(word, 0);
            if (value == 0)
            {
                return false;
            }

            larg = value;
            return true;
        }

        private void MicrowordMicroStart()
        {
            if (microwordAdapter == null)
            {
                return;
            }

            if (controlII.ControlStoreLoadCount != microwordCsSyncedLoadCount)
            {
                // VALIDATE BEFORE COMMIT (milestone 16, measured 2026-08-18):
                // the SINTRAN-L BIGDISK packs ship (SYSTEM)CONTROL-STORE:DATA
                // that is byte-identical to MICRO-5800-B30 - the 128-bit
                // ND-5000 microcode (262144 bytes = 16384 x 16, loads run to
                // WA $38E3). Feeding that into the 144-bit engine put garbage
                // at CS 0 and the init run threw on the ND-100 IOX thread.
                // Every REAL ND500 word carries odd parity over its 144
                // bits (proven for all of CONT-STORE-10611), so a store where
                // most words FAIL odd parity is a foreign image: refuse the
                // sync, leave the engine's current store untouched, and trace
                // the refusal. The engine then keeps answering with whatever
                // it already runs - it must never execute foreign microcode.
                int words = RetroCore.CPU.Microcode.ND500UC.ControlStore.WordCount;
                int parityFails = 0;
                for (int w = 0; w < words; w++)
                {
                    int pop = 0;
                    for (int p = 0; p < ND500ControlII.CS_PARTS_PER_WORD; p++)
                    {
                        pop += System.Numerics.BitOperations.PopCount(controlII.ReadControlStorePart(w, p));
                    }
                    if ((pop & 1) == 0)
                    {
                        parityFails++;
                    }
                }

                microwordCsSyncedLoadCount = controlII.ControlStoreLoadCount;

                if (parityFails > words / 16)
                {
                    Trace3022($"  MICROWORD CS SYNC REFUSED: {parityFails}/{words} words fail 144-bit odd parity " +
                              $"- the loaded image is not ND500 microcode (SINTRAN-L packs carry the " +
                              $"128-bit MICRO-5800-B30 here); engine store left untouched");
                }
                else
                {
                    var cs = microwordAdapter.Cpu.Cs;
                    for (int w = 0; w < words; w++)
                    {
                        // PART INDEX == CS INDEX (MEASURED 2026-08-18, P6v3, from a
                        // real SINTRAN load of CONT-STORE-10611 off
                        // D:\BIGDISK0-L-JULY.IMG). The file's PACKED18 word 0 is
                        // CS8-first: 0000 0000 0000 000C 7000 9000 0000 0198 2973.
                        // The strobes arrived at the 5015 in the REVERSE of that
                        // order - part 0 held 2973B, the microcode version word,
                        // which is CS0 (bits 15-0). So SINTRAN's loader numbers its
                        // parts the same way the hardware numbers the CS halfwords:
                        // part p = CS p. Reading parts 0..8 into hi..arg (the old
                        // code) put the version word in the TOP of hi, i.e. garbage
                        // at CS 0, and micro-start threw
                        // "COND code 0B tested at CS 0B not implemented yet".
                        // Correct word 0 after this mapping: Hi=000000000000000C,
                        // Mid=7000900000000198, Arg=2973.
                        ulong hi = ((ulong)controlII.ReadControlStorePart(w, 8) << 48)
                                 | ((ulong)controlII.ReadControlStorePart(w, 7) << 32)
                                 | ((ulong)controlII.ReadControlStorePart(w, 6) << 16)
                                 | controlII.ReadControlStorePart(w, 5);
                        ulong mid = ((ulong)controlII.ReadControlStorePart(w, 4) << 48)
                                  | ((ulong)controlII.ReadControlStorePart(w, 3) << 32)
                                  | ((ulong)controlII.ReadControlStorePart(w, 2) << 16)
                                  | controlII.ReadControlStorePart(w, 1);
                        ushort arg = controlII.ReadControlStorePart(w, 0);
                        cs.WriteWord(w, hi, mid, arg);
                    }
                    Trace3022($"  MICROWORD CS SYNC: {microwordCsSyncedLoadCount} load strobes, " +
                              $"maxWA={controlII.ControlStoreMaxLoadedWa} (0x{controlII.ControlStoreMaxLoadedWa:X4}), " +
                              $"word0 CS0 (version) = {Convert.ToString(microwordAdapter.Cpu.Cs.Arg[0], 8)}B");
                }
            }

            if (!microwordAdapter.ControlStoreLoaded)
            {
                // Still no microcode - nothing to start. STATUS stays as the
                // surrounding strobe left it (NOT bit 9: presenting 5CLOST at
                // boot makes SINTRAN drop the ND-500 outright - see
                // AttachMicrowordCpu's measured note).
                return;
            }

            try
            {
                microwordAdapter.MicroStart();
            }
            catch (Exception ex)
            {
                // An engine decode gap on a freshly synced store must NOT kill
                // the ND-100 thread (measured: it propagated into the SINTRAN
                // run loop as "Unexpected ND100 CPU exception" and froze the
                // whole boot). Trace it and leave the engine parked where it
                // stopped - the harness reads State.Mpc/TickCount to diagnose.
                Trace3022($"  MICROWORD MICRO-START THREW: {ex.GetType().Name}: {ex.Message} " +
                          $"(engine parked at Mpc={Convert.ToString(microwordAdapter.Cpu.State.Mpc, 8)}B)");
            }
        }

        #region Microword-engine register seams (used only by CpuND500UCAdapter)

        // These expose the 3022's registers to the adapter's TAG-OUT strobes
        // with the CARVED semantics (ND500-5015-MICROCODE-INTEGRATION.md §3).
        // All run on the IOX thread (the synchronous clocking model); STATUS
        // mutations still take _statusLock because the M1 async stop path of
        // the servicer world shares the same register (R2-1).

        /// <summary>The 24-bit MAR as an ND-100 WORD address (TAG 0/1 target).</summary>
        internal uint MicrowordMar
        {
            get => mar;
            set => mar = value & 0xFFFFFF;
        }

        /// <summary>STATUS as the microcode's TAG 2 reads it.</summary>
        internal ushort MicrowordReadStatus() => (ushort)statusRegister;

        /// <summary>
        /// STATUS as the microcode's TAG 3 writes it. A write that RAISES bit 3
        /// (ND500Finished) is the completion edge - it latches the level-12
        /// request exactly like the servicer path's SetOperationComplete, so
        /// the interrupt protocol (R2-8/R2-9 latch, IDENT clear) is identical
        /// in both modes.
        /// </summary>
        internal void MicrowordWriteStatus(ushort value)
        {
            bool finishedRose;
            lock (_statusLock)
            {
                finishedRose = (statusRegister & StatusRegisterBits.ND500Finished) == 0
                    && (value & (ushort)StatusRegisterBits.ND500Finished) != 0;
                statusRegister = (StatusRegisterBits)value;
            }
            if (finishedRose)
            {
                LatchLevel12Request();
            }
        }

        /// <summary>CONTROL as the microcode's TAG 4 reads it.</summary>
        internal ushort MicrowordReadControl() => (ushort)controlRegister;

        /// <summary>
        /// TAG 5 reset-activate: drop the CONTROL activate condition ONLY (the
        /// 2026-08-11 carve - the interface lock is NOT touched; it drops via
        /// TERM5/UNLC5 or the terminate/power-fail UNLOCK discrete).
        /// </summary>
        internal void MicrowordResetActivate()
        {
            controlRegister &= ~ControlWordBits.ActivateND500Operation;
        }

        /// <summary>
        /// TAG 6: DMA-read ONE 16-bit ND-100 word (MAR convention: word
        /// address; byte = word &lt;&lt; 1, same as the servicer host seam).
        /// </summary>
        internal ushort MicrowordDmaReadWord(uint wordAddress) => ReadNd100Word(wordAddress << 1);

        /// <summary>TAG 7: DMA-write ONE 16-bit ND-100 word (word address).</summary>
        internal void MicrowordDmaWriteWord(uint wordAddress, ushort value) => WriteNd100Word(wordAddress << 1, value);

        /// <summary>STATUS bit 9 (5CLOST) - gates the activate (CS-load window).</summary>
        internal bool MicrowordClockStopped =>
            (statusRegister & StatusRegisterBits.ND500MicroClockStopped) != 0;

        #endregion

        /// <summary>
        /// Called by ND-500 CPU when it (the microcode) writes to its TAG register.
        /// Per the carve (section 10.2) this is the TAG-OUT direction: 5015 -> 3022.
        /// The 3-bit code operates on the 3022's own registers; codes 6/7 are the
        /// microcode's DMA against ND-100 memory (message fetch / answer write-back).
        /// </summary>
        /// <param name="tagValue">TAG-OUT value from ND-500 (bits 0-2 code, bit 3 = ND-100 if 0, bit 7 = MOST half)</param>
        public void OnND500WritesTag(ushort tagValue)
        {
            // Latch the microcode-driven TAG-OUT value (RTAG5 reads back the TAG-IN
            // register, not this one - carve 10.1 bit-5 return function)
            tagOutRegister = tagValue;

#if DEBUG_DETAIL
            Log($"ND-500 wrote TAG-OUT: code={(TagOutCodes)(tagValue & 0x07)}, raw=0x{tagValue:X4}");
#endif

            // TAG codes are LOW-LEVEL register strobes, NOT a high-level message protocol.
            // The invented "code 8 = MonitorCall / 9 = PageFault / 16 = OperationComplete" scheme is
            // FABRICATED - it exists in neither the ND hardware nor SINTRAN - and is removed here.
            // Authority: byte-verified carve, section 10 of
            //   E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md
            // Completion / level-12 interrupt is driven by the REAL activate/finish protocol
            // (ExecuteND500Operation -> ND500Finished -> LatchLevel12Request), not by TAG codes.
            ProcessTagOut(tagValue);
        }


        // R2-8/R2-9 (hardware ruling, Ronny 2026-07-18; Q7 carve: SINTRAN's 5STDRIV DETECTS
        // completion via the level-12 LINE, not by polling a finished bit - so this line MUST
        // be modelled correctly). The level-12 REQUEST is a LATCH, modelled SEPARATELY from
        // ND500Finished: set at completion, cleared ONLY by IDENT / master-clear / reset.
        // The CPU-visible line is:  Level12Output = InterruptPending AND InterruptEnabled.
        // A new activate may clear ND500Finished but must NEVER clear this latch (that was the
        // R2-9 bug: activate's re-check dropped a pending, unacknowledged level-12). Finished
        // stays as status the driver may still read; pending answers "has the CPU IDENTed it".
        // Written from BOTH the IOX thread (activate/LCON5) and the CPU thread (async stop
        // completion via AnswerWritten), so guarded by _statusLock like statusRegister (R2-1).
        private bool _level12InterruptPending;

        /// <summary>
        /// Latch a level-12 request (a completion occurred) and re-evaluate the output line.
        /// The latch persists until IDENT / master-clear / reset - a new activate must NOT
        /// clear it (R2-9). Called at every genuine completion (SetOperationComplete, TERM5).
        /// </summary>
        private void LatchLevel12Request()
        {
            lock (_statusLock) { _level12InterruptPending = true; }
            // Sample N5STA HERE. SINTRAN's CHN5STATUS reads it at 135012 off this doorbell and
            // routes the whole swapper decode on it - ANSWER(3) reaches DECOMESS/SWPDECODER,
            // WAITING falls to 135061 and the message is dropped silently. Nothing sampled at
            // MON 377B time can see that decision. See Nd500MicrocodeServicer.NoteDoorbellN5Sta.
            servicer.NoteDoorbellN5Sta();
            UpdateLevel12Output();
        }

        /// <summary>
        /// Pure line evaluator (formerly CheckTriggerInterrupt): drive the CPU-visible level-12
        /// line = latched request AND interrupt-enable. NEVER modifies the latch. Call on every
        /// interrupt-enable change (LCON5 bit 0) so a held request re-asserts on re-enable and
        /// drops on disable - the hold-until-IDENT semantics.
        /// </summary>
        private void UpdateLevel12Output()
        {
            bool line;
            lock (_statusLock)
            {
                line = _level12InterruptPending
                    && ((statusRegister & StatusRegisterBits.InterruptEnabled) != 0);
            }
#if DEBUG_DETAIL
            if (line)
            {
                Log($"ND500 level 12 asserted (pending request + interrupts enabled)");
            }
#endif
            SetInterruptBit(line);
        }

        /// <summary>
        /// IDENT for level 12 = the ND-100 acknowledging the ND-500 completion interrupt.
        /// Hardware ruling (Ronny 2026-07-18): the real 3022 does NOT leave interrupts armed
        /// after IDENT - it clears BOTH the enable and the line. So we clear ALL THREE: the
        /// pending latch (request acknowledged), the interrupt-enable at its SOURCE (control
        /// bit 0) AND the status mirror (so a re-mirror can't revive it), and the line bit
        /// (base.IDENT). Aligns with the 7 other NDBus controllers (NDBusDeviceBase documents
        /// the enable-clear override) plus the dedicated latch the others don't need.
        /// </summary>
        internal override ushort IDENT(ushort level)
        {
            if (level == InterruptLevel)
            {
                lock (_statusLock)
                {
                    _level12InterruptPending = false;
                    controlRegister &= ~ControlWordBits.EnableInterruptFromND500; // clear at source (bit 0)
                    statusRegister &= ~StatusRegisterBits.InterruptEnabled;        // clear the mirror
                }
            }
            return base.IDENT(level); // clears the InterruptBits line bit + returns IdentCode
        }

        /// <summary>
        /// Test mode flag from Control Register
        /// </summary>
        public bool isTestMode { get { return (controlRegister & ControlWordBits.TestMode) != 0; } }

        /// <summary>
        /// Interface locked flag
        /// </summary>
        public bool isLocked { get { return (statusRegister & StatusRegisterBits.InterfaceLocked) != 0; } }


        /// <summary>
        /// ND-500 busy flag
        /// </summary>
        public bool isBusy { get { return (statusRegister & StatusRegisterBits.ND500Busy) != 0; } }

        /// <summary>
        /// ND-500 finished flag
        /// </summary>
        public bool isFinished { get { return (statusRegister & StatusRegisterBits.ND500Finished) != 0; } }




        /// <summary>
        /// Read ND-500 CPU register (type-safe access)
        /// </summary>
        public uint ReadCpuRegister(IND500Cpu.ND500Register register)
        {
            if (nd500Cpu == null)
                return 0;

            Registers regs = nd500Cpu.CpuRegisters as Registers;
            if (regs == null)
                return 0;

            switch (register)
            {
                // Core registers
                case IND500Cpu.ND500Register.PC:
                case IND500Cpu.ND500Register.P:
                    return regs.PC;
                case IND500Cpu.ND500Register.ST1:
                    return regs.ST.ST1;
                case IND500Cpu.ND500Register.ST2:
                    return regs.ST.ST2;

                // Integer registers
                case IND500Cpu.ND500Register.I1: return regs.I1;
                case IND500Cpu.ND500Register.I2: return regs.I2;
                case IND500Cpu.ND500Register.I3: return regs.I3;
                case IND500Cpu.ND500Register.I4: return regs.I4;

                // Float accumulators
                case IND500Cpu.ND500Register.A1: return regs.A1;
                case IND500Cpu.ND500Register.A2: return regs.A2;
                case IND500Cpu.ND500Register.A3: return regs.A3;
                case IND500Cpu.ND500Register.A4: return regs.A4;

                // Float extensions
                case IND500Cpu.ND500Register.E1: return regs.E1;
                case IND500Cpu.ND500Register.E2: return regs.E2;
                case IND500Cpu.ND500Register.E3: return regs.E3;
                case IND500Cpu.ND500Register.E4: return regs.E4;

                // Addressing registers
                case IND500Cpu.ND500Register.L: return regs.L;
                case IND500Cpu.ND500Register.B: return regs.B;
                case IND500Cpu.ND500Register.R: return regs.R;

                // Special purpose registers
                case IND500Cpu.ND500Register.TOS: return regs.TOS;
                case IND500Cpu.ND500Register.LL: return regs.LL;
                case IND500Cpu.ND500Register.HL: return regs.HL;
                case IND500Cpu.ND500Register.THA: return regs.THA;

                // Memory management registers
                case IND500Cpu.ND500Register.CED: return regs.CED;
                case IND500Cpu.ND500Register.CAD: return regs.CAD;
                case IND500Cpu.ND500Register.PS: return regs.PS;
                case IND500Cpu.ND500Register.DITBASE: return regs.DITBASE;

                // Control registers
                case IND500Cpu.ND500Register.OTE1: return regs.OTE1;
                case IND500Cpu.ND500Register.OTE2: return regs.OTE2;
                case IND500Cpu.ND500Register.CTE1: return regs.CTE1;
                case IND500Cpu.ND500Register.CTE2: return regs.CTE2;
                case IND500Cpu.ND500Register.MTE1: return regs.MTE1;
                case IND500Cpu.ND500Register.MTE2: return regs.MTE2;
                case IND500Cpu.ND500Register.TEMM1: return regs.TEMM1;
                case IND500Cpu.ND500Register.TEMM2: return regs.TEMM2;

                default:
                    return 0;
            }
        }

        /// <summary>
        /// Write ND-500 CPU register (type-safe access)
        /// </summary>
        public void WriteCpuRegister(IND500Cpu.ND500Register register, uint value)
        {
            if (nd500Cpu == null)
                return;

            Registers regs = nd500Cpu.CpuRegisters as Registers;
            if (regs == null)
                return;

            switch (register)
            {
                // Core registers
                case IND500Cpu.ND500Register.PC:
                case IND500Cpu.ND500Register.P:
                    regs.PC = value;
                    break;
                case IND500Cpu.ND500Register.ST1:
                    regs.ST.ST1 = value;
                    break;
                case IND500Cpu.ND500Register.ST2:
                    regs.ST.ST2 = value;
                    break;

                // Integer registers
                case IND500Cpu.ND500Register.I1: regs.I1 = value; break;
                case IND500Cpu.ND500Register.I2: regs.I2 = value; break;
                case IND500Cpu.ND500Register.I3: regs.I3 = value; break;
                case IND500Cpu.ND500Register.I4: regs.I4 = value; break;

                // Float accumulators
                case IND500Cpu.ND500Register.A1: regs.A1 = value; break;
                case IND500Cpu.ND500Register.A2: regs.A2 = value; break;
                case IND500Cpu.ND500Register.A3: regs.A3 = value; break;
                case IND500Cpu.ND500Register.A4: regs.A4 = value; break;

                // Float extensions
                case IND500Cpu.ND500Register.E1: regs.E1 = value; break;
                case IND500Cpu.ND500Register.E2: regs.E2 = value; break;
                case IND500Cpu.ND500Register.E3: regs.E3 = value; break;
                case IND500Cpu.ND500Register.E4: regs.E4 = value; break;

                // Addressing registers
                case IND500Cpu.ND500Register.L: regs.L = value; break;
                case IND500Cpu.ND500Register.B: regs.B = value; break;
                case IND500Cpu.ND500Register.R: regs.R = value; break;

                // Special purpose registers
                case IND500Cpu.ND500Register.TOS: regs.TOS = value; break;
                case IND500Cpu.ND500Register.LL: regs.LL = value; break;
                case IND500Cpu.ND500Register.HL: regs.HL = value; break;
                case IND500Cpu.ND500Register.THA: regs.THA = value; break;

                // Memory management registers
                case IND500Cpu.ND500Register.CED: regs.CED = value; break;
                case IND500Cpu.ND500Register.CAD: regs.CAD = value; break;
                case IND500Cpu.ND500Register.PS: regs.PS = value; break;
                case IND500Cpu.ND500Register.DITBASE: regs.DITBASE = value; break;

                // Control registers
                case IND500Cpu.ND500Register.OTE1: regs.OTE1 = value; break;
                case IND500Cpu.ND500Register.OTE2: regs.OTE2 = value; break;
                case IND500Cpu.ND500Register.CTE1: regs.CTE1 = value; break;
                case IND500Cpu.ND500Register.CTE2: regs.CTE2 = value; break;
                case IND500Cpu.ND500Register.MTE1: regs.MTE1 = value; break;
                case IND500Cpu.ND500Register.MTE2: regs.MTE2 = value; break;
                case IND500Cpu.ND500Register.TEMM1: regs.TEMM1 = value; break;
                case IND500Cpu.ND500Register.TEMM2: regs.TEMM2 = value; break;
            }
        }

        /// <summary>
        /// Read one 16-bit ND-100 word for the mailbox engine. The address is the
        /// emulator byte address the 24-bit MAR points at (2 bytes per ND-100 word,
        /// matching ReadND100Memory's convention). Addresses inside the shared-memory
        /// window are served from the MPM RAM directly (big-endian) so unit tests can
        /// place the mailbox there without a full ND-100 bus; anything else goes
        /// through the DMA path like the real microcode's TAG-OUT code 6.
        /// </summary>
        private ushort ReadNd100Word(uint byteAddress)
        {
            if (_deviceRam != null &&
                byteAddress >= SharedMemoryStart &&
                byteAddress + 1 < SharedMemoryStart + SharedMemorySize)
            {
                byte hi = _deviceRam.Read(byteAddress);
                byte lo = _deviceRam.Read(byteAddress + 1);
                return (ushort)((hi << 8) | lo);
            }

            // UNIT CHANGE - do not remove. NDBusDeviceBase.DMARead takes a PHYSICAL WORD
            // address and does its own `coreAddress << 1` to reach the byte-addressed
            // ISystemBus.ReadMemory16. This method's parameter is a BYTE address, so it
            // must be halved here. Passing the byte address straight through doubled every
            // address that missed the shared-memory window above. The mailbox never showed
            // it because the mailbox lives INSIDE the window and takes the _deviceRam
            // shortcut, never reaching this line; the bulk block copies (MICFU 30B/31B)
            // take their ND-100 com-buffer address out of the message and land in ordinary
            // ND-100 core, which is exactly the case that came here. Settled 2026-08-20 as
            // research item R4 - and it is ONE bug, not two cancelling: SharedMemoryStart
            // (0x00420000) is a correct BYTE base, confirmed against the live
            // MEMORY-CONFIGURATION reading (ND-500 address 0 = ND-100 word 010200000 =
            // byte 0x420000 = page 004100 * 2048).
            //
            // MEASURED, and it matters for how much you should trust this: the gate-5
            // cpu-stat boot produces BYTE-IDENTICAL console output with and without the
            // `>> 1` (same fatal, same MAR 00010220230, same N500 STATUS 000200, runs
            // 2026-08-20 21:23 and 21:28). So this line is fixed on CONTRACT grounds and
            // is currently UNEXERCISED by that boot - every access it makes stays inside
            // the shared-memory window and returns above. The fix is a precondition for
            // the bulk block copies, not a cure for the cpu-stat stop.
            int word = DMARead(byteAddress >> 1);
            return word < 0 ? (ushort)0 : (ushort)word;
        }

        /// <summary>
        /// Write one 16-bit ND-100 word for the mailbox engine (answer write-back,
        /// the microcode's TAG-OUT code 7 path). Same addressing as ReadNd100Word.
        /// </summary>
        private void WriteNd100Word(uint byteAddress, ushort value)
        {
            if (_deviceRam != null &&
                byteAddress >= SharedMemoryStart &&
                byteAddress + 1 < SharedMemoryStart + SharedMemorySize)
            {
                // Marked so the trace names the SERVICER as the writer. This path pokes the
                // device RAM straight - no CPU store, no DMAWrite - so before this marker its
                // writes showed as `unattributed` on the servicer's own thread while the
                // ND-100's PC stamp made them look like ND-100 code.
                ServicerWriteDepth++;
                try
                {
                    _deviceRam.Write(byteAddress, (byte)(value >> 8));
                    _deviceRam.Write(byteAddress + 1, (byte)(value & 0xFF));
                }
                finally { ServicerWriteDepth--; }
                return;
            }

            // Same unit change as ReadNd100Word - DMAWrite takes a PHYSICAL WORD address
            // and shifts it left itself. See the long note there (research item R4).
            DMAWrite(byteAddress >> 1, value);
        }

        /// <summary>
        /// Read 32-bit value from ND-100 memory (DMA access)
        /// </summary>
        private uint ReadND100Memory(uint address)
        {
            // UNIT INCONSISTENCY, FLAGGED NOT FIXED (2026-08-20, research item R4).
            // DMARead takes a PHYSICAL WORD address, so the `+ 2` below steps TWO words
            // (four bytes) to reach what should be the adjacent 16-bit half. Either this
            // stride is wrong, or `address` is meant as a byte address and the first
            // DMARead is double-shifted - exactly one of the two lines is wrong and I
            // have not established which, so nothing is changed here. This is NOT the
            // path the microword engine uses (CpuND500UCAdapter calls
            // MicrowordDmaReadWord directly); it serves the older TAG 6/7 handler in
            // ProcessTagOut, where the caller passes the raw MAR. Settle it before
            // relying on the TAG 6/7 path for anything.
            int lowWord = DMARead(address);
            int highWord = DMARead(address + 2);

            if (lowWord < 0 || highWord < 0)
                return 0; // Memory access failed

            return ((uint)highWord << 16) | (uint)lowWord;
        }

        /// <summary>
        /// Write 32-bit value to ND-100 memory (DMA access)
        /// </summary>
        private void WriteND100Memory(uint address, uint data)
        {
            // Use DMA mechanism from base class
            DMAWrite(address, (ushort)(data & 0xFFFF));          // Low word
            DMAWrite(address + 2, (ushort)((data >> 16) & 0xFFFF)); // High word
        }

        /// <summary>
        /// Set operation completed and trigger interrupt if enabled
        /// </summary>
        private void SetOperationComplete()
        {
            // One atomic step: no observable busy-cleared-but-not-finished state
            // (this runs on the CPU thread for M1 async stop completions - R2-1)
            UpdateStatusBits(set: StatusRegisterBits.ND500Finished, clear: StatusRegisterBits.ND500Busy);

            // The completion LATCHES the level-12 request (R2-8/R2-9); the line then asserts
            // iff interrupts are enabled. The answer/N5STA write already happened before this
            // call (Q7: no ND-100 poll window -> answer-before-interrupt-edge is the invariant,
            // and it holds - the servicer writes N5STA, then AnswerWritten -> here raises it).
            LatchLevel12Request();
        }

        /// <summary>
        /// Process a TAG-OUT command driven by the ND-500 microcode (5015 -> 3022,
        /// carve section 10.2). The 3-bit code operates on the 3022's own registers.
        /// Codes 6/7 are the microcode's DMA against ND-100 memory (message fetch /
        /// answer write-back) - they do NOT signal completion; completion travels
        /// through the activate/finish protocol (ND500Finished + the level-12 latch).
        /// </summary>
        private void ProcessTagOut(ushort tagValue)
        {
            TagOutCodes code = (TagOutCodes)(tagValue & 0x07);

#if DEBUG_DETAIL
            Log($"TAG-OUT command: {code}");
#endif

            switch (code)
            {
                case TagOutCodes.ReadMemoryAddressRegister:
                    // ND-500 wants to read MAR
                    dataRegister = mar;
                    break;

                case TagOutCodes.WriteMemoryAddressRegister:
                    // ND-500 wants to write MAR
                    mar = dataRegister & 0xFFFFFF; // 24-bit only
                    break;

                case TagOutCodes.ReadStatusRegister:
                    // ND-500 wants to read status
                    dataRegister = (ushort)statusRegister;
                    break;

                case TagOutCodes.WriteStatusRegister:
                    // ND-500 wants to write status
                    WriteStatus((StatusRegisterBits)(dataRegister & 0xFFFF));
                    break;

                case TagOutCodes.ReadControlRegister:
                    // ND-500 wants to read control
                    dataRegister = (uint)controlRegister;
                    break;

                case TagOutCodes.ResetActivate:
                    // TAG 5 = RESET ACTIVATE: drops the activate condition (the
                    // CONTROL activate bit that feeds the CPU's S2 bit 5) so the
                    // IDLE loop stops re-dispatching the same activate. It does
                    // NOT touch the interface lock - carved 2026-08-11 from
                    // CONT-STORE-10611: the microcode issues TAG 5 at 007573,
                    // at activate-handler ENTRY, and the lock demonstrably stays
                    // up through the whole queue walk (the mailbox exit has no
                    // UNLOCK; the lock drops via TERM5/UNLC5 or the UNLOCK
                    // discrete on the terminate/power-fail paths only). The old
                    // model here ("this unlocks the interface") predated the
                    // carve and was wrong.
                    controlRegister &= ~ControlWordBits.ActivateND500Operation;
                    break;

                case TagOutCodes.ReadDataRegister:
                    // ND-500 microcode reads from ND-100 memory at address in MAR
                    // (message-block fetch). Plain DMA - does NOT signal completion;
                    // completion travels through the activate/finish protocol only.
                    dataRegister = ReadND100Memory(mar);
                    break;

                case TagOutCodes.WriteDataRegister:
                    // ND-500 microcode writes to ND-100 memory at address in MAR
                    // (answer write-back). Plain DMA - does NOT signal completion.
                    WriteND100Memory(mar, dataRegister);
                    break;
            }
        }

        /// <summary>
        /// Process a TAG-IN strobe code written by the ND-100 via LTAG5 (IOX offset 11).
        /// Direction per the carve (section 10.1): ND-100 -> 5015. The 4-bit code
        /// (enum TagInCodes) clocks/enables registers ON THE 5015 CARD (DATA-IN/OUT,
        /// WA, BREAK, CSCNT - also the control-store load path).
        /// TAG-IN bit 5 (0x20 / octal 40) = "Return TAG" flag (returns TAG-IN bits 0-4).
        ///
        /// Phase 1 (ND500-BUS-INTERFACE-DESIGN.md): there is no 5015 object yet, so the
        /// 3022 only LATCHES the value; the strobes will be routed over the
        /// ND500InterfaceLink to ND500ControlII in Phase 3. A previous version applied
        /// the strobes to the 3022's OWN registers (WACLK clobbered the 3022 MAR,
        /// DICLK1/2 loaded DATA from the tag word itself, DUNL cleared the 3022 lock) -
        /// all wrong-side effects, removed.
        /// </summary>
        private void ProcessTagIn(ushort tagValue)
        {
            // Check Return TAG flag (bit 5 = octal 40 = 0x20)
            // "bit 5 (octal 040) is used to return TAG-IN bits (0-4)" (carve 10.1)
            bool returnTag = (tagValue & 0x20) != 0;

            if (returnTag)
            {
#if DEBUG_DETAIL
                Log($"TAG-IN return flag (bit 5) set - latching raw value");
#endif
                // Store raw TAG-IN value for read-back via RTAG5
                tagInRegister = tagValue;
                return; // Don't strobe
            }

#if DEBUG_DETAIL
            // Extract operation code (bits 0-3) for the log
            Log($"TAG-IN strobe: {(ND500ControlII.TagInCode)(tagValue & 0x0F)} -> 5015 over the link");
#endif

            // ── Phase 3: route the strobe over the cable to the 5015 ──
            // The full 16-code table (carve 10.1) lives on the card
            // (ND500ControlII.OnTagIn), including the trace-proven control-store
            // engine: the SINTRAN loader VERIFIES the download by reading back
            // words 0-7 (CSCNT read-bit + DUEN + EDUTEN + CLKD5 + test-mode
            // DATA read) and aborts with "Error in loading Control Store" if
            // the data does not match - so the CS parts must actually be
            // stored, on the 5015 where they belong. The DBU pairs carry the
            // 3022's DATAX value the strobed register clocks in.
            link.TagInStrobe(tagValue & 0x0F, csDataX);

            // Store TAG-IN value for reading back via RTAG5
            tagInRegister = tagValue;
        }

        /// <summary>
        /// Source the 3RMICV micro-version reply from the LOADED ND500 control store.
        /// Called at MICRO-START (RETG5 restart) - the moment a freshly loaded store
        /// takes effect. ND500 144-bit convention (byte-verified against the real
        /// CONT-STORE-10611 image, 2026-08-10): the version identifier is word 0
        /// bits 15-0 (= CS0, part index 8) - the field the original N500 assembler
        /// stamped (guide 14.9). The microcode's own read-micro-version routine
        /// (function 1, dispatch 007637 -> 011430) answers with the SAME value as a
        /// LARG constant: 24563B = 10611 decimal for CONT-STORE-10611.DATA - the image
        /// is literally named after it. Mirrors OctobusND5000Station's Task #16
        /// (there: CS word 1 LARG on the 128-bit format). Skips a zero word (store
        /// not loaded) and never overrides an operator-explicit setting.
        /// </summary>
        private void DeriveMicroVersionFromControlStore()
        {
            if (servicer.MicroVersionExplicit)
                return;

            ushort version = controlII.ReadControlStorePart(0, 8);   // word 0, CS0 (bits 15-0)
            if (version != 0)
            {
                servicer.MicroVersion = version;
                Trace3022($"  3RMICV MicroVersion := 0x{version:X4} ({Convert.ToString(version, 8)}B) from ND500 control-store word 0 CS0");
            }
        }

        // ── 3022-side DATAX register (carried to the 5015 on the DBU pairs) ──
        private ushort csDataX;          // last DATAX value (LLOW5 write)

        public override ushort Read(int address)
        {
            Register r = (Register)address;
            ushort value = 0;

            // Check test mode


            switch (r)
            {
                case Register.ReadMarX2:
                    // Read MAR (requires 2 reads for 24-bit value)
                    // First read: low 16 bits, second read: high 8 bits
                    if (mar_read_ff)
                    {
                        // second read, high 8 bit of 24 bit
                        value = (ushort)((mar >> 16) & 0xFF);
                    }
                    else
                    {
                        // First read, lower 16 of 24 bit
                        value = (ushort)(mar & 0xFFFF);
                    }
                    mar_read_ff = !mar_read_ff;

                    break;

                case Register.ReadStatusRegister:
                    // Build status register
                    /*
					WriteStatus(0);
					if (isBusy) statusRegister |= (ushort)StatusRegisterBits.ND500Busy;
					if (isFinished) statusRegister |= (ushort)StatusRegisterBits.ND500Finished;
					if (isLocked) statusRegister |= (ushort)StatusRegisterBits.InterfaceLocked;
					*/
                    // (The page-in coupling poll driver was here on the READ, but status-register READS
                    // go silent once the bridge phase ends - see the WRITE-path hook in Write(), which
                    // fires continuously through the swapper spin.)
                    value = (ushort)statusRegister;
                    break;

                case Register.ReadControlRegister:
                    if (!isLocked || isTestMode)
                        value = (ushort)controlRegister;
                    break;

                case Register.MasterClear:
                    if (!isLocked && isTestMode)
                    {
                        // In test mode: Read DATA (low 16 bits)
                        value = (ushort)(dataRegister & 0xFFFF);
                    }
                    else if (!isTestMode)
                    {
                        // MCLR5 strobe fires on IOX READ too - trace-proven 2026-07-16
                        // ("Read from MasterClear" in the 5MCLE sequence; carve: AAT 6; IOXT).
                        if (nd500Cpu != null)
                        {
                            nd500Cpu.Reset();
                        }
                        SetInterruptBit(false);
                        Reset();
                        // MCLR5 = "restart microcode CS 0": rerun the real init
                        // path to IDLE on an attached microword engine.
                        MicrowordMicroStart();
                    }
                    break;

                case Register.ReadTagIn:
                    if (!isTestMode)
                    {
                        value = tagInRegister;
                    }
                    else if (!isLocked)
                    {
                        // Test mode: Read UPPER-LIM (HL register)
                        value = (ushort)(ReadCpuRegister(IND500Cpu.ND500Register.HL) & 0xFFFF);
                    }
                    break;

                case Register.ReadLowerLimit:
                    if (!isLocked && isTestMode)
                    {
                        // Test mode: Read LOWER-LIM (LL register)
                        value = (ushort)(ReadCpuRegister(IND500Cpu.ND500Register.LL) & 0xFFFF);
                    }
                    break;

                case Register.SetLock:
                    // SLOC5/UNLC5 are STROBES: the live trace (2026-07-16) proves
                    // SINTRAN's WRTAG/WRDAT helpers execute UNLC5 as an IOX READ
                    // ("Read from ReleaseLock value 1" in the control-store load loop).
                    // Returning state WITHOUT strobing left the interface locked
                    // through the whole CS load -> every LCON5 write was ignored
                    // (locked+not-test) -> load/verify failed -> ECSLOAD forever
                    // ("Loading Control Store" hang). The strobe must fire on read
                    // AND write. Return value: prior lock state (diagnostic).
                    value = isLocked ? (ushort)1 : (ushort)0;
                    SetStatusBits(StatusRegisterBits.InterfaceLocked);
                    break;

                case Register.ReleaseLock:
                    value = isLocked ? (ushort)1 : (ushort)0;
                    ClearStatusBits(StatusRegisterBits.InterfaceLocked);
                    break;
            }

#if DEBUG_DETAIL
            Log($"Read from {r} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }

        public override void Reset()
        {
            mar = 0;
            mar_read_ff = false;
            mar_write_ff = false;
            // STATUS = 0 leaves bit 9 (5CLOST, micro clock stopped) CLEAR = control
            // store loaded / clock running. This is the gate the SINTRAN monitor tests
            // before VERSION etc. - it must pass on a ready/idle ND-500 (design doc
            // section 5.3, "control-store gate"). Only RETG5 MicroclockStop sets it.
            WriteStatus(0);
            controlRegister = 0;
            dataRegister = 0;
            tagInRegister = 0;
            tagOutRegister = 0;

            // Master-clear / reset acknowledges any pending level-12 request (R2-8/R2-9).
            // Both MCLR5 strobe paths (IOX read + write) route through Reset(), so this is
            // the single latch-clear point besides IDENT.
            lock (_statusLock) { _level12InterruptPending = false; }

            // MSTR.CLR discrete travels the cable too (drops a stale 5015 DATA-OUT
            // enable; the 5015 registers and control store survive, as the CS-load
            // protocol requires). Null-guarded: base reset may run before the ctor
            // creates the link.
            link?.MasterClear();

#if DEBUG_DETAIL
            Log($"RESET");
#endif
        }

        public override void Write(int address, ushort value)
        {
            Register r = (Register)address;

#if DEBUG_DETAIL
            Log($"Write to {r} value {Numeric.Num2Str(value)}");
#endif

            // Bug B trace (opt-in): every IOX write, with the pre-write mode/lock context.
            // STATUS shown via the [Flags] enum ToString so the bits are human-readable (Ronny's ask).
            Trace3022($"W {r}(offs{address})=0x{value:X4} [lock={(isLocked ? 1 : 0)} test={(isTestMode ? 1 : 0)} STATUS=0x{(ushort)statusRegister:X4} ({statusRegister})]");

            // NOTE: a page-in coupling poll driver was here (on the station WRITE), but MEASURED that the
            // ND-100's spin-phase writes bypass this Write() - 17,294 writes ran to instr #1.88M without
            // ever reaching here - so the write path is NOT a reliable coupling driver during the swapper
            // spin. The demand-zero fallback is now driven from the ND-100 INSTRUCTION LOOP
            // (CpuND100.ExecuteOneClockCycleImpl, every 512 instrs), which keeps running to the end.

            switch (r)
            {
                case Register.LoadMarX2:
                    // Write MAR (requires 2 writes for 24-bit value), MS PART FIRST
                    // per the carve (section 3.2 "Load MAR - 2 writes, MS first" and
                    // the ACT50 sequence: step 1 A:=5MBBANK, step 2 A:=message address).
                    // The read side (RMAR5) is LS first - the two directions differ.
                    if (mar_write_ff)
                    {
                        // Second write: low 16 bits
                        mar = (mar & 0xFFFF0000) | value;
                    }
                    else
                    {
                        // First write: high 8 bits (bank; only bits 0-7 of a 24-bit address)
                        mar = (mar & 0x0000FFFF) | ((uint)(value & 0xFF) << 16);
                    }
                    // Trace the MAR build: which half this write landed in (the ff phase
                    // BEFORE the toggle) and the resulting 24-bit mar. A desynced ff phase
                    // would swap bank/addr and mis-point the servicer (Bug B suspect).
                    Trace3022($"  MARBUILD half={(mar_write_ff ? "LS" : "MS")} wrote=0x{value:X4} -> mar=0x{mar:X6}");
                    mar_write_ff = !mar_write_ff;
                    break;

                case Register.LoadStatusRegister:
                    if (!isLocked && isTestMode)
                    {
                        // LSTA5: bits 0, 5, 9 and 15 are NOT writable (TST26 / carve
                        // section 4). Bit 0 mirrors CONTROL bit 0, bit 5 is the lock,
                        // bit 9 is the micro-clock state, bit 15 mirrors CONTROL bit 15.
                        const ushort LSTA5_WRITABLE = unchecked((ushort)~0x8221); // ~(bit15|bit9|bit5|bit0)
                        lock (_statusLock) // atomic masked RMW (R2-1)
                        {
                            statusRegister = (StatusRegisterBits)(
                                ((ushort)statusRegister & 0x8221) | (value & LSTA5_WRITABLE));
                        }
                        UpdateLevel12Output(); // re-evaluate the line (LSTA5 can't touch bit 0, but harmless)
                    }
                    break;

                case Register.LoadControlRegister:
                    if (!isLocked || isTestMode)
                    {
                        controlRegister = (ControlWordBits)value;

                        // STATUS bit 0 = "interrupt enabled" and bit 15 mirror CONTROL
                        // bits 0/15 (carve section 4 STATUS bit map, grade MANUAL).
                        // This is what lets UpdateLevel12Output see the int-enable
                        // the driver wrote with LCON5 (ACT50 writes CONTROL=5).
                        if ((value & 0x0001) != 0)
                            SetStatusBits(StatusRegisterBits.InterruptEnabled);
                        else
                            ClearStatusBits(StatusRegisterBits.InterruptEnabled);
                        if ((value & 0x8000) != 0)
                            SetStatusBits((StatusRegisterBits)0x8000);
                        else
                            ClearStatusBits((StatusRegisterBits)0x8000);

                        // R2-8: ANY LCON5 bit-0 change re-evaluates the level-12 line so a held
                        // (un-IDENTed) request re-asserts on re-enable and drops on disable -
                        // hold-until-IDENT. Runs on every LCON5 write, not just the activate.
                        UpdateLevel12Output();

                        // Handle programmed clear
                        if ((controlRegister & ControlWordBits.ND500ProgrammedClear) != 0)
                        {
                            if (nd500Cpu != null)
                            {
                                nd500Cpu.Reset();
                            }
                            // Programmed clear restarts a microword engine the
                            // same way MCLR5 does (CS 0 -> init path -> IDLE).
                            MicrowordMicroStart();
                        }

                        // Handle activate operation
                        if ((controlRegister & ControlWordBits.ActivateND500Operation) != 0)
                        {
                            // Per hardware docs: "Bit 2 - Activate ND-500 operation (and lock the communication)"
                            // Lock the interface while ND-500 is running
                            SetStatusBits(StatusRegisterBits.InterfaceLocked);

                            // Clear finished. BUSY is NOT set here: SINTRAN's WRTAG
                            // helper wraps EVERY TAG strobe in LCON5:=44B, and setting
                            // busy on each left it stuck (live trace 2026-07-16 second
                            // run: idle RSTA5 polls returned $204 = 5CLOST+BUSY; the
                            // gate doc demands idle STATUS 0). Busy is managed by the
                            // message engine (set + cleared around real work).
                            ClearStatusBits(StatusRegisterBits.ND500Finished);

                            // R2-9: re-evaluate the line ONLY - a new activate clears Finished
                            // but must NOT clear a pending, unacknowledged level-12 request.
                            UpdateLevel12Output();

                            Trace3022($"  ACTIVATE mar=0x{mar:X6} (word)={(mar & 0xFFFFFF)} ctrl=0x{value:X4}");
                            ExecuteND500Operation();
                        }
                    }
                    break;

                case Register.MasterClear:
                    if (!isTestMode)
                    {
                        // Master clear strobe - available in BOTH not-test decodes
                        // (locked AND unlocked; four-mode table, carve 3.2). BYTE-PROVEN:
                        // the FUNCS 5MCLE body (035B MASTER-CLEAR, @153304B) issues
                        // "AAT 6; IOXT" with NO SLOC5 before it - requiring the lock here
                        // made SINTRAN's master clear a silent no-op and left 5CLOST
                        // stuck, hanging every command in "Loading Control Store".
                        if (nd500Cpu != null)
                        {
                            nd500Cpu.Reset();
                        }
                        SetInterruptBit(false);
                        Reset();
                        // MCLR5 = "restart microcode CS 0": rerun the real init
                        // path to IDLE on an attached microword engine.
                        MicrowordMicroStart();
                    }
                    else if (!isLocked)
                    {
                        // Test mode: Load DATA (low 16 bits)
                        dataRegister = (dataRegister & 0xFFFF0000) | value;
                    }
                    break;

                case Register.Terminate:
                    if (isLocked && !isTestMode)
                    {
                        // Terminate operation: always release the lock + activate bit.
                        bool completionPending = isFinished; // captured BEFORE we touch status
                        ClearStatusBits(StatusRegisterBits.InterfaceLocked);
                        controlRegister &= ~ControlWordBits.ActivateND500Operation;
                        ClearStatusBits(StatusRegisterBits.ND500Busy);

                        // TERM5 must only RE-AFFIRM an existing completion, never MANUFACTURE one.
                        // For a real ND500 MESSAGE, SetOperationComplete has already set
                        // ND500Finished before TERM5, so TERM5 re-affirms it and raises its OWN
                        // (second) level-12 pulse (S1 finding: two interrupts per message).
                        // But for a BARE unlock with NO pending completion (SINTRAN's XTER500 /
                        // XACT500 driving the ND-500 during the CONTROL-STORE LOAD), the interface
                        // is locked-but-not-finished; synthesizing ND500Finished here left the
                        // finished bit STUCK through the CS-load and hung SINTRAN in an infinite
                        // LCON5/TERM5/LSTA5 retry (root-caused 2026-07-19 via the carve + 3022
                        // RegisterTrace). The CS-LOAD-TRACE doc's healthy STATUS timeline is
                        // $004/$024/$200/$0 - it NEVER shows $0008. So only re-affirm/latch when a
                        // completion was already pending.
                        if (completionPending)
                        {
                            SetStatusBits(StatusRegisterBits.ND500Finished);
                            LatchLevel12Request();
                        }
                    }
                    else if (!isLocked && isTestMode)
                    {
                        // Test mode: Load DATA (high 16 bits)
                        dataRegister = (dataRegister & 0x0000FFFF) | ((uint)value << 16);
                    }
                    break;

                case Register.WriteTagOut:
                    if (!isTestMode)
                    {
                        // LTAG5 (offset 11): the ND-100 writes a TAG-IN strobe code that
                        // lands on the 5015 (carve 10.1). NOT the TAG-OUT direction -
                        // TAG-OUT is driven by the ND-500 microcode (see OnND500WritesTag).
                        ProcessTagIn(value);
                    }
                    else if (!isLocked)
                    {
                        // Test mode: Load UPPER-LIM (HL register)
                        WriteCpuRegister(IND500Cpu.ND500Register.HL, value);
                    }
                    break;

                case Register.WriteDataX:
                    // The DATAX value feeds the 5015 (DICLK1/DIEN route it to the CDB) -
                    // capture it for the control-store engine in every mode (trace-proven:
                    // the loader writes DATAX in the WRTAG lock/unlock cycle).
                    csDataX = value;
                    if (isLocked && !isTestMode)
                    {
                        // Write DATAX (extended data)
                        dataRegister = (dataRegister & 0x0000FFFF) | ((uint)value << 16);
                    }
                    else if (!isLocked && isTestMode)
                    {
                        // Test mode: Load LOWER-LIM (LL register)
                        WriteCpuRegister(IND500Cpu.ND500Register.LL, value);
                    }
                    break;

                case Register.WriteData:
                    // CLKD5 = "clock DATA" STROBE: when the 5015 DATA-OUT is enabled
                    // (DUEN/EDUTEN), this clocks the enabled data - the control-store
                    // read-back part - into the 3022 DATA register, where the loader's
                    // test-mode DATA read (offset 6) picks it up for the verify
                    // compare (trace-proven sequence: CSCNT(read) -> DUEN -> EDUTEN ->
                    // CLKD5 -> LCON5:=28 -> read DATA). The written value is a don't-care.
                    if (controlII.TryClockDataOut(out ushort dataOutValue))
                    {
                        dataRegister = (dataRegister & 0xFFFF0000) | dataOutValue;
                    }
                    else if (isLocked)
                    {
                        // Write DATA (low 16 bits) - used for DMA data transfers
                        dataRegister = (dataRegister & 0xFFFF0000) | value;
                    }
                    break;

                case Register.SetLock:
                    // SLOC5 (014 oct): set the interface lock (STATUS bit 5).
                    // SINTRAN enable sequence step 4 (carve 5.3): LCON5=10, LSTA5=0,
                    // LCON5=1, SLOC5. Value on the bus is unused - it is a strobe.
                    SetStatusBits(StatusRegisterBits.InterfaceLocked);
                    break;

                case Register.ReleaseLock:
                    // UNLC5 (016 oct): release the interface lock (STATUS bit 5).
                    // 5MCST step 1 (carve 9.1): UNLC5, LCON5=40, RETG5=2.
                    ClearStatusBits(StatusRegisterBits.InterfaceLocked);
                    break;
                case Register.ReturnGate:
                {
                    // RETG5 - Return Gate / Microclock Control
                    // Used by SINTRAN 5MCST (Micro Stop) routine during boot and forced termination
                    //
                    // Bit 1 (0x02) = Microclock Stop command
                    // This halts the ND-500 microcode execution and sets 5CLOST status bit

                    if ((value & (ushort)ReturnGateBits.MicroclockStop) != 0)
                    {
                        // Microclock STOP command
                        // Sets status bits that SINTRAN will observe on next poll.
                        // No explicit CPU halt call needed - SINTRAN doesn't wait for confirmation.
                        // In real hardware, this physically stops the microclock.
                        // The ND-500 CPU emulator should check ND500MicroClockStopped during execution.
                        SetStatusBits(StatusRegisterBits.ND500MicroClockStopped);  // Set 5CLOST (bit 9)
                        ClearStatusBits(StatusRegisterBits.ND500Busy);              // Clear busy
                        ClearStatusBits(StatusRegisterBits.InterfaceLocked);        // Unlock interface

                        Trace3022($"  RETG5 STOP (0x{value:X2}) -> 5CLOST SET");
#if DEBUG_DETAIL
                        Log($"RETG5: Microclock STOP command (0x{value:X2}) - 5CLOST set");
#endif
                    }
                    else
                    {
                        // RETG5 with the STOP bit CLEAR = restart the micro clock.
                        // BYTE-PROVEN: the FUNCS MPSTA body (025B MICRO-START, @153006B-
                        // 153011B) ends with "SAA 0; AAT 17; IOXT" - RETG5 := 0 is what
                        // brings the CPU back after LOAD-CONTROL-STORE. Ignoring this
                        // write left 5CLOST stuck and every MON-60 command returned
                        // ECSLOAD ("Loading Control Store" ... "Error in loading Control
                        // Store" on the live machine).
                        ClearStatusBits(StatusRegisterBits.ND500MicroClockStopped); // Clear 5CLOST

                        // MICRO-START is when a freshly loaded control store takes effect -
                        // derive the 3RMICV reply from it (ND500 Task #16 counterpart).
                        DeriveMicroVersionFromControlStore();

                        // A microword engine restarts from CS 0 at micro-start
                        // (whether RETG5 resumes or restarts is not doc-settled;
                        // CS 0 is the only defined entry - see the adapter docs).
                        MicrowordMicroStart();

                        Trace3022($"  RETG5 RESTART/MICRO-START (0x{value:X2}) -> 5CLOST CLEARED");
#if DEBUG_DETAIL
                        Log($"RETG5: Microclock RESTART (0x{value:X2}) - 5CLOST cleared");
#endif
                    }
                }
                break;
            }


        }

        /// <summary>
        /// The MICFU code of the last mailbox message processed by the activate/answer
        /// engine, or null if no message has been processed. Diagnostic/test hook.
        /// (Forwards to the shared servicer since the S0 extraction.)
        /// </summary>
        public N5MicroFunction? LastProcessedMicroFunction => servicer.LastProcessedMicroFunction;

        /// <summary>
        /// OPT-IN register-level trace hook (Bug B investigation, 2026-07-18). Null by
        /// default = zero overhead. When set, the 3022 emits one line at each state-
        /// changing event (IOX writes, RETG5 micro-clock stop/restart, activate, and the
        /// mailbox dispatch outcome) so a harness can capture the exact IOX sequence that
        /// underlies the "status" activate/finished oscillation. Reads are NOT traced
        /// (RSTA5 polling would flood). Diagnostic only - carries no protocol semantics.
        /// </summary>
        public Action<string> RegisterTrace;

        /// <summary>
        /// Optional hooks the machine wires to the RTC's <c>PauseWallClock</c>/
        /// <c>ResumeWallClock</c> so the synchronous ND-500 microword engine run in
        /// <see cref="ExecuteND500Operation"/> does not leak host wall-clock time into
        /// SINTRAN's real-time clock (and its ND-500 timeout). Null = no-op (e.g. the
        /// servicer path or deterministic-mode machines).
        /// </summary>
        public Action PauseHostClock;
        public Action ResumeHostClock;

        /// <summary>Emit a register-level trace line if the hook is attached (no-op otherwise).</summary>
        private void Trace3022(string msg) => RegisterTrace?.Invoke(msg);

        /// <summary>
        /// Byte address of the last mailbox message processed. Diagnostic/test hook.
        /// (Forwards to the shared servicer since the S0 extraction.)
        /// </summary>
        public uint LastProcessedMessageAddress => servicer.LastProcessedMessageAddress;

        /// <summary>
        /// Raised when the activate/answer engine has processed a mailbox message —
        /// BEFORE the answer status is written (S0 review F4: result data must be in
        /// place before N5STA:=3 releases SINTRAN; completion is signalled after).
        /// Allows an attached ND-500 CPU / 5015 model to add result data.
        /// (Forwards to the shared servicer since the S0 extraction.)
        /// </summary>
        public event Action<uint, ushort> MessageProcessed
        {
            add => servicer.MessageProcessed += value;
            remove => servicer.MessageProcessed -= value;
        }

        #region IServicerHost (the 3022 as the servicer's classic-generation bus host)

        // Explicit implementations delegate to the existing private helpers so the
        // memory-access behavior is byte-for-byte the pre-extraction one.

        ushort IServicerHost.ReadNd100Word(uint byteAddress) => ReadNd100Word(byteAddress);

        void IServicerHost.WriteNd100Word(uint byteAddress, ushort value) => WriteNd100Word(byteAddress, value);

        // ND-500 address 0 = the MPM window start (MEM-CONF: ND-100 page 4100B) -
        // the 13B/14B RESIRD/RESIWR mapping this engine has always used.
        uint IServicerHost.Nd500AddressBase => SharedMemoryStart;

        // ND500 3022: X5BEX / LINK are 24-bit ND-100 WORD addresses (MAR convention). byte = word<<1.
        // (Unchanged from the previous inline ProcessChain behaviour; the octobus host differs.)
        uint IServicerHost.ResolveMailboxLink(uint linkValue) => (linkValue & 0xFFFFFF) << 1;

        /// <summary>
        /// Managed thread id of the thread synchronously inside the servicer's
        /// chain walk (0 = none) - answers written ON THAT THREAD complete via
        /// the return value, not via AnswerWritten (M1: asynchronous stop
        /// answers DO complete here). THREAD-IDENTITY, not a bool, per
        /// validation flag 1a (bus session 2026-07-17): with a plain bool, a
        /// CPU-thread stop landing while the IOX thread is mid-ProcessChain for
        /// a DIFFERENT message would see "in sync" and silently skip its
        /// completion - a lost level-12 wakeup. Comparing the calling thread's
        /// id suppresses completion only for answers that are genuinely part of
        /// the synchronous activate.
        /// </summary>
        private int _syncMailboxThreadId;

        // ND500 3022 completion has TWO shapes:
        //  - synchronous (the activate itself answered): driven by the
        //    ProcessMessage return value in ExecuteND500Operation - AnswerWritten
        //    is a no-op there (pre-M1 behavior, unchanged).
        //  - asynchronous (M1 answer-at-stop: a MON/trap stop answers the
        //    process's activation message OUTSIDE any activate): THIS is where
        //    finished + level 12 must fire - the microcode's MSG_END -> TAG-OUT
        //    completion made explicit.
        void IServicerHost.AnswerWritten(uint messageByteAddress)
        {
            if (System.Threading.Volatile.Read(ref _syncMailboxThreadId) != System.Environment.CurrentManagedThreadId)
            {
                SetOperationComplete();
            }
        }

        void IServicerHost.ServicerLog(string message) => Log(message);

        // DIAGNOSTIC [Ronny 2026-09-12]: full shared-memory read+write trace for the duration of one
        // forwarded MON call. Armed by the servicer on a 412B forward, disarmed on its answer, so the
        // ring holds EXACTLY what SINTRAN's connect handler reads/writes in shared memory during the
        // call. No window filter (FilterHi via EnableWindow(0, ~0) admits every address), so it
        // sidesteps the MPM offset-vs-machine address-basis question. Dumped via _mpmTrace.Dump().
        void IServicerHost.SetMonWindowMpmTrace(bool on)
        {
            if (_mpmTrace == null) return;
            if (on)
            {
                _mpmTrace.SetCapacity(524288);

                // INDEX-REGION READ+WRITE mode (RETROCORE_ND500_MONWIN_IDXWIN=1): NARROW windows over
                // seg-5 index entries 8..15 in BOTH address views - the ND-500 read view (MPM offset
                // 0x35010..0x35020, where FINDX loads entry 9=0x35012 / entry 14=0x3501C) and the
                // ND-100 write view (window 0x455010..0x455020, where the connect wrote entry 14). This
                // captures BOTH FINDX's index READS and the connect's WRITES for those entries, WITHOUT
                // the WAITF poll flood (its 0x_004 addresses are outside these windows). It splits the
                // read-path fork [2026-09-12]: does FINDX load 0x3501C and get 0x4FD8 (=> multi-level
                // walk to an empty level-2), or load a different cell / get 0 (=> read aliasing)?
                if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("RETROCORE_ND500_MONWIN_IDXWIN")))
                {
                    // NARROW index windows (entries 8..15) only. A WIDE descriptor-region window over
                    // the register block (0x445000 size 0x1000) with reads+writes OOM'd the test host
                    // 2026-09-12 - the swapper hammers that region, filling the 524288 ring and
                    // allocating per entry until the testhost died. The STATE the swapper gates on is
                    // captured live and capped instead via RETROCORE_ND500_STATEGATE_PCS (CpuND500), so
                    // this window stays small.
                    _mpmTrace.CaptureReads = true;
                    _mpmTrace.CaptureWrites = true;
                    _mpmTrace.EnableWindow(0x35010u, 0x10u);   // ND-500 read view, entries 8..15
                    _mpmTrace.AddWindow(0x455010u, 0x10u);     // ND-100 window write view, entries 8..15
                }
                else
                {
                    // WRITES-ONLY, WHOLE-MPM (default). Measured 2026-09-12: reads flooded the window
                    // (~4.7M accesses, ~97% a WAITF-style poll spin) and wrapped the ring, flushing the
                    // connect. Writes are ~2.8% (~130k), which fit the ring without wrapping. Reads
                    // opt-in via RETROCORE_ND500_MONWIN_READS=1 (will wrap unless region-filtered - use
                    // MONWIN_IDXWIN for the targeted index read/write view instead).
                    bool captureReads = !string.IsNullOrEmpty(
                        System.Environment.GetEnvironmentVariable("RETROCORE_ND500_MONWIN_READS"));
                    _mpmTrace.CaptureReads = captureReads;
                    _mpmTrace.CaptureWrites = true;
                    _mpmTrace.EnableWindow(0u, 0xFFFFFFFEu); // effectively no window: capture ALL accesses
                }
            }
            else
            {
                _mpmTrace.Disable();
            }
        }

        // ND500 3022: SINTRAN's ND500 driver has no X5SEM semaphore and no
        // X500DF shared structures (5000/octobus only) - plain implementation is
        // correct here because nothing contends; the octobus station implements
        // these with Interlocked against its backing array (contract flag (a)).
        bool IServicerHost.TryTakeSemaphore(uint byteAddress)
        {
            ushort v = ReadNd100Word(byteAddress);
            if (v != 0)
                return false;
            WriteNd100Word(byteAddress, 0xFFFF); // taken marker (host-internal convention)
            return true;
        }

        void IServicerHost.ReleaseSemaphore(uint byteAddress) => WriteNd100Word(byteAddress, 0);

        // Not applicable on ND500 (see IServicerHost docs): the servicer must
        // skip ring/semaphore paths when these are 0.
        uint IServicerHost.MailboxHeaderBase => 0;
        uint IServicerHost.CpuExtensionBlockBase => 0;

        #endregion

        /// <summary>
        /// Command register flag has been set to ActivateND500Operation
        /// </summary>
        private void ExecuteND500Operation()
        {
            // Milestone 4: a microword engine replaces the servicer path outright.
            // The REAL microcode does everything the code below emulates - busy
            // OR'd in before reset-activate, the message fetch/answer DMA, the
            // queue-empty 177777 marker, busy-clear + finished-set - through
            // TAG-OUT strobes against the seams above; completion/level-12 rides
            // the finished edge in MicrowordWriteStatus. Nothing else here may
            // run, or the two engines would double-drive STATUS.
            if (microwordAdapter != null)
            {
                // The engine runs SYNCHRONOUSLY on the ND-100 thread here, so the
                // real host time of a whole macro program lands as a single blocked
                // interval on the ND-100. In wall-clock RTC mode that interval would
                // leak into SINTRAN's real-time clock and burn its ND-500 timeout
                // budget (LINKER-B01 / CAT-CAT5 "ND-500 timeout", 2026-09-06). Freeze
                // the host clock around the run - on real hardware the ND-500 runs
                // concurrently and does not advance the ND-100 RTC for its own account.
                PauseHostClock?.Invoke();
                try
                {
                    microwordAdapter.OnActivate();
                }
                catch (Exception ex)
                {
                    // Same rule as MicrowordMicroStart: an engine decode gap
                    // must never propagate into the ND-100 run loop (measured:
                    // it froze the whole SINTRAN boot as "Unexpected ND100 CPU
                    // exception"). Trace and leave the engine parked.
                    Trace3022($"  MICROWORD ACTIVATE THREW: {ex.GetType().Name}: {ex.Message} " +
                              $"(engine parked at Mpc={Convert.ToString(microwordAdapter.Cpu.State.Mpc, 8)}B)");
                }
                finally
                {
                    ResumeHostClock?.Invoke();
                }
                return;
            }

            // NOTE: the former "operation field 0 = start CPU (clear 5CLOST)" here was
            // FABRICATED and trace-disproven 2026-07-16: SINTRAN's WRTAG helper writes
            // LCON5:=44B around EVERY TAG strobe, and clearing 5CLOST on that write
            // silently restarted the "stopped" micro clock and planted FINISHED,
            // hanging STATUS at the illegal $28. Only RETG5 (stop bit clear) and the
            // MCLR5 master-clear strobe restart the micro clock.

            // The activate/answer engine: on activate the microcode leaves IDLE and
            // DMA-fetches the message the 24-bit MAR points at (carve 5MPM doc).
            bool processed = ProcessMailboxMessage();

            // Completion (finished + level 12) ONLY when a message was actually
            // executed - a bare CONTROL activate (e.g. the WRTAG strobe wrapper)
            // must leave STATUS untouched apart from the lock.
            if (processed)
            {
                SetOperationComplete();
            }

            // Carve-conformant BUSY (CONT-STORE-10611, carved 2026-08-11): the real
            // activate handler ORs STATUS bit 2 in at CS 007572 (TAG 2 read / OR
            // BM#2 / TAG 3 write) BEFORE reset-activate, and a TAKEN start (3START
            // 23B -> 010201 -> ... -> JMPMAP at 011401) leaves the mailbox loop
            // WITHOUT ever reaching the queue-empty busy-clear (011421-011425).
            // So while a started process runs, the real 3022 STATUS shows BUSY;
            // the stop's answer (MSG_END -> AnswerWritten -> SetOperationComplete)
            // clears it, matching the microcode's answer -> queue-empty exit.
            // Busy is deliberately NOT set for bare activates: SINTRAN's WRTAG
            // wraps every TAG strobe in LCON5:=44B with the micro clock STOPPED
            // (live trace 2026-07-16: setting busy per-activate stuck idle RSTA5
            // polls at $204). A synchronously answered message needs no set here
            // either - set-then-cleared inside one IOX has no ND-100 poll window.
            if (servicer.ActiveProcessMessageAddress != 0)
            {
                SetStatusBits(StatusRegisterBits.ND500Busy);
            }
        }

        /// <summary>
        /// The activate/answer engine — since the S0 extraction the engine itself is
        /// the shared Nd500MicrocodeServicer (Emulated.HW\ND\CPU\ND500\Servicer);
        /// this method keeps ONLY the 3022-specific doorbell decode: the message
        /// address arrives in the 24-bit MAR (ACT50: two LMAR5 writes, MS first).
        /// Completion (STATUS finished + level 12) stays with the caller
        /// (ExecuteND500Operation) exactly as before.
        /// </summary>
        private bool ProcessMailboxMessage()
        {
            if (mar == 0)
            {
                Trace3022("  PROCMSG skip: mar==0 (bare activate, no completion)");
                return false; // no message pointer - bare activate, no completion
            }

            // MAR is an ND-100 WORD address (live-proven 2026-07-16: the timeout status
            // block showed MAR 010220230B = word 0x212098 = byte 0x424130, inside the
            // MPM window above page 4100B). The engine's memory helpers take emulator
            // BYTE addresses - convert here.
            // S1: the microcode walks the whole message CHAIN from the activation
            // address (MSG_NEXTL, link word at offset 0, -1 sentinel) - so does the
            // servicer. Single-message activations behave exactly as before (every
            // live trace so far has LINK = -1 on the first message).
            uint msgBase = (mar & 0xFFFFFF) << 1;
            System.Threading.Volatile.Write(ref _syncMailboxThreadId, System.Environment.CurrentManagedThreadId);
            try
            {
                // Header the servicer will inspect, read BEFORE ProcessChain mutates N5STA.
                // N5STA word offset 2 (byte +4); MICFU word offset 6 (byte +12); link at +0/+2.
                ushort hdrN5sta = ReadNd100Word(msgBase + 4);
                ushort hdrMicfu = ReadNd100Word(msgBase + 12);
                uint hdrLink = ((uint)ReadNd100Word(msgBase) << 16) | ReadNd100Word(msgBase + 2);
                Trace3022($"  MSGHDR base=0x{msgBase:X6} link=0x{hdrLink:X8} N5STA=0x{hdrN5sta:X4} MICFU=0x{hdrMicfu:X4}");

                // Full message BODY, not just the header. Without this a message whose payload we
                // do not yet decode is invisible in the trace - it shows up as a MICFU name and
                // nothing else, which is exactly how the three 17B DEPOSIT-REGISTER messages
                // SINTRAN sends just before the 21B/23B swapper start went unexamined.
                // 32 words covers the header plus the parameter area of every message shape in
                // the catalog. Only emitted when tracing is on, so it costs nothing in normal runs.
                if (RegisterTrace != null)
                {
                    var msgDump = new System.Text.StringBuilder("    MSGBODY");
                    for (uint w = 0; w < 32; w++)
                    {
                        if ((w & 7) == 0)
                        {
                            msgDump.Append($" |{w:D2}:");
                        }
                        msgDump.Append($" {ReadNd100Word(msgBase + w * 2):X4}");
                    }
                    Trace3022(msgDump.ToString());
                }

                bool processed = servicer.ProcessChain(msgBase);
                Trace3022($"  PROCMSG base=0x{msgBase:X6} -> processed={(processed ? 1 : 0)} lastMICFU={servicer.LastProcessedMicroFunction?.ToString() ?? "-"}");
                return processed;
            }
            finally
            {
                System.Threading.Volatile.Write(ref _syncMailboxThreadId, 0);
            }
        }

    }
}
