//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>Next P, P and saved P, against the microcode that depends on them.</summary>
    [TestFixture]
    public sealed class PrefetchProgramCountersTests
    {
        private const int AdPc = 0x1C3;   // AD,PC, ND-30.013.02 appendix A
        private const int Eop = 1;
        private const int CeopT = 2;
        private const int Pcont = 7;
        private const int CeopF = 10;

        /// <summary>
        /// In every step of an instruction P is its own address: "P =:" (000506B) stores P in
        /// its only word and CALL reads P after its first PCONT (002341B).
        /// </summary>
        [Test]
        public void P_IsTheInstructionsOwnAddress_InAllItsSteps()
        {
            ProgramCounters c = new ProgramCounters { Next = 0x1000 };
            c.PrefetchClock(2, true, false);
            Assert.That((c.P, c.Next), Is.EqualTo((0x1000u, 0x1002u)));
            c.PrefetchClock(5, false, false);
            Assert.That((c.P, c.Next), Is.EqualTo((0x1000u, 0x1007u)));
        }

        /// <summary>When the next instruction starts, saved P is the one that just ended.</summary>
        [Test]
        public void SavedP_IsTheInstructionBefore()
        {
            ProgramCounters c = new ProgramCounters { Next = 0x1000 };
            c.PrefetchClock(3, true, false);
            c.PrefetchClock(1, true, false);
            Assert.That((c.SavedP, c.P), Is.EqualTo((0x1000u, 0x1003u)));
        }

        /// <summary>
        /// CALL and ENTS, the P part of each microword: L gets the return address, and saved P stays on
        /// the CALL until the subroutine's second instruction.
        /// </summary>
        [Test]
        public void CallAndEnter_KeepSavedPOnTheCall_AndGiveTheReturnAddress()
        {
            const uint call = 0x1000;
            const uint arguments = 0x1006;
            const uint afterArguments = 0x100A;
            const uint enter = 0x2000;
            const uint afterEnter = 0x2003;
            ProgramCounters c = new ProgramCounters { P = 0xFF0, Next = call };
            c.PrefetchClock(5, true, false);            // the code and the address operand
            c.PrefetchClock(1, false, false);           // 000317B PCONT: the argument count
            Assert.That(c.P, Is.EqualTo(call));         // 002341B A,P D,AM#36
            c.LoadP(false);                             // 002344B AD,PC, no bit 142
            uint l = c.P;                               // 002345B A,P D,L
            Assert.That((l, c.SavedP), Is.EqualTo((arguments, call)));

            c.LoadNext(enter);                          // 002345B START
            c.PrefetchClock(3, true, true);             // 002347B PCONT, bit 142
            c.LoadP(true);                              // 002435B AD,PC, bit 142
            uint resume = c.P;                          // 002437B A,P D,AM#32
            Assert.That((resume, c.SavedP), Is.EqualTo((afterEnter, call)));

            c.LoadNext(l);                              // the argument list, from AM#31 = L
            c.PrefetchClock(4, false, false);           // 002440B FADC and on
            c.LoadP(true);                              // 002446B AD,PC, bit 142
            l = c.P;                                    // 002447B A,P D,L
            Assert.That((l, c.SavedP), Is.EqualTo((afterArguments, call)));

            c.LoadNext(resume);                         // 002447B START
            c.PrefetchClock(1, true, true);             // 002450B EOP, bit 142
            Assert.That((c.P, c.SavedP), Is.EqualTo((afterEnter, call)));
            c.PrefetchClock(1, true, false);
            Assert.That(c.SavedP, Is.EqualTo(afterEnter));
        }

        /// <summary>5109 sheet 1: PCINH holds the prefetch clocks, not AD,PC.</summary>
        [Test]
        public void ATrap_StopsThePrefetchClocks_NotTheMicrowords()
        {
            ProgramCounters c = new ProgramCounters { P = 1, SavedP = 2, Next = 3, PrefetchClocksStopped = true };
            c.PrefetchClock(4, true, false);
            Assert.That((c.P, c.SavedP, c.Next), Is.EqualTo((1u, 2u, 3u)));
            c.LoadP(false);
            Assert.That((c.P, c.SavedP, c.Next), Is.EqualTo((3u, 1u, 3u)));
        }

        /// <summary>
        /// Bit 142 only stops saved P from being loaded, so it is useless in a word that does
        /// not make P load. Every word that has it either has AD,PC or ends or steps the prefetch.
        /// </summary>
        [Test]
        public void EveryWordWithBit142_LoadsP()
        {
            MicrowordCache store = new MicrowordCache(TestImage.LoadStore());
            List<int> without = new List<int>();
            int found = 0;
            for (int a = 0; a < store.Words.Length; a++)
            {
                Microword w = store.Words[a];
                if (w.SpareBit == 0)
                {
                    continue;
                }

                found++;
                if (w.ASelect != AdPc && w.Prf is not (Eop or CeopT or CeopF or Pcont))
                {
                    without.Add(a);
                }
            }

            Assert.That(found, Is.EqualTo(12));
            Assert.That(without, Is.Empty);
        }
    }
}
