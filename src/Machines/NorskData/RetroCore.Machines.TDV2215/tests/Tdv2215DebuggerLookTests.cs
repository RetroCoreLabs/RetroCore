//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The windows of the debugger on the TDV 2215's character RAM change nothing on the board.
    /// </summary>
    [TestFixture]
    public sealed class Tdv2215DebuggerLookTests
    {
        /// <summary>
        /// A read of the character RAM by the program loads the attribute register from the attribute RAM. A listing
        /// or a memory window over the same addresses does not.
        /// </summary>
        /// <param name="disassembly">
        /// True for the disassembly window, false for the memory window.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void ALookAtTheCharacterRam_LeavesTheAttributeRegister(bool disassembly)
        {
            TDV2215Machine machine = TestMachine.New();
            machine.Reset();
            uint window = CharacterRam(machine);
            const byte inTheRam = 0x05, inTheRegister = 0x02;
            for (uint i = 0; i < 64; i++)
            {
                machine.Display.WriteAttribute(window + i, inTheRam);
            }

            machine.Ports.SetAttributeRegister(inTheRegister);

            if (disassembly) DisassemblyWindow.Build(machine.Cpu, window, 0, 4, 0);
            else machine.Cpu.ReadByteForDebugger(window);

            Assert.That(machine.Ports.AttributeRegister, Is.EqualTo(inTheRegister), "after the look");
            machine.Bus.ReadMemory(window);
            Assert.That(machine.Ports.AttributeRegister, Is.EqualTo(inTheRam), "after the program's read");
        }

        // The first address where the mapper PROM selects the display's window. One of the settings of the
        // bank bits C0 and C1 in control port 1 has it.
        private static uint CharacterRam(TDV2215Machine machine)
        {
            for (int latch = 0; latch < 256; latch++)
            {
                machine.Ports.WritePort(0x50, (byte)latch);
                if (machine.Ports.Nvsel)
                {
                    continue;
                }

                for (uint address = 0; address < 0x10000; address += 0x800)
                {
                    if (machine.MemoryMap.Decode(address) == TdvMemoryMap.ChipSelect.Cnvd)
                    {
                        return address;
                    }
                }
            }

            Assert.Fail("the mapper PROM never selects the display");
            return 0;
        }
    }
}
