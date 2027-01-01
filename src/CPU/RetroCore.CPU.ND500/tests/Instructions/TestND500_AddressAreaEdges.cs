//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// The edges of the area that the LL and HL registers guard (ND-05.009.4, 6.5.3).
    /// </summary>
    /// <remarks>
    /// "If the actual logical address referenced is unsigned greater than the LL register and less than or equal to the HL register, a trap
    /// condition occurs", and "If HL below LL access from 0 to HL or greater than LL will be trapped; access to addresses from HL+1 to LL
    /// will not be trapped". The traps are not enabled here: the status bit alone tells whether the address counted.
    /// </remarks>
    [TestFixture]
    public class TestND500_AddressAreaEdges
    {
        private const uint CodeAddress = 0x1000;
        private const uint DataAddress = 0x2008;
        private const uint TrapTable = 0x6000;
        private const uint HandlerAddress = 0x7000;

        /// <summary>
        /// W1 := B.8 reads the word at 2008H. LL is outside the area, HL is inside it.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="low">
        /// LL.
        /// </param>
        /// <param name="high">
        /// HL.
        /// </param>
        /// <param name="inside">
        /// True when 2008H is guarded.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0x2008u, 0x2010u, false)]
        [TestCase(Nd500Generation.ND500, 0x2007u, 0x2010u, true)]
        [TestCase(Nd500Generation.ND500, 0x2000u, 0x2008u, true)]
        [TestCase(Nd500Generation.ND500, 0x2000u, 0x2007u, false)]
        [TestCase(Nd500Generation.ND500, 0x3000u, 0x2008u, true)]
        [TestCase(Nd500Generation.ND500, 0x3000u, 0x2007u, false)]
        [TestCase(Nd500Generation.ND500, 0x2008u, 0x1800u, false)]
        [TestCase(Nd500Generation.ND500, 0x2007u, 0x1800u, true)]
        [TestCase(Nd500Generation.ND500, 0x2008u, 0x2008u, false)]
        [TestCase(Nd500Generation.ND5000, 0x2008u, 0x2010u, false)]
        [TestCase(Nd500Generation.ND5000, 0x2000u, 0x2008u, true)]
        [TestCase(Nd500Generation.ND5000, 0x3000u, 0x2008u, true)]
        [TestCase(Nd500Generation.ND5000, 0x2008u, 0x1800u, false)]
        public void Read_AboveLowLimit_UpToAndWithHighLimit(Nd500Generation generation, uint low, uint high, bool inside)
        {
            CpuND500 cpu = Run(generation, low, high);

            Assert.That(cpu.regs.I1, Is.EqualTo(0x11223344u), "the word is read");
            Assert.That(cpu.regs.ST.ATR, Is.EqualTo(inside), "address trap read");
        }

        /// <summary>
        /// The instruction is two bytes at 1000H, and the fetch trap is enabled with a handler at 7000H. The ND-500 compares the address the
        /// instruction starts at and no other byte of it.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="low">
        /// LL.
        /// </param>
        /// <param name="high">
        /// HL.
        /// </param>
        /// <param name="inside">
        /// True when the instruction counts as fetched from the area.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0x0FFFu, 0x1000u, true)]
        [TestCase(Nd500Generation.ND500, 0x1000u, 0x1001u, false)]
        [TestCase(Nd500Generation.ND500, 0x0F00u, 0x0FFFu, false)]
        [TestCase(Nd500Generation.ND5000, 0x0FFFu, 0x1000u, true)]
        [TestCase(Nd500Generation.ND5000, 0x1000u, 0x1001u, true)]
        public void Fetch_FirstByteOnTheNd500(Nd500Generation generation, uint low, uint high, bool inside)
        {
            CpuND500 cpu = Run(generation, low, high, fetchTrap: true);

            Assert.That(cpu.regs.PC, Is.EqualTo(inside ? HandlerAddress : CodeAddress + 2), "the handler of the fetch trap is entered");
        }

        private static CpuND500 Run(Nd500Generation generation, uint low, uint high, bool fetchTrap = false)
        {
            RetroCore.SystemBus.SystemBus memory = TestMemory.Create(1024 * 1024);
            CpuND500 cpu = new CpuND500(new Registers(), memory);
            cpu.Generation = generation;

            // W1 := B.8
            memory.WriteMemory(CodeAddress, 0x0C);
            memory.WriteMemory(CodeAddress + 1, 0x42);
            memory.WriteMemory(DataAddress, 0x11);
            memory.WriteMemory(DataAddress + 1, 0x22);
            memory.WriteMemory(DataAddress + 2, 0x33);
            memory.WriteMemory(DataAddress + 3, 0x44);
            cpu.regs.B = 0x2000;
            cpu.regs.LL = low;
            cpu.regs.HL = high;
            if (fetchTrap)
            {
                // Trap 21 with its own handler.
                memory.WriteMemory(TrapTable + 21 * 4 + 2, (byte)(HandlerAddress >> 8));
                memory.WriteMemory(TrapTable + 21 * 4 + 3, (byte)(HandlerAddress & 0xFF));
                // ENTT with two byte constants: a place in the handler table must point to one.
                byte[] entry = { 0xBC, 0xCD, 0x7F, 0xCD, 0x7F };
                for (int i = 0; i < entry.Length; i++)
                {
                    memory.WriteMemory(HandlerAddress + (uint)i, entry[i]);
                }
                cpu.regs.THA = TrapTable;
                cpu.regs.TOS = 0x9000;
                cpu.regs.OTE1 = 1u << 21;
            }
            cpu.regs.PC = CodeAddress;
            cpu.ExecuteOne();
            return cpu;
        }
    }
}
