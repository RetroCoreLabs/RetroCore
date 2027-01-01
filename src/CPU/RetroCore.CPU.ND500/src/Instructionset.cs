//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;



namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        private CpuND500 cpu;
        private Registers regs;
        private ISystemBus bus;

        public Dictionary<ushort, Instruction> InstructionDictionary = new Dictionary<ushort, Instruction>();

        public Instruction[] OpCodeArray = new Instruction[64 * 1024];

        public Instructionset(CpuND500 cpu, Registers regs, ISystemBus bus)
        {
            this.cpu = cpu;
            this.regs = regs;
            this.bus = bus;


            // Auto-generated from nd500_instructions.h
            // Total unique opcodes: 529
            // Unique instruction methods: 223
            InitializeInstructions();

        }



        internal InstructionBase? FindInstruction(ushort opCode)
        {
            // Aarray logic is faster than dictionary lookup
            Instruction? i = OpCodeArray[opCode];

            if (i is null)
            {
                // Handle illegal opcodes
                //throw new Exception("Illegal opcode encountered");
                Logger.Log($"Illegal opcode encountered: 0x{opCode:X4}", Logger.LogLevel.CPU);
            }
            return i;
        }

        void AddToDictionary(Instruction instr)
        {
            try
            {
                ushort opcode = (ushort)instr.OpCode;
                instr.DescribeOperands();
                if (!InstructionDictionary.ContainsKey(opcode))
                {
                    InstructionDictionary.Add(opcode, instr);
                }
                OpCodeArray[opcode] = instr;
            }
            catch (Exception ex)
            {
                throw;
            }
        }





        internal List<string> DumpOpCodes()
        {
            int totopcodes = 0;
            List<string> list = new List<string>();

            foreach (var instr in InstructionDictionary.Values)
            {

                string decoded = $"OpCode [0x{instr.OpCode:X4} {instr.OpCodeName.PadRight(10, ' ')}]  Function[{instr.FunctionName.PadRight(10, ' ')}] Count[{instr.OperandCount}] Variants[{instr.VariantNumber}] Prefixes[{instr.Prefixes.ToString().PadRight(10, ' ')}] ";

                list.Add(decoded);
                totopcodes++;
            }
            list.Add($"Total number of implemented opcodes {totopcodes}");

            return list;
        }



        #region Helper functions for memory access


        /// <summary>
        /// Read n bytes from virtual memory (used for fetching multi-byte operands)
        /// ND-500 is BIG-ENDIAN so we read MSB first
        /// </summary>
        /// <param name="virtualAddress"></param>
        /// <param name="numbytes"></param>
        /// <returns></returns>
        internal uint ReadMemory(uint virtualAddress, int numbytes)
        {
            if (bus == null) return 0;
            uint data = 0;

            // One request of the instruction, although it is read byte by byte here.
            cpu.NoteDataAddress(virtualAddress, false);
            bool checks = cpu.SuspendDataChecks();

            // use cpu.ReadVirtualMemory which is byte oriented and handles memory mapping and protection
            // ND-500 is big-endian: MSB first
            for (int i = 0; i < numbytes; i++)
            {
                uint b = cpu.ReadVirtualMemory(virtualAddress + (uint)i);
                data = (data << 8) | b;
            }

            cpu.ResumeDataChecks(checks);



            return data;
        }

        /// <summary>
        /// Read n bytes from PROGRAM space (used for reading opcodes/code, not data)
        /// ND-500 has separate program and data segments with different page tables.
        /// Uses PMON (Program MMU) instead of DMON (Data MMU).
        /// ND-500 is BIG-ENDIAN so we read MSB first.
        /// </summary>
        /// <param name="virtualAddress">Virtual address in program space</param>
        /// <param name="numbytes">Number of bytes to read (1-4)</param>
        /// <returns>Value read from program memory</returns>
        internal uint FetchMemory(uint virtualAddress, int numbytes)
        {
            if (bus == null) return 0;
            uint data = 0;

            // use cpu.FetchVirtualMemory which reads from PROGRAM space (PMON)
            // ND-500 is big-endian: MSB first
            for (int i = 0; i < numbytes; i++)
            {
                uint b = cpu.FetchVirtualMemory(virtualAddress + (uint)i);
                data = (data << 8) | b;
            }

            return data;
        }


        /// <summary>
        /// Help function to write n bytes to virtual memory (used for writing multi-byte operands)
        /// ND-500 is BIG-ENDIAN so we write MSB first
        /// </summary>
        /// <param name="virtualAddress"></param>
        /// <param name="data"></param>
        /// <param name="numbytes"></param>
        internal void WriteMemory(uint virtualAddress, uint data, int numbytes)
        {
            if (bus == null) return;

            // One request of the instruction, although it is written byte by byte here.
            cpu.NoteDataAddress(virtualAddress, true);
            bool checks = cpu.SuspendDataChecks();

            // use cpu.WriteVirtualMemory which is byte oriented and handles memory mapping and protection
            // ND-500 is big-endian: MSB first
            for (int i = numbytes - 1; i >= 0; i--)
            {
                byte b = (byte)((data >> (i * 8)) & 0xFF);
                cpu.WriteVirtualMemory(virtualAddress + (uint)(numbytes - 1 - i), b);
            }

            cpu.ResumeDataChecks(checks);
        }

        #endregion
    }

    /// <summary>
    /// JSON model for instructions.json metadata loading
    /// </summary>
    internal class InstructionMetadataJson
    {
        public string Generator { get; set; } = string.Empty;
        public string Architecture { get; set; } = string.Empty;
        public int TotalInstructions { get; set; }
        public List<InstructionJson> Instructions { get; set; } = new List<InstructionJson>();
    }

    internal class InstructionJson
    {
        public string Opcode { get; set; } = string.Empty;
        public string Mnemonic { get; set; } = string.Empty;
        public string DirectOperandMask { get; set; } = "0x00";
        public List<int> DirectOperandSizes { get; set; } = new List<int>();
        public bool HasVariableOperands { get; set; } = false;
    }
}
