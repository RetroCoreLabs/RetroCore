//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using R = RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// The tables of the 82586 as its data sheet (231246) and reference manual (210891-002) draw them.
    /// </summary>
    [TestFixture]
    public class Intel82586RegsTests
    {
        /// <summary>
        /// Reference manual, section 3.1.1: SYSBUS at 0FFFFF6H and the ISCP address at 0FFFFFCH.
        /// </summary>
        [Test]
        public void InitializationRoot_IsAtItsFixedAddress()
        {
            Assert.That(R.SCP_ADDRESS + R.SCP_SYSBUS, Is.EqualTo(0xFF_FFF6));
            Assert.That(R.SCP_ADDRESS + R.SCP_ISCP_ADDRESS, Is.EqualTo(0xFF_FFFC));
        }

        /// <summary>
        /// The words of each table follow each other, in the order of the drawings.
        /// </summary>
        [Test]
        public void Words_StandInTheOrderOfTheDrawings()
        {
            Assert.That(new[] { R.ISCP_BUSY, R.ISCP_SCB_OFFSET, R.ISCP_SCB_BASE }, Is.EqualTo(new[] { 0, 2, 4 }), "3.1.2");
            int[] scb =
            {
                R.SCB_STATUS, R.SCB_COMMAND, R.SCB_CBL_OFFSET, R.SCB_RFA_OFFSET, R.SCB_CRCERRS, R.SCB_ALNERRS, R.SCB_RSCERRS,
                R.SCB_OVRNERRS,
            };
            Assert.That(scb, Is.EqualTo(new[] { 0, 2, 4, 6, 8, 10, 12, 14 }), "page 1-12");
            Assert.That(new[] { R.CB_STATUS, R.CB_COMMAND, R.CB_LINK_OFFSET, R.CB_PARAMETERS }, Is.EqualTo(new[] { 0, 2, 4, 6 }));
            Assert.That(new[] { R.TRANSMIT_TBD_OFFSET, R.TRANSMIT_DESTINATION_ADDRESS, R.TRANSMIT_LENGTH_FIELD }, Is.EqualTo(new[] { 6, 8, 14 }), "page 1-19");
            Assert.That(new[] { R.TBD_EOF_ACT_COUNT, R.TBD_NEXT_BD_OFFSET, R.TBD_BUFFER_ADDRESS }, Is.EqualTo(new[] { 0, 2, 4 }), "page 1-20");
            Assert.That(new[] { R.FD_STATUS, R.FD_COMMAND, R.FD_LINK_OFFSET, R.FD_RBD_OFFSET }, Is.EqualTo(new[] { 0, 2, 4, 6 }), "page 1-26");
            Assert.That(new[] { R.RBD_STATUS, R.RBD_NEXT_BD_OFFSET, R.RBD_BUFFER_ADDRESS, R.RBD_EL_SIZE }, Is.EqualTo(new[] { 0, 2, 4, 8 }), "page 1-27");
        }

        /// <summary>
        /// The bits of each word, in the order of the drawings, from bit 15 down.
        /// </summary>
        [Test]
        public void Bits_StandInTheOrderOfTheDrawings()
        {
            int[] four = { 0x8000, 0x4000, 0x2000, 0x1000 };
            Assert.That(new int[] { R.SCB_CX, R.SCB_FR, R.SCB_CNA, R.SCB_RNR }, Is.EqualTo(four), "page 1-13");
            Assert.That(new int[] { R.ACK_CX, R.ACK_FR, R.ACK_CNA, R.ACK_RNR }, Is.EqualTo(four), "page 1-13");
            Assert.That(R.SCB_CX | R.SCB_FR | R.SCB_CNA | R.SCB_RNR, Is.EqualTo(R.SCB_EVENTS));
            Assert.That(new int[] { R.CB_C, R.CB_B, R.CB_OK, R.CB_A }, Is.EqualTo(four), "page 1-14");
            Assert.That(new int[] { R.CB_EL, R.CB_S, R.CB_I, R.CB_CMD_MASK }, Is.EqualTo(new[] { 0x8000, 0x4000, 0x2000, 7 }), "page 1-14");
            Assert.That(new int[] { R.TBD_EOF, R.TBD_ACT_COUNT_MASK }, Is.EqualTo(new[] { 0x8000, 0x3FFF }), "page 1-20");
            Assert.That(new int[] { R.FD_C, R.FD_B, R.FD_OK, R.FD_EL, R.FD_S }, Is.EqualTo(new[] { 0x8000, 0x4000, 0x2000, 0x8000, 0x4000 }), "page 1-26");
            Assert.That(new int[] { R.RBD_EOF, R.RBD_F, R.RBD_ACT_COUNT_MASK, R.RBD_EL, R.RBD_SIZE_MASK }, Is.EqualTo(new[] { 0x8000, 0x4000, 0x3FFF, 0x8000, 0x3FFF }), "page 1-27");
        }

        /// <summary>
        /// The numbers in the fields of the SCB (page 1-13) and the command numbers (page 1-14 on).
        /// </summary>
        [Test]
        public void Fields_HaveTheirNumbers()
        {
            int[] cus = { R.CUS_IDLE, R.CUS_SUSPENDED, R.CUS_ACTIVE, R.CUS_MASK };
            int[] rus = { R.RUS_IDLE, R.RUS_SUSPENDED, R.RUS_NO_RESOURCES, R.RUS_READY, R.RUS_MASK };
            int[] cuc = { R.CUC_NOP, R.CUC_START, R.CUC_RESUME, R.CUC_SUSPEND, R.CUC_ABORT, R.CUC_MASK };
            int[] ruc = { R.RUC_NOP, R.RUC_START, R.RUC_RESUME, R.RUC_SUSPEND, R.RUC_ABORT, R.RUC_MASK };
            Assert.That(cus, Is.EqualTo(new[] { 0 << 8, 1 << 8, 2 << 8, 7 << 8 }));
            Assert.That(rus, Is.EqualTo(new[] { 0 << 4, 1 << 4, 2 << 4, 4 << 4, 7 << 4 }));
            Assert.That(cuc, Is.EqualTo(new[] { 0 << 8, 1 << 8, 2 << 8, 3 << 8, 4 << 8, 7 << 8 }));
            Assert.That(ruc, Is.EqualTo(new[] { 0 << 4, 1 << 4, 2 << 4, 3 << 4, 4 << 4, 7 << 4 }));
            Assert.That(R.SCB_RESET, Is.EqualTo(1 << 7));

            int[] commands =
            {
                R.CMD_NOP, R.CMD_IA_SETUP, R.CMD_CONFIGURE, R.CMD_MC_SETUP, R.CMD_TRANSMIT, R.CMD_TDR, R.CMD_DUMP, R.CMD_DIAGNOSE,
            };
            Assert.That(commands, Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }));
        }
    }
}
