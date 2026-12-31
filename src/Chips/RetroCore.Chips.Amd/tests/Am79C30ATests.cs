//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Amd.Tests
{
    /// <summary>
    /// Tests for <see cref="Am79C30A"/>: the CR / DR indirect register access, the INIT default,
    /// the interrupt register in idle mode, and the loud failures for every part that is not
    /// modelled.
    /// </summary>
    /// <remarks>
    /// Source: AMD ISDN Data Book 1989, Am79C30A data sheet:
    ///  - page 1-9: INIT resets to 0 (idle mode, INT enabled).
    ///  - page 1-10: IR is cleared when it is read.
    ///  - page 1-13: the direct registers, A2..A0.
    ///  - page 1-18: the command codes and how many DR bytes each one moves.
    /// </remarks>
    [TestFixture]
    public class Am79C30ATests
    {
        // SPARCstation 1 OBIO address (Programmer's Model 4.2.1.9). The chip does not care.
        private const uint Base = 0xF720_1000;

        private const uint Cr = Base + 0;   // write CR, read IR
        private const uint Dr = Base + 1;

        private Am79C30A _chip = null!;

        [SetUp]
        public void SetUp()
        {
            _chip = new Am79C30A(Base);
        }

        // ── Reset and INIT ──────────────────────────────────────────────

        [Test]
        public void Reset_InitIsZero_InterruptReleased()
        {
            Assert.That(_chip.Init, Is.EqualTo(0x00));
            Assert.That(_chip.InterruptAsserted, Is.False);
        }

        [Test]
        public void InitCommand_ReadsTheResetDefault()
        {
            _chip.WriteByte(Cr, 0x21);

            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x00));
        }

        [Test]
        public void InitCommand_WriteThenRead_RoundTrips()
        {
            _chip.WriteByte(Cr, 0x21);
            _chip.WriteByte(Dr, 0x04);
            _chip.WriteByte(Cr, 0x21);

            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x04));
            Assert.That(_chip.Init, Is.EqualTo(0x04));
        }

        [Test]
        public void Reset_ReturnsInitToDefault()
        {
            _chip.WriteByte(Cr, 0x21);
            _chip.WriteByte(Dr, 0x04);

            _chip.Reset();

            Assert.That(_chip.Init, Is.EqualTo(0x00));
        }

        // ── Multi-byte commands ─────────────────────────────────────────

        [Test]
        public void GxCommand_TwoBytes_LsbThenMsb()
        {
            _chip.WriteByte(Cr, 0x63);
            _chip.WriteByte(Dr, 0x12);
            _chip.WriteByte(Dr, 0x34);
            _chip.WriteByte(Cr, 0x63);

            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x12));
            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x34));
        }

        [Test]
        public void MapPerform_MovesFortySixBytes_SharedWithTheSingleCommands()
        {
            _chip.WriteByte(Cr, 0x6B);
            for (int i = 0; i < 46; i++)
            {
                _chip.WriteByte(Dr, (byte)(0x80 + i));
            }

            // GX follows the 16 X and 16 R coefficient bytes: bytes 32 and 33.
            _chip.WriteByte(Cr, 0x63);
            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x80 + 32));
            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x80 + 33));
        }

        [Test]
        public void DataByte_AfterTheLastOne_Throws()
        {
            _chip.WriteByte(Cr, 0x21);
            _chip.WriteByte(Dr, 0x00);

            Assert.Throws<InvalidOperationException>(() => _chip.WriteByte(Dr, 0x00));
        }

        [Test]
        public void NewCommand_RestartsTheByteCount()
        {
            _chip.WriteByte(Cr, 0x63);
            _chip.WriteByte(Dr, 0x11);
            _chip.WriteByte(Cr, 0x63);
            _chip.WriteByte(Dr, 0x22);
            _chip.WriteByte(Dr, 0x33);
            _chip.WriteByte(Cr, 0x63);

            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x22));
        }

        // ── Interrupt register ──────────────────────────────────────────

        [Test]
        public void InterruptRegister_IdleMode_ReadsZero()
        {
            Assert.That(_chip.ReadByte(Cr), Is.EqualTo(0x00));
            Assert.That(_chip.InterruptAsserted, Is.False);
        }

        [Test]
        public void InterruptRegister_ActiveMode_IsNotModelled()
        {
            _chip.WriteByte(Cr, 0x21);
            _chip.WriteByte(Dr, 0x01);

            Assert.Throws<InvalidOperationException>(() => _chip.ReadByte(Cr));
        }

        [Test]
        public void Peek_InterruptRegister_DoesNotFail()
        {
            Assert.That(_chip.PeekByte(Cr), Is.EqualTo(0x00));
        }

        // Peek-does-not-mutate contract for the Cli chip browser: a peek of DR returns the
        // next byte of the command without stepping; a live read still steps to the next.
        [Test]
        public void PeekData_DoesNotStep_LiveReadStillDoes()
        {
            _chip.WriteByte(Cr, 0x63);
            _chip.WriteByte(Dr, 0x12);
            _chip.WriteByte(Dr, 0x34);
            _chip.WriteByte(Cr, 0x63);

            Assert.That(_chip.PeekByte(Dr), Is.EqualTo(0x12));
            Assert.That(_chip.PeekByte(Dr), Is.EqualTo(0x12), "peek must not step to the MSB");

            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x12), "live read returns the LSB");
            Assert.That(_chip.PeekByte(Dr), Is.EqualTo(0x34), "live read DID step to the MSB");
            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x34));
            Assert.That(_chip.PeekByte(Dr), Is.EqualTo(0x00), "past the last byte a peek reads 0");
            Assert.Throws<InvalidOperationException>(() => _chip.ReadByte(Dr), "past the last byte a CPU read throws");
        }

        // ── Loud failures ───────────────────────────────────────────────

        [Test]
        public void UndefinedCommand_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => _chip.WriteByte(Cr, 0x00));
            Assert.Throws<InvalidOperationException>(() => _chip.WriteByte(Cr, 0x92));
        }

        [Test]
        public void DataAccess_BeforeAnyCommand_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => _chip.ReadByte(Dr));
            Assert.Throws<InvalidOperationException>(() => _chip.WriteByte(Dr, 0x00));
        }

        [Test]
        public void UnwrittenRegister_Read_Throws()
        {
            // GX has no documented reset value in this model.
            _chip.WriteByte(Cr, 0x63);

            Assert.Throws<InvalidOperationException>(() => _chip.ReadByte(Dr));
        }

        [Test]
        public void ReadOnlyCommand_Write_Throws()
        {
            _chip.WriteByte(Cr, 0xA1);   // Read LSR

            Assert.Throws<InvalidOperationException>(() => _chip.WriteByte(Dr, 0x00));
        }

        [Test]
        public void WriteOnlyCommand_Read_Throws()
        {
            _chip.WriteByte(Cr, 0xA8);   // Write MFQB

            Assert.Throws<InvalidOperationException>(() => _chip.ReadByte(Dr));
        }

        [TestCase(0xA1, TestName = "StatusRead_LSR_Throws")]
        [TestCase(0xA7, TestName = "StatusRead_MFSB_Throws")]
        [TestCase(0x89, TestName = "StatusRead_DRCR_Throws")]
        [TestCase(0x91, TestName = "StatusRead_ASR_Throws")]
        public void StatusRegister_Read_Throws(int command)
        {
            _chip.WriteByte(Cr, (byte)command);

            Assert.Throws<InvalidOperationException>(() => _chip.ReadByte(Dr));
        }

        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        public void DirectRegister_Read_IsNotModelled(int reg)
        {
            Assert.Throws<InvalidOperationException>(() => _chip.ReadByte(Base + (uint)reg));
        }

        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        public void DirectRegister_Write_IsNotModelled(int reg)
        {
            Assert.Throws<InvalidOperationException>(() => _chip.WriteByte(Base + (uint)reg, 0x00));
        }

        // ── Shown by name in the Chip Inspector ─────────────────────────

        /// <summary>
        /// INIT is shown as it was written and the command under way is not disturbed; a register the chip cannot answer
        /// for is shown as not known, with the reason.
        /// </summary>
        [Test]
        public void RegistersByName_WhatIsKnown_AndWhatIsNot()
        {
            _chip.WriteByte(Cr, 0x21);
            _chip.WriteByte(Dr, 0x04);
            _chip.WriteByte(Cr, 0x21);

            Assert.That(TryShow("Init", out ulong init, out _), Is.True);
            Assert.That(init, Is.EqualTo(0x04));
            Assert.That(_chip.ReadByte(Dr), Is.EqualTo(0x04), "the read of INIT is still under way");

            Assert.That(TryShow("LiuStatus", out _, out string? status), Is.False);
            Assert.That(status, Does.Contain("not modelled"));
            Assert.That(TryShow("MuxControl1", out _, out string? unwritten), Is.False);
            Assert.That(unwritten, Does.Contain("not been written"));
        }

        private bool TryShow(string register, out ulong value, out string? reason)
        {
            Assert.That(RetroCore.Abstractions.Chips.ChipRegisterInspection.TryResolveRegister(_chip, register,
                out RetroCore.Abstractions.Chips.ChipRegisterDescriptor? found), Is.True, register + " is not listed");
            return RetroCore.Abstractions.Chips.ChipRegisterInspection.TryReadRegister(_chip, found!, 0, live: false, out value, out reason);
        }

        // ── Address decode ──────────────────────────────────────────────

        [Test]
        public void AddressWindow_IsEightBytes()
        {
            Assert.That(_chip.IsMappedAddress(Base), Is.True);
            Assert.That(_chip.IsMappedAddress(Base + 7), Is.True);
            Assert.That(_chip.IsMappedAddress(Base + 8), Is.False);
            Assert.That(_chip.IsMappedAddress(Base - 1), Is.False);
        }
    }
}
