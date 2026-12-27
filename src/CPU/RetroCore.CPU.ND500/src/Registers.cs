//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Status Register (ST) - 64-bit register (ST1 + ST2)
    /// Contains condition codes set by arithmetic and logical operations
    /// Reference: ND-500 Reference Manual, Chapter 6.5
    /// </summary>
    public class StatusRegister
    {
        // === DATA STATUS BITS (Chapter 6.5.1) ===

        /// <summary>
        /// Reserved bit 0 - No documented function in ND-500 architecture
        /// </summary>
        public bool Reserved0 { get; set; }

        /// <summary>
        /// Z - Zero (Bit 5)
        /// Set if the operand/result was exactly zero
        /// </summary>
        [Register("Z", Group = "Flags", DisplayOrder = 5, Description = "Zero - Result is zero (bit 5)")]
        public bool Z { get; set; }

        /// <summary>
        /// C - Carry (Bit 6)
        /// Set if carry out of or borrowing into the most significant bit occurs
        /// Only set for integer arithmetic
        /// </summary>
        [Register("C", Group = "Flags", DisplayOrder = 6, Description = "Carry - Carry/borrow (bit 6)")]
        public bool C { get; set; }

        /// <summary>
        /// S - Sign (Bit 7)
        /// Holds the sign bit of the last operand/result
        /// </summary>
        [Register("S", Group = "Flags", DisplayOrder = 7, Description = "Sign - Result sign bit (bit 7)")]
        public bool S { get; set; }

        /// <summary>
        /// K - Flag (Bit 8)
        /// Used for signalling and synchronization
        /// Set by descriptor operations when accessing last element
        /// </summary>
        [Register("K", Group = "Flags", DisplayOrder = 8, Description = "K Flag - Signalling/sync (bit 8)")]
        public bool K { get; set; }

        /// <summary>
        /// O - Overflow (Bit 9)
        /// Integer overflow - result too large for destination
        /// Only set for integer arithmetic
        /// </summary>
        [Register("O", Group = "Flags", DisplayOrder = 9, Description = "Overflow - Integer overflow (bit 9)")]
        public bool O { get; set; }

        /// <summary>
        /// Reserved bit 10 - No documented function in ND-500 architecture
        /// </summary>
        public bool Reserved10 { get; set; }

        /// <summary>
        /// IVO - Invalid Operation (Bit 11)
        /// Ignorable trap - e.g., square root of negative number
        /// </summary>
        [Register("IVO", Group = "Flags", DisplayOrder = 11, Description = "Invalid Operation (bit 11)")]
        public bool IVO { get; set; }

        /// <summary>
        /// DZ - Divide by Zero (Bit 12)
        /// Ignorable trap - division by zero attempted
        /// </summary>
        [Register("DZ", Group = "Flags", DisplayOrder = 12, Description = "Divide by Zero (bit 12)")]
        public bool DZ { get; set; }

        /// <summary>
        /// FU - Floating Underflow (Bit 13)
        /// Ignorable trap - result too small for float format
        /// </summary>
        [Register("FU", Group = "Flags", DisplayOrder = 13, Description = "Floating Underflow (bit 13)")]
        public bool FU { get; set; }

        /// <summary>
        /// FO - Floating Overflow (Bit 14)
        /// Ignorable trap - result too large for float format
        /// </summary>
        [Register("FO", Group = "Flags", DisplayOrder = 14, Description = "Floating Overflow (bit 14)")]
        public bool FO { get; set; }

        /// <summary>
        /// BO - BCD Overflow (Bit 15)
        /// Ignorable trap - BCD result too large for destination
        /// </summary>
        [Register("BO", Group = "Flags", DisplayOrder = 15, Description = "BCD Overflow (bit 15)")]
        public bool BO { get; set; }

        // === TRACING STATUS BITS (Chapter 6.5.2) ===

        /// <summary>
        /// SIT - Single Instruction Trap (Bit 17)
        /// Ignorable trap - for debugging
        /// </summary>
        [Register("SIT", Group = "Flags", DisplayOrder = 17, Description = "Single Instruction Trap (bit 17)")]
        public bool SIT { get; set; }

        /// <summary>
        /// BT - Branch Trap (Bit 18)
        /// Ignorable trap - for debugging/profiling
        /// </summary>
        [Register("BT", Group = "Flags", DisplayOrder = 18, Description = "Branch Trap (bit 18)")]
        public bool BT { get; set; }

        /// <summary>
        /// CT - Call Trap (Bit 19)
        /// Ignorable trap - for debugging/profiling
        /// </summary>
        [Register("CT", Group = "Flags", DisplayOrder = 19, Description = "Call Trap (bit 19)")]
        public bool CT { get; set; }

        /// <summary>
        /// BPT - Breakpoint Instruction Trap (Bit 20)
        /// Ignorable trap - for debugging
        /// </summary>
        [Register("BPT", Group = "Flags", DisplayOrder = 20, Description = "Breakpoint Trap (bit 20)")]
        public bool BPT { get; set; }

        // === INSTRUCTION/OPERAND REFERENCE STATUS BITS (Chapter 6.5.3) ===

        /// <summary>
        /// IOV - Illegal Operand Value (Bit 16)
        /// Ignorable trap
        /// </summary>
        public bool IOV { get; set; }

        /// <summary>
        /// ATF - Address Trap Fetch (Bit 21)
        /// Ignorable trap
        /// </summary>
        public bool ATF { get; set; }

        /// <summary>
        /// ATR - Address Trap Read (Bit 22)
        /// Ignorable trap
        /// </summary>
        public bool ATR { get; set; }

        /// <summary>
        /// ATW - Address Trap Write (Bit 23)
        /// Ignorable trap
        /// </summary>
        public bool ATW { get; set; }

        /// <summary>
        /// AZ - Address Zero Access (Bit 24)
        /// Ignorable trap
        /// </summary>
        public bool AZ { get; set; }

        /// <summary>
        /// DR - Descriptor Range (Bit 25)
        /// Ignorable trap
        /// </summary>
        public bool DR { get; set; }

        /// <summary>
        /// IX - Illegal Index (Bit 26)
        /// Ignorable trap
        /// </summary>
        public bool IX { get; set; }

        /// <summary>
        /// STO - Stack Overflow (Bit 27)
        /// Ignorable trap
        /// </summary>
        public bool STO { get; set; }

        /// <summary>
        /// STU - Stack Underflow (Bit 28)
        /// Ignorable trap
        /// </summary>
        public bool STU { get; set; }

        /// <summary>
        /// XSE - Index Scaling Error (Bit 32)
        /// Non-ignorable trap
        /// </summary>
        public bool XSE { get; set; }

        /// <summary>
        /// IIC - Illegal Instruction Code (Bit 33)
        /// Non-ignorable trap
        /// </summary>
        public bool IIC { get; set; }

        /// <summary>
        /// IOS - Illegal Operand Specifier (Bit 34)
        /// Non-ignorable trap
        /// </summary>
        public bool IOS { get; set; }

        /// <summary>
        /// ISE - Instruction Sequence Error (Bit 35)
        /// Non-ignorable trap
        /// </summary>
        public bool ISE { get; set; }

        /// <summary>
        /// PV - Protect Violation (Bit 36)
        /// Non-ignorable trap
        /// </summary>
        public bool PV { get; set; }

        /// <summary>
        /// THM - Trap Handler Missing (Bit 37)
        /// Fatal trap
        /// </summary>
        public bool THM { get; set; }

        /// <summary>
        /// PGF - Page Fault (Bit 38)
        /// Fatal trap
        /// </summary>
        public bool PGF { get; set; }

        // === MISCELLANEOUS STATUS BITS (Chapter 6.5.4) ===

        /// <summary>
        /// PIA - Privileged Instructions Allowed (Bit 1)
        /// </summary>
        public bool PIA { get; set; }

        /// <summary>
        /// PD - Part Done (Bit 2)
        /// </summary>
        public bool PD { get; set; }

        /// <summary>
        /// IR - Instruction Reference (Bit 3)
        /// </summary>
        public bool IR { get; set; }

        /// <summary>
        /// PSD - Process Switch Disabled (Bit 4)
        /// </summary>
        public bool PSD { get; set; }

        /// <summary>
        /// PRT - Programmed Trap (Bit 29)
        /// </summary>
        public bool PRT { get; set; }

        /// <summary>
        /// DT - Disable Process Switch Timeout (Bit 30)
        /// </summary>
        public bool DT { get; set; }

        /// <summary>
        /// DE - Disable Process Switch Error (Bit 31)
        /// </summary>
        public bool DE { get; set; }

        // === SYSTEM ERROR STATUS BITS (Chapter 6.5.5) ===

        /// <summary>
        /// PWF - Power Failure (Bit 39)
        /// Fatal trap
        /// </summary>
        public bool PWF { get; set; }

        /// <summary>
        /// PRF - Processor Fault (Bit 40)
        /// Fatal trap
        /// </summary>
        public bool PRF { get; set; }

        /// <summary>
        /// HF - Hardware Fault (Bit 41)
        /// Fatal trap
        /// </summary>
        public bool HF { get; set; }

        /// <summary>
        /// Reserved bits 42-63 - Raw storage for undefined bits (22 bits)
        /// </summary>
        private uint Reserved42_63;

        /// <summary>
        /// ST1 - Lower 32 bits of status register (computed from individual flags)
        /// </summary>
        public uint ST1
        {
            get => (uint)(ReadBits() & 0xFFFFFFFF);
            set
            {
                ulong current = ReadBits();
                current = (current & 0xFFFFFFFF00000000) | value;
                WriteBits(current);
            }
        }

        /// <summary>
        /// ST2 - Upper 32 bits of status register (computed from individual flags)
        /// </summary>
        public uint ST2
        {
            get => (uint)((ReadBits() >> 32) & 0xFFFFFFFF);
            set
            {
                ulong current = ReadBits();
                current = (current & 0xFFFFFFFF) | ((ulong)value << 32);
                WriteBits(current);
            }
        }

        // === MICROCODE REGISTERS (CPU Internal) ===

        /// <summary>
        /// mic1 - Microcode register 1 (CPU internal)
        /// </summary>
        public uint mic1 { get; set; }

        /// <summary>
        /// mic2 - Microcode register 2 (CPU internal)
        /// </summary>
        public uint mic2 { get; set; }

        /// <summary>
        /// mic3 - Microcode register 3 (CPU internal)
        /// </summary>
        public uint mic3 { get; set; }

        /// <summary>
        /// mic4 - Microcode register 4 (CPU internal)
        /// </summary>
        public uint mic4 { get; set; }

        /// <summary>
        /// Read ST register as 64-bit value
        /// Uses correct bit positions per ND-500 Reference Manual Chapter 6.5
        /// </summary>
        public ulong ReadBits()
        {
            ulong bits = 0;

            // Data status bits
            if (Reserved0) bits |= (1ul << 0);
            if (PIA) bits |= (1ul << 1);
            if (PD) bits |= (1ul << 2);
            if (IR) bits |= (1ul << 3);
            if (PSD) bits |= (1ul << 4);
            if (Z) bits |= (1ul << 5);
            if (C) bits |= (1ul << 6);
            if (S) bits |= (1ul << 7);
            if (K) bits |= (1ul << 8);
            if (O) bits |= (1ul << 9);
            if (Reserved10) bits |= (1ul << 10);
            if (IVO) bits |= (1ul << 11);
            if (DZ) bits |= (1ul << 12);
            if (FU) bits |= (1ul << 13);
            if (FO) bits |= (1ul << 14);
            if (BO) bits |= (1ul << 15);
            if (IOV) bits |= (1ul << 16);
            if (SIT) bits |= (1ul << 17);
            if (BT) bits |= (1ul << 18);
            if (CT) bits |= (1ul << 19);
            if (BPT) bits |= (1ul << 20);
            if (ATF) bits |= (1ul << 21);
            if (ATR) bits |= (1ul << 22);
            if (ATW) bits |= (1ul << 23);
            if (AZ) bits |= (1ul << 24);
            if (DR) bits |= (1ul << 25);
            if (IX) bits |= (1ul << 26);
            if (STO) bits |= (1ul << 27);
            if (STU) bits |= (1ul << 28);
            if (PRT) bits |= (1ul << 29);
            if (DT) bits |= (1ul << 30);
            if (DE) bits |= (1ul << 31);
            if (XSE) bits |= (1ul << 32);
            if (IIC) bits |= (1ul << 33);
            if (IOS) bits |= (1ul << 34);
            if (ISE) bits |= (1ul << 35);
            if (PV) bits |= (1ul << 36);
            if (THM) bits |= (1ul << 37);
            if (PGF) bits |= (1ul << 38);
            if (PWF) bits |= (1ul << 39);
            if (PRF) bits |= (1ul << 40);
            if (HF) bits |= (1ul << 41);

            // Include reserved bits 42-63
            bits |= ((ulong)Reserved42_63) << 42;

            return bits;
        }

        /// <summary>
        /// Write ST register from 64-bit value
        /// Uses correct bit positions per ND-500 Reference Manual Chapter 6.5
        /// </summary>
        public void WriteBits(ulong bits)
        {
            // Extract all bits
            Reserved0 = (bits & (1ul << 0)) != 0;
            PIA = (bits & (1ul << 1)) != 0;
            PD = (bits & (1ul << 2)) != 0;
            IR = (bits & (1ul << 3)) != 0;
            PSD = (bits & (1ul << 4)) != 0;
            Z = (bits & (1ul << 5)) != 0;
            C = (bits & (1ul << 6)) != 0;
            S = (bits & (1ul << 7)) != 0;
            K = (bits & (1ul << 8)) != 0;
            O = (bits & (1ul << 9)) != 0;
            Reserved10 = (bits & (1ul << 10)) != 0;
            IVO = (bits & (1ul << 11)) != 0;
            DZ = (bits & (1ul << 12)) != 0;
            FU = (bits & (1ul << 13)) != 0;
            FO = (bits & (1ul << 14)) != 0;
            BO = (bits & (1ul << 15)) != 0;
            IOV = (bits & (1ul << 16)) != 0;
            SIT = (bits & (1ul << 17)) != 0;
            BT = (bits & (1ul << 18)) != 0;
            CT = (bits & (1ul << 19)) != 0;
            BPT = (bits & (1ul << 20)) != 0;
            ATF = (bits & (1ul << 21)) != 0;
            ATR = (bits & (1ul << 22)) != 0;
            ATW = (bits & (1ul << 23)) != 0;
            AZ = (bits & (1ul << 24)) != 0;
            DR = (bits & (1ul << 25)) != 0;
            IX = (bits & (1ul << 26)) != 0;
            STO = (bits & (1ul << 27)) != 0;
            STU = (bits & (1ul << 28)) != 0;
            PRT = (bits & (1ul << 29)) != 0;
            DT = (bits & (1ul << 30)) != 0;
            DE = (bits & (1ul << 31)) != 0;
            XSE = (bits & (1ul << 32)) != 0;
            IIC = (bits & (1ul << 33)) != 0;
            IOS = (bits & (1ul << 34)) != 0;
            ISE = (bits & (1ul << 35)) != 0;
            PV = (bits & (1ul << 36)) != 0;
            THM = (bits & (1ul << 37)) != 0;
            PGF = (bits & (1ul << 38)) != 0;
            PWF = (bits & (1ul << 39)) != 0;
            PRF = (bits & (1ul << 40)) != 0;
            HF = (bits & (1ul << 41)) != 0;

            // Extract and store reserved bits 42-63 (22 bits)
            Reserved42_63 = (uint)((bits >> 42) & 0x3FFFFF);

            // ST1/ST2 are now computed properties from individual flags
        }

        /// <summary>
        /// Get flags as string (uppercase = set, lowercase = clear)
        /// Shows commonly used flags: PDZSCKO
        /// P=PIA (Privileged), D=PSD (Process Switch Disabled), Z=Zero, S=Sign, C=Carry, K=K-flag, O=Overflow
        /// </summary>
        public string ReadString()
        {
            string flags = "";
            flags += PIA ? "P" : "p";  // Privileged Instructions Allowed (bit 1)
            flags += PSD ? "D" : "d";  // Process Switch Disabled (bit 4)
            flags += Z ? "Z" : "z";    // Zero (bit 5)
            flags += S ? "S" : "s";    // Sign (bit 7)
            flags += C ? "C" : "c";    // Carry (bit 6)
            flags += K ? "K" : "k";    // K-flag (bit 8)
            flags += O ? "O" : "o";    // Overflow (bit 9)
            return flags;
        }

        /// <summary>
        /// Set flags from string
        /// </summary>
        public void WriteString(string flagsString)
        {
            Clear();
            foreach (char ch in flagsString)
            {
                switch (ch)
                {
                    case 'Z': Z = true; break;
                    case 'S': S = true; break;
                    case 'C': C = true; break;
                    case 'K': K = true; break;
                    case 'O': O = true; break;
                    // Legacy compatibility
                    case 'N': S = true; break;  // Old name
                    case 'V': O = true; break;  // Old name
                    case 'P': K = true; break;  // Old name
                }
            }
        }

        /// <summary>
        /// Clear all flags
        /// </summary>
        public void Clear()
        {
            // Data status bits
            Z = C = S = K = O = false;
            IVO = DZ = FU = FO = BO = false;

            // Tracing status bits
            SIT = BT = CT = BPT = false;

            // Instruction/operand reference bits
            IOV = ATF = ATR = ATW = AZ = false;
            DR = IX = STO = STU = false;
            XSE = IIC = IOS = ISE = PV = THM = PGF = false;

            // Miscellaneous bits
            PIA = PD = IR = PSD = PRT = DT = DE = false;

            // System error bits
            PWF = PRF = HF = false;

            // ST1/ST2 are computed properties and will be 0 when all flags are false
        }
    }

    /// <summary>
    /// ND-500/ND-5000 CPU Registers
    /// Complete 32-bit register architecture with group-based organization
    /// Groups: Core (PC/Flags), Integer (I1-I4), Float (A1-A4, E1-E4), Addressing (P/L/B/R), Special, Control
    /// </summary>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Flags", "== Status Flags ==", 2)]
    [RegisterGroup("Integer", "== Integer Registers (I1-I4) ==", 3)]
    [RegisterGroup("Float", "== Float Registers (A1-A4) ==", 4)]
    [RegisterGroup("FloatExt", "== Float Extensions (E1-E4) ==", 5)]
    [RegisterGroup("Addressing", "== Addressing Registers ==", 6)]
    [RegisterGroup("Special", "== Special Purpose ==", 7)]
    [RegisterGroup("Control", "== Control Registers ==", 8)]
    public partial class Registers : RegistersBase
    {
        public FetchedInstruction fetchedInstruction { get { return base.fetchedInstructionRef as FetchedInstruction; } }

        #region Core Registers (PC and Status)

        /// <summary>
        /// Status register containing condition codes and flags
        /// </summary>
        public StatusRegister ST { get; internal set; }

        /// <summary>
        /// Program Counter - Current instruction address (32-bit)
        /// Exposed as PC for RetroCore framework compatibility
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter - Current instruction address", IsPC = true, BitWidth = 32, IsAddressRegister = true)]
        public override uint PC { get; set; }

        /// <summary>
        /// FLAGS register - Complete ND-500 Status Register flags
        /// Contains all CPU status flags from ST register
        /// </summary>
        [Register("FLAGS", Group = "Core", DisplayOrder = 1, Description = "Status Register Flags", IsFlagsRegister = true, BitWidth = 32)]
        public override uint FLAGS
        {
            get => (uint)(ST.ReadBits() & 0xFFFFFFFF); // Return lower 32 bits for display
            set => ST.WriteBits(value);
        }

        /// <summary>
        /// ST1 - Lower 32 bits of Status Register
        /// </summary>
        [Register("ST1", Group = "Core", DisplayOrder = 2, Description = "Status Register (low 32 bits)", BitWidth = 32)]
        public uint ST1
        {
            get => ST.ST1;
            set => ST.ST1 = value;
        }

        /// <summary>
        /// ST2 - Upper 32 bits of Status Register
        /// </summary>
        [Register("ST2", Group = "Core", DisplayOrder = 3, Description = "Status Register (high 32 bits)", BitWidth = 32)]
        public uint ST2
        {
            get => ST.ST2;
            set => ST.ST2 = value;
        }

        public override string GetFlagsAsString()
        {
            return ST.ReadString();
        }

        public override void SetFlagsFromString(string flagsString)
        {
            ST.WriteString(flagsString);
        }

        #endregion

        #region Integer Accumulators/Index Registers (I1-I4) - 32-bit

        /// <summary>
        /// I1 - Integer register 1 (32-bit)
        /// Can be accessed as: BI1 (bit field), BY1 (byte), H1 (halfword), W1 (word)
        /// NOTE: These are NOT nested like x86 - they're context-based interpretations
        /// NOTE: The microcode definition (ND-05.022.1 SAMSON, MICROCODE-FIELDS.md) names the
        /// index registers X1-X4 (A,X1 / B,X1 / D,X1 fields; AB,X1ORS is glossed "DESC(X)(I1)") -
        /// same physical registers, microcode naming. So microcode listings writing D,X1
        /// (e.g. the 3MONCO restart delivering FUNCV) mean this register.
        /// </summary>
        [Register("I1", Group = "Integer", DisplayOrder = 10, Description = "Integer register 1 (W1/H1/BY1/BI1)", BitWidth = 32)]
        public uint I1 { get; set; }

        /// <summary>
        /// I2 - Integer register 2 (32-bit)
        /// Can be accessed as: BI2 (bit field), BY2 (byte), H2 (halfword), W2 (word)
        /// </summary>
        [Register("I2", Group = "Integer", DisplayOrder = 11, Description = "Integer register 2 (W2/H2/BY2/BI2)", BitWidth = 32)]
        public uint I2 { get; set; }

        /// <summary>
        /// I3 - Integer register 3 (32-bit)
        /// Can be accessed as: BI3 (bit field), BY3 (byte), H3 (halfword), W3 (word)
        /// </summary>
        [Register("I3", Group = "Integer", DisplayOrder = 12, Description = "Integer register 3 (W3/H3/BY3/BI3)", BitWidth = 32)]
        public uint I3 { get; set; }

        /// <summary>
        /// I4 - Integer register 4 (32-bit)
        /// Can be accessed as: BI4 (bit field), BY4 (byte), H4 (halfword), W4 (word)
        /// </summary>
        [Register("I4", Group = "Integer", DisplayOrder = 13, Description = "Integer register 4 (W4/H4/BY4/BI4)", BitWidth = 32)]
        public uint I4 { get; set; }

        #endregion

        #region Floating-Point Accumulators (A1-A4) - 32-bit

        /// <summary>
        /// A1 - Float accumulator 1 (32-bit)
        /// Used as F1 for single precision, or the HIGH 32 bits of D1 (with E1) for double precision
        /// </summary>
        [Register("A1", Group = "Float", DisplayOrder = 20, Description = "Float accumulator 1 (F1 single, D1 high)", BitWidth = 32)]
        public uint A1 { get; set; }

        /// <summary>
        /// A2 - Float accumulator 2 (32-bit)
        /// Used as F2 for single precision, or the HIGH 32 bits of D2 (with E2) for double precision
        /// </summary>
        [Register("A2", Group = "Float", DisplayOrder = 21, Description = "Float accumulator 2 (F2 single, D2 high)", BitWidth = 32)]
        public uint A2 { get; set; }

        /// <summary>
        /// A3 - Float accumulator 3 (32-bit)
        /// Used as F3 for single precision, or the HIGH 32 bits of D3 (with E3) for double precision
        /// </summary>
        [Register("A3", Group = "Float", DisplayOrder = 22, Description = "Float accumulator 3 (F3 single, D3 high)", BitWidth = 32)]
        public uint A3 { get; set; }

        /// <summary>
        /// A4 - Float accumulator 4 (32-bit)
        /// Used as F4 for single precision, or the HIGH 32 bits of D4 (with E4) for double precision
        /// </summary>
        [Register("A4", Group = "Float", DisplayOrder = 23, Description = "Float accumulator 4 (F4 single, D4 high)", BitWidth = 32)]
        public uint A4 { get; set; }

        #endregion

        #region Floating-Point Extensions (E1-E4) - 32-bit

        /// <summary>
        /// E1 - Float extension 1 (32-bit)
        /// LOW 32 bits of D1 when used for double precision (D1 = A1:E1, An is the high half)
        /// </summary>
        [Register("E1", Group = "FloatExt", DisplayOrder = 30, Description = "Float extension 1 (D1 low 32 bits)", BitWidth = 32)]
        public uint E1 { get; set; }

        /// <summary>
        /// E2 - Float extension 2 (32-bit)
        /// LOW 32 bits of D2 when used for double precision (D2 = A2:E2, An is the high half)
        /// </summary>
        [Register("E2", Group = "FloatExt", DisplayOrder = 31, Description = "Float extension 2 (D2 low 32 bits)", BitWidth = 32)]
        public uint E2 { get; set; }

        /// <summary>
        /// E3 - Float extension 3 (32-bit)
        /// LOW 32 bits of D3 when used for double precision (D3 = A3:E3, An is the high half)
        /// </summary>
        [Register("E3", Group = "FloatExt", DisplayOrder = 32, Description = "Float extension 3 (D3 low 32 bits)", BitWidth = 32)]
        public uint E3 { get; set; }

        /// <summary>
        /// E4 - Float extension 4 (32-bit)
        /// LOW 32 bits of D4 when used for double precision (D4 = A4:E4, An is the high half)
        /// </summary>
        [Register("E4", Group = "FloatExt", DisplayOrder = 33, Description = "Float extension 4 (D4 low 32 bits)", BitWidth = 32)]
        public uint E4 { get; set; }

        #endregion

        #region Addressing Registers (P, L, B, R) - 32-bit

        /// <summary>
        /// P - Program Counter (32-bit)
        /// Current instruction address, automatically updated by CPU
        /// NOTE: Same as PC property above, kept for ND-500 naming convention
        /// </summary>
        [Register("P", Group = "Addressing", DisplayOrder = 40, Description = "Program Counter register", BitWidth = 32, IsAddressRegister = true)]
        public uint P { get => PC; set => PC = value; }

        /// <summary>
        /// P1 - Trapping P: the address of the instruction that caused the most recent trap.
        /// <para>
        /// The ND-500/5000 keeps TWO program registers. <see cref="P"/> is the restart address and
        /// runs ahead of the fault, because the fetch advances it (and also decodes operands)
        /// before the instruction executes. P1 holds the instruction that actually failed.
        /// </para>
        /// <para>
        /// This is not an emulator convenience - it is how the machine is documented and
        /// operated. ND-05.017.01 "ND-5000 HARDWARE MAINTENANCE" chapter 6 STEP 2 tells the
        /// engineer to find a failing instruction like this:
        /// <code>
        /// N500: ATTACH-PROCESS 0
        /// N500: LOOK-AT-REGISTER P
        /// P  : XXXXXXXXXX
        /// P1 : XXXXXXXXXX:&lt;Failing instruction&gt;
        /// </code>
        /// ND annotate P1 as the failing instruction; P is NOT. The whole of STEP 2 exists
        /// because the address printed in a trap report (which is P) does not identify the
        /// instruction. The same pair appears in the context block as "Trapping P register" and
        /// "Restart P register" (ND-05.017.01 Appendix A.1, registers 0 and 1).
        /// </para>
        /// <para>
        /// Worked example, measured 2026-08-03: the SINTRAN swapper trap reported
        /// "At program address: 1 10533B". P1 read back 0o1000010533 as well - and that address is
        /// not an instruction at all. It is a byte INSIDE the operand of the <c>RPHS</c> at
        /// 0o1000010525, which our instruction table wrongly described as taking four inline
        /// literal bytes instead of a normal operand (see the corrected entry in
        /// Instructionset.Init.cs). So P1 did its job perfectly: it named the exact byte we
        /// resumed decoding at, which is what exposed the table defect. A P1 that does not land on
        /// an instruction boundary is evidence about the DECODER, not noise to be explained away.
        /// </para>
        /// </summary>
        [Register("P1", Group = "Addressing", DisplayOrder = 40, Description = "Trapping P - address of the instruction that caused the last trap", BitWidth = 32, IsAddressRegister = true)]
        public uint P1 { get; set; }

        /// <summary>
        /// L - Link register (32-bit)
        /// Stores return address for subroutine calls
        /// Set by CALL instruction, used by RET instruction
        /// </summary>
        [Register("L", Group = "Addressing", DisplayOrder = 41, Description = "Link register - Return address", BitWidth = 32, IsAddressRegister = true)]
        public uint L { get; set; }

        /// <summary>
        /// B - Base register (32-bit)
        /// Base pointer for local variable frame (stack frame base)
        /// Used in local addressing mode: b.N = memory at [B + N]
        /// </summary>
        [Register("B", Group = "Addressing", DisplayOrder = 42, Description = "Base register - Local frame pointer", BitWidth = 32, IsAddressRegister = true)]
        public uint B { get; set; }

        /// <summary>
        /// R - Record register (32-bit)
        /// Base pointer for record/structure access
        /// Used in record addressing mode: r.N = memory at [R + N]
        /// </summary>
        [Register("R", Group = "Addressing", DisplayOrder = 43, Description = "Record register - Structure base pointer", BitWidth = 32, IsAddressRegister = true)]
        public uint R { get; set; }

        #endregion

        #region Special Purpose Registers - 32-bit

        /// <summary>
        /// TOS - Top Of Stack (32-bit)
        /// Stack overflow detection limit
        /// Hardware checks: Stack pointer > TOS → Stack overflow trap
        /// </summary>
        [Register("TOS", Group = "Special", DisplayOrder = 50, Description = "Top of Stack - Stack overflow limit", BitWidth = 32, IsAddressRegister = true)]
        public uint TOS
        {
            get => _tos;
            set
            {
                // PROVENANCE TRAIL. TOS has FIVE writers - the context-block load, the DIT/PCB
                // load, the INIT/ENTM/ENTT/RETT frame instructions, and the program's own
                // `tos:=` - and a run that ends with TOS=0 cannot say which of them last touched
                // it. That distinction is the whole question: cpu-stat sets its own TOS with a
                // `tos:=` at 0x0800466C right after MON 422B GSWSP, then page-faults, and by the
                // time GETB runs TOS reads 0. GETB reads its buddy-heap freelist head at TOS+12,
                // so a zero TOS makes it read address 12 and hand back a garbage pointer -
                // measured: 0x0000000A - which the runtime stores through, landing a halfword on
                // the caller's stack frame and corrupting the frame base ENTS reads.
                //
                // "The program never set it" and "the program set it and something cleared it"
                // have different fixes and produce the identical final zero, so the ordered trail
                // is the only thing that separates them. Bounded, and only records real changes.
                if (value != _tos && TosTrail.Count < TosTrailMax)
                {
                    TosTrail.Add($"TOS 0x{_tos:X8} -> 0x{value:X8} PC=0x{PC:X8} PS={PS} CED={CED}"
                        + $" B=0x{B:X8} | {TosWriterName()}");
                }
                _tos = value;
            }
        }

        /// <summary>Backing field for <see cref="TOS"/>.</summary>
        private uint _tos;

        /// <summary>
        /// Ordered record of every change to <see cref="TOS"/>: old, new, PC, process and writer.
        /// </summary>
        public readonly List<string> TosTrail = new List<string>();

        /// <summary>Cap on <see cref="TosTrail"/> so a long boot cannot grow it without bound.</summary>
        private const int TosTrailMax = 400;

        /// <summary>
        /// Ordered record of every <c>GETB</c> the CPU executes, recorded at ENTRY.
        /// </summary>
        /// <remarks>
        /// The existing ND500_HEAPLOG trace only writes from the OUTCOME paths inside GETB, so a
        /// GETB that returns before reaching them writes nothing - and an absent trace file reads
        /// exactly like an instruction that never ran. Measured 2026-09-03: cpu-stat's single
        /// `getb` at 0x08004149 sits in straight-line code between two `tos:=` instructions that
        /// BOTH appear in the TOS trail, so it certainly executed, and ND500_HEAPLOG produced no
        /// file at all. Recording at entry separates "never executed", "executed and bailed early"
        /// and "executed and allocated" - three states one missing file cannot tell apart.
        /// </remarks>
        public readonly List<string> GetbTrail = new List<string>();

        /// <summary>Cap on <see cref="GetbTrail"/>.</summary>
        public const int GetbTrailMax = 200;

        /// <summary>
        /// Ordered record of every change to the local trap-enable half <c>OTE1</c> and to
        /// <c>THA</c>, with old, new, PC, process and the writing method.
        /// </summary>
        /// <remarks>
        /// Same question as <see cref="TosTrail"/>, for the register that decides whether a trap
        /// is DELIVERED at all. cpu-stat enables its own traps at 0x080047B2
        /// (<c>ote1=: r4</c> / <c>w4 or</c> a mask / <c>ote1:= r4</c>) and installs handlers with
        /// 34 <c>ENTT</c>s, and its heap allocator DEPENDS on that: a fresh heap has every free
        /// list empty, so the first <c>GETB</c> correctly raises STO and the program's own handler
        /// is supposed to grow the heap through MON 422B GSWSP and retry. Measured: the trap is
        /// never dispatched, because the dispatch gate reads OTE and MTE and both are zero.
        /// <para>
        /// "The program never enabled it" and "the program enabled it and something cleared it"
        /// produce the identical zero and have different fixes - the same distinction TosTrail was
        /// built for, on the register that matters more.
        /// </para>
        /// </remarks>
        public readonly List<string> TrapEnableTrail = new List<string>();

        /// <summary>Cap on <see cref="TrapEnableTrail"/>.</summary>
        private const int TrapEnableTrailMax = 400;

        /// <summary>
        /// Adds one line to <see cref="TrapEnableTrail"/>, naming the register, the change and the
        /// method making it.
        /// </summary>
        /// <param name="what">Register name.</param>
        /// <param name="oldValue">Value before.</param>
        /// <param name="newValue">Value after.</param>
        private void NoteTrapEnableChange(string what, uint oldValue, uint newValue)
        {
            if (TrapEnableTrail.Count >= TrapEnableTrailMax) return;
            TrapEnableTrail.Add($"{what} 0x{oldValue:X8} -> 0x{newValue:X8} PC=0x{PC:X8} PS={PS}"
                + $" CED={CED} | {TosWriterName()}");
        }

        /// <summary>
        /// Names the method that is assigning TOS, for the provenance trail.
        /// </summary>
        /// <returns>Up to three caller frames, outermost last.</returns>
        /// <remarks>
        /// A PC alone does not identify the writer here: a context load and a DIT load both run
        /// with the same guest PC, and the `tos:=` instruction and ENTT run at PCs that mean
        /// nothing without knowing which handler is executing. The frame names are the cheapest
        /// thing that tells them apart, and the trail is bounded so the cost is bounded with it.
        /// </remarks>
        private static string TosWriterName()
        {
            var st = new System.Diagnostics.StackTrace(2, false);
            var sb = new System.Text.StringBuilder();
            int n = st.FrameCount < 3 ? st.FrameCount : 3;
            for (int i = 0; i < n; i++)
            {
                var m = st.GetFrame(i)?.GetMethod();
                if (m == null) continue;
                if (sb.Length != 0) sb.Append(" <- ");
                sb.Append(m.DeclaringType?.Name).Append('.').Append(m.Name);
            }
            return sb.ToString();
        }

        /// <summary>
        /// LL - Low Limit (32-bit)
        /// Lower bound for memory access checks
        /// Hardware checks: Memory access < LL → Trap
        /// </summary>
        [Register("LL", Group = "Special", DisplayOrder = 51, Description = "Low Limit - Memory lower bound", BitWidth = 32, IsAddressRegister = true)]
        public uint LL { get; set; }

        /// <summary>
        /// HL - High Limit (32-bit)
        /// Upper bound for memory access checks
        /// Hardware checks: Memory access > HL → Trap
        /// </summary>
        [Register("HL", Group = "Special", DisplayOrder = 52, Description = "High Limit - Memory upper bound", BitWidth = 32, IsAddressRegister = true)]
        public uint HL { get; set; }

        /// <summary>
        /// THA - Trap Handler Address (32-bit)
        /// Entry point for exception handling
        /// When a trap occurs, CPU jumps to address in THA
        /// </summary>
        [Register("THA", Group = "Special", DisplayOrder = 53, Description = "Trap Handler Address - Exception entry point", BitWidth = 32, IsAddressRegister = true)]
        public uint THA
        {
            get => _tha;
            set
            {
                // THA is traced with OTE1 because it is the OTHER half of the same gate: the
                // dispatch path requires a non-zero handler address, and StartProcessFromContextBlock
                // reloads the whole trap configuration from the PCB whenever it reads THA as zero -
                // so a THA that arrives zero silently resets the enables too.
                if (value != _tha) NoteTrapEnableChange("THA ", _tha, value);
                _tha = value;
            }
        }

        /// <summary>Backing field for <see cref="THA"/>.</summary>
        private uint _tha;

        #endregion

        #region Memory Management Registers - 32-bit

        /// <summary>
        /// CED - Current Executing Domain (32-bit)
        /// Domain number of currently executing code
        /// Updated by domain calls and trap handling
        /// Read-only for user code (microprogram accessible)
        /// </summary>
        [Register("CED", Group = "Special", DisplayOrder = 54, Description = "Current Executing Domain", BitWidth = 32)]
        public uint CED { get; set; }

        /// <summary>
        /// CAD - Current Alternative Domain (32-bit)
        /// Domain number for ALT(...) prefix access
        /// Set by domain calls to calling domain number
        /// Allows parameter passing between domains
        /// </summary>
        [Register("CAD", Group = "Special", DisplayOrder = 55, Description = "Current Alternative Domain", BitWidth = 32)]
        public uint CAD { get; set; }

        /// <summary>
        /// PS - Process Segment (32-bit)
        /// Pointer to process descriptor segment
        /// Contains domain information tables, capability tables
        /// Updated on process switch
        /// Microprogram accessible only
        /// </summary>
        [Register("PS", Group = "Special", DisplayOrder = 56, Description = "Process Segment register", BitWidth = 32)]
        public uint PS { get; set; }

        /// <summary>
        /// PSTP - Physical Segment Table Pointer (32-bit)
        /// Hardware register pointing to Physical Segment Table (PST) base address
        /// Used by MMU for virtual-to-physical address translation
        /// Each PST entry maps a virtual segment to physical pages
        /// Updated on process switch or MMU reconfiguration
        /// </summary>
        [Register("PSTP", Group = "Special", DisplayOrder = 57, Description = "Physical Segment Table Pointer", BitWidth = 32, IsAddressRegister = true)]
        public uint PSTP { get; set; }

        /// <summary>
        /// DITBASE - Domain Information Table base address (32-bit)
        /// Points to start of DIT in memory (typically in Domain 0)
        /// Each entry is 16 bytes (4 words) per domain
        /// Used for domain switching and protection
        /// </summary>
        [Register("DITBASE", Group = "Special", DisplayOrder = 58, Description = "Domain Information Table base address", BitWidth = 32, IsAddressRegister = true)]
        public uint DITBASE { get; set; }

        /// <summary>
        /// True once a Domain Information Table base has been DECLARED, whatever its value.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a flag and not a magic base value</b></para>
        /// The DIT accessors used to treat <c>DITBASE == 0</c> as "no DIT configured". **Zero is a
        /// valid base**: on the octobus lane SINTRAN puts the table at ND-500 physical 0 - it
        /// writes <c>pcb_ote1..pcb_hl</c> at <c>0x96..0xC7</c>, which is PCB base <c>0x00</c>,
        /// domain 0 - and the microword harness assumes the same
        /// (<c>SwapperStartDiagnosticTests.PcbTableBase = 0x00</c>).
        /// </para>
        /// <para>
        /// So the sentinel collided with the only value this system uses: a correctly configured
        /// table was indistinguishable from an absent one and every read was refused. Measured
        /// cost - <c>THA=0</c> after a completed 3START, which disables trap delivery entirely
        /// because the dispatch gate requires <c>THA != 0</c>. Two earlier fixes measured no change
        /// because both sat downstream of it.
        /// </para>
        /// <para>
        /// A separate flag can express "base 0, configured", which no value of <c>DITBASE</c> can.
        /// </para>
        /// </remarks>
        public bool DitConfigured { get; set; }

        #endregion

        #region Control Registers (64-bit pairs) - OTE, CTE, MTE, TEMM

        /// <summary>
        /// OTE1 - Own Trap Enable (lower 32 bits)
        /// Trap mask for current level
        /// </summary>
        [Register("OTE1", Group = "Control", DisplayOrder = 60, Description = "Own Trap Enable (low 32)", BitWidth = 32)]
        public uint OTE1
        {
            get => _ote1;
            set
            {
                // See TrapEnableTrail: this register decides whether a trap is delivered, and a
                // run that ends with it zero cannot say whether the program never set it or
                // something cleared what it set.
                if (value != _ote1) NoteTrapEnableChange("OTE1", _ote1, value);
                _ote1 = value;
            }
        }

        /// <summary>Backing field for <see cref="OTE1"/>.</summary>
        private uint _ote1;

        /// <summary>
        /// OTE2 - Own Trap Enable (upper 32 bits)
        /// </summary>
        [Register("OTE2", Group = "Control", DisplayOrder = 61, Description = "Own Trap Enable (high 32)", BitWidth = 32)]
        public uint OTE2 { get; set; }

        /// <summary>
        /// CTE1 - Child Trap Enable (lower 32 bits)
        /// Trap mask for child processes
        /// </summary>
        [Register("CTE1", Group = "Control", DisplayOrder = 62, Description = "Child Trap Enable (low 32)", BitWidth = 32)]
        public uint CTE1 { get; set; }

        /// <summary>
        /// CTE2 - Child Trap Enable (upper 32 bits)
        /// </summary>
        [Register("CTE2", Group = "Control", DisplayOrder = 63, Description = "Child Trap Enable (high 32)", BitWidth = 32)]
        public uint CTE2 { get; set; }

        /// <summary>
        /// MTE1 - Mother Trap Enable (lower 32 bits)
        /// Trap mask from parent process
        /// </summary>
        [Register("MTE1", Group = "Control", DisplayOrder = 64, Description = "Mother Trap Enable (low 32)", BitWidth = 32)]
        public uint MTE1 { get; set; }

        /// <summary>
        /// MTE2 - Mother Trap Enable (upper 32 bits)
        /// </summary>
        [Register("MTE2", Group = "Control", DisplayOrder = 65, Description = "Mother Trap Enable (high 32)", BitWidth = 32)]
        public uint MTE2 { get; set; }

        /// <summary>
        /// TEMM1 - Trap Enable Modification Mask (lower 32 bits)
        /// </summary>
        [Register("TEMM1", Group = "Control", DisplayOrder = 66, Description = "Trap Enable Modification Mask (low 32)", BitWidth = 32)]
        public uint TEMM1 { get; set; }

        /// <summary>
        /// TEMM2 - Trap Enable Modification Mask (upper 32 bits)
        /// </summary>
        [Register("TEMM2", Group = "Control", DisplayOrder = 67, Description = "Trap Enable Modification Mask (high 32)", BitWidth = 32)]
        public uint TEMM2 { get; set; }

        #endregion


        #region Internal Microcode registers

        // Used by system instrctions and microcode only
        // TODO: Find out their purpose
        public uint mic1 { get; set; }

        public uint mic2 { get; set; }
        public uint mic3 { get; set; }

        public uint mic4 { get; set; }
        #endregion

        #region Helper Methods for Register Access

        /// <summary>
        /// Get integer register by number (1-4)
        /// </summary>
        public uint GetIntegerRegister(int regNum)
        {
            switch (regNum)
            {
                case 1: return I1;
                case 2: return I2;
                case 3: return I3;
                case 4: return I4;
                default: throw new ArgumentOutOfRangeException(nameof(regNum), "Register number must be 1-4");
            }
        }

        /// <summary>
        /// Set integer register by number (1-4)
        /// </summary>
        public void SetIntegerRegister(int regNum, uint value)
        {
            switch (regNum)
            {
                case 1: I1 = value; break;
                case 2: I2 = value; break;
                case 3: I3 = value; break;
                case 4: I4 = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(regNum), "Register number must be 1-4");
            }
        }

        /// <summary>
        /// Get float accumulator by number (1-4)
        /// </summary>
        public uint GetFloatAccumulator(int regNum)
        {
            switch (regNum)
            {
                case 1: return A1;
                case 2: return A2;
                case 3: return A3;
                case 4: return A4;
                default: throw new ArgumentOutOfRangeException(nameof(regNum), "Register number must be 1-4");
            }
        }

        /// <summary>
        /// Set float accumulator by number (1-4)
        /// </summary>
        public void SetFloatAccumulator(int regNum, uint value)
        {
            switch (regNum)
            {
                case 1: A1 = value; break;
                case 2: A2 = value; break;
                case 3: A3 = value; break;
                case 4: A4 = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(regNum), "Register number must be 1-4");
            }
        }

        /// <summary>
        /// Get float extension by number (1-4)
        /// </summary>
        public uint GetFloatExtension(int regNum)
        {
            switch (regNum)
            {
                case 1: return E1;
                case 2: return E2;
                case 3: return E3;
                case 4: return E4;
                default: throw new ArgumentOutOfRangeException(nameof(regNum), "Register number must be 1-4");
            }
        }

        /// <summary>
        /// Set float extension by number (1-4)
        /// </summary>
        public void SetFloatExtension(int regNum, uint value)
        {
            switch (regNum)
            {
                case 1: E1 = value; break;
                case 2: E2 = value; break;
                case 3: E3 = value; break;
                case 4: E4 = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(regNum), "Register number must be 1-4");
            }
        }

        /// <summary>
        /// Get double precision float (64-bit from the An:En pair, An the HIGH half).
        /// </summary>
        /// <remarks>
        /// Dn = An:En with An the HIGH 32 bits and En the LOW 32 bits. Primary evidence
        /// (1988): the dbx opcode table baseline/ucb/dbx/ops.nd500 gives "neg f" and
        /// "neg d" the SAME octal opcode 0224 (0x94) - one instruction serves both widths,
        /// which is only possible if a single and a double keep their sign bit in the same
        /// physical register, i.e. An. The formats agree: an ND-500 single
        /// (sign|exp9|mant22) is bit-for-bit the top 32 bits of an ND-500 double
        /// (sign|exp9|mant54), confirmed against the 1988 libc where genlib/atof.o stores
        /// 10.0 as 0x4110000000000000 while ".float 10.0" assembles to 0x41100000.
        /// This accessor used to pack the halves the other way round; the executing
        /// emulator path (InstructionHelpers.ReadDoubleRegister/WriteDoubleRegister) was
        /// corrected first and this one was left behind.
        /// </remarks>
        public ulong GetDoublePrecision(int regNum)
        {
            uint high = GetFloatAccumulator(regNum);   // An = HIGH half
            uint low = GetFloatExtension(regNum);      // En = LOW half
            return ((ulong)high << 32) | low;
        }

        /// <summary>
        /// Set double precision float (64-bit into the An:En pair, An the HIGH half).
        /// See <see cref="GetDoublePrecision"/> for the evidence.
        /// </summary>
        public void SetDoublePrecision(int regNum, ulong value)
        {
            SetFloatAccumulator(regNum, (uint)((value >> 32) & 0xFFFFFFFF));  // An = HIGH half
            SetFloatExtension(regNum, (uint)(value & 0xFFFFFFFF));            // En = LOW half
        }

        #endregion

        #region Initialization and Reset

        /// <summary>
        /// Clear all registers to default values
        /// </summary>
        public void Clear()
        {
            // Core registers
            PC = 0;
            ST?.Clear();

            // Integer registers
            I1 = I2 = I3 = I4 = 0;

            // Float accumulators
            A1 = A2 = A3 = A4 = 0;

            // Float extensions
            E1 = E2 = E3 = E4 = 0;

            // Addressing registers
            P = L = B = R = 0;

            // Special purpose
            TOS = LL = HL = THA = 0;

            // Memory management
            CED = CAD = PS = PSTP = DITBASE = 0;
            DitConfigured = false;

            // Control registers
            OTE1 = OTE2 = CTE1 = CTE2 = 0;
            MTE1 = MTE2 = TEMM1 = TEMM2 = 0;

            // Microcode registers
            mic1 = mic2 = mic3 = mic4 = 0;
        }

        /// <summary>
        /// Constructor - Initialize register structures
        /// </summary>
        public Registers()
        {
            ST = new StatusRegister();
            Clear();
        }

        /// <summary>
        /// Take a copy of the whole register set for a nested program run.
        /// </summary>
        /// <returns>An independent snapshot to hand to <see cref="RestoreFromNestedRun"/>.</returns>
        /// <remarks>
        /// A memberwise copy is deliberately enough: every register is a value type. The two
        /// reference members are handled explicitly - the status register is copied by value below,
        /// and the fetched instruction is NOT restored because the CPU re-fetches from the restored
        /// PC. Used by CpuND500.SaveStateForNestedRun (MON 317B UECOM).
        /// </remarks>
        public RegistersBase MemberwiseCloneForNestedRun()
        {
            var copy = (Registers)MemberwiseClone();

            // ST is a class, so the memberwise copy aliases it - give the snapshot its own.
            copy.ST = new StatusRegister();
            copy.ST.WriteBits(ST.ReadBits());

            return copy;
        }

        /// <summary>
        /// Put back a register set captured by <see cref="MemberwiseCloneForNestedRun"/>.
        /// </summary>
        /// <param name="saved">The snapshot; ignored when null or of another type.</param>
        public void RestoreFromNestedRun(RegistersBase saved)
        {
            if (saved is not Registers source) return;

            // Copy the value-type registers back one by one rather than swapping the object, so
            // any reference the CPU or debugger holds to THIS Registers instance stays valid.
            PC = source.PC;
            P = source.P;
            B = source.B;
            L = source.L;
            R = source.R;
            TOS = source.TOS;
            LL = source.LL;
            HL = source.HL;
            THA = source.THA;

            I1 = source.I1; I2 = source.I2; I3 = source.I3; I4 = source.I4;
            A1 = source.A1; A2 = source.A2; A3 = source.A3; A4 = source.A4;
            E1 = source.E1; E2 = source.E2; E3 = source.E3; E4 = source.E4;

            PS = source.PS;
            CAD = source.CAD;
            CED = source.CED;

            OTE1 = source.OTE1; OTE2 = source.OTE2;
            CTE1 = source.CTE1; CTE2 = source.CTE2;
            MTE1 = source.MTE1; MTE2 = source.MTE2;
            TEMM1 = source.TEMM1; TEMM2 = source.TEMM2;

            DITBASE = source.DITBASE;
            DitConfigured = source.DitConfigured;
            PSTP = source.PSTP;

            // The stop mode is on the CPU class in this repository, not in the registers. The nested
            // run keeps it beside the register set (NestedRunState.StopMode) and puts it back there.

            ST.WriteBits(source.ST.ReadBits());
        }

        #endregion
    }
}
