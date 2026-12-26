//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>A processor on a bus with storage, ready at a program level.</summary>
    internal sealed class Ibm3705TestFixture
    {
        /// <summary>Where the instruction under test is.</summary>
        public const uint Start = 0x1000;

        private Ibm3705TestFixture(Ibm3705Cpu cpu, byte[] memory)
        {
            Cpu = cpu;
            Memory = memory;
        }

        /// <summary>Gets the processor.</summary>
        public Ibm3705Cpu Cpu { get; }

        /// <summary>Gets the bytes of storage.</summary>
        public byte[] Memory { get; }

        /// <summary>Gets the state.</summary>
        public ref Ibm3705State State => ref Cpu.Registers.State;

        /// <summary>Gets the latches of the active level as 0 to 3: C is 2, Z is 1.</summary>
        public uint Cz => Cpu.Registers.FLAGS;

        /// <summary>A processor with 18-bit registers (3705-II, 256K) at a level.</summary>
        public static Ibm3705TestFixture Create(int level = 5) => Create(Ibm3705Model.Ibm3705IIModelsEToH, 256 * 1024, level);

        /// <summary>A processor at a level, at <see cref="Start"/>; level 0 leaves it as reset.</summary>
        public static Ibm3705TestFixture Create(Ibm3705Model model, uint storage, int level = 5)
        {
            byte[] memory = new byte[storage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, storage - 1, memory, "storage").Build();
            Ibm3705TestFixture fixture = new Ibm3705TestFixture(new Ibm3705Cpu(bus, model, storage), memory);
            if (level != 0) fixture.Cpu.ForceLevel(level, Start);
            return fixture;
        }

        /// <summary>Put halfwords into storage.</summary>
        public void Load(uint address, params int[] halfwords)
        {
            for (int i = 0; i < halfwords.Length; i++)
            {
                Memory[address + (2 * i)] = (byte)(halfwords[i] >> 8);
                Memory[address + (2 * i) + 1] = (byte)halfwords[i];
            }
        }

        /// <summary>Read a halfword of storage.</summary>
        public int Half(uint address) => (Memory[address] << 8) | Memory[address + 1];

        /// <summary>Read a register of the active group.</summary>
        public uint Reg(uint number) => Cpu.GetReg(number);

        /// <summary>Write a register of the active group.</summary>
        public void Set(uint number, uint value) => Cpu.SetReg(number, value);

        /// <summary>Run the instruction given, at the current address.</summary>
        public int Run(params int[] halfwords)
        {
            Load(Cpu.Registers.PC, halfwords);
            return Cpu.ExecuteOne();
        }

        /// <summary>Run OUT of a value to an external register, with register 1.</summary>
        public void Out(int external, uint value)
        {
            Set(1, value);
            Run(0x0104 | ((external & 0x70) << 8) | ((external & 0xF) << 4));
        }

        /// <summary>Run IN from an external register into register 1.</summary>
        public uint In(int external)
        {
            Set(1, 0x3FFFF);
            Run(0x010C | ((external & 0x70) << 8) | ((external & 0xF) << 4));
            return Reg(1);
        }
    }
}
