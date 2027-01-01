//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Hn RPGU reads the pages the instruction itself has used, also with paging off.
    /// </summary>
    /// <remarks>
    /// <para><b>The microprogram</b></para>
    /// 010617B fetches the operand as a word (the manual gives it as read, word) and 010621B shifts it 15 places left, so the operand is the page number
    /// divided by 16. 010571B and 010620B write 0 to the two process control registers, 010622B and 010627B load the two groups and 010623B gives their OR.
    /// <para><b>The board</b></para>
    /// Memory management, board 5005 (drawing 322505). Sheet 4: the page used memories 8B, 10B, 12B and 14B are selected by TSBE, and their write request RQW
    /// is IATOK and the strobe TSBFS. Sheet 3: TSBE is bit 4 of the process control register 10G, on when the bit is 0. Sheet 5: the flip-flop 27A that gives
    /// IATOK is held set while PON, paging on, is off. Sheet 6: TSBFS comes from the delay line 25A at every address, PON is not in it. So with paging off and
    /// 0 in the process control register every page that is addressed is marked.
    /// </remarks>
    [TestFixture]
    public sealed class PageUsedWithPagingOffTests
    {
        /// <summary>
        /// H1 RPGU with the group number as a word at B, with the program at 5000 hexadecimal (page 10) and B at 2000 hexadecimal (page 4).
        /// </summary>
        /// <param name="group">
        /// The group number.
        /// </param>
        /// <param name="pages">
        /// The bits of the group, one for each page.
        /// </param>
        /// <param name="zero">
        /// The flag Z.
        /// </param>
        [TestCase(0u, 0x410u, 0u)]
        [TestCase(1u, 0u, 0x20u)]
        public void ProgramAndOperandPagesAreMarked(uint group, uint pages, uint zero)
        {
            StringBuilder path = new StringBuilder();
            OracleState seed = new OracleState { P = 0x5000, B = 0x2000 };
            uint s1 = 0;
            OracleState after = OracleRunner.RunMicroOnly([0xFE, 0x8C, 0xC1, 0x00], seed, [new OracleRunner.MemCell(0x2000, 4, group)], [], out _, privileged: true,
                microInspect: cpu => s1 = cpu.Regs.S1, microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That(path.ToString(), Is.EqualTo("354 10614 10615 10617 10570 10571 10620 10621 10562 10563 10564 10565 10566 10567 10622 10625 10624 10626 10627 10630 10624 "
                + "10623 10606 10607 10610 10611 10612 10613 2327 2325 "));
            Assert.That(after.X[0], Is.EqualTo(pages));
            Assert.That(s1 & 0x20, Is.EqualTo(zero));
        }
    }
}
