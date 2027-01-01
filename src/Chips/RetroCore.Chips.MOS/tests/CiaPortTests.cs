//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The two ports with every latch and direction value. Sources: MOS 6526 data sheet, section I/O ports (a
    /// read always gives the pins, for outputs too; the latch keeps all eight bits), Electrical
    /// characteristics (pull-ups at the inputs) and Reset (inputs without a wire read 1).
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaPortTests
    {
        private static uint LatchOf(PortType port) => port == PortType.PORT_A ? PortA : PortB;

        private static uint DirectionOf(PortType port) => port == PortType.PORT_A ? DirectionA : DirectionB;

        private static void SetMask(CiaTestChip cia, PortType port, int mask)
        {
            if (port == PortType.PORT_A)
            {
                cia.Chip.SetPortAInputMask((byte)mask);
            }
            else
            {
                cia.Chip.SetPortBInputMask((byte)mask);
            }
        }

        /// <summary>
        /// All 65536 pairs of latch and direction, against several levels from outside: a read gives the level of the
        /// pins. A high output that something outside pulls to ground reads 0 on port A of the 6526 and port B of the
        /// 8520; the other port of each drives its high outputs hard enough to keep them (program ciaports; 8520
        /// specification, section 1.5.1).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="port">
        /// Which port.
        /// </param>
        /// <param name="outside">
        /// Levels the machine puts on the inputs.
        /// </param>
        [Test]
        public void Read_GivesThePins_ForEveryLatchAndDirection(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values] PortType port,
            [Values(0x00, 0x55, 0xAA, 0x3C, 0xFF)] int outside)
        {
            CiaTestChip cia = new CiaTestChip(part);
            cia.Chip.OnPortRead += (PortType asked, ref byte value) => value = (byte)(asked == port ? outside : ~outside);
            bool givesWay = port == (part == DeviceType.CIA8520 ? PortType.PORT_B : PortType.PORT_A);
            for (int direction = 0; direction < 256; direction++)
            {
                cia.Write(DirectionOf(port), direction);
                for (int latch = 0; latch < 256; latch++)
                {
                    cia.Write(LatchOf(port), latch);
                    int outputs = latch & direction & (givesWay ? outside : 0xFF);
                    int expected = outputs | (outside & ~direction & 0xFF);
                    int pins = cia.Read(LatchOf(port));
                    if (pins != expected)
                    {
                        Assert.That(pins, Is.EqualTo(expected), $"latch ${latch:X2} direction ${direction:X2}");
                    }
                }
            }
            Assert.That(cia.Read(DirectionOf(port)), Is.EqualTo(0xFF), "the direction stays readable");
        }

        /// <summary>
        /// The same pairs with nothing connected: inputs read 1 (data sheet, Reset). The other port, which has its
        /// own latch and direction, stays as it is.
        /// </summary>
        /// <param name="port">
        /// Which port.
        /// </param>
        [Test]
        public void UnconnectedInputs_ReadOne([Values] PortType port)
        {
            PortType other = port == PortType.PORT_A ? PortType.PORT_B : PortType.PORT_A;
            CiaTestChip cia = new CiaTestChip();
            cia.Write(LatchOf(other), 0x69);
            cia.Write(DirectionOf(other), 0xF0);
            for (int direction = 0; direction < 256; direction++)
            {
                cia.Write(DirectionOf(port), direction);
                for (int latch = 0; latch < 256; latch++)
                {
                    cia.Write(LatchOf(port), latch);
                    int expected = (latch | ~direction) & 0xFF;
                    int pins = cia.Read(LatchOf(port));
                    if (pins != expected)
                    {
                        Assert.That(pins, Is.EqualTo(expected), $"latch ${latch:X2} direction ${direction:X2}");
                    }
                }
            }
            Assert.That(cia.Read(LatchOf(other)), Is.EqualTo(0x6F));
        }

        /// <summary>
        /// A pin that something outside pulls low reads 0, as an input and as an output whose latch bit is 1
        /// (data sheet, I/O ports: the pin counts, not the latch). Every latch and direction with sixteen masks,
        /// and every mask.
        /// </summary>
        /// <param name="port">
        /// Which port.
        /// </param>
        [Test]
        public void PinHeldLowFromOutside_ReadsZero([Values] PortType port)
        {
            CiaTestChip cia = new CiaTestChip();
            for (int mask = 0; mask < 256; mask++)
            {
                SetMask(cia, port, mask);
                int step = mask % 17 == 0 ? 1 : 15;
                for (int direction = 0; direction < 256; direction += step)
                {
                    cia.Write(DirectionOf(port), direction);
                    for (int latch = 0; latch < 256; latch += step)
                    {
                        cia.Write(LatchOf(port), latch);
                        int expected = (latch | ~direction) & mask;
                        int pins = cia.Read(LatchOf(port));
                        if (pins != expected)
                        {
                            Assert.That(pins, Is.EqualTo(expected), $"latch ${latch:X2} direction ${direction:X2} mask ${mask:X2}");
                        }
                    }
                }
            }
            SetMask(cia, port, 0xFF);
            Assert.That(cia.Read(LatchOf(port)), Is.EqualTo(0xFF), "let go again");
        }

        /// <summary>
        /// One port's outside levels do not reach the other port.
        /// </summary>
        [Test]
        public void HoldingOnePortLow_LeavesTheOther()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetPortAInputMask(0x0F);
            Assert.That(cia.Read(PortB), Is.EqualTo(0xFF));
            cia.Chip.SetPortAInputMask(0xFF);
            cia.Chip.SetPortBInputMask(0xF0);
            Assert.That(cia.Read(PortA), Is.EqualTo(0xFF));
            Assert.That(cia.Read(PortB), Is.EqualTo(0xF0));
        }

        /// <summary>
        /// A latch bit written while its pin is an input comes out when the direction bit becomes 1 (data sheet,
        /// I/O ports). The machine is told the new level: an input counts as 1, by its pull-up.
        /// </summary>
        /// <param name="port">
        /// Which port.
        /// </param>
        [Test]
        public void OutputLevels_AreToldToTheMachine_OnLatchAndDirectionWrites([Values] PortType port)
        {
            CiaTestChip cia = new CiaTestChip();
            int told = -1;
            int wrongPort = 0;
            cia.Chip.OnPortWrite += (asked, value) =>
            {
                if (asked == port)
                {
                    told = value;
                }
                else
                {
                    wrongPort++;
                }
            };
            for (int latch = 0; latch < 256; latch++)
            {
                cia.Write(DirectionOf(port), 0x00);
                told = -1;
                cia.Write(LatchOf(port), latch);
                cia.Run(1);
                Assert.That(told, Is.EqualTo(-1).Or.EqualTo(0xFF), "all inputs");
                for (int direction = 1; direction < 256; direction++)
                {
                    told = -1;
                    cia.Write(DirectionOf(port), direction);
                    cia.Run(1);
                    int expected = (latch | ~direction) & 0xFF;
                    int before = (latch | ~(direction - 1)) & 0xFF;
                    if (told != expected && (told != -1 || before != expected))
                    {
                        Assert.That(told, Is.EqualTo(expected), $"latch ${latch:X2} direction ${direction:X2}");
                    }
                }
                told = -1;
                cia.Write(LatchOf(port), latch ^ 0xFF);
                cia.Run(1);
                Assert.That(told, Is.EqualTo(latch ^ 0xFF), "all outputs");
            }
            Assert.That(wrongPort, Is.Zero, "the other port did not change");
        }

        /// <summary>
        /// The latch of port A can be looked at whatever the direction and the pins are.
        /// </summary>
        [Test]
        public void ReadPortALatch_GivesTheLatch()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetPortAInputMask(0x33);
            for (int direction = 0; direction < 256; direction += 15)
            {
                cia.Write(DirectionA, direction);
                for (int latch = 0; latch < 256; latch++)
                {
                    cia.Write(PortA, latch);
                    Assert.That(cia.Chip.ReadPortALatch(), Is.EqualTo(latch));
                }
            }
        }

        /// <summary>
        /// Port B looked at without an effect gives the same pins as a read, timer outputs too.
        /// </summary>
        [Test]
        public void PeekPortB_GivesThePins()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.OnPortRead += (PortType port, ref byte value) => value = 0xC5;
            cia.Chip.SetPortBInputMask(0xFD);
            cia.SetLatch(TimerA, 3);
            cia.SetLatch(TimerB, 5);
            cia.Write(ControlA, 0x07);
            cia.Write(ControlB, 0x03);
            for (int direction = 0; direction < 256; direction++)
            {
                cia.Write(DirectionB, direction);
                cia.Write(PortB, direction * 7);
                cia.Run(1);
                byte look = cia.Chip.PeekPortB();
                Assert.That(cia.Peek(PortB), Is.EqualTo(look));
                Assert.That(cia.Read(PortB), Is.EqualTo(look));
            }
        }

        /// <summary>
        /// After a reset both ports are inputs with a latch of 0 (data sheet, Reset).
        /// </summary>
        [Test]
        public void Reset_MakesInputs_AndClearsTheLatches()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Write(PortA, 0xFF);
            cia.Write(PortB, 0xFF);
            cia.Write(DirectionA, 0xFF);
            cia.Write(DirectionB, 0xFF);
            List<int> told = new List<int>();
            cia.Chip.Reset();
            Assert.That(cia.Read(DirectionA), Is.Zero);
            Assert.That(cia.Read(DirectionB), Is.Zero);
            cia.Chip.OnPortWrite += (_, value) => told.Add(value);
            cia.Write(DirectionA, 0xFF);
            cia.Write(DirectionB, 0xFF);
            cia.Run(1);
            Assert.That(told, Has.Count.EqualTo(2));
            Assert.That(told, Is.All.Zero, "latches are 0");
        }
    }
}
