//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.Lib;
using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// One ND-100 processor with memory, for the tests of single instructions: runs one instruction, repairs a page
    /// fault, and lists the memory accesses in order.
    /// </summary>
    internal sealed class ND100InstructionRig
    {
        /// <summary>
        /// Address of the instruction. It is never one of the operands.
        /// </summary>
        public const ushort Code = 0x0400; // 2000 octal, page 1

        // Write, read and fetch permitted, ring 3
        private const ushort PagePresent = 0xE600;
        private const ushort PageAbsent = 0x0600;

        private readonly ND100Memory _memory;

        /// <summary>
        /// The processor.
        /// </summary>
        public CpuND100 Cpu { get; }

        /// <summary>
        /// All registers.
        /// </summary>
        public Registers Registers { get; }

        /// <summary>
        /// The accesses of the last instruction: "r" or "w" and the physical address in octal.
        /// </summary>
        public List<string> Accesses { get; } = new List<string>();

        public ND100InstructionRig(CpuND100.CpuType type)
        {
            _memory = new ND100Memory(1024 * 1024, type, MachineEnvironment.Test);
            Cpu = new CpuND100(_memory.Bus, type, CpuND100.MMSType.MMS1) { PhysicalMemory = _memory };
            Registers = (Registers)Cpu.CpuRegisters;
            _memory.Bus.MemoryAccessed += (address, space, value, isWrite, deviceName, accessType) =>
            {
                // A word is two byte accesses on this bus; the even one stands for the word
                if ((address & 1) == 0) Accesses.Add((isWrite ? "w" : "r") + Convert.ToString(address >> 1, 8));
            };
        }

        /// <summary>
        /// The registers of the running level.
        /// </summary>
        public GeneralRegisters R => Registers.currentRegisters;

        /// <summary>
        /// Reads a word of physical memory.
        /// </summary>
        public ushort this[int address]
        {
            get => _memory.Bus.ReadMemory16((uint)address << 1);
            set => _memory.Bus.WriteMemory16((uint)address << 1, value);
        }

        /// <summary>
        /// Turns paging on. The standard page table maps every page to itself, the alternative one to the page 64 higher.
        /// </summary>
        public void TurnPagingOn()
        {
            Registers.PONI = true;
            Registers.SEXI = true;
            for (int page = 0; page < 64; page++)
            {
                SetPage(0, page, true);
                SetPage(1, page, true);
            }

            Registers.PCR[Registers.PIL] = 3 | (1 << 7); // Ring 3, page table 0, alternative page table 1
        }

        /// <summary>
        /// Puts a page in memory or takes it away.
        /// </summary>
        public void SetPage(int table, int page, bool present)
        {
            uint entry = (uint)(0xFE00 + (((table * 64) + page) * 2));
            Registers.pagingTables.Write(entry, present ? PagePresent : PageAbsent, true);
            Registers.pagingTables.Write(entry + 1, (ushort)(page + (table * 64)), true);
        }

        /// <summary>
        /// Makes an interrupt wait on level 13, or takes it away.
        /// </summary>
        public void SetInterruptWaiting(bool waiting)
        {
            Registers.IONI = true;
            Registers.PIE = 1 << 13;
            Registers.PID = (ushort)(waiting ? 1 << 13 : 0);
            Registers.checkit = waiting;
        }

        /// <summary>
        /// Runs one instruction at <see cref="Code"/>.
        /// </summary>
        /// <returns>
        /// True when it ran to its end, false when it stopped at a page fault.
        /// </returns>
        public bool Run(ushort opcode)
        {
            Registers.fetchedInstructionRef = Cpu.CreateInstruction(Code, opcode, false);
            R.P = Code + 1;
            Accesses.Clear();
            try
            {
                Registers.ExecuteFetchedInstruction();
                return true;
            }
            catch (CPUException)
            {
                return false;
            }
        }

        /// <summary>
        /// The accesses of the last instruction in one line.
        /// </summary>
        public string AccessList => string.Join(" ", Accesses);
    }
}
