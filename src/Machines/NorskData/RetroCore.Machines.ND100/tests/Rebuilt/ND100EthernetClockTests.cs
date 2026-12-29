//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using NUnit.Framework;
using RetroCore.Buses.NDBus;
using RetroCore.Common;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// How fast the parts of the Ethernet II card run in one second of the ND-100. Source of the
    /// clocks: the card's drawing ND-324534, sheet 1 ("12CLK is 12,5 MHz", "3CLK is 3,125 MHz").
    /// </summary>
    [TestFixture]
    public sealed class ND100EthernetClockTests
    {
        private const int CallsPerSecond = 507_500; // the ND-100 calls a card this often
        private const uint Program = 0x400;
        private const uint TimerHandler = 0x700;
        private const uint TimerVector = 0x45 * 4;  // vector register 40, channel 5: timer C

        private NDBusEthernetII _card = null!;
        private uint _at;

        [SetUp]
        public void SetUp()
        {
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _card = new NDBusEthernetII(0);
            _card.Write(3, 0x30); // reset and halt, as the ND-100 does before it loads a program
            At(0, 0x0000, 0x3000, 0x0000, (ushort)Program); // stack, start address
        }

        [TearDown]
        public void TearDown() => _card.Dispose();

        [Test]
        public void TheProcessor_RunsAtTwelveAndAHalfMegahertz()
        {
            // moveq #0,d0; loop: addq.l #1,d0 (8 clocks); bra.s loop (10 clocks)
            At(Program, 0x7000, 0x5280, 0x60FC);

            RunOneSecond();

            // 12 500 000 / 18, less the start-up and what is left of the last round.
            Assert.That(_card.cpu.Core.State.D0, Is.EqualTo(694_444).Within(4));
        }

        [Test]
        public void TheTimerChip_CountsItsOwnClock()
        {
            // As the card's firmware sets its clock interrupt: 50 hex starts timer C, divided by 64; count 244.
            // 3 125 000 / 64 / 244 = 200.1 interrupts in a second.
            At(Program, 0x7000);                                              // moveq #0,d0
            MoveByte(0x40, 0xEF_00D7);                                        // vector register
            MoveByte(0xF4, 0xEF_00E3);                                        // timer C count
            MoveByte(0x20, 0xEF_00C9);                                        // interrupt enable B: timer C
            MoveByte(0x20, 0xEF_00D5);                                        // interrupt mask B: timer C
            MoveByte(0x50, 0xEF_00DD);                                        // timer C on, divided by 64
            At(_at, 0x46FC, 0x2000, 0x60FE);                                  // move #$2000,sr; stay here
            At(TimerHandler, 0x5280, 0x4E73);                                 // addq.l #1,d0; rte
            At(TimerVector, 0x0000, (ushort)TimerHandler);

            RunOneSecond();

            Assert.That(_card.cpu.Core.State.D0, Is.EqualTo(200));
        }

        private void RunOneSecond()
        {
            _card.Write(3, 0); // the ND-100 lets the 68000 go
            for (int i = 0; i < CallsPerSecond; i++) _card.Clock();
        }

        private void MoveByte(byte value, uint address) =>
            At(_at, 0x13FC, value, (ushort)(address >> 16), (ushort)address);

        private void At(uint address, params ushort[] words)
        {
            _at = address;
            for (int i = 0; i < words.Length; i++)
            {
                _card.MemoryMap.WriteMemory(_at, (byte)(words[i] >> 8));
                _card.MemoryMap.WriteMemory(_at + 1, (byte)words[i]);
                _at += 2;
            }
        }
    }
}
