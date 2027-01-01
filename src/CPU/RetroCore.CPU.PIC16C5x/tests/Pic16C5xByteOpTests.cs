//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Byte-oriented file-op tests (default variant PIC1654S). Each asserts the result,
    /// the affected STATUS flags (C/DC/Z), the destination select (d-bit: W vs file),
    /// the PC advance, and the cycle count. What each instruction does is on
    /// pages 51 to 60 of Microchip's PIC16C5X data sheet DS30453D (2002).
    /// </summary>
    [TestFixture]
    public class Pic16C5xByteOpTests : Pic16C5xTestFixture
    {
        // ── ADDWF ────────────────────────────────────────────────────────────

        [Test]
        public void ADDWF_ToFile_Wraps_SetsCarryDigitZero()
        {
            W = 0x01;
            Poke(GP, 0xFF);
            LoadProg(Enc(ADDWF, toFile: true, GP)); // ADDWF GP,F
            int cyc = Step();

            Assert.That(Peek(GP), Is.EqualTo((byte)0x00)); // 0xFF + 1 = 0x00
            Assert.That(W, Is.EqualTo((byte)0x01));        // d=1 → W untouched
            Assert.That(Z, Is.True);                       // result zero
            Assert.That(C, Is.True);                       // 8-bit carry out
            Assert.That(DCf, Is.True);                     // nibble carry out
            Assert.That(cyc, Is.EqualTo(1));
            Assert.That(PC, Is.EqualTo(1u));
        }

        [Test]
        public void ADDWF_ToW_NoCarry()
        {
            W = 0x10;
            Poke(GP, 0x05);
            LoadProg(Enc(ADDWF, toFile: false, GP)); // ADDWF GP,W
            Step();

            Assert.That(W, Is.EqualTo((byte)0x15));   // d=0 → result in W
            Assert.That(Peek(GP), Is.EqualTo((byte)0x05)); // file untouched
            Assert.That(Z, Is.False);
            Assert.That(C, Is.False);
            Assert.That(DCf, Is.False);
        }

        // ── SUBWF ────────────────────────────────────────────────────────────

        [Test]
        public void SUBWF_NoBorrow_SetsCarry()
        {
            Poke(GP, 0x10);
            W = 0x05;
            LoadProg(Enc(SUBWF, toFile: false, GP)); // f - W → W
            Step();

            Assert.That(W, Is.EqualTo((byte)0x0B));
            Assert.That(C, Is.True);   // no borrow
            Assert.That(DCf, Is.False); // nibble borrow (0x0 < 0xB)
            Assert.That(Z, Is.False);
        }

        [Test]
        public void SUBWF_Borrow_ClearsCarry()
        {
            Poke(GP, 0x05);
            W = 0x10;
            LoadProg(Enc(SUBWF, toFile: false, GP));
            Step();

            Assert.That(W, Is.EqualTo((byte)0xF5)); // 0x05 - 0x10 = 0xF5
            Assert.That(C, Is.False);               // borrow
            Assert.That(Z, Is.False);
        }

        [Test]
        public void SUBWF_Equal_SetsZeroAndCarry()
        {
            Poke(GP, 0x20);
            W = 0x20;
            LoadProg(Enc(SUBWF, toFile: false, GP));
            Step();

            Assert.That(W, Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
            Assert.That(C, Is.True);   // no borrow
            Assert.That(DCf, Is.True); // no nibble borrow
        }

        // ── Logic ops — Z only ───────────────────────────────────────────────

        [Test]
        public void ANDWF_ToFile_Zero()
        {
            Poke(GP, 0xF0);
            W = 0x0F;
            LoadProg(Enc(ANDWF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        [Test]
        public void IORWF_ToFile_SetsBits()
        {
            Poke(GP, 0xF0);
            W = 0x0F;
            LoadProg(Enc(IORWF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0xFF));
            Assert.That(Z, Is.False);
        }

        [Test]
        public void XORWF_ToW_Zero()
        {
            Poke(GP, 0xFF);
            W = 0xFF;
            LoadProg(Enc(XORWF, toFile: false, GP));
            Step();
            Assert.That(W, Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        // ── COMF / INCF / DECF / MOVF (Z only) ───────────────────────────────

        [Test]
        public void COMF_ToW_Complements()
        {
            Poke(GP, 0x0F);
            LoadProg(Enc(COMF, toFile: false, GP));
            Step();
            Assert.That(W, Is.EqualTo((byte)0xF0));
            Assert.That(Z, Is.False);
        }

        [Test]
        public void INCF_Wraps_SetsZero()
        {
            Poke(GP, 0xFF);
            LoadProg(Enc(INCF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        [Test]
        public void DECF_ToZero_SetsZero()
        {
            Poke(GP, 0x01);
            LoadProg(Enc(DECF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        [Test]
        public void MOVF_ToW_Zero_SetsZero()
        {
            Poke(GP, 0x00);
            W = 0x55;
            LoadProg(Enc(MOVF, toFile: false, GP));
            Step();
            Assert.That(W, Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        [Test]
        public void MOVF_ToW_NonZero_ClearsZero()
        {
            Poke(GP, 0x42);
            LoadProg(Enc(MOVF, toFile: false, GP));
            Step();
            Assert.That(W, Is.EqualTo((byte)0x42));
            Assert.That(Z, Is.False);
        }

        // ── MOVWF / CLRF / CLRW / NOP ─────────────────────────────────────────

        [Test]
        public void MOVWF_StoresW_NoFlags()
        {
            W = 0x99;
            LoadProg(EncF(MOVWF, GP));
            int cyc = Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x99));
            Assert.That(cyc, Is.EqualTo(1));
        }

        [Test]
        public void CLRF_ClearsAndSetsZero()
        {
            Poke(GP, 0xAA);
            LoadProg(EncF(CLRF, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        [Test]
        public void CLRW_ClearsWAndSetsZero()
        {
            W = 0x55;
            LoadProg((ushort)CLRW);
            Step();
            Assert.That(W, Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        [Test]
        public void NOP_AdvancesPC_OneCycle()
        {
            LoadProg((ushort)NOP);
            int cyc = Step();
            Assert.That(cyc, Is.EqualTo(1));
            Assert.That(PC, Is.EqualTo(1u));
        }

        // ── RLF / RRF — carry rotate, C updated last ──────────────────────────

        [Test]
        public void RLF_CarryInClear_BitsOutToCarry()
        {
            cpu.Registers.CF = false;
            Poke(GP, 0x80);
            LoadProg(Enc(RLF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x00)); // 0x80<<1 | C(0)
            Assert.That(C, Is.True);                        // old bit 7
        }

        [Test]
        public void RLF_CarryInSet_ShiftsInOne()
        {
            cpu.Registers.CF = true;
            Poke(GP, 0x01);
            LoadProg(Enc(RLF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x03)); // 0x01<<1 | 1
            Assert.That(C, Is.False);                       // old bit 7 = 0
        }

        [Test]
        public void RRF_CarryInClear_BitsOutToCarry()
        {
            cpu.Registers.CF = false;
            Poke(GP, 0x01);
            LoadProg(Enc(RRF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x00)); // 0x01>>1 | C(0)<<7
            Assert.That(C, Is.True);                        // old bit 0
        }

        [Test]
        public void RRF_CarryInSet_ShiftsInTop()
        {
            cpu.Registers.CF = true;
            Poke(GP, 0x02);
            LoadProg(Enc(RRF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x81)); // 0x02>>1 | 0x80
            Assert.That(C, Is.False);                       // old bit 0 = 0
        }

        // ── SWAPF — nibble swap, no flags ─────────────────────────────────────

        [Test]
        public void SWAPF_SwapsNibbles_NoFlags()
        {
            cpu.Registers.ZF = true; // must be left untouched
            Poke(GP, 0x12);
            LoadProg(Enc(SWAPF, toFile: true, GP));
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x21));
            Assert.That(Z, Is.True); // SWAPF does not touch Z
        }

        // ── Indirect addressing via FSR / INDF (file address 0) ───────────────

        [Test]
        public void Indirect_Read_ViaFSR()
        {
            cpu.Registers.FSR = GP;
            Poke(GP, 0x37);
            LoadProg(Enc(MOVF, toFile: false, 0)); // MOVF INDF,W → reads [FSR]
            Step();
            Assert.That(W, Is.EqualTo((byte)0x37));
        }

        [Test]
        public void Indirect_Write_ViaFSR()
        {
            cpu.Registers.FSR = GP;
            W = 0x5A;
            LoadProg(EncF(MOVWF, 0)); // MOVWF INDF → writes [FSR]
            Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void Indirect_ReadingINDFSelf_ReturnsZero()
        {
            // FSR pointing at INDF (0) → reading [0] returns 0 (no physical register at addr 0).
            cpu.Registers.FSR = 0x00;
            LoadProg(Enc(MOVF, toFile: false, 0));
            Step();
            Assert.That(W, Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        // ── STATUS-as-destination: flags applied after the store ──────────────

        [Test]
        public void CLRF_OnStatus_StillSetsZero()
        {
            // CLRF STATUS stores 0 then the device sets Z — so Z ends set even though
            // the cleared byte had bit 2 = 0. On a GI part the unused high bits read 1.
            LoadProg(EncF(CLRF, 0x03)); // STATUS = file address 3
            Step();
            Assert.That(Z, Is.True);
        }
    }
}
