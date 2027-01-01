//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The four signals of the mouse, as the Macintosh's interrupt routine finds them after each edge.
    /// </summary>
    /// <remarks>
    /// Guide to the Macintosh Family Hardware, second edition, table 7-1; Inside Macintosh, volume III, pages III-25 to
    /// III-28. The SCC's register 0 has the DCD inputs in bit 3; the inputs are active low, so the
    /// bit is 1 while the mouse's signal is low (Inside Macintosh III-27, figure 6; Zilog SCC manual, RR0).
    /// </remarks>
    [TestFixture]
    public class MacMouseSignalTests
    {
        private const uint ViaPortB = 0xE8_0000;
        private const uint SccControlB = 0x9F_FFF8, SccControlA = 0x9F_FFFA;   // sccRBase + bCtl, + aCtl
        private const uint SccReadToWrite = 0xBF_FFF9 - 0x9F_FFF8;             // sccWBase - sccRBase
        private const byte ResetExternalInterrupts = 0x10;                     // command in write register 0
        private const byte Dcd = 1 << 3, X2 = 1 << 4, Y2 = 1 << 5, Button = 1 << 3;

        /// <summary>
        /// Every step is one edge of the interrupt signal of its direction, with the other signal at the
        /// level of the table, and as many steps come as the host moved.
        /// </summary>
        /// <param name="x">
        /// Movement to the right.
        /// </param>
        /// <param name="y">
        /// Movement down.
        /// </param>
        /// <param name="sameX">
        /// X2 is at the level of X1 after an edge.
        /// </param>
        /// <param name="sameY">
        /// Y2 is at the level of Y1 after an edge.
        /// </param>
        [TestCase(6, 0, true, false)]
        [TestCase(-6, 0, false, false)]
        [TestCase(0, 6, false, false)]
        [TestCase(0, -6, false, true)]
        [TestCase(5, -3, true, true)]
        [TestCase(-2, 7, false, false)]
        public void EachStep_IsOneEdgeWithTheDirectionOnTheOtherSignal(int x, int y, bool sameX, bool sameY)
        {
            MacClassicMachine machine = Start();
            machine.MovePointer(x, y, false, false);
            // The SCC keeps the level of the first edge until the interrupt routine has seen it.
            machine.Bus.WriteMemory(SccControlA + SccReadToWrite, ResetExternalInterrupts);
            machine.Bus.WriteMemory(SccControlB + SccReadToWrite, ResetExternalInterrupts);
            bool x1 = Level(machine, SccControlA), y1 = Level(machine, SccControlB);
            int edgesX = 0, edgesY = 0;
            for (int i = 0; i < 400; i++)
            {
                machine.Run(100);
                bool newX1 = Level(machine, SccControlA), newY1 = Level(machine, SccControlB);
                byte port = machine.Bus.ReadMemory(ViaPortB);
                if (newX1 != x1)
                {
                    edgesX++;
                    Assert.That((port & X2) != 0, Is.EqualTo(newX1 == sameX), $"X2 after edge {edgesX}");
                    machine.Bus.WriteMemory(SccControlA + SccReadToWrite, ResetExternalInterrupts);
                }
                if (newY1 != y1)
                {
                    edgesY++;
                    Assert.That((port & Y2) != 0, Is.EqualTo(newY1 == sameY), $"Y2 after edge {edgesY}");
                    machine.Bus.WriteMemory(SccControlB + SccReadToWrite, ResetExternalInterrupts);
                }
                x1 = newX1;
                y1 = newY1;
            }
            Assert.That(edgesX, Is.EqualTo(System.Math.Abs(x)), "steps to the side");
            Assert.That(edgesY, Is.EqualTo(System.Math.Abs(y)), "steps up or down");
        }

        /// <summary>
        /// Without movement the mouse's signals stay and the button still reaches port B (III-26: bit 3, 0 = pressed).
        /// </summary>
        [Test]
        public void TheButton_ReachesPortBWithoutMovement()
        {
            MacClassicMachine machine = Start();
            byte before = machine.Bus.ReadMemory(ViaPortB);
            bool x1 = Level(machine, SccControlA), y1 = Level(machine, SccControlB);
            machine.MovePointer(0, 0, true, false);
            machine.Run(5000);
            byte after = machine.Bus.ReadMemory(ViaPortB);
            Assert.That(before & Button, Is.Not.Zero);
            Assert.That(after & Button, Is.Zero);
            Assert.That(after & (X2 | Y2), Is.EqualTo(before & (X2 | Y2)));
            Assert.That(Level(machine, SccControlA), Is.EqualTo(x1));
            Assert.That(Level(machine, SccControlB), Is.EqualTo(y1));
        }

        private static MacClassicMachine Start()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            machine.Reset();
            machine.Run(1000);
            return machine;
        }

        private static bool Level(MacClassicMachine machine, uint control) => (machine.Bus.ReadMemory(control) & Dcd) == 0;
    }
}
