//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Programs that work with the beam: a read of the video address counter in the middle of an
    /// instruction, and Timer B at the end of a line's data.
    /// </summary>
    [TestFixture]
    public class AtariStBeamTests
    {
        private const uint Program = 0x2000;
        private const int LineClocks = 512;

        private AtariSTMachine _machine = null!;
        private long _pictureStart;

        [SetUp]
        public void SetUp()
        {
            _machine = new AtariSTMachine("1040");
            _machine.Shifter.OnVsync += NotePictureStart;
            _machine.Shifter.WriteByte(0xFF820A, 0x02);   // 50 Hz
            _machine.Shifter.WriteByte(0xFF8201, 0x01);   // the picture is at $010000
            _machine.Cpu68000.State.SSP = 0x8000;
            _machine.Cpu68000.State.InterruptMask = 7;
        }

        private void NotePictureStart(bool active)
        {
            if (active) _pictureStart = _machine.DeviceScheduler!.CurrentTick;
        }

        // Runs from the given address until the program has come to the other one.
        private void RunTo(uint from, uint to)
        {
            _machine.Cpu68000.State.PC = from;
            int steps = 0;
            while (_machine.Cpu68000.State.PC != to && steps++ < 200_000) _machine.Run(1);
            Assert.That(_machine.Cpu68000.State.PC, Is.EqualTo(to));
        }

        // The routine that starts nearly every program that works with the beam (Delta Force, "How to
        // code a fullscreen"): it waits for the first count of the counter and then waits the longer the
        // smaller the count was, so what follows is always at the same place of the line.
        [Test]
        public void TheSyncRoutine_EndsAtTheSamePlaceOfTheLine()
        {
            AtariStMemory.Write(_machine, Program,
                0xE289,           // LSR.L #1,D1 ; the start of the loop is moved by changing the count
                0x1038, 0x8209,   // wait: MOVE.B $FFFF8209.W,D0
                0x67FA,           // BEQ.S wait
                0x4600,           // NOT.B D0
                0xE128,           // LSL.B D0,D0
                0x60FE);          // BRA.S *

            long earliest = long.MaxValue;
            long latest = 0;
            for (int shift = 1; shift <= 8; shift++)
            {
                AtariStMemory.Write(_machine, Program, (ushort)(0xE089 | ((shift & 7) << 9)));
                long before = _pictureStart;
                while (_pictureStart == before) _machine.Run(1);
                RunTo(Program, Program + 12);
                long place = _machine.DeviceScheduler!.CurrentTick - _pictureStart;
                Assert.That(place / LineClocks, Is.EqualTo(63), "the first line of the picture");
                earliest = System.Math.Min(earliest, place);
                latest = System.Math.Max(latest, place);
            }
            TestContext.Out.WriteLine($"clocks {earliest} to {latest}, in the line {earliest % LineClocks} to {latest % LineClocks}");
            Assert.That(latest, Is.EqualTo(earliest));
        }

        // "A NOP takes 4 cycles as specified in the 68000 manual, but EXG takes 8 cycles instead of the 6
        // specified in the manual" (Alien, "Overscan Techniques", ST Magazine 51, 1991).
        [TestCase(0x4E71, 4)]
        [TestCase(0xC141, 8)]
        public void AnInstruction_TakesAMultipleOfFourClocks(int instruction, int clocks)
        {
            ushort word = (ushort)instruction;
            AtariStMemory.Write(_machine, Program, word, word, word, word, word, word);
            _machine.Cpu68000.State.PC = Program;
            _machine.Run(1);   // comes to a turn of the bus
            long before = _machine.DeviceScheduler!.CurrentTick;
            _machine.Run(4);
            Assert.That(_machine.DeviceScheduler.CurrentTick - before, Is.EqualTo(4 * clocks).Within(2));
        }

        // The loop with which the start of The Mindbomb Demo unpacks itself. Each word is unpacked with
        // the count of the beam at that moment, so the loop has to take exactly as long as on the real
        // machine: 96 clocks, which is what makes the unpacked words a program. The two clocks at the
        // end of CMPA and the two at the start of BNE share one turn of the bus.
        [Test]
        public void MindbombsLoop_Takes96Clocks()
        {
            AtariStMemory.Write(_machine, Program,
                0x1210,           // MOVE.B (A0),D1
                0x341C,           // MOVE.W (A4)+,D2
                0xB342,           // EOR.W D1,D2
                0xE149,           // LSL.W #8,D1
                0xB55A,           // EOR.W D2,(A2)+
                0x42AE, 0x0004,   // CLR.L 4(A6)
                0xB7CA,           // CMPA.L A2,A3
                0x66EE);          // BNE.S
            _machine.Cpu68000.State.A0 = 0xFFFF8209;
            _machine.Cpu68000.State.A2 = 0x4000;
            _machine.Cpu68000.State.A3 = 0x5000;
            _machine.Cpu68000.State.A4 = 0x3000;
            _machine.Cpu68000.State.A6 = 0x6000;
            _machine.Cpu68000.State.PC = Program;
            _machine.Run(8);
            long before = _machine.DeviceScheduler!.CurrentTick;
            _machine.Run(80);
            Assert.That(_machine.DeviceScheduler.CurrentTick - before, Is.EqualTo(10 * 96));
        }

        // Timer B counts the ends of the lines (Atari, Engineering Hardware Specification: "the first
        // of which occurs at the end of the first display line").
        [Test]
        public void TimerB_CountsAtTheEndOfEachLinesData()
        {
            AtariStMemory.Write(_machine, Program,
                0x4238, 0xFA1B,           // CLR.B $FFFFFA1B.W ; Timer B off
                0x11FC, 0x0002, 0xFA21,   // MOVE.B #2,$FFFFFA21.W ; two lines
                0x11FC, 0x0008, 0xFA1B,   // MOVE.B #8,$FFFFFA1B.W ; count events
                0x0C38, 0x0001, 0xFA21,   // wait: CMPI.B #1,$FFFFFA21.W
                0x66F8,                   // BNE.S wait
                0x60FE);
            long before = _pictureStart;
            while (_pictureStart == before) _machine.Run(1);
            RunTo(Program, Program + 24);
            long place = _machine.DeviceScheduler!.CurrentTick - _pictureStart;
            Assert.That(place / LineClocks, Is.EqualTo(63));
            Assert.That(place % LineClocks, Is.InRange(376, 376 + 60));
        }

        // In the event count mode the input of Timer B also interrupts on channel 3, the one of port line I3, and the timer
        // counts on by itself (MC68901 data sheet, January 1984, section 5.1.3, page 5-4). A picture has 200 lines.
        [Test]
        public void TimerB_InputAsksForEachLine_AndTheTimerForEachPicture()
        {
            const uint LineHandler = 0x2100;
            const uint TimerHandler = 0x2110;
            const uint LineCount = 0x3000;
            const uint TimerCount = 0x3002;
            AtariStMemory.Write(_machine, Program,
                0x11FC, 0x0040, 0xFA17,   // MOVE.B #$40,$FFFFFA17.W ; vectors from $40, automatic end of interrupt
                0x11FC, 0x00C8, 0xFA21,   // MOVE.B #200,$FFFFFA21.W
                0x11FC, 0x0008, 0xFA1B,   // MOVE.B #8,$FFFFFA1B.W   ; count events
                0x11FC, 0x0001, 0xFA07,   // MOVE.B #1,$FFFFFA07.W   ; Timer B
                0x11FC, 0x0001, 0xFA13,   // MOVE.B #1,$FFFFFA13.W
                0x11FC, 0x0008, 0xFA09,   // MOVE.B #8,$FFFFFA09.W   ; channel 3
                0x11FC, 0x0008, 0xFA15,   // MOVE.B #8,$FFFFFA15.W
                0x46FC, 0x2500,           // MOVE.W #$2500,SR        ; only the MC68901
                0x60FE);
            AtariStMemory.Write(_machine, LineHandler, 0x5278, (ushort)LineCount, 0x4E73);     // ADDQ.W #1,LineCount ; RTE
            AtariStMemory.Write(_machine, TimerHandler, 0x5278, (ushort)TimerCount, 0x4E73);
            AtariStMemory.Write(_machine, 0x43 * 4, 0, (ushort)LineHandler, 0, 0, 0, 0, 0, 0, 0, 0, 0, (ushort)TimerHandler);
            AtariStMemory.Write(_machine, LineCount, 0, 0);

            _machine.Cpu68000.State.PC = Program + 46;   // the loop at the end, until a picture starts
            WaitForPictures(1);
            _machine.Cpu68000.State.PC = Program;
            WaitForPictures(3);

            Assert.That(ReadWord(LineCount), Is.EqualTo(3 * 200));
            Assert.That(ReadWord(TimerCount), Is.EqualTo(3));
        }

        private void WaitForPictures(int count)
        {
            for (int i = 0; i < count; i++)
            {
                long before = _pictureStart;
                while (_pictureStart == before) _machine.Run(1);
            }
        }

        private int ReadWord(uint address)
        {
            return (_machine.Cpu68000.ReadByteForDebugger(address) << 8) | _machine.Cpu68000.ReadByteForDebugger(address + 1);
        }
    }
}
