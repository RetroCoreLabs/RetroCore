//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.CPU.ND100
{

    public class FetchedInstruction : FetchedInstructionBase
    {
        public AdressingMode Adressingmode;

        // Calculated effective address for memory operations		
        public PageTable pageTable;

        // Memory Reference Instructions
        public bool mriX;
        public bool mriI;
        public bool mriB;
        public sbyte mriDisplacement { get; set; }

        // FloatingPointConversion Instructions
        public sbyte riScaling;

        // Shift Instructions
        public ShiftType siType;
        public bool siIsNegative;
        public byte siRegister;
        public byte siNumber;


        // Register Operation Instructions
        public byte roRAD;
        public byte roC;
        public byte roI;
        public byte roCM1;
        public byte roCLD;
        public ROPRegister roSrc { get; set; }
        public ROPRegister roDst { get; set; }

        // Skip instructions
        public SkipCondition skpCondition;

        // Bit Operation Instruction
        public byte bopBN; /// The specified bit to be manipulated is specified by the &lt;bn&gt; field 
		public BOPStatusRegister bopStatusRegister; // Used when roDst == INVALID

        // Register Block and Inter-Level Register instructions
        public byte rLevel;

        //  Input Output Control Instruction
        internal ushort IOAddress;

        // Accumulator Transfer Instruction
        internal byte atiRegister;


        /// <summary>
        /// Cast base Instrcution refetence to local CPU instruction reference
        /// (Helper property)
        /// </summary>
        public Instruction? Instruction { get { return base.instruction as Instruction; } }


        public FetchedInstruction(uint address)
        {
            // Set default value for this object
            StartAddress = address;
            pageTable = PageTable.StandardPageTable;
            Adressingmode = AdressingMode.Undefined;
        }


    }
}
