//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Sintran;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// H3f: pins the membership of each swapper bit table, and pins that they are DIFFERENT.
    ///
    /// <para>Three wrong facts survived for weeks here, and none was a coding slip - all came
    /// from re-deriving the bit maths at a call site. A little-endian word-shift turns
    /// <c>00 E0 00 00</c> into {21,22,23}; a byte-addressed LSB-first reading turns it into
    /// {13,14,15}; the post-indexed <c>bi</c> the swapper actually executes counts elements FROM
    /// THE LEFT (ND-05.009.4, bn = 7 - REM) and gives {8,9,10}. And the `{1,5,6,7}` / grow
    /// conflation treated two tables answering two questions as one. These tests make all of it
    /// unrepeatable, using the RAW bytes from SWAPPER-K01.DSEG.</para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public sealed class SintranBitTableTests
    {
        [Test]
        public void Grow_is_8_9_10_and_nothing_else()
        {
            Assert.That(SintranBitTable.GrowPermit.Members(), Is.EqualTo(new[] { 8, 9, 10 }),
                "grow table 1000224744 = 00 E0 00 00 read as a post-indexed bi: elements counted "
                + "from the left, so the E0 at byte 1 is elements 8,9,10. LSB-first gives 13,14,15 "
                + "and a word-shift gives 21..23; both are WRONG.");
        }

        [Test]
        public void Allocate_on_touch_is_1_5_6_7_and_nothing_else()
        {
            Assert.That(SintranBitTable.AllocateOnTouch.Members(), Is.EqualTo(new[] { 1, 5, 6, 7 }),
                "install table 1000224770 = 47 00 00 00 (raw DSEG): 0x47 = 0100 0111 from the left "
                + "= elements 1,5,6,7.");
        }

        /// <summary>
        /// THE CONFLATION TEST. The two tables must disagree about at least one STATE, or a
        /// caller could use either and never notice. Measured segments make this concrete:
        /// STATE 7 allocates on touch but is NOT in the grow set, and STATE 9 (an NRF input) is in
        /// the grow set but does NOT allocate on touch. Neither table is a subset of the other.
        /// </summary>
        [Test]
        public void The_two_tables_answer_different_questions()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SintranBitTable.AllocateOnTouch.Contains(7), Is.True,
                    "STATE 7 is psn 12's, the segment that WORKS - it allocates on touch");
                Assert.That(SintranBitTable.GrowPermit.Contains(7), Is.False,
                    "...but STATE 7 is NOT in the grow set. Same state, opposite answers.");

                Assert.That(SintranBitTable.GrowPermit.Contains(9), Is.True,
                    "STATE 9 (an NRF input connected with AccessType 2) is in the grow set");
                Assert.That(SintranBitTable.AllocateOnTouch.Contains(9), Is.False);

                // STATE 0xA = 10 is the linker's / CONVERT-DOM's fresh output: grow set, so a
                // read of a page not yet written is 22B NO SUCH PAGE by the swapper's design.
                Assert.That(SintranBitTable.GrowPermit.Contains(10), Is.True);
                Assert.That(SintranBitTable.AllocateOnTouch.Contains(10), Is.False);

                // STATE 0xB = 11 is the failing segments' (psn 13 and 14): in NEITHER table.
                Assert.That(SintranBitTable.AllocateOnTouch.Contains(11), Is.False,
                    "STATE 0xB is psn 13/14's - not allocate-on-touch, which is why the fault "
                    + "goes to the file index");
                Assert.That(SintranBitTable.GrowPermit.Contains(11), Is.False);

                // 13,14,15 were the members under the wrong (LSB-first) reading: none is a member.
                Assert.That(SintranBitTable.GrowPermit.Contains(13), Is.False);
                Assert.That(SintranBitTable.GrowPermit.Contains(14), Is.False);
                Assert.That(SintranBitTable.GrowPermit.Contains(15), Is.False);
            });
        }

        /// <summary>
        /// A STATE nibble is 4 bits, so values outside a table must answer "no" rather than throw
        /// or wrap. An emulation must not crash because a guest handed it an odd number.
        /// </summary>
        [Test]
        public void Out_of_range_states_are_not_members_and_do_not_throw()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SintranBitTable.GrowPermit.Contains(-1), Is.False);
                Assert.That(SintranBitTable.GrowPermit.Contains(9999), Is.False);
                Assert.That(SintranBitTable.AllocateOnTouch.Contains(-1), Is.False);
                Assert.That(SintranBitTable.AllocateOnTouch.Contains(9999), Is.False);
            });
        }

        /// <summary>
        /// The existing decoder must agree with the table, so there is ONE answer to the
        /// grow question rather than two implementations that can drift apart.
        /// </summary>
        [Test]
        public void SwmsgDecode_agrees_with_the_grow_table()
        {
            for (int state = 0; state <= 15; state++)
            {
                Assert.That(SintranSwmsgDecode.IsGrowPermitted(state),
                    Is.EqualTo(SintranBitTable.GrowPermit.Contains(state)),
                    $"STATE {state}: the decoder and the table disagree - two implementations of "
                    + "one fact have drifted");
            }
        }
    }
}
