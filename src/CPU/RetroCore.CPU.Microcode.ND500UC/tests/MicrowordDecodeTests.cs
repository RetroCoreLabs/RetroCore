//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Decode spot-checks against known words of the real CONT-STORE-10611 image.
    /// Expected values come from the lossless ND500Disassembler listing
    /// (CONT-STORE-10611.uc) and the Appendix A mnemonic value table.
    /// </summary>
    [TestFixture]
    public class MicrowordDecodeTests
    {
        private static Microword Decode(ControlStore cs, int address)
        {
            return new Microword(cs.Hi[address], cs.Mid[address], cs.Arg[address]);
        }

        /// <summary>
        /// Word 0: `JMP PRF,CLEAR 630,24563` - the entry word jumps to the init path
        /// at 630B with a prefetch clear; CS0 carries the 24563B identifier.
        /// </summary>
        [Test]
        public void Word0_Jmp_PrfClear_ToInit()
        {
            ControlStore cs = TestImage.LoadStore();
            Microword w = Decode(cs, 0);
            Assert.That(w.SeqTrue, Is.EqualTo(0xC7), "JMP = 307B");
            Assert.That(w.CsaAddress, Is.EqualTo(0x198), "target 630B");
            Assert.That(w.Prf, Is.EqualTo(9), "PRF,CLEAR = 11B");
            Assert.That(w.Sarg, Is.EqualTo(10611), "identifier 24563B");
            Assert.That(w.CSeq, Is.EqualTo(0));
            Assert.That(w.DSelect, Is.EqualTo(0), "no destination");
        }

        /// <summary>
        /// Word 633B: `ALU,ADIR A,XD,LARG D,AM#4 NEXT SLOW2 140100,0` - the first
        /// register-file constant write: AM#4 := long argument C0400000 hex =
        /// ND float -1.0.
        /// </summary>
        [Test]
        public void Word633_WritesFloatMinusOne_ToAm4()
        {
            ControlStore cs = TestImage.LoadStore();
            Microword w = Decode(cs, 0x19B);                    // 633B
            Assert.That(w.AluTrue, Is.EqualTo(0x1F), "ALU,ADIR = 37B");
            Assert.That(w.ASelect, Is.EqualTo(0x1D1), "A,XD,LARG = 721B");
            Assert.That(w.DSelect, Is.EqualTo(0x184), "D,AM#4 = 604B");
            Assert.That(w.SeqTrue, Is.EqualTo(0xEF), "NEXT = 357B");
            Assert.That(w.Larg, Is.EqualTo(0xC0400000u), "float -1.0 = 140100B,0B");
        }

        /// <summary>
        /// Word 11404B: `UNLOCK JMP 11427,0` - one of the exactly two UNLOCK sites in
        /// the image (the other is 7775B). UNLOCK is DSEL 1555B (Appendix A row 712).
        /// </summary>
        [Test]
        public void Word11404_Is_Unlock()
        {
            ControlStore cs = TestImage.LoadStore();
            Microword w = Decode(cs, 0x1304);                   // 11404B
            Assert.That(w.DSelect, Is.EqualTo(0x36D), "UNLOCK = DSEL 1555B");
            Assert.That(w.SeqTrue, Is.EqualTo(0xC7), "JMP");
            Assert.That(w.CsaAddress, Is.EqualTo(0x1317), "target 11427B");
        }

        /// <summary>
        /// Word 11014B (IDLE loop head): `ALU,ADIR A,XD,SARG D,TRAPONOFF COND,TRAP
        /// NEXT SET SLOW1 1` - arm the trap system and select the TRAP condition for
        /// the next word's C,SEQ.
        /// </summary>
        [Test]
        public void Word11014_IdleHead_ArmsTrapCondition()
        {
            ControlStore cs = TestImage.LoadStore();
            Microword w = Decode(cs, 0x120C);                   // 11014B
            Assert.That(w.DSelect, Is.EqualTo(0x343), "D,TRAPONOFF = 1503B");
            Assert.That(w.Cond, Is.EqualTo(0x11), "COND,TRAP = 21B");
            Assert.That(w.Set, Is.EqualTo(1), "SET");
            Assert.That(w.Sarg, Is.EqualTo(1));
            Assert.That(w.SeqTrue, Is.EqualTo(0xEF), "NEXT");
        }

        /// <summary>
        /// Word 11015B: `ALU,AND A,XD,S2 B,BM#12 C,SEQ COND,MZRO NEXT SET F,JMP
        /// PRF,CLEAR SLOW2 11014,0` - test TRAP (selected by 11014B); false = no trap
        /// = jump back to 11014B. That false path IS the idle spin.
        /// </summary>
        [Test]
        public void Word11015_IdleSpin_TestsTrap_FalseJumpsBack()
        {
            ControlStore cs = TestImage.LoadStore();
            Microword w = Decode(cs, 0x120D);                   // 11015B
            Assert.That(w.AluTrue, Is.EqualTo(0x1E), "ALU,AND = 36B");
            Assert.That(w.ASelect, Is.EqualTo(0x1C1), "A,XD,S2 = 701B");
            Assert.That(w.BSelect, Is.EqualTo(0x8A), "B,BM#12 = 212B (bit mask bit 10 = power fail)");
            Assert.That(w.CSeq, Is.EqualTo(1), "C,SEQ");
            Assert.That(w.Cond, Is.EqualTo(0x0C), "COND,MZRO = 14B (selected for the NEXT test)");
            Assert.That(w.Set, Is.EqualTo(1));
            Assert.That(w.SeqTrue, Is.EqualTo(0xEF), "NEXT on trap pending");
            Assert.That(w.SeqFalse, Is.EqualTo(0xC7), "F,JMP back to idle head");
            Assert.That(w.CsaAddress, Is.EqualTo(0x120C), "11014B");
        }

        /// <summary>
        /// Word 630B: `ALU,FZRO D,CSCNT JMPNS SLOW1 632,0` - JMPNS (301B) is the
        /// jump-WITH-PUSH form (same code as JSR; the stack bits 00 = PUSH, proven by
        /// the Appendix A rows), which is how the init path calls its subroutines.
        /// </summary>
        [Test]
        public void Word630_JmpNs_IsCallWithPush()
        {
            ControlStore cs = TestImage.LoadStore();
            Microword w = Decode(cs, 0x198);                    // 630B
            Assert.That(w.AluTrue, Is.EqualTo(0x1C), "ALU,FZRO = 34B");
            Assert.That(w.DSelect, Is.EqualTo(0x364), "D,CSCNT = 1544B");
            Assert.That(w.SeqTrue, Is.EqualTo(0xC1), "JMPNS/JSR = 301B");
            Assert.That(w.CsaAddress, Is.EqualTo(0x19A), "632B");
        }

        /// <summary>
        /// Every word of the image must decode without the raw pieces disagreeing
        /// with re-extraction (loss check over the full store: the partition +
        /// argument overlays reproduce SEQ/CSA/DSEL consistently).
        /// </summary>
        [Test]
        public void AllWords_Decode_Retains_RawPieces()
        {
            ControlStore cs = TestImage.LoadStore();
            MicrowordCache cache = new MicrowordCache(cs);
            for (int address = 0; address < ControlStore.WordCount; address++)
            {
                Microword w = cache.Words[address];
                Assert.That(w.RawHi, Is.EqualTo(cs.Hi[address]), $"CS {Convert.ToString(address, 8)}B hi");
                Assert.That(w.RawMid, Is.EqualTo(cs.Mid[address]), $"CS {Convert.ToString(address, 8)}B mid");
                Assert.That(w.RawArg, Is.EqualTo(cs.Arg[address]), $"CS {Convert.ToString(address, 8)}B arg");
            }
        }
    }
}
