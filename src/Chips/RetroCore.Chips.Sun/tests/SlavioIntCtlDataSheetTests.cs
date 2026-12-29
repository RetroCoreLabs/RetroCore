//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The SLAVIO interrupt controller checked against the NCR89C105 data sheet,
    /// "Interrupt Control" section (Table 6-23, Figures 6-8 to 6-12, Table 6-24).
    /// </summary>
    [TestFixture]
    public class SlavioIntCtlDataSheetTests
    {
        // Every defined field of the target mask register (Figure 6-12): bits 7..16
        // (SBus levels, K, S, E), 18..20 (SC, T, V), 22 (F) and 28..31 (M, I, ME, MA).
        private const uint DefinedMaskBits = 0xF05DFF80u;

        [Test]
        public void Reset_SetsEveryMaskBit()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;

            ic.Reset();

            Assert.That(ic.ReadMasterRegister(offset: 4), Is.EqualTo(DefinedMaskBits),
                "\"All pending interrupts are cleared, and all mask bits are set upon system reset\"");
        }

        [Test]
        public void Reset_ThenClearingOnlyMaskAll_StillHoldsEachSourceBack()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.WriteMasterRegister(offset: 8, value: 0x80000000u);   // clear Mask All only

            ic.SetIrq(18, true);                                       // SCSI

            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(0),
                "The SCSI mask bit is still set from reset, so the source must not reach the CPU");

            ic.WriteMasterRegister(offset: 8, value: 1u << 18);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(4), "Unmasked, SCSI interrupts at level 4 (Table 6-24)");
        }

        [Test]
        public void ProcessorPending_ShowsHardintAndSoftintBits()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;

            ic.SetIrq(18, true);                                       // SCSI, level 4
            ic.SetTimerIrq(true);                                      // processor counter, level 14
            ic.WriteCpuRegister(offset: 8, value: 1u << (16 + 3));    // SOFTINT.3

            uint pending = ic.ReadCpuRegister(offset: 0);

            Assert.That(pending, Is.EqualTo((1u << 4) | (1u << 14) | (1u << 19)),
                "Figure 6-8: HARDINT[15:1] in bits 15:1, one bit per requested level, and SOFTINT[15:1] in bits 31:17");
        }

        [Test]
        public void MaskAll_HidesTheHardintBits_ButNotTheSoftints()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;
            ic.SetIrq(15, true);                                       // serial, level 12
            ic.WriteCpuRegister(offset: 8, value: 1u << (16 + 5));    // SOFTINT.5

            ic.WriteMasterRegister(offset: 12, value: 0x80000000u);   // set Mask All

            Assert.That(ic.ReadCpuRegister(offset: 0), Is.EqualTo(1u << 21),
                "\"MA: Mask All interrupts. Writing a 1 disables all interrupts\" - software interrupts are not interrupt sources of the mask register");
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(5));
        }

        /// <summary>
        /// "Writing a 1 to ... the IC bit in the Interrupt Clear pseudoregister clears the
        /// associated interrupt": level 15 goes away although the module still holds its error line,
        /// and a new error raises it again.
        /// </summary>
        /// <remarks>
        /// The SPARCstation 4 PROM needs this: its level 15 handler saves the state, enables traps
        /// and only then reads the fault registers that release the line. A nested level 15 is
        /// answered with this write alone.
        /// </remarks>
        [Test]
        public void ProcessorClear_Ic_ClearsLevel15_WhileTheModuleErrorIsStillUp()
        {
            const int moduleError = 30;
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.Reset();
            ic.WriteMasterRegister(0x8, 0xFFFF_FFFFu);
            ic.SetIrq(moduleError, true);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(15));

            ic.WriteCpuRegister(4, 0x8000_8000u);

            Assert.That(ic.ComputeCurrentIpl(), Is.Zero, "cleared by IC");
            Assert.That(ic.ReadCpuRegister(0) & 0x8000u, Is.Zero, "HARDINT 15");
            Assert.That(ic.ReadMasterRegister(0) & (1u << moduleError), Is.Not.Zero, "ME shows the line, which is still up");

            ic.SetIrq(moduleError, false);
            ic.SetIrq(moduleError, true);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(15), "the next error");
        }

        // The power-on test in the boot PROM of the SPARCstation 10 and 20 (OBP 2.25, offset 0xD338)
        // sets every mask bit and expects F87FFFFF. A reset masks them all.
        [Test]
        public void MaskRegister_OfTheSuperSparcBoards_HoldsTheirBits()
        {
            SlavioIntCtl ic = new SlavioIntCtl(SlavioIntCtl.SuperSparcBoardMaskBits);
            Assert.That(ic.ReadMasterRegister(0x4), Is.EqualTo(0xF87F_FFFFu), "after a reset");
            ic.WriteMasterRegister(0x8, 0xFFFF_FFFFu);
            Assert.That(ic.ReadMasterRegister(0x4), Is.EqualTo(0u), "all cleared");
            ic.WriteMasterRegister(0xC, 0xFFFF_FFFFu);
            Assert.That(ic.ReadMasterRegister(0x4), Is.EqualTo(0xF87F_FFFFu), "all set");
        }

        // The memory controller (bit 28) and the bridge (bit 29) come in at level 15.
        [TestCase(28)]
        [TestCase(29)]
        public void TheErrorsOfTheSuperSparcBoards_AreLevel15(int source)
        {
            SlavioIntCtl ic = new SlavioIntCtl(SlavioIntCtl.SuperSparcBoardMaskBits);
            ic.WriteMasterRegister(0x8, 0xFFFF_FFFFu);
            ic.SetIrq(source, true);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(15));
        }
    }
}
