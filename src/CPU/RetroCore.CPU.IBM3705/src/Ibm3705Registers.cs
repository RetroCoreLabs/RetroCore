//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.IBM3705
{
    /// <summary>The registers with the metadata the debugger shows.</summary>
    [RegisterGroup("Core", "== Core ==", 1)]
    [RegisterGroup("Group 0", "== Group 0 (levels 1, 2) ==", 2)]
    [RegisterGroup("Group 1", "== Group 1 (level 3) ==", 3)]
    [RegisterGroup("Group 2", "== Group 2 (level 4) ==", 4)]
    [RegisterGroup("Group 3", "== Group 3 (level 5) ==", 5)]
    [RegisterGroup("Control", "== Control ==", 6)]
    public sealed class Ibm3705Registers : RegistersBase
    {
        /// <summary>The state itself: a field, so the processor works on it directly.</summary>
        public Ibm3705State State;

        private readonly uint _addressMask;

        /// <summary>Where level 1 starts (GC30-3004-6 page 2-4).</summary>
        internal const uint LevelOneStart = 0x0010;

        internal Ibm3705Registers(uint addressMask)
        {
            _addressMask = addressMask;
        }

        /// <summary>
        /// Gets or sets the address of the next instruction: register 0 of the active group,
        /// except that the first instruction of level 1 comes from X'0010'.
        /// </summary>
        [Register("IA", Group = "Core", DisplayOrder = 0, Description = "Instruction address", IsPC = true, IsAddressRegister = true, BitWidth = 20)]
        public override uint PC
        {
            get => State.LevelOneEntry ? LevelOneStart : State.General[State.GroupBase];
            set
            {
                State.LevelOneEntry = false;
                State.General[State.GroupBase] = value & _addressMask;
            }
        }

        /// <summary>Gets or sets the condition latches of the active level: bit 1 is C, bit 0 is Z.</summary>
        [Register("CZ", Group = "Core", DisplayOrder = 1, Description = "Condition latches C and Z", IsFlagsRegister = true, ShowInTrace = true, TraceOrder = 0, BitWidth = 2)]
        public override uint FLAGS
        {
            get => State.Conditions[State.Level];
            set => State.Conditions[State.Level] = (byte)(value & 3);
        }

        /// <summary>Gets the active program level, 0 when waiting.</summary>
        [Register("LEVEL", Group = "Core", DisplayOrder = 2, Description = "Active program level (0 = waiting)", IsReadOnly = true, ShowInTrace = true, TraceOrder = 1, BitWidth = 3)]
        public byte LEVEL => (byte)State.Level;

        /// <summary>Gets or sets the lagging address register.</summary>
        [Register("LAR", Group = "Core", DisplayOrder = 3, Description = "Lagging address register", IsAddressRegister = true, BitWidth = 20)]
        public uint LAR { get => State.LaggingAddress; set => State.LaggingAddress = value & _addressMask; }

        /// <summary>Gets or sets general register 0 of group 0 (levels 1 and 2).</summary>
        [Register("G0R0", Group = "Group 0", DisplayOrder = 0, Description = "Group 0 register 0 (levels 1 and 2)", IsAddressRegister = true, BitWidth = 20)]
        public uint G0R0 { get => State.General[0]; set => State.General[0] = value & _addressMask; }

        /// <summary>Gets or sets general register 1 of group 0 (levels 1 and 2).</summary>
        [Register("G0R1", Group = "Group 0", DisplayOrder = 1, Description = "Group 0 register 1 (levels 1 and 2)", IsAddressRegister = true, BitWidth = 20)]
        public uint G0R1 { get => State.General[1]; set => State.General[1] = value & _addressMask; }

        /// <summary>Gets or sets general register 2 of group 0 (levels 1 and 2).</summary>
        [Register("G0R2", Group = "Group 0", DisplayOrder = 2, Description = "Group 0 register 2 (levels 1 and 2)", IsAddressRegister = true, BitWidth = 20)]
        public uint G0R2 { get => State.General[2]; set => State.General[2] = value & _addressMask; }

        /// <summary>Gets or sets general register 3 of group 0 (levels 1 and 2).</summary>
        [Register("G0R3", Group = "Group 0", DisplayOrder = 3, Description = "Group 0 register 3 (levels 1 and 2)", IsAddressRegister = true, BitWidth = 20)]
        public uint G0R3 { get => State.General[3]; set => State.General[3] = value & _addressMask; }

        /// <summary>Gets or sets general register 4 of group 0 (levels 1 and 2).</summary>
        [Register("G0R4", Group = "Group 0", DisplayOrder = 4, Description = "Group 0 register 4 (levels 1 and 2)", IsAddressRegister = true, BitWidth = 20)]
        public uint G0R4 { get => State.General[4]; set => State.General[4] = value & _addressMask; }

        /// <summary>Gets or sets general register 5 of group 0 (levels 1 and 2).</summary>
        [Register("G0R5", Group = "Group 0", DisplayOrder = 5, Description = "Group 0 register 5 (levels 1 and 2)", IsAddressRegister = true, BitWidth = 20)]
        public uint G0R5 { get => State.General[5]; set => State.General[5] = value & _addressMask; }

        /// <summary>Gets or sets general register 6 of group 0 (levels 1 and 2).</summary>
        [Register("G0R6", Group = "Group 0", DisplayOrder = 6, Description = "Group 0 register 6 (levels 1 and 2)", IsAddressRegister = true, BitWidth = 20)]
        public uint G0R6 { get => State.General[6]; set => State.General[6] = value & _addressMask; }

        /// <summary>Gets or sets general register 7 of group 0 (levels 1 and 2).</summary>
        [Register("G0R7", Group = "Group 0", DisplayOrder = 7, Description = "Group 0 register 7 (levels 1 and 2)", IsAddressRegister = true, BitWidth = 20)]
        public uint G0R7 { get => State.General[7]; set => State.General[7] = value & _addressMask; }

        /// <summary>Gets or sets general register 0 of group 1 (level 3).</summary>
        [Register("G1R0", Group = "Group 1", DisplayOrder = 0, Description = "Group 1 register 0 (level 3)", IsAddressRegister = true, BitWidth = 20)]
        public uint G1R0 { get => State.General[8]; set => State.General[8] = value & _addressMask; }

        /// <summary>Gets or sets general register 1 of group 1 (level 3).</summary>
        [Register("G1R1", Group = "Group 1", DisplayOrder = 1, Description = "Group 1 register 1 (level 3)", IsAddressRegister = true, BitWidth = 20)]
        public uint G1R1 { get => State.General[9]; set => State.General[9] = value & _addressMask; }

        /// <summary>Gets or sets general register 2 of group 1 (level 3).</summary>
        [Register("G1R2", Group = "Group 1", DisplayOrder = 2, Description = "Group 1 register 2 (level 3)", IsAddressRegister = true, BitWidth = 20)]
        public uint G1R2 { get => State.General[10]; set => State.General[10] = value & _addressMask; }

        /// <summary>Gets or sets general register 3 of group 1 (level 3).</summary>
        [Register("G1R3", Group = "Group 1", DisplayOrder = 3, Description = "Group 1 register 3 (level 3)", IsAddressRegister = true, BitWidth = 20)]
        public uint G1R3 { get => State.General[11]; set => State.General[11] = value & _addressMask; }

        /// <summary>Gets or sets general register 4 of group 1 (level 3).</summary>
        [Register("G1R4", Group = "Group 1", DisplayOrder = 4, Description = "Group 1 register 4 (level 3)", IsAddressRegister = true, BitWidth = 20)]
        public uint G1R4 { get => State.General[12]; set => State.General[12] = value & _addressMask; }

        /// <summary>Gets or sets general register 5 of group 1 (level 3).</summary>
        [Register("G1R5", Group = "Group 1", DisplayOrder = 5, Description = "Group 1 register 5 (level 3)", IsAddressRegister = true, BitWidth = 20)]
        public uint G1R5 { get => State.General[13]; set => State.General[13] = value & _addressMask; }

        /// <summary>Gets or sets general register 6 of group 1 (level 3).</summary>
        [Register("G1R6", Group = "Group 1", DisplayOrder = 6, Description = "Group 1 register 6 (level 3)", IsAddressRegister = true, BitWidth = 20)]
        public uint G1R6 { get => State.General[14]; set => State.General[14] = value & _addressMask; }

        /// <summary>Gets or sets general register 7 of group 1 (level 3).</summary>
        [Register("G1R7", Group = "Group 1", DisplayOrder = 7, Description = "Group 1 register 7 (level 3)", IsAddressRegister = true, BitWidth = 20)]
        public uint G1R7 { get => State.General[15]; set => State.General[15] = value & _addressMask; }

        /// <summary>Gets or sets general register 0 of group 2 (level 4).</summary>
        [Register("G2R0", Group = "Group 2", DisplayOrder = 0, Description = "Group 2 register 0 (level 4)", IsAddressRegister = true, BitWidth = 20)]
        public uint G2R0 { get => State.General[16]; set => State.General[16] = value & _addressMask; }

        /// <summary>Gets or sets general register 1 of group 2 (level 4).</summary>
        [Register("G2R1", Group = "Group 2", DisplayOrder = 1, Description = "Group 2 register 1 (level 4)", IsAddressRegister = true, BitWidth = 20)]
        public uint G2R1 { get => State.General[17]; set => State.General[17] = value & _addressMask; }

        /// <summary>Gets or sets general register 2 of group 2 (level 4).</summary>
        [Register("G2R2", Group = "Group 2", DisplayOrder = 2, Description = "Group 2 register 2 (level 4)", IsAddressRegister = true, BitWidth = 20)]
        public uint G2R2 { get => State.General[18]; set => State.General[18] = value & _addressMask; }

        /// <summary>Gets or sets general register 3 of group 2 (level 4).</summary>
        [Register("G2R3", Group = "Group 2", DisplayOrder = 3, Description = "Group 2 register 3 (level 4)", IsAddressRegister = true, BitWidth = 20)]
        public uint G2R3 { get => State.General[19]; set => State.General[19] = value & _addressMask; }

        /// <summary>Gets or sets general register 4 of group 2 (level 4).</summary>
        [Register("G2R4", Group = "Group 2", DisplayOrder = 4, Description = "Group 2 register 4 (level 4)", IsAddressRegister = true, BitWidth = 20)]
        public uint G2R4 { get => State.General[20]; set => State.General[20] = value & _addressMask; }

        /// <summary>Gets or sets general register 5 of group 2 (level 4).</summary>
        [Register("G2R5", Group = "Group 2", DisplayOrder = 5, Description = "Group 2 register 5 (level 4)", IsAddressRegister = true, BitWidth = 20)]
        public uint G2R5 { get => State.General[21]; set => State.General[21] = value & _addressMask; }

        /// <summary>Gets or sets general register 6 of group 2 (level 4).</summary>
        [Register("G2R6", Group = "Group 2", DisplayOrder = 6, Description = "Group 2 register 6 (level 4)", IsAddressRegister = true, BitWidth = 20)]
        public uint G2R6 { get => State.General[22]; set => State.General[22] = value & _addressMask; }

        /// <summary>Gets or sets general register 7 of group 2 (level 4).</summary>
        [Register("G2R7", Group = "Group 2", DisplayOrder = 7, Description = "Group 2 register 7 (level 4)", IsAddressRegister = true, BitWidth = 20)]
        public uint G2R7 { get => State.General[23]; set => State.General[23] = value & _addressMask; }

        /// <summary>Gets or sets general register 0 of group 3 (level 5).</summary>
        [Register("G3R0", Group = "Group 3", DisplayOrder = 0, Description = "Group 3 register 0 (level 5)", IsAddressRegister = true, BitWidth = 20)]
        public uint G3R0 { get => State.General[24]; set => State.General[24] = value & _addressMask; }

        /// <summary>Gets or sets general register 1 of group 3 (level 5).</summary>
        [Register("G3R1", Group = "Group 3", DisplayOrder = 1, Description = "Group 3 register 1 (level 5)", IsAddressRegister = true, BitWidth = 20)]
        public uint G3R1 { get => State.General[25]; set => State.General[25] = value & _addressMask; }

        /// <summary>Gets or sets general register 2 of group 3 (level 5).</summary>
        [Register("G3R2", Group = "Group 3", DisplayOrder = 2, Description = "Group 3 register 2 (level 5)", IsAddressRegister = true, BitWidth = 20)]
        public uint G3R2 { get => State.General[26]; set => State.General[26] = value & _addressMask; }

        /// <summary>Gets or sets general register 3 of group 3 (level 5).</summary>
        [Register("G3R3", Group = "Group 3", DisplayOrder = 3, Description = "Group 3 register 3 (level 5)", IsAddressRegister = true, BitWidth = 20)]
        public uint G3R3 { get => State.General[27]; set => State.General[27] = value & _addressMask; }

        /// <summary>Gets or sets general register 4 of group 3 (level 5).</summary>
        [Register("G3R4", Group = "Group 3", DisplayOrder = 4, Description = "Group 3 register 4 (level 5)", IsAddressRegister = true, BitWidth = 20)]
        public uint G3R4 { get => State.General[28]; set => State.General[28] = value & _addressMask; }

        /// <summary>Gets or sets general register 5 of group 3 (level 5).</summary>
        [Register("G3R5", Group = "Group 3", DisplayOrder = 5, Description = "Group 3 register 5 (level 5)", IsAddressRegister = true, BitWidth = 20)]
        public uint G3R5 { get => State.General[29]; set => State.General[29] = value & _addressMask; }

        /// <summary>Gets or sets general register 6 of group 3 (level 5).</summary>
        [Register("G3R6", Group = "Group 3", DisplayOrder = 6, Description = "Group 3 register 6 (level 5)", IsAddressRegister = true, BitWidth = 20)]
        public uint G3R6 { get => State.General[30]; set => State.General[30] = value & _addressMask; }

        /// <summary>Gets or sets general register 7 of group 3 (level 5).</summary>
        [Register("G3R7", Group = "Group 3", DisplayOrder = 7, Description = "Group 3 register 7 (level 5)", IsAddressRegister = true, BitWidth = 20)]
        public uint G3R7 { get => State.General[31]; set => State.General[31] = value & _addressMask; }

        /// <summary>Gets the program level masks.</summary>
        [Register("MASK", Group = "Control", DisplayOrder = 0, Description = "The program level masks", IsReadOnly = true, BitWidth = 16)]
        public ushort MASK => State.Masks;

        /// <summary>Gets the adapter level 1 requests.</summary>
        [Register("R76", Group = "Control", DisplayOrder = 1, Description = "The adapter level 1 requests", IsReadOnly = true, BitWidth = 16)]
        public ushort R76 => State.Requests76;

        /// <summary>Gets the adapter level 2 and 3 requests.</summary>
        [Register("R77", Group = "Control", DisplayOrder = 2, Description = "The adapter level 2 and 3 requests", IsReadOnly = true, BitWidth = 16)]
        public ushort R77 => State.Requests77;

        /// <summary>Gets the CCU level 1 requests.</summary>
        [Register("R7E", Group = "Control", DisplayOrder = 3, Description = "The CCU level 1 requests", IsReadOnly = true, BitWidth = 16)]
        public ushort R7E => State.Requests7E;

        /// <summary>Gets the CCU level 2, 3 and 4 requests.</summary>
        [Register("R7F", Group = "Control", DisplayOrder = 4, Description = "The CCU level 2, 3 and 4 requests", IsReadOnly = true, BitWidth = 16)]
        public ushort R7F => State.Requests7F;

        /// <summary>Gets or sets the CCU check register.</summary>
        [Register("CHK", Group = "Control", DisplayOrder = 5, Description = "The CCU check register", BitWidth = 16)]
        public ushort CHK { get => State.CheckRegister; set => State.CheckRegister = value; }

        /// <summary>Gets or sets the CRC remainder.</summary>
        [Register("CRCP", Group = "Control", DisplayOrder = 6, Description = "The CRC remainder", BitWidth = 16)]
        public ushort CRCP { get => State.CrcRemainder; set => State.CrcRemainder = value; }

        /// <summary>Gets or sets the CRC data register.</summary>
        [Register("CRCQ", Group = "Control", DisplayOrder = 7, Description = "The CRC data register", BitWidth = 8)]
        public byte CRCQ { get => State.CrcData; set => State.CrcData = value; }

        /// <summary>Gets or sets display register 1.</summary>
        [Register("DSP1", Group = "Control", DisplayOrder = 8, Description = "Display register 1", BitWidth = 20)]
        public uint DSP1 { get => State.Display1; set => State.Display1 = value; }

        /// <summary>Gets or sets display register 2.</summary>
        [Register("DSP2", Group = "Control", DisplayOrder = 9, Description = "Display register 2", BitWidth = 20)]
        public uint DSP2 { get => State.Display2; set => State.Display2 = value; }

        /// <summary>The latches as text.</summary>
        /// <returns>For example <c>C- L5</c>.</returns>
        public override string GetFlagsAsString()
        {
            uint flags = FLAGS;
            return ((flags & 2) != 0 ? "C" : "-") + ((flags & 1) != 0 ? "Z" : "-") + " L" + (char)('0' + State.Level);
        }

        /// <summary>Set the latches of the active level from text: a C and a Z that are there are on.</summary>
        /// <param name="flagsString">For example <c>C- L5</c>; only C and Z are looked at.</param>
        public override void SetFlagsFromString(string flagsString)
        {
            FLAGS = (flagsString.Contains('C', System.StringComparison.OrdinalIgnoreCase) ? 2u : 0u)
                | (flagsString.Contains('Z', System.StringComparison.OrdinalIgnoreCase) ? 1u : 0u);
        }
    }
}
