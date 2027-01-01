//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-3 Architecture Manual, Revision 2.0 Preliminary, May 1985, section 5.14 "Ethernet Interface"
//   Sun-2 Architecture Manual, December 1983, section 6.13: the register is cleared on all resets
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Sun.Ethernet;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The control register of the Sun-3 Ethernet interface against the architecture manual.
    /// </summary>
    [TestFixture]
    [Category("Ethernet")]
    public class SunOBIEManualTests
    {
        private const uint Register = 0x0C_0000;
        private const byte NoReset = 0x80;
        private const byte NoLoopback = 0x40;
        private const byte ChannelAttention = 0x20;
        private const byte InterruptEnable = 0x10;
        private const byte Error = 0x02;
        private const byte Interrupt = 0x01;
        private const byte Running = NoReset | NoLoopback;

        private readonly List<bool> _line = [];
        private ushort[] _memory = [];
        private bool _busError;
        private SunOBIE _board = null!;

        [SetUp]
        public void SetUp()
        {
            _line.Clear();
            _busError = false;
            // Memory from FF0000H on; the initialization tables of the 82586 are at its end.
            _memory = new ushort[0x8000];
            _memory[0xFFFC / 2] = 0x1000;
            _memory[0xFFFE / 2] = 0x00FF;
            _memory[0x1000 / 2] = 1;
            _memory[0x1002 / 2] = 0x2000;
            _memory[0x1006 / 2] = 0x00FF;
            _board = new SunOBIE(Register);
            _board.Chip.DmaRead = address =>
            {
                if (_busError) _board.SignalBusError();
                return _memory[(address & 0xFFFF) / 2];
            };
            _board.Chip.DmaWrite = (address, value) => _memory[(address & 0xFFFF) / 2] = value;
            _board.OnInterrupt += level => _line.Add(level);
        }

        private bool IsInitialized => _memory[0x1000 / 2] == 0;

        [Test]
        public void AfterReset_TheRegisterIsZero()
        {
            Assert.That(_board.Read(Register), Is.Zero);
            _board.Write(Register, Running | InterruptEnable);
            _board.Reset();
            Assert.That(_board.Read(Register), Is.Zero);
        }

        [Test]
        public void OnlyTheFourHighBitsCanBeWritten()
        {
            _board.Write(Register, 0xFF);
            Assert.That(_board.Read(Register), Is.EqualTo(0xF0));
        }

        [Test]
        public void TheRegisterIsOneByte()
        {
            _board.Write(Register, Running);
            _board.Write(Register + 1, 0xFF);
            Assert.That(_board.Read(Register), Is.EqualTo(Running));
            Assert.That(_board.Read(Register + 1), Is.Zero);
            Assert.That(_board.Read(Register - 1), Is.EqualTo(0xFF));
        }

        [Test]
        public void ChannelAttention_StaysSet_AndCountsWhenItFalls()
        {
            _board.Write(Register, Running);
            _board.Write(Register, Running | ChannelAttention);
            Assert.That(_board.Read(Register), Is.EqualTo(Running | ChannelAttention));
            Assert.That(IsInitialized, Is.False, "the 82586 takes the edge from high to low");
            _board.Write(Register, Running);
            Assert.That(IsInitialized, Is.True);
        }

        [Test]
        public void ChannelAttention_InReset_DoesNothing()
        {
            _board.Write(Register, NoLoopback | ChannelAttention);
            _board.Write(Register, NoLoopback);
            _board.Write(Register, Running);
            Assert.That(IsInitialized, Is.False);
        }

        [Test]
        public void Interrupt_ShowsInTheRegister_ButNeedsIntenToReachTheProcessor()
        {
            Initialize(Running);
            Assert.That(_board.Read(Register), Is.EqualTo(Running | Interrupt));
            Assert.That(_line, Is.Empty);
            _board.Write(Register, Running | InterruptEnable);
            Assert.That(_line, Is.EqualTo(new[] { true }));
            _board.Write(Register, Running);
            Assert.That(_line, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void Reset_TakesTheInterruptAway()
        {
            Initialize(Running | InterruptEnable);
            _board.Write(Register, NoLoopback | InterruptEnable);
            Assert.That(_line, Is.EqualTo(new[] { true, false }));
            Assert.That(_board.Read(Register) & Interrupt, Is.Zero);
        }

        [Test]
        public void BusError_StopsTheChip_UntilItIsReset()
        {
            _busError = true;
            Initialize(Running | InterruptEnable);
            Assert.That(IsInitialized, Is.False);
            Assert.That(_board.Read(Register), Is.EqualTo(Running | InterruptEnable | Error | Interrupt));
            Assert.That(_line, Is.EqualTo(new[] { true }));

            _busError = false;
            Pulse(Running | InterruptEnable);
            Assert.That(IsInitialized, Is.False, "no further channel activity");

            _board.Write(Register, NoLoopback);
            Assert.That(_board.Read(Register), Is.EqualTo(NoLoopback));
            Initialize(Running);
            Assert.That(IsInitialized, Is.True);
            Assert.That(_board.Read(Register) & Error, Is.Zero);
        }

        [Test]
        public void BusError_InReset_IsNotRemembered()
        {
            _board.SignalBusError();
            Assert.That(_board.Read(Register), Is.Zero);
        }

        [Test]
        public void Loopback_CutsTheChipOffFromTheCable()
        {
            Assert.That(_board.Chip.FrontEndLoopback, Is.True);
            _board.Write(Register, Running);
            Assert.That(_board.Chip.FrontEndLoopback, Is.False);
            _board.Write(Register, NoReset);
            Assert.That(_board.Chip.FrontEndLoopback, Is.True);
        }

        [Test]
        public void SetAddressRange_TellsTheBus()
        {
            int told = 0;
            _board.AddressesChanged += () => told++;
            _board.SetAddressRange(0x8_8000, 0x8_8001);
            Assert.That(told, Is.EqualTo(1));
            _board.Write(0x8_8000, Running);
            Assert.That(_board.Read(0x8_8000), Is.EqualTo(Running));
        }

        private void Initialize(byte control)
        {
            _board.Write(Register, control);
            Pulse(control);
        }

        private void Pulse(byte control)
        {
            _board.Write(Register, (byte)(control | ChannelAttention));
            _board.Write(Register, control);
        }
    }
}
