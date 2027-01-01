//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Which vector the 68000 of an Atari ST gets when it takes an interrupt.
    /// </summary>
    /// <remarks>
    /// The MC68901 puts its vector on the bus in the interrupt acknowledge cycle of the 68000, so the vector belongs to
    /// the most urgent channel of that moment, not of the moment the request began. The programs here run without a ROM.
    /// </remarks>
    [TestFixture]
    public sealed class AtariStInterruptVectorTests
    {
        private const int ClocksPerSecond = 8_000_000;
        private const int VectorOfHBlank = 24 + 2;
        private const int VectorOfVBlank = 24 + 4;
        private const int VectorOfTimerC = 0x45;     // vector register $40, channel 5
        private const int VectorOfKeyboard = 0x46;   // vector register $40, channel 6

        private const uint InterruptPendingB = 0xFFFA0D;
        private const byte TimerCChannel = 0x20;
        private const byte KeyboardChannel = 0x40;

        private const uint Program = 0x2000;
        private const uint TimerHandler = 0x2100;
        private const uint KeyboardHandler = 0x2140;
        private const uint BeamHandler = 0x2180;
        private const uint TimerCount = 0x3000;
        private const uint KeyboardCount = 0x3002;

        /// <summary>
        /// The timer asks first, then a byte of the keyboard comes before the 68000 has taken the interrupt. The keyboard
        /// is the more urgent one, so its vector is the one the 68000 must get, and both must go on working afterwards.
        /// </summary>
        /// <remarks>
        /// The byte comes at eight different places in a line of the picture, because the machine works out the level of
        /// the interrupt anew at the start of each line.
        /// </remarks>
        /// <param name="mega">
        /// The Mega ST instead of the 1040 ST.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void KeyByteWhileTheTimerWaits_GetsItsOwnVector_AndBothGoOn(bool mega)
        {
            AtariSTMachine machine = Build(mega);
            List<int> vectors = new List<int>();
            machine.Cpu68000.OnInterruptAcknowledged += (level, vector) =>
            {
                if (level == 6) vectors.Add(vector);
            };
            Run(machine, 0.2);   // the keyboard's self-test and its version code are over

            for (int round = 0; round < 8; round++)
            {
                machine.Cpu68000.State.InterruptMask = 7;
                WaitForRequest(machine, TimerCChannel);
                Run(machine, round * 67.0 / ClocksPerSecond);
                if ((round & 1) == 0) machine.KeyDown(HostKey.A);
                else machine.KeyUp(HostKey.A);
                WaitForRequest(machine, KeyboardChannel);

                vectors.Clear();
                machine.Cpu68000.State.InterruptMask = 0;
                Run(machine, 0.001);
                Assert.That(vectors, Has.Count.GreaterThan(0), $"round {round}");
                Assert.That(vectors[0], Is.EqualTo(VectorOfKeyboard), $"round {round}");
                Assert.That(ReadWord(machine, KeyboardCount), Is.EqualTo(2 + round), $"the version code and the bytes so far, round {round}");
            }

            int ticks = ReadWord(machine, TimerCount);
            Run(machine, 0.5);
            Assert.That(ReadWord(machine, TimerCount) - ticks, Is.EqualTo(100).Within(1), "200 times a second");
        }

        /// <summary>
        /// The timer's request waits while the more urgent keyboard is in service. It is made when the keyboard's handler
        /// clears its in-service bit, so the timer's handler runs right after it and no tick is lost.
        /// </summary>
        /// <remarks>
        /// MC68901 data sheet, January 1984, section 3.4.3, page 3-6.
        /// </remarks>
        /// <param name="mega">
        /// The Mega ST instead of the 1040 ST.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void TimerThatWaitsForTheKeyboardsHandler_IsTakenRightAfterIt(bool mega)
        {
            AtariSTMachine machine = Build(mega);
            Run(machine, 0.2);
            machine.Cpu68000.State.InterruptMask = 7;
            WaitForRequest(machine, TimerCChannel);
            machine.KeyDown(HostKey.A);
            WaitForRequest(machine, KeyboardChannel);
            List<int> vectors = new List<int>();
            machine.Cpu68000.OnInterruptAcknowledged += (level, vector) =>
            {
                if (level == 6) vectors.Add(vector);
            };

            machine.Cpu68000.State.InterruptMask = 0;
            Run(machine, 0.0002);   // a handler takes about 10 microseconds, the timer runs out every 5 milliseconds

            Assert.That(vectors, Is.EqualTo(new[] { VectorOfKeyboard, VectorOfTimerC }));
        }

        /// <summary>
        /// The beam's two interrupts have no chip that names a vector: they use the autovectors of levels 2 and 4.
        /// </summary>
        /// <param name="mega">
        /// The Mega ST instead of the 1040 ST.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void BeamInterrupts_UseTheAutovectors(bool mega)
        {
            AtariSTMachine machine = Build(mega);
            int lines = 0;
            int pictures = 0;
            int wrong = 0;
            machine.Cpu68000.OnInterruptAcknowledged += (level, vector) =>
            {
                if (level == 2 && vector == VectorOfHBlank) lines++;
                else if (level == 4 && vector == VectorOfVBlank) pictures++;
                else if (level != 6) wrong++;
            };

            Run(machine, 0.5);

            Assert.That(lines, Is.GreaterThan(1000));
            Assert.That(pictures, Is.GreaterThan(10));
            Assert.That(wrong, Is.Zero);
        }

        // The machine with a program that switches on Timer C and the interrupt of the keyboard, and then does nothing.
        private static AtariSTMachine Build(bool mega)
        {
            AtariSTMachine machine = mega ? new AtariMegaSTMachine("MEGA2", null) : new AtariSTMachine("1040");
            machine.Monitor = AtariSTMonitor.Color;   // the longest lines

            AtariStMemory.Write(machine, Program,
                0x46FC, 0x2700,                     // move.w #$2700,sr
                0x4FF9, 0x0000, 0x7000,             // lea    $7000,sp
                0x13FC, 0x0048, 0x00FF, 0xFA17,     // move.b #$48,$FFFA17   vectors from $40, end of interrupt by program
                0x13FC, 0x0060, 0x00FF, 0xFA09,     // move.b #$60,$FFFA09   enable channels 5 and 6
                0x13FC, 0x0060, 0x00FF, 0xFA15,     // move.b #$60,$FFFA15   and let them ask
                0x13FC, 0x0003, 0x00FF, 0xFC00,     // move.b #3,$FFFC00     reset the keyboard's ACIA
                0x13FC, 0x0096, 0x00FF, 0xFC00,     // move.b #$96,$FFFC00   it asks for each byte it gets
                0x13FC, 0x00C0, 0x00FF, 0xFA23,     // move.b #192,$FFFA23   Timer C: 2.4576 MHz / 64 / 192 = 200 Hz
                0x13FC, 0x0050, 0x00FF, 0xFA1D,     // move.b #$50,$FFFA1D
                0x46FC, 0x2000,                     // move.w #$2000,sr
                0x60FE);                            // bra    *

            AtariStMemory.Write(machine, TimerHandler,
                0x5278, (ushort)TimerCount,         // addq.w #1,TimerCount
                0x13FC, 0x00DF, 0x00FF, 0xFA11,     // move.b #$DF,$FFFA11   channel 5 is done
                0x4E73);                            // rte
            AtariStMemory.Write(machine, KeyboardHandler,
                0x5278, (ushort)KeyboardCount,      // addq.w #1,KeyboardCount
                0x1239, 0x00FF, 0xFC02,             // move.b $FFFC02,d1     take the byte
                0x13FC, 0x00BF, 0x00FF, 0xFA11,     // move.b #$BF,$FFFA11   channel 6 is done
                0x4E73);                            // rte
            AtariStMemory.Write(machine, BeamHandler, 0x4E73);

            SetVector(machine, VectorOfHBlank, BeamHandler);
            SetVector(machine, VectorOfVBlank, BeamHandler);
            SetVector(machine, VectorOfTimerC, TimerHandler);
            SetVector(machine, VectorOfKeyboard, KeyboardHandler);
            AtariStMemory.Write(machine, TimerCount, 0, 0);

            machine.Cpu68000.State.SSP = 0x7000;
            machine.Cpu68000.State.InterruptMask = 7;
            machine.Cpu68000.State.PC = Program;
            return machine;
        }

        private static void SetVector(AtariSTMachine machine, int vector, uint handler)
        {
            AtariStMemory.Write(machine, (uint)(vector * 4), (ushort)(handler >> 16), (ushort)handler);
        }

        private static int ReadWord(AtariSTMachine machine, uint address)
        {
            return (machine.Cpu68000.ReadByteForDebugger(address) << 8) | machine.Cpu68000.ReadByteForDebugger(address + 1);
        }

        // Runs one instruction at a time until the MC68901 holds a request of the channel.
        private static void WaitForRequest(AtariSTMachine machine, byte channel)
        {
            long end = machine.DeviceScheduler!.CurrentTick + ClocksPerSecond / 20;
            while ((machine.MFP.PeekByte(InterruptPendingB) & channel) == 0)
            {
                Assert.That(machine.DeviceScheduler.CurrentTick, Is.LessThan(end), $"channel bit {channel:X2} never asked");
                machine.Run(1);
            }
        }

        private static void Run(AtariSTMachine machine, double seconds)
        {
            long end = machine.DeviceScheduler!.CurrentTick + (long)(seconds * ClocksPerSecond);
            while (machine.DeviceScheduler.CurrentTick < end) machine.Run(50);
        }
    }
}
