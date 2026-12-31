//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The card's registers, control and status bits, commands and the message on the bus.
    public partial class NDBusOctobus
    {
        #region Register Definitions

        /// <summary>
        /// Octobus interface register map (100400-100407 for interface 0)
        ///
        /// Structure verified from NPL source (s3vs-4.symb lines 12971-12994):
        ///   Input Controller (IOCT0):  IOX 100400, driver SOCTO, interrupt IOCTO, ident 60
        ///   Output Controller (OOCT0): IOX 100400+4, driver SOCTW, interrupt SOCTW, ident 61
        ///
        /// Register convention: Even addresses = Read, Odd addresses = Write
        ///
        /// INPUT CONTROLLER REGISTERS (+0 to +3, ident 60):
        ///   +0 (100400): Read data
        ///   +1 (100401): Write data
        ///   +2 (100402): Read status - interface presence detection (OCSTART: T:=HDEV+2)
        ///   +3 (100403): Write control - DCONT=3, value 20 octal clears interface
        ///
        /// OUTPUT CONTROLLER REGISTERS (+4 to +7, ident 61):
        ///   Base address is 100404 (HDEV+4), so these are +0 to +3 relative to output base:
        ///   +4 (100404): Read data        (+0 relative to output base)
        ///   +5 (100405): Write command    (+1 relative to output base) - data/commands
        ///   +6 (100406): Read status      (+2 relative to output base) - bit 3 = data ready
        ///   +7 (100407): Write control    (+3 relative to output base) - DCONT for output
        ///
        /// Source references:
        ///   PH-P2-OPPSTART.NPL:4049 - T:=HDEV+2; *IOXT (check interface present)
        ///   PH-P2-OPPSTART.NPL:4054 - T:=HDEV+DCONT; 20; *IOXT (clear input interface)
        ///   PH-P2-OPPSTART.NPL:4055 - T+4; *IOXT (clear output interface, T now at +7)
        ///   PH-P2-OPPSTART.NPL:3923 - T:=100406; *IOXT (read status for SAMSON detection)
        ///   PH-P2-OPPSTART.NPL:3931 - T:=100405; A\/CMMACLE; *IOXT (send master clear)
        ///   s3vs-4.symb:12992 - 100400+4; SOCTW; SOCTW (output base is HDEV+4)
        /// </summary>
        internal enum Register
        {
            // ============================================
            // INPUT CONTROLLER REGISTERS (+0 to +3)
            // Base: 100400 for interface 0
            // Ident code: 60 (interface 0)
            // Datafield: IOCT0, driver SOCTO, interrupt IOCTO
            // ============================================

            /// <summary>
            /// Read data from input controller
            /// IOX +0 (100400) - READ (even address)
            /// </summary>
            InputReadData = 0,

            /// <summary>
            /// Write data to input controller
            /// IOX +1 (100401) - WRITE (odd address)
            /// </summary>
            InputWriteData = 1,

            /// <summary>
            /// Read input status register
            /// Used by OCSTART: T:=HDEV+2; *IOXT (check interface present)
            /// A=7 means IOX error (interface not present)
            /// IOX +2 (100402) - READ (even address)
            /// </summary>
            InputReadStatus = 2,

            /// <summary>
            /// Write input control register (DCONT)
            /// Used by OCSTART: T:=HDEV+DCONT; 20; *IOXT (clear interface)
            /// DCONT = 000003 octal (from SYMBOL-1-LIST.SYMB.TXT)
            /// Value 20 octal = clear interface
            /// IOX +3 (100403) - WRITE (odd address)
            /// </summary>
            InputWriteControl = 3,

            // ============================================
            // OUTPUT CONTROLLER REGISTERS (+4 to +7)
            // Base: 100404 for interface 0
            // Ident code: 61 (interface 0)
            // Datafield: OOCT0, driver SOCTW, interrupt SOCTW
            // ============================================

            /// <summary>
            /// Read data from output controller
            /// IOX +4 (100404) - READ (even address)
            /// </summary>
            OutputReadData = 4,

            /// <summary>
            /// Write command to output controller
            /// Used by CH5CPUPRESENT: T:=100405; A\/CMMACLE; *IOXT
            /// Commands: CMMACLE (master clear Samson), CMACONT (continue ACCP)
            /// IOX +5 (100405) - WRITE (odd address)
            /// </summary>
            OutputWriteCommand = 5,

            /// <summary>
            /// Read output status register
            /// Used by CH5CPUPRESENT: T:=100406; *IOXT; WHILE A NBIT 3
            /// Bit 3 = Data ready (wait for this before sending commands)
            /// A=0 after IOX means interface present
            /// IOX +6 (100406) - READ (even address)
            /// </summary>
            OutputReadStatus = 6,

            /// <summary>
            /// Write control to output controller (DCONT for output)
            /// Used by OCSTART: T+4; *IOXT (T was at +3, so T+4 = +7)
            /// This is +3 relative to output controller base (100404)
            /// Same function as InputWriteControl (+3) but for output controller
            /// IOX +7 (100407) - WRITE (odd address)
            /// </summary>
            OutputWriteControl = 7
        }

        #endregion

        #region Control Word Bits

        /// <summary>
        /// Control register bit definitions
        /// </summary>
        [Flags]
        public enum ControlWordBits : ushort
        {
            None = 0,

            /// <summary>
            /// Bit 0 - Enable interrupt
            /// </summary>
            InterruptEnable = 1 << 0,

            /// <summary>
            /// Bit 1 - Reserved
            /// </summary>
            Reserved1 = 1 << 1,

            /// <summary>
            /// Bit 2 - Enable transmit
            /// </summary>
            TransmitEnable = 1 << 2,

            /// <summary>
            /// Bit 3 - Enable receive
            /// </summary>
            ReceiveEnable = 1 << 3,

            /// <summary>
            /// Bit 4 - Master clear (CMMACLE)
            /// Used during SAMSON initialization to reset the system
            /// Source: PH-P2-OPPSTART.NPL line 3931
            /// </summary>
            MasterClear = 1 << 4,

            /// <summary>
            /// Bit 5 - Continue ACCP (CMACONT)
            /// Resume ACCP processor after stop
            /// Source: PH-P2-OPPSTART.NPL line 3932
            /// </summary>
            ContinueACCP = 1 << 5,

            /// <summary>
            /// Bit 6 - Reset interface
            /// </summary>
            Reset = 1 << 6,

            /// <summary>
            /// Bit 7 - Test mode
            /// </summary>
            TestMode = 1 << 7
        }

        #endregion

        #region Status Register Bits

        /// <summary>
        /// Transmit status register bit definitions (Output controller +6)
        /// Source: Hardware decode with value 0377 octal
        /// </summary>
        [Flags]
        public enum TransmitStatusBits : ushort
        {
            [System.ComponentModel.Browsable(false)]
            None = 0,

            /// <summary>
            /// Bit 0 - Interrupt enabled
            /// </summary>
            [System.ComponentModel.Description("Bit 0: interrupt enabled")]
            InterruptEnable = 1 << 0,

            /// <summary>
            /// Bit 1 - Not used
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            NotUsed1 = 1 << 1,

            /// <summary>
            /// Bit 2 - Request on
            /// </summary>
            [System.ComponentModel.Description("Bit 2: request on")]
            RequestOn = 1 << 2,

            /// <summary>
            /// Bit 3 - Ready for transfer
            /// CRITICAL: Used by CH5CPUPRESENT to detect SAMSON
            /// Source: PH-P2-OPPSTART.NPL line 3928 "WHILE A NBIT 3"
            /// </summary>
            [System.ComponentModel.Description("Bit 3: ready for transfer")]
            ReadyForTransfer = 1 << 3,

            /// <summary>
            /// Bit 4 - Error
            /// </summary>
            [System.ComponentModel.Description("Bit 4: error")]
            Error = 1 << 4,

            /// <summary>
            /// Bit 5 - Retry counter 0
            /// </summary>
            [System.ComponentModel.Description("Bit 5: retry counter is 0")]
            RetryCounter0 = 1 << 5,

            /// <summary>
            /// Bit 6 - Not present
            /// </summary>
            [System.ComponentModel.Description("Bit 6: the station called is not present")]
            NotPresent = 1 << 6,

            /// <summary>
            /// Bit 7 - Busy
            /// </summary>
            [System.ComponentModel.Description("Bit 7: busy")]
            Busy = 1 << 7,

            /// <summary>
            /// Bit 8 - Parity error
            /// </summary>
            [System.ComponentModel.Description("Bit 8: parity error")]
            ParityError = 1 << 8,

            //Bit 9-14 not ised


            /// <summary>
            /// Bit 15 - Master
            /// </summary>
            [System.ComponentModel.Description("Bit 15: this station is the master")]
            Master = 1 << 15
        }

        /// <summary>
        /// Receive status register bit definitions (Input controller +2)
        /// Source: Hardware test program decode
        /// Note: This is a 16-bit register (bits 8-13 contain station number)
        /// </summary>
        [Flags]
        public enum ReceiveStatusBits : ushort
        {
            [System.ComponentModel.Browsable(false)]
            None = 0,

            /// <summary>
            /// Bit 0 - Interrupt enable
            /// </summary>
            [System.ComponentModel.Description("Bit 0: interrupt enabled")]
            InterruptEnable = 1 << 0,

            /// <summary>
            /// Bit 1 - Not used
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            NotUsed1 = 1 << 1,

            /// <summary>
            /// Bit 2 - FIFO Not Full (has space available)
            ///
            /// IMPORTANT: This bit has INVERTED logic compared to what the name might suggest.
            /// - SET (1) = FIFO has space available, can accept more data
            /// - CLEAR (0) = FIFO is full, cannot accept more data
            ///
            /// Hardware behavior:
            /// - After Reset/MasterClear: Bit is SET (FIFO is empty, has maximum space)
            /// - During fill loop: Bit remains SET while FIFO has space
            /// - When FIFO reaches capacity (16 words): Bit is CLEARED
            ///
            /// The test program "Check receive fifo length" uses this bit to count
            /// how many words can be written: while(bit2==1) { write; count++ }
            /// </summary>
            [System.ComponentModel.Description("Bit 2: 1 = there is room in the receive FIFO, 0 = it is full")]
            FifoNotFull = 1 << 2,

            /// <summary>
            /// Bit 3 - Ready for transfer (RFT)
            /// Source: Test program "Not ready for transfer on receive"
            /// Note: Overlaps with Speed field bit 0, but RFT is the primary meaning
            /// </summary>
            [System.ComponentModel.Description("Bit 3: ready for transfer")]
            ReadyForTransfer = 1 << 3,

            /// <summary>
            /// Bits 4-5 - Speed field upper bits (bit 3 is RFT, so speed is really bits 4-5)
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            SpeedBit1 = 1 << 4,
            [System.ComponentModel.Browsable(false)]
            SpeedBit2 = 1 << 5,

            /// <summary>
            /// Mask for Speed field (bits 4-5) in receive status
            /// </summary>
            [System.ComponentModel.Description("Bits 4 and 5: speed")]
            ReceiveSpeedMask = SpeedBit1 | SpeedBit2,

            /// <summary>
            /// Bit 6 - Not used
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            NotUsed6 = 1 << 6,

            /// <summary>
            /// Bit 7 - Not used
            /// </summary>
            [System.ComponentModel.Browsable(false)]
            NotUsed7 = 1 << 7,

            // Bits 8-13 - Station number (6-bit value)
            // Use StationMask to extract: (status &amp; StationMask) >> 8
            [System.ComponentModel.Browsable(false)]
            StationBit0 = 1 << 8,
            [System.ComponentModel.Browsable(false)]
            StationBit1 = 1 << 9,
            [System.ComponentModel.Browsable(false)]
            StationBit2 = 1 << 10,
            [System.ComponentModel.Browsable(false)]
            StationBit3 = 1 << 11,
            [System.ComponentModel.Browsable(false)]
            StationBit4 = 1 << 12,
            [System.ComponentModel.Browsable(false)]
            StationBit5 = 1 << 13,

            /// <summary>
            /// Mask for Station number field (bits 8-13) in receive status
            /// </summary>
            [System.ComponentModel.Description("Bits 8 to 13: station number of this interface")]
            ReceiveStationMask = StationBit0 | StationBit1 | StationBit2 | StationBit3 | StationBit4 | StationBit5
        }


        #endregion

        #region Octobus Commands

        /// <summary>
        /// Octobus CM* command codes - the LOW BYTE of a control frame
        /// (C bit set, station in bits 13-8; add EBIT = 0x80 for emergency codes).
        ///
        /// Values are the NPL-verified CM* symbols from
        /// N5000-SYMBOLS.SYMB.TXT / SYMBOL-1-LIST.SYMB.TXT (all octal in source;
        /// note the 5-character symbol truncation: CMMACLE appears as CMMAC,
        /// CMACONT as CMACO, CMCPURES as CMCPU).
        ///
        /// DEBUNK: an earlier version of this enum used invented power-of-two
        /// values (MasterClear=0x0010, ContinueACCP=0x0020, ...). 0x0010 = 020
        /// octal was conflated with the DCONT "clear interface" value written to
        /// control registers +3/+7 (OCSTART) - a completely different mechanism.
        /// The decode was also dead code (value &amp; 0xFF00 could never match the
        /// low-byte codes). Removed; do not reintroduce.
        ///
        /// Cross-check with ND-05.020.01 chapter 5.3.9: EBIT|CMMAC = 241B =
        /// "master clear" emergency, EBIT|044B = 244B = "terminate ACCP".
        /// </summary>
        public enum OctobusCommandCode : byte
        {
            /// <summary>CMACK = 000B - Acknowledge</summary>
            Acknowledge = 0x00,

            /// <summary>CMSYS(PAR) = 016B - System parameter (sent as multibyte MCOMMAND high byte)</summary>
            SystemParameter = 0x0E,

            /// <summary>CMREA = 020B - Read address</summary>
            ReadAddress = 0x10,

            /// <summary>CMDWW = 024B - Direct write word</summary>
            DirectWriteWord = 0x14,

            /// <summary>CMDRW = 026B - Direct read word</summary>
            DirectReadWord = 0x16,

            /// <summary>CMRUN = 033B - Run</summary>
            Run = 0x1B,

            /// <summary>CMSTO = 034B - Stop</summary>
            Stop = 0x1C,

            /// <summary>CMCON = 035B - Continue</summary>
            Continue = 0x1D,

            /// <summary>CMRES = 036B - Reset</summary>
            Reset = 0x1E,

            /// <summary>CMMAC(LE) = 041B - Master Clear. With EBIT: 241B emergency (PH-P2-OPPSTART.NPL:3931)</summary>
            MasterClear = 0x21,

            /// <summary>CMACO(NT) = 042B - Continue ACCP. With EBIT: 242B emergency (PH-P2-OPPSTART.NPL:3932)</summary>
            ContinueAccp = 0x22,

            /// <summary>044B - Terminate ACCP. With EBIT: 244B emergency (ND-05.020.01 ch. 5.3.9)</summary>
            TerminateAccp = 0x24,

            /// <summary>CMENK = 061B - Enable kick</summary>
            EnableKick = 0x31,

            /// <summary>CMMIC = 066B - Microcode command</summary>
            Microcode = 0x36,

            /// <summary>CMCPU(RES) = 071B - CPU reset. Sent as MULTIBYTE message to OMD 3 (ACCP), not a raw frame (MP-P2-N500.NPL:3328-3341 XRS5CPU)</summary>
            CpuReset = 0x39,

            /// <summary>CMTES = 072B - Test command</summary>
            Test = 0x3A
        }

        /// <summary>
        /// Kick numbers used on the octobus (frame low bits, C=1 K=1 messages).
        /// Triple-verified: NPL symbols (N100KICK=1, CLRKICK=3, IDLEKICK=6),
        /// the kick table in ND-05.020.01 page 336 (1-2 activate ND-5000 process,
        /// 3 clear flag/continue, 4 update internal clock, 5 NUCLEUS kick,
        /// 6 save context/go IDLE), and the ND-5800 microcode kick dispatch
        /// OCB_DEC_K (kicks 1,2 -> ACTIVATE, 3 -> OCB_KICK03 resume,
        /// 4/5 -> OCB_KICK05, 6 -> OCB_KICK06 save context + idle).
        /// </summary>
        public enum OctobusKickNumber : byte
        {
            /// <summary>N100KICK = 1 - activate ND-5000 process (kick from ND-100)</summary>
            N100Kick = 1,

            /// <summary>Kick 2 - activate ND-5000 process (second activation kick)</summary>
            Activate2 = 2,

            /// <summary>CLRKICK = 3 - clear flag, continue process</summary>
            ClearKick = 3,

            /// <summary>Kick 4 - update internal clock</summary>
            UpdateClock = 4,

            /// <summary>Kick 5 - NUCLEUS kick</summary>
            NucleusKick = 5,

            /// <summary>IDLEKICK = 6 - save context, go IDLE</summary>
            IdleKick = 6
        }

        #endregion

        #region Octobus Message Structure

        /// <summary>
        /// 32-bit Octobus message structure
        /// </summary>
        public struct OctobusMessage
        {
            /// <summary>
            /// Destination station number (0-62)
            /// </summary>
            public byte DestinationStation;

            /// <summary>
            /// Source station number (0-62)
            /// </summary>
            public byte SourceStation;

            /// <summary>
            /// Message type/command
            /// </summary>
            public byte MessageType;

            /// <summary>
            /// Message data byte
            /// </summary>
            public byte Data;

            /// <summary>
            /// Extended data word (for longer messages)
            /// </summary>
            public ushort ExtendedData;

            /// <summary>
            /// Pack message into 32-bit word (big-endian)
            /// </summary>
            public uint ToUInt32()
            {
                return (uint)((DestinationStation << 24) |
                              (SourceStation << 16) |
                              (MessageType << 8) |
                              Data);
            }

            /// <summary>
            /// Unpack 32-bit word into message structure
            /// </summary>
            public static OctobusMessage FromUInt32(uint value)
            {
                return new OctobusMessage
                {
                    DestinationStation = (byte)((value >> 24) & 0xFF),
                    SourceStation = (byte)((value >> 16) & 0xFF),
                    MessageType = (byte)((value >> 8) & 0xFF),
                    Data = (byte)(value & 0xFF)
                };
            }
        }

        #endregion
    }
}
