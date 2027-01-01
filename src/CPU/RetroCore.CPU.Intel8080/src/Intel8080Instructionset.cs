//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intel8080
{

    /// <summary>
    /// CPU Instructions initialisation and helper functions.
    ///
    /// References:
    /// - https://en.wikipedia.org/wiki/Intel_8080
    /// - 8080 OpCodes: https://pastraiser.com/cpu/i8080/i8080_opcodes.html
    /// - 8085 OpCodes: https://pastraiser.com/cpu/i8085/i8085_opcodes.html
    /// </summary>
    public partial class Intel8080Instructionset : IInstructionset
    {
        // Strongly-typed fields (no CpuContext, no generics, no runtime casts — §6.12).
        private readonly Cpu8080 _cpu;
        private readonly Intel8080Registers _regs;

        // The bus the instructions read and write data on: the machine's, or while a debugger watches one in front of
        // it that reports each access. The bytes of an instruction are read by the CPU's fetch, on its own Bus.
        private ISystemBus _bus;
        private readonly Cpu8080.CpuType _cpuType;

        // The 8085 has two flags more than the 8080, V and UI, and skips the second address byte of a
        // jump or call it does not take.
        private readonly bool _is8085;

        /// <summary>
        /// The bus for data. See <see cref="Cpu8080.WatchLogicalAccesses"/>.
        /// </summary>
        internal ISystemBus DataBus
        {
            get => _bus;
            set => _bus = value;
        }

        /// <summary>
        /// Flat 256-entry opcode dispatch table — one slot per byte opcode, populated
        /// once in the constructor. Hot-path lookup is a direct indexed array access
        /// (single <c>mov</c> + bounds-check elision on the JIT when the index is a
        /// <c>byte</c>) — no hash, no equality check, no enumerator allocation. Slots
        /// for undefined opcodes stay <c>null</c>; the fetch path treats null as
        /// illegal-instruction.
        /// </summary>
        public readonly Intel8080Instruction?[] OpcodeTable = new Intel8080Instruction?[256];

        private int _instructionCount;

        /// <summary>Number of registered (non-null) entries in <see cref="OpcodeTable"/> — used by diagnostics.</summary>
        public int InstructionCount => _instructionCount;

        /// <summary>
        /// Build the instruction set for <paramref name="cpu"/>. Every instruction
        /// handler takes references it needs via strongly-typed ctor parameters, so
        /// the dispatch table is fully populated by the time this constructor
        /// returns — no lazy init, no context object.
        /// </summary>
        /// <param name="cpu">CPU this instruction set is bound to.</param>
        /// <param name="regs">8080 register file.</param>
        /// <param name="bus">System bus the handlers read/write memory and IO through.</param>
        /// <param name="cpuType">Silicon variant (8080 / 8085 / 80C85B) — gates variant-specific handlers.</param>
        public Intel8080Instructionset(Cpu8080 cpu, Intel8080Registers regs, ISystemBus bus, Cpu8080.CpuType cpuType)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = regs ?? throw new ArgumentNullException(nameof(regs));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _cpuType = cpuType;
            _is8085 = cpuType != Cpu8080.CpuType.Cpu8080;

            initializeInstructions();
        }

        /// <summary>
        /// Look up the handler for <paramref name="opcode"/>. Returns null for
        /// opcodes outside the implemented range — the CPU's fetch path treats
        /// that as an illegal-instruction trap. Direct indexed access into
        /// <see cref="OpcodeTable"/>, one <c>mov</c> on the JIT output.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public InstructionBase? LookupInstruction(byte opcode)
        {
            return OpcodeTable[opcode];
        }

        /// <summary>Fast-path lookup returning the typed instruction directly (skips the <see cref="InstructionBase"/> upcast used by <see cref="IInstructionset.LookupInstruction"/>).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Intel8080Instruction? Lookup(byte opcode)
        {
            return OpcodeTable[opcode];
        }

        /// <summary>Dump every registered opcode as a human-readable string — used by the disassembler's "list all" command and by tests.</summary>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> list = new List<string>();

            int totopcodes = 0;
            for (int i = 0; i < OpcodeTable.Length; i++)
            {
                Intel8080Instruction? instr = OpcodeTable[i];
                if (instr == null) continue;
                string decoded = $"OpCode: {instr.OpCode:X2} {instr.OpCodeName.PadRight(5, ' ')} ";
                list.Add(decoded);
                totopcodes++;
            }

            list.Add($"Total number of implemented opcodes {totopcodes}");

            return list;
        }

        private void AddToDictionary(Intel8080Instruction instr)
        {
            byte idx = (byte)instr.OpCode;
            if (OpcodeTable[idx] != null)
            {
                throw new InvalidOperationException($"Opcode 0x{idx:X2} already registered.");
            }
            OpcodeTable[idx] = instr;
            _instructionCount++;
        }


        /// <summary>
        /// Registers the ten opcodes that have no line in Intel's manuals. The name stands in brackets
        /// to show that.
        /// </summary>
        /// <remarks>
        /// They are other instructions, of another length, on each processor:
        ///  - 8085: Newbridge Microsystems, CA80C85B data sheet, 1989, table 9 on page 9-15, and Tundra, 8000 Series Components Manual, 1996, table 2-10 on page 2-16. Tundra draws LHLX with a data byte, Newbridge without; it is taken without, because the text uses none.
        ///  - 8080: no document is known. They act as NOP, JMP, CALL and RET.
        /// </remarks>
        private void AddUnlistedInstructions()
        {
            if (_cpuType == Cpu8080.CpuType.Cpu8080)
            {
                AddToDictionary(new Intel8080Instruction(0x08, "[NOP]", NOP, true));
                AddToDictionary(new Intel8080Instruction(0x10, "[NOP]", NOP, true));
                AddToDictionary(new Intel8080Instruction(0x18, "[NOP]", NOP, true));
                AddToDictionary(new Intel8080Instruction(0x28, "[NOP]", NOP, true));
                AddToDictionary(new Intel8080Instruction(0x38, "[NOP]", NOP, true));
                AddToDictionary(new Intel8080Instruction(0xCB, "[JMP] a", JMP, true));
                AddToDictionary(new Intel8080Instruction(0xD9, "[RET]", RET, true));
                AddToDictionary(new Intel8080Instruction(0xDD, "[CALL] a", CALL, true));
                AddToDictionary(new Intel8080Instruction(0xED, "[CALL] a", CALL, true));
                AddToDictionary(new Intel8080Instruction(0xFD, "[CALL] a", CALL, true));
                return;
            }

            AddToDictionary(new Intel8080Instruction(0x08, "[DSUB]", DSUB, true));
            AddToDictionary(new Intel8080Instruction(0x10, "[ARHL]", ARHL, true));
            AddToDictionary(new Intel8080Instruction(0x18, "[RDEL]", RDEL, true));
            AddToDictionary(new Intel8080Instruction(0x28, "[LDHI] b", LDHI, true));
            AddToDictionary(new Intel8080Instruction(0x38, "[LDSI] b", LDSI, true));
            AddToDictionary(new Intel8080Instruction(0xCB, "[RSTV]", RSTV, true));
            AddToDictionary(new Intel8080Instruction(0xD9, "[SHLX]", SHLX, true));
            AddToDictionary(new Intel8080Instruction(0xDD, "[JNUI] a", JNUI, true));
            AddToDictionary(new Intel8080Instruction(0xED, "[LHLX]", LHLX, true));
            AddToDictionary(new Intel8080Instruction(0xFD, "[JUI] a", JUI, true));
        }

        /// <summary>
        /// Main routine to initialize all known instructions for the 8080.
        /// Reference: http://sparksandflames.com/files/x86InstructionChart.html
        /// </summary>
        internal void initializeInstructions()
        {

            // Note, if last char in opcodename is one of the below lower case:
            // b = byte data
            // d = 16b data
            // a = 16b address

            AddUnlistedInstructions();

            // ## OpCodes 00-0F
            AddToDictionary(new Intel8080Instruction(0x00, "NOP", NOP));
            AddToDictionary(new Intel8080Instruction(0x01, "LXI B,d", LXI_B));
            AddToDictionary(new Intel8080Instruction(0x02, "STAX B", STAX_B));
            AddToDictionary(new Intel8080Instruction(0x03, "INX B", INX_B));
            AddToDictionary(new Intel8080Instruction(0x04, "INR B", INR_B));
            AddToDictionary(new Intel8080Instruction(0x05, "DCR B", DCR_B));
            AddToDictionary(new Intel8080Instruction(0x06, "MVI B,b", MVI_B));
            AddToDictionary(new Intel8080Instruction(0x07, "RLC", RLC));
            AddToDictionary(new Intel8080Instruction(0x09, "DAD B", DAD_B));
            AddToDictionary(new Intel8080Instruction(0x0A, "LDAX B", LDAX_B));
            AddToDictionary(new Intel8080Instruction(0x0B, "DCX B", DCX_B));
            AddToDictionary(new Intel8080Instruction(0x0C, "INR C", INR_C));
            AddToDictionary(new Intel8080Instruction(0x0D, "DCR C", DCR_C));
            AddToDictionary(new Intel8080Instruction(0x0E, "MVI C,b", MVI_C));
            AddToDictionary(new Intel8080Instruction(0x0F, "RRC", RRC));

            // ## OpCodes 10-1F
            AddToDictionary(new Intel8080Instruction(0x11, "LXI D,d", LXI_D));
            AddToDictionary(new Intel8080Instruction(0x12, "STAX D", STAX_D));
            AddToDictionary(new Intel8080Instruction(0x13, "INX D", INX_D));
            AddToDictionary(new Intel8080Instruction(0x14, "INR D", INR_D));
            AddToDictionary(new Intel8080Instruction(0x15, "DCR D", DCR_D));
            AddToDictionary(new Intel8080Instruction(0x16, "MVI D,b", MVI_D));
            AddToDictionary(new Intel8080Instruction(0x17, "RAL", RAL));
            AddToDictionary(new Intel8080Instruction(0x19, "DAD D", DAD_D));
            AddToDictionary(new Intel8080Instruction(0x1A, "LDAX D", LDAX_D));
            AddToDictionary(new Intel8080Instruction(0x1B, "DCX D", DCX_D));
            AddToDictionary(new Intel8080Instruction(0x1C, "INR E", INR_E));
            AddToDictionary(new Intel8080Instruction(0x1D, "DCR E", DCR_E));
            AddToDictionary(new Intel8080Instruction(0x1E, "MVI E,b", MVI_E));
            AddToDictionary(new Intel8080Instruction(0x1F, "RAR", RAR));

            // ## OpCodes 20-2F
            AddToDictionary(new Intel8080Instruction(0x20, "RIM", RIM, true)); // 80C85B specific
            AddToDictionary(new Intel8080Instruction(0x21, "LXI H,d", LXI_H));
            AddToDictionary(new Intel8080Instruction(0x22, "SHLD a", SHLD));
            AddToDictionary(new Intel8080Instruction(0x23, "INX H", INX_H));
            AddToDictionary(new Intel8080Instruction(0x24, "INR H", INR_H));
            AddToDictionary(new Intel8080Instruction(0x25, "DCR H", DCR_H));
            AddToDictionary(new Intel8080Instruction(0x26, "MVI H,b", MVI_H));
            AddToDictionary(new Intel8080Instruction(0x27, "DAA", DAA));
            AddToDictionary(new Intel8080Instruction(0x29, "DAD H", DAD_H));
            AddToDictionary(new Intel8080Instruction(0x2A, "LHLD a", LHLD));
            AddToDictionary(new Intel8080Instruction(0x2B, "DCX H", DCX_H));
            AddToDictionary(new Intel8080Instruction(0x2C, "INR L", INR_L));
            AddToDictionary(new Intel8080Instruction(0x2D, "DCR L", DCR_L));
            AddToDictionary(new Intel8080Instruction(0x2E, "MVI L,b", MVI_L));
            AddToDictionary(new Intel8080Instruction(0x2F, "CMA", CMA));

            // ## OpCodes 30-3F
            AddToDictionary(new Intel8080Instruction(0x30, "SIM", SIM, true)); // 80C85B specific
            AddToDictionary(new Intel8080Instruction(0x31, "LXI SP,d", LXI_SP));
            AddToDictionary(new Intel8080Instruction(0x32, "STA a", STA));
            AddToDictionary(new Intel8080Instruction(0x33, "INX SP", INX_SP));
            AddToDictionary(new Intel8080Instruction(0x34, "INR M", INR_M));
            AddToDictionary(new Intel8080Instruction(0x35, "DCR M", DCR_M));
            AddToDictionary(new Intel8080Instruction(0x36, "MVI M,b", MVI_M));
            AddToDictionary(new Intel8080Instruction(0x37, "STC", STC));
            AddToDictionary(new Intel8080Instruction(0x39, "DAD SP", DAD_SP));
            AddToDictionary(new Intel8080Instruction(0x3A, "LDA a", LDA));
            AddToDictionary(new Intel8080Instruction(0x3B, "DCX SP", DCX_SP));
            AddToDictionary(new Intel8080Instruction(0x3C, "INR A", INR_A));
            AddToDictionary(new Intel8080Instruction(0x3D, "DCR A", DCR_A));
            AddToDictionary(new Intel8080Instruction(0x3E, "MVI A,b", MVI_A));
            AddToDictionary(new Intel8080Instruction(0x3F, "CMC", CMC));

            // ## OpCodes 40-4F
            AddToDictionary(new Intel8080Instruction(0x40, "MOV B,B", MOV_B_B));
            AddToDictionary(new Intel8080Instruction(0x41, "MOV B,C", MOV_B_C));
            AddToDictionary(new Intel8080Instruction(0x42, "MOV B,D", MOV_B_D));
            AddToDictionary(new Intel8080Instruction(0x43, "MOV B,E", MOV_B_E));
            AddToDictionary(new Intel8080Instruction(0x44, "MOV B,H", MOV_B_H));
            AddToDictionary(new Intel8080Instruction(0x45, "MOV B,L", MOV_B_L));
            AddToDictionary(new Intel8080Instruction(0x46, "MOV B,M", MOV_B_M));
            AddToDictionary(new Intel8080Instruction(0x47, "MOV B,A", MOV_B_A));
            AddToDictionary(new Intel8080Instruction(0x48, "MOV C,B", MOV_C_B));
            AddToDictionary(new Intel8080Instruction(0x49, "MOV C,C", MOV_C_C));
            AddToDictionary(new Intel8080Instruction(0x4A, "MOV C,D", MOV_C_D));
            AddToDictionary(new Intel8080Instruction(0x4B, "MOV C,E", MOV_C_E));
            AddToDictionary(new Intel8080Instruction(0x4C, "MOV C,H", MOV_C_H));
            AddToDictionary(new Intel8080Instruction(0x4D, "MOV C,L", MOV_C_L));
            AddToDictionary(new Intel8080Instruction(0x4E, "MOV C,M", MOV_C_M));
            AddToDictionary(new Intel8080Instruction(0x4F, "MOV C,A", MOV_C_A));

            // ## OpCodes 50-5F
            AddToDictionary(new Intel8080Instruction(0x50, "MOV D,B", MOV_D_B));
            AddToDictionary(new Intel8080Instruction(0x51, "MOV D,C", MOV_D_C));
            AddToDictionary(new Intel8080Instruction(0x52, "MOV D,D", MOV_D_D));
            AddToDictionary(new Intel8080Instruction(0x53, "MOV D,E", MOV_D_E));
            AddToDictionary(new Intel8080Instruction(0x54, "MOV D,H", MOV_D_H));
            AddToDictionary(new Intel8080Instruction(0x55, "MOV D,L", MOV_D_L));
            AddToDictionary(new Intel8080Instruction(0x56, "MOV D,M", MOV_D_M));
            AddToDictionary(new Intel8080Instruction(0x57, "MOV D,A", MOV_D_A));
            AddToDictionary(new Intel8080Instruction(0x58, "MOV E,B", MOV_E_B));
            AddToDictionary(new Intel8080Instruction(0x59, "MOV E,C", MOV_E_C));
            AddToDictionary(new Intel8080Instruction(0x5A, "MOV E,D", MOV_E_D));
            AddToDictionary(new Intel8080Instruction(0x5B, "MOV E,E", MOV_E_E));
            AddToDictionary(new Intel8080Instruction(0x5C, "MOV E,H", MOV_E_H));
            AddToDictionary(new Intel8080Instruction(0x5D, "MOV E,L", MOV_E_L));
            AddToDictionary(new Intel8080Instruction(0x5E, "MOV E,M", MOV_E_M));
            AddToDictionary(new Intel8080Instruction(0x5F, "MOV E,A", MOV_E_A));

            // ## OpCodes 60-6F
            AddToDictionary(new Intel8080Instruction(0x60, "MOV H,B", MOV_H_B));
            AddToDictionary(new Intel8080Instruction(0x61, "MOV H,C", MOV_H_C));
            AddToDictionary(new Intel8080Instruction(0x62, "MOV H,D", MOV_H_D));
            AddToDictionary(new Intel8080Instruction(0x63, "MOV H,E", MOV_H_E));
            AddToDictionary(new Intel8080Instruction(0x64, "MOV H,H", MOV_H_H));
            AddToDictionary(new Intel8080Instruction(0x65, "MOV H,L", MOV_H_L));
            AddToDictionary(new Intel8080Instruction(0x66, "MOV H,M", MOV_H_M));
            AddToDictionary(new Intel8080Instruction(0x67, "MOV H,A", MOV_H_A));
            AddToDictionary(new Intel8080Instruction(0x68, "MOV L,B", MOV_L_B));
            AddToDictionary(new Intel8080Instruction(0x69, "MOV L,C", MOV_L_C));
            AddToDictionary(new Intel8080Instruction(0x6A, "MOV L,D", MOV_L_D));
            AddToDictionary(new Intel8080Instruction(0x6B, "MOV L,E", MOV_L_E));
            AddToDictionary(new Intel8080Instruction(0x6C, "MOV L,H", MOV_L_H));
            AddToDictionary(new Intel8080Instruction(0x6D, "MOV L,L", MOV_L_L));
            AddToDictionary(new Intel8080Instruction(0x6E, "MOV L,M", MOV_L_M));
            AddToDictionary(new Intel8080Instruction(0x6F, "MOV L,A", MOV_L_A));

            // ## OpCodes 70-7F
            AddToDictionary(new Intel8080Instruction(0x70, "MOV M,B", MOV_M_B));
            AddToDictionary(new Intel8080Instruction(0x71, "MOV M,C", MOV_M_C));
            AddToDictionary(new Intel8080Instruction(0x72, "MOV M,D", MOV_M_D));
            AddToDictionary(new Intel8080Instruction(0x73, "MOV M,E", MOV_M_E));
            AddToDictionary(new Intel8080Instruction(0x74, "MOV M,H", MOV_M_H));
            AddToDictionary(new Intel8080Instruction(0x75, "MOV M,L", MOV_M_L));
            AddToDictionary(new Intel8080Instruction(0x76, "HLT", HLT));
            AddToDictionary(new Intel8080Instruction(0x77, "MOV M,A", MOV_M_A));
            AddToDictionary(new Intel8080Instruction(0x78, "MOV A,B", MOV_A_B));
            AddToDictionary(new Intel8080Instruction(0x79, "MOV A,C", MOV_A_C));
            AddToDictionary(new Intel8080Instruction(0x7A, "MOV A,D", MOV_A_D));
            AddToDictionary(new Intel8080Instruction(0x7B, "MOV A,E", MOV_A_E));
            AddToDictionary(new Intel8080Instruction(0x7C, "MOV A,H", MOV_A_H));
            AddToDictionary(new Intel8080Instruction(0x7D, "MOV A,L", MOV_A_L));
            AddToDictionary(new Intel8080Instruction(0x7E, "MOV A,M", MOV_A_M));
            AddToDictionary(new Intel8080Instruction(0x7F, "MOV A,A", MOV_A_A));

            // ## OpCodes 80-8F
            AddToDictionary(new Intel8080Instruction(0x80, "ADD B", ADD_B));
            AddToDictionary(new Intel8080Instruction(0x81, "ADD C", ADD_C));
            AddToDictionary(new Intel8080Instruction(0x82, "ADD D", ADD_D));
            AddToDictionary(new Intel8080Instruction(0x83, "ADD E", ADD_E));
            AddToDictionary(new Intel8080Instruction(0x84, "ADD H", ADD_H));
            AddToDictionary(new Intel8080Instruction(0x85, "ADD L", ADD_L));
            AddToDictionary(new Intel8080Instruction(0x86, "ADD M", ADD_M));
            AddToDictionary(new Intel8080Instruction(0x87, "ADD A", ADD_A));
            AddToDictionary(new Intel8080Instruction(0x88, "ADC B", ADC_B));
            AddToDictionary(new Intel8080Instruction(0x89, "ADC C", ADC_C));
            AddToDictionary(new Intel8080Instruction(0x8A, "ADC D", ADC_D));
            AddToDictionary(new Intel8080Instruction(0x8B, "ADC E", ADC_E));
            AddToDictionary(new Intel8080Instruction(0x8C, "ADC H", ADC_H));
            AddToDictionary(new Intel8080Instruction(0x8D, "ADC L", ADC_L));
            AddToDictionary(new Intel8080Instruction(0x8E, "ADC M", ADC_M));
            AddToDictionary(new Intel8080Instruction(0x8F, "ADC A", ADC_A));

            // ## OpCodes 90-9F
            AddToDictionary(new Intel8080Instruction(0x90, "SUB B", SUB_B));
            AddToDictionary(new Intel8080Instruction(0x91, "SUB C", SUB_C));
            AddToDictionary(new Intel8080Instruction(0x92, "SUB D", SUB_D));
            AddToDictionary(new Intel8080Instruction(0x93, "SUB E", SUB_E));
            AddToDictionary(new Intel8080Instruction(0x94, "SUB H", SUB_H));
            AddToDictionary(new Intel8080Instruction(0x95, "SUB L", SUB_L));
            AddToDictionary(new Intel8080Instruction(0x96, "SUB M", SUB_M));
            AddToDictionary(new Intel8080Instruction(0x97, "SUB A", SUB_A));
            AddToDictionary(new Intel8080Instruction(0x98, "SBB B", SBB_B));
            AddToDictionary(new Intel8080Instruction(0x99, "SBB C", SBB_C));
            AddToDictionary(new Intel8080Instruction(0x9A, "SBB D", SBB_D));
            AddToDictionary(new Intel8080Instruction(0x9B, "SBB E", SBB_E));
            AddToDictionary(new Intel8080Instruction(0x9C, "SBB H", SBB_H));
            AddToDictionary(new Intel8080Instruction(0x9D, "SBB L", SBB_L));
            AddToDictionary(new Intel8080Instruction(0x9E, "SBB M", SBB_M));
            AddToDictionary(new Intel8080Instruction(0x9F, "SBB A", SBB_A));

            // ## OpCodes A0-AF
            AddToDictionary(new Intel8080Instruction(0xA0, "ANA B", ANA_B));
            AddToDictionary(new Intel8080Instruction(0xA1, "ANA C", ANA_C));
            AddToDictionary(new Intel8080Instruction(0xA2, "ANA D", ANA_D));
            AddToDictionary(new Intel8080Instruction(0xA3, "ANA E", ANA_E));
            AddToDictionary(new Intel8080Instruction(0xA4, "ANA H", ANA_H));
            AddToDictionary(new Intel8080Instruction(0xA5, "ANA L", ANA_L));
            AddToDictionary(new Intel8080Instruction(0xA6, "ANA M", ANA_M));
            AddToDictionary(new Intel8080Instruction(0xA7, "ANA A", ANA_A));
            AddToDictionary(new Intel8080Instruction(0xA8, "XRA B", XRA_B));
            AddToDictionary(new Intel8080Instruction(0xA9, "XRA C", XRA_C));
            AddToDictionary(new Intel8080Instruction(0xAA, "XRA D", XRA_D));
            AddToDictionary(new Intel8080Instruction(0xAB, "XRA E", XRA_E));
            AddToDictionary(new Intel8080Instruction(0xAC, "XRA H", XRA_H));
            AddToDictionary(new Intel8080Instruction(0xAD, "XRA L", XRA_L));
            AddToDictionary(new Intel8080Instruction(0xAE, "XRA M", XRA_M));
            AddToDictionary(new Intel8080Instruction(0xAF, "XRA A", XRA_A));

            // ## OpCodes B0-BF
            AddToDictionary(new Intel8080Instruction(0xB0, "ORA B", ORA_B));
            AddToDictionary(new Intel8080Instruction(0xB1, "ORA C", ORA_C));
            AddToDictionary(new Intel8080Instruction(0xB2, "ORA D", ORA_D));
            AddToDictionary(new Intel8080Instruction(0xB3, "ORA E", ORA_E));
            AddToDictionary(new Intel8080Instruction(0xB4, "ORA H", ORA_H));
            AddToDictionary(new Intel8080Instruction(0xB5, "ORA L", ORA_L));
            AddToDictionary(new Intel8080Instruction(0xB6, "ORA M", ORA_M));
            AddToDictionary(new Intel8080Instruction(0xB7, "ORA A", ORA_A));
            AddToDictionary(new Intel8080Instruction(0xB8, "CMP B", CMP_B));
            AddToDictionary(new Intel8080Instruction(0xB9, "CMP C", CMP_C));
            AddToDictionary(new Intel8080Instruction(0xBA, "CMP D", CMP_D));
            AddToDictionary(new Intel8080Instruction(0xBB, "CMP E", CMP_E));
            AddToDictionary(new Intel8080Instruction(0xBC, "CMP H", CMP_H));
            AddToDictionary(new Intel8080Instruction(0xBD, "CMP L", CMP_L));
            AddToDictionary(new Intel8080Instruction(0xBE, "CMP M", CMP_M));
            AddToDictionary(new Intel8080Instruction(0xBF, "CMP A", CMP_A));

            // ## OpCodes C0-CF
            AddToDictionary(new Intel8080Instruction(0xC0, "RNZ  ", RNZ));
            AddToDictionary(new Intel8080Instruction(0xC1, "POP B", POP_B));
            AddToDictionary(new Intel8080Instruction(0xC2, "JNZ a", JNZ));
            AddToDictionary(new Intel8080Instruction(0xC3, "JMP a", JMP));
            AddToDictionary(new Intel8080Instruction(0xC4, "CNZ a", CNZ));
            AddToDictionary(new Intel8080Instruction(0xC5, "PUSH B", PUSH_B));
            AddToDictionary(new Intel8080Instruction(0xC6, "ADI b", ADI));
            AddToDictionary(new Intel8080Instruction(0xC7, "RST 0", RST_0));
            AddToDictionary(new Intel8080Instruction(0xC8, "RZ", RZ));
            AddToDictionary(new Intel8080Instruction(0xC9, "RET", RET));
            AddToDictionary(new Intel8080Instruction(0xCA, "JZ a", JZ));
            AddToDictionary(new Intel8080Instruction(0xCC, "CZ a", CZ));
            AddToDictionary(new Intel8080Instruction(0xCD, "CALL a", CALL));
            AddToDictionary(new Intel8080Instruction(0xCE, "ACI b", ACI));
            AddToDictionary(new Intel8080Instruction(0xCF, "RST 1", RST_1));

            // ## OpCodes D0-DF
            AddToDictionary(new Intel8080Instruction(0xD0, "RNC", RNC));
            AddToDictionary(new Intel8080Instruction(0xD1, "POP D", POP_D));
            AddToDictionary(new Intel8080Instruction(0xD2, "JNC a", JNC));
            AddToDictionary(new Intel8080Instruction(0xD3, "OUT b", OUT));
            AddToDictionary(new Intel8080Instruction(0xD4, "CNC a", CNC));
            AddToDictionary(new Intel8080Instruction(0xD5, "PUSH D", PUSH_D));
            AddToDictionary(new Intel8080Instruction(0xD6, "SUI b", SUI));
            AddToDictionary(new Intel8080Instruction(0xD7, "RST 2", RST_2));
            AddToDictionary(new Intel8080Instruction(0xD8, "RC", RC));
            AddToDictionary(new Intel8080Instruction(0xDA, "JC a", JC));
            AddToDictionary(new Intel8080Instruction(0xDB, "IN b", IN));
            AddToDictionary(new Intel8080Instruction(0xDC, "CC a", CC));
            AddToDictionary(new Intel8080Instruction(0xDE, "SBI b", SBI));
            AddToDictionary(new Intel8080Instruction(0xDF, "RST 3", RST_3));

            // ## OpCodes E0-EF
            AddToDictionary(new Intel8080Instruction(0xE0, "RPO", RPO));
            AddToDictionary(new Intel8080Instruction(0xE1, "POP H", POP_H));
            AddToDictionary(new Intel8080Instruction(0xE2, "JPO a", JPO));
            AddToDictionary(new Intel8080Instruction(0xE3, "XTHL", XTHL));
            AddToDictionary(new Intel8080Instruction(0xE4, "CPO a", CPO));
            AddToDictionary(new Intel8080Instruction(0xE5, "PUSH H", PUSH_H));
            AddToDictionary(new Intel8080Instruction(0xE6, "ANI b", ANI));
            AddToDictionary(new Intel8080Instruction(0xE7, "RST 4", RST_4));
            AddToDictionary(new Intel8080Instruction(0xE8, "RPE", RPE));
            AddToDictionary(new Intel8080Instruction(0xE9, "PCHL", PCHL));
            AddToDictionary(new Intel8080Instruction(0xEA, "JPE a", JPE));
            AddToDictionary(new Intel8080Instruction(0xEB, "XCHG", XCHG));
            AddToDictionary(new Intel8080Instruction(0xEC, "CPE a", CPE));
            AddToDictionary(new Intel8080Instruction(0xEE, "XRI b", XRI));
            AddToDictionary(new Intel8080Instruction(0xEF, "RST 5", RST_5));

            // ## OpCodes F0-FF
            AddToDictionary(new Intel8080Instruction(0xF0, "RP", RP));
            AddToDictionary(new Intel8080Instruction(0xF1, "POP PSW", POP_PSW));
            AddToDictionary(new Intel8080Instruction(0xF2, "JP a", JP));
            AddToDictionary(new Intel8080Instruction(0xF3, "DI", DI));
            AddToDictionary(new Intel8080Instruction(0xF4, "CP a", CP));
            AddToDictionary(new Intel8080Instruction(0xF5, "PUSH PSW", PUSH_PSW)); // Also known as "PUSH AF"
            AddToDictionary(new Intel8080Instruction(0xF6, "ORI b", ORI));
            AddToDictionary(new Intel8080Instruction(0xF7, "RST 6", RST_6));
            AddToDictionary(new Intel8080Instruction(0xF8, "RM", RM));
            AddToDictionary(new Intel8080Instruction(0xF9, "SPHL", SPHL));
            AddToDictionary(new Intel8080Instruction(0xFA, "JM a", JM));
            AddToDictionary(new Intel8080Instruction(0xFB, "EI", EI));
            AddToDictionary(new Intel8080Instruction(0xFC, "CM a", CM));
            AddToDictionary(new Intel8080Instruction(0xFE, "CPI b", CPI));
            AddToDictionary(new Intel8080Instruction(0xFF, "RST 7", RST_7));

        }

        #region helper functions

        /// <summary>
        /// Set flag Zero, Sign, and Parity from <paramref name="val"/>.
        /// </summary>
        internal void SetZSP(int val)
        {
            _regs.ZF = ((val & 0xFF) == 0); // Zero
            _regs.SF = ((val & 0x80) == 0x80); // Bit 7, 0x80 => negative, set sign flag
            _regs.PF = CalcParity((byte)val, 8);
        }


        /// <summary>
        /// Set flag Zero, Sign, Parity, and Carry based on a WORD value.
        /// </summary>
        internal void SetZSP16(int val)
        {
            _regs.ZF = ((val & 0xFFFF) == 0); // Zero
            _regs.SF = (val >> 15) != 0; // Bit 15, 0x8000 => negative, set sign flag
            _regs.PF = CalcParity((byte)val, 16);
            _regs.CF = val > 0xFFFF;
        }

        /// <summary>
        /// Return true if we have Even parity.
        /// </summary>
        private static bool CalcParity(byte val, byte size)
        {
            if (size == 8)
            {
                return s_parity[val] == 1;
            }

            byte bitCount = 0;
            for (int i = 0; i < size; i++)
            {
                if ((val & (1 << i)) != 0)
                    bitCount++;
            }

            return (bitCount & 1) == 0;
        }


        /// <summary>
        /// Precomputed parity lookup — 1 means even parity for the byte at that index.
        /// Matches the 8080's hardware parity flag definition.
        /// </summary>
        public static readonly byte[] s_parity = new byte[]
        {
            1, 0, 0, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0,
            0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1,
            0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1,
            1, 0, 0, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0,
            0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1,
            1, 0, 0, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0,
            1, 0, 0, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0,
            0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 0, 1, 1, 0, 1, 0, 0, 1
        };

        #endregion
    }
}
