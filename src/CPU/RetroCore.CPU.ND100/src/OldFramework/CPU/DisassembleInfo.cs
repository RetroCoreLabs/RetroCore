//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;

namespace RetroCore.CPU.ND100.OldFramework.CPU
{
    // This class stood in the CPU base class file of the old repository (CpuBase.cs). This
    // repository has no such class, so it lives here, unchanged, for the ND-100 CPU's
    // Disassemble(address) method, which fills one in.

    /// <summary>
    /// Class to keep one line of disassembled info.
    /// Reused across all CPU's and are filled with information during the specific implementation in each CPU.
    /// </summary>
    public class DisassembleInfo
    {

        //TODO: Evaluate if we should refactor to Add "Instruction" bject to constructor to avoid potential "null" reference

        public DisassembleInfo(uint address)
        {
            Address = address;
        }
        /// <summary>
        /// Address in memory
        /// </summary>
        public uint Address { get; set; } = 0;

        /// <summary>
        /// Number of bytes this opcode takes in memory
        /// </summary>
        public uint OpcodeLength { get; set; } = 1;

        /// <summary>
        /// Is there a breakpoint at this memory location
        /// </summary>
        public bool HasBreakpoint { get; set; } = false;

        /// <summary>
        /// The dissasembled text
        /// </summary>
        public string AssemblyText { get; set; } = new string(String.Empty);


        /// <summary>
        /// The name of the opcode
        /// </summary>
        public string OpcodeName { get; set; } = new string(String.Empty);

        /// <summary>
        /// If this address is matched with one (or more symbols) they will be stored here
        /// </summary>
        public string Symbols { get; set; } = new string(String.Empty);

        /// <summary>
        /// If disassembler is asked to fetch helper text from the opcode then its stored in this string
        /// </summary>
        public string HelperText { get; set; } = new string(String.Empty);

        /// <summary>
        /// Byte array of all the fetched bytes for the opcode
        /// </summary>
        public byte[]? opcode { get; set; } = null;

        public override string ToString()
        {
            string bp = HasBreakpoint ? " * " : "";
            string hex = "";

            if (opcode != null)
            {
                for (ushort i = 0; i < opcode.Length; i++)
                {
                    byte b = opcode[i];
                    hex += $"{b:X2} ";
                }
            }


            string preFix = $"{bp}".PadRight(4) + Numeric.Num2Str(Address, len: 8).PadRight(10);
            //string decoded = $"{preFix} {hex} {AssemblyText} {opCodeParams}";
            string decoded = $"{preFix} {hex} {AssemblyText}";

            return decoded;

        }
    }
}
