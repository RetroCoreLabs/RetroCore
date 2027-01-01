//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Which status a trap handler can give back with RETT (ND-05.009.4 6.4 and 13.11; ND-500 microprogram 011737B to 012024B, ND-5000 014347B to
    /// 014516B).
    /// </summary>
    /// <remarks>
    /// ENTT writes the status in the frame, where the handler may change it, and once more outside the frame. RETT puts the two together.
    /// The program here is one NEG that overflows, a handler that is ENTT and RETT, and a change to the frame in between.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Trap")]
    public class TestND500_RettStatus : ND500InstructionTestBase
    {
        private const uint HandlerTable = 0x6000;
        private const uint Frame = HandlerTable + 256;
        private const uint Handler = 0x7000;
        private const uint StatusInFrame = Frame + 88;
        private const uint Status2InFrame = Frame + 92;

        private uint WordAt(uint address) => (uint)(mem.ReadMemory(address) << 24 | mem.ReadMemory(address + 1) << 16 | mem.ReadMemory(address + 2) << 8 | mem.ReadMemory(address + 3));

        private void EnterTheHandler(Nd500Generation generation, uint status)
        {
            cpu.Generation = generation;
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x90, 0x90 });                          // W1 NEG, twice
            WriteInstruction(Handler, new byte[] { 0xBC, 0xCD, 0x7F, 0xCD, 0x7F, 0x83 });            // ENTT, RETT
            WriteWord(HandlerTable + 9 * 4, Handler);
            regs.THA = HandlerTable;
            regs.OTE1 = 1u << 9;
            regs.TOS = 0x9000;
            regs.ST.ST1 = status;
            regs.ST.ST2 = 0x40;
            regs.I1 = 0x80000000;            // its negation overflows
            regs.PC = TEST_CODE_ADDRESS;
            cpu.ExecuteOne();
            Assert.That(regs.PC, Is.EqualTo(Handler), "the trap is given to the handler");
            cpu.ExecuteOne();
            Assert.That(regs.B, Is.EqualTo(Frame), "ENTT has made the frame");
        }

        /// <summary>
        /// A handler can set K and take a status bit away, but it cannot give its program privilege or turn process switching off, nor change ST2.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void OnlySomeBitsComeFromTheFrame(Nd500Generation generation)
        {
            EnterTheHandler(generation, 1u << 13);
            uint inFrame = WordAt(StatusInFrame);
            WriteWord(StatusInFrame, (inFrame | 1u << 1 | 1u << 4 | 1u << 8) & ~(1u << 13));
            WriteWord(Status2InFrame, 0x3F);
            cpu.ExecuteOne();

            Assert.Multiple(() =>
            {
                Assert.That(regs.PC, Is.EqualTo(TEST_CODE_ADDRESS + 1), "on after the instruction that trapped");
                Assert.That(regs.ST.ST1 & (1u << 1), Is.Zero, "privilege");
                Assert.That(regs.ST.ST1 & (1u << 4), Is.Zero, "process switch disabled");
                Assert.That(regs.ST.ST1 & (1u << 8), Is.Not.Zero, "K");
                Assert.That(regs.ST.ST1 & (1u << 13), Is.Zero, "the bit taken away");
                Assert.That(regs.ST.ST2, Is.EqualTo(0x40u), "ST2");
            });
        }

        /// <summary>
        /// "Setting a trap bit will cause a new trap immediately on return" (6.4).
        /// </summary>
        [Test]
        public void ATrapBitSetInTheFrame_GivesTheTrapAgain()
        {
            EnterTheHandler(Nd500Generation.ND500, 0);
            WriteWord(StatusInFrame, WordAt(StatusInFrame) | 1u << 9);
            cpu.ExecuteOne();
            Assert.That(regs.PC, Is.EqualTo(Handler));
        }

        /// <summary>
        /// RETT does not ask whether a handler is active: it loads from B, and the trap enables stay as they are.
        /// </summary>
        [Test]
        public void WithoutAHandler_TheRegistersAreLoaded()
        {
            EnterTheHandler(Nd500Generation.ND500, 0);
            cpu.GetPCB((byte)regs.CAD).InsideTrapHandler = false;
            regs.OTE1 = 0x1000;
            cpu.ExecuteOne();
            Assert.That(regs.PC, Is.EqualTo(TEST_CODE_ADDRESS + 1));
            Assert.That(regs.OTE1, Is.EqualTo(0x1000u));
        }

        /// <summary>
        /// The ND-500 keeps the status in the register block of the process (270B, 274B), so it is still there when another process has run meanwhile.
        /// </summary>
        [Test]
        public void TheKeptStatus_FollowsTheProcess()
        {
            const uint Block = 0x5000;
            WriteWord(Block, TEST_CODE_ADDRESS);
            WriteWord(Block + 0xB8, 0x12);
            WriteWord(Block + 0xBC, 0x40);
            Assert.That(cpu.StartProcessFromContextBlock(Block, run: false), Is.True);
            Assert.That(cpu.GetPCB((byte)regs.CED).KeptST1, Is.EqualTo(0x12u));

            cpu.GetPCB((byte)regs.CED).KeptST1 = 0x10;
            cpu.SaveProcessContextBlock(Block);
            Assert.That(WordAt(Block + 0xB8), Is.EqualTo(0x10u));
            Assert.That(WordAt(Block + 0xBC), Is.EqualTo(0x40u));
        }
    }
}
