//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The two addresses that a trap handler gets: that of the instruction with the trap condition ("trapping P") and that of the instruction to go on
    /// with (saved P); ND-05.009.4, 6.4. They are the same for a trap handled before or during the instruction, and saved P is the next instruction
    /// for one handled after it. Which it is stands for each trap in table 10.
    /// </summary>
    /// <remarks>
    /// The microprogram differs from table 10 in three: 011052B has the illegal index (26, "during") and the programmed trap (29, "before") among those
    /// after the instruction, and 011062B has the error with the process switch disabled (31, "after") among those before it. A trap in the
    /// entry point instruction of a subroutine gives the CALL: 002344B puts it in saved P, and it stays there until the entry is done.
    /// Not here: 36 to 41, which are reported to the ND-100.
    /// </remarks>
    [TestFixture]
    public sealed class TrapAddressesTests
    {
        private const uint Program = OracleRunner.Program;
        private const uint First = Program + 2;             // the instruction under test: after W4 := 5
        private const uint Target = Program + 0x20;
        private const uint Local = 0x2000;
        private const uint Data = Local + 8;                // B.8
        private const uint TrapHandlers = 0x3000;
        private const uint Frame = TrapHandlers + 0x100;
        private const uint Handler = 0x3400;

        private static TestCaseData Trap(int number, string name, byte[] code, uint trapping, uint saved, uint low = 0, uint high = 0)
        {
            return new TestCaseData(number, code, trapping, saved, low, high).SetArgDisplayNames($"{number} {name}");
        }

        private static IEnumerable<TestCaseData> Traps()
        {
            // After the instruction.
            yield return Trap(9, "overflow", [0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF], First, First + 6);
            yield return Trap(11, "invalid operation, F1 SQRT -1.0", [0xFC, 0xD4, 0xCF, 0xC0, 0x40, 0, 0], First, First + 7);
            yield return Trap(11, "invalid operation, F1 SQRT F2, and then W INCR DESC(abs)(W1)", [0x11, 0xCF, 0xC0, 0x40, 0, 0, 0xFC, 0xD4, 0xD1, 0x4F, 0xF0, 0xC4, 0, 0, 0x20, 0x21], First + 6, First + 9);
            yield return Trap(11, "invalid operation, F1 SQRT F2, and then NOOP", [0x11, 0xCF, 0xC0, 0x40, 0, 0, 0xFC, 0xD4, 0xD1, 0x03], First + 6, First + 9);
            yield return Trap(12, "divide by zero", [0x78, 0x00], First, First + 2);
            yield return Trap(13, "floating underflow", [0x10, 0xCF, 0, 0x40, 0, 0, 0x70, 0xCF, 0, 0x40, 0, 0], First + 6, First + 12);
            yield return Trap(14, "floating overflow", [0x10, 0xCF, 0x7F, 0xC0, 0, 0, 0x70, 0xCF, 0x7F, 0xC0, 0, 0], First + 6, First + 12);
            yield return Trap(15, "BCD overflow, PSHIFT of 1234 to 3 digits", [0xFE, 0xB2, 0x44, 0x46], First, First + 4);
            yield return Trap(16, "illegal operand value, W LOOP with step 0", [0xFD, 0x2F, 0x42, 0x00, 0x05, 0x10], First, First + 6);
            yield return Trap(17, "single instruction", [0x0D, 0x05], Program, First);
            yield return Trap(18, "branch", [0xC0, 0x1E], First, Target);
            yield return Trap(19, "call", [0xC3, 0, 0, 0x50, 0x20, 0], First, Target + 2);
            yield return Trap(21, "address trap fetch", [0x0D, 0x05], First, First + 2, First - 1, First + 1);
            yield return Trap(22, "address trap read", [0x0C, 0x42], First, First + 2, Data - 1, Data + 1);
            yield return Trap(23, "address trap write", [0x20, 0x42], First, First + 2, Data - 1, Data + 1);
            yield return Trap(24, "address zero", [0x0C, 0xC4, 0, 0, 0, 0], First, First + 6);

            yield return Trap(26, "illegal index, W1 LIND 11,0,10", [0xAC, 0x0B, 0x00, 0x0A], First, First + 4);
            yield return Trap(29, "programmed trap, ST1 := bit 29", [0xFD, 0xB9, 0xCF, 0x20, 0, 0, 0], First, First + 7);
            yield return Trap(30, "process switch disabled too long: SOLO ; GO to itself", [0xFE, 0x00, 0xC0, 0x00], First + 2, First + 2);

            // Before or during the instruction.
            yield return Trap(20, "breakpoint", [0x02], First, First);
            yield return Trap(25, "descriptor range", [0x0C, 0xF2, 0x42], First, First);
            yield return Trap(27, "stack overflow in ENTS", [0xC3, 0, 0, 0x50, 0x20, 0], First, First);
            yield return Trap(28, "stack underflow", [0x80], First, First);
            yield return Trap(31, "error with the process switch disabled", [0x0D, 0x05], Program, Program);
            yield return Trap(33, "the highest number goes first: SOLO ; an illegal code, also 31", [0xFE, 0x00, 0x00], First + 2, First + 2);
            yield return Trap(32, "index scaling", [0x0C, 0xE2, 0x00], First, First);
            yield return Trap(33, "illegal instruction code", [0x00], First, First);
            yield return Trap(34, "illegal operand specifier, W1 =: 5", [0x20, 0x05], First, First);
            yield return Trap(35, "instruction sequence, ENTS without a call", [0xB8, 0x14], First, First);

            // The call has already gone to its target, which is no entry point. AM#36 holds the address of the call (002341B, 002342B), and the trap routine
            // takes P from there (011075B, 011076B).
            yield return Trap(35, "instruction sequence, CALL to W4 := 5", [0xC3, 0, 0, 0x50, 0x22, 0], First, First);
            yield return Trap(35, "instruction sequence, CALLG to W4 := 5", [0xB5, 0xCF, 0, 0, 0x50, 0x22, 0], First, First);
        }

        /// <summary>
        /// The instruction raises the condition with its trap enabled, and the handler runs: ENTT 10,20 ; W1 := 26 ; GO to itself.
        /// </summary>
        /// <param name="number">
        /// The number of the trap, table 10.
        /// </param>
        /// <param name="code">
        /// The instructions after W4 := 5.
        /// </param>
        /// <param name="trapping">
        /// Trapping P.
        /// </param>
        /// <param name="saved">
        /// Saved P.
        /// </param>
        /// <param name="low">
        /// The low limit for the address traps.
        /// </param>
        /// <param name="high">
        /// The high limit.
        /// </param>
        [TestCaseSource(nameof(Traps))]
        public void Addresses(int number, byte[] code, uint trapping, uint saved, uint low, uint high)
        {
            byte[] all = Prepare(number, code, out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out _);
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(Frame + 20, 4, 0), new OracleRunner.MemCell(Frame + 24, 4, 0)];
            uint[] cells = [];
            OracleState after = new OracleState();
            Assert.DoesNotThrow(() => after = OracleRunner.RunMicroOnly(all, seed, memory, check, out cells, microCompletions: 400, budgetOverride: 4000,
                microSetup: cpu =>
                {
                    cpu.Regs.Te = enable1;
                    if (number == 31)
                    {
                        cpu.Regs.S1 |= enable1;             // on before the first instruction, as in TST23 of the hardware test program
                    }

                    cpu.Regs.Ll = low;
                    cpu.Regs.Hl = high;
                }));
            Assert.That((cells[0], cells[1], after.X[0]), Is.EqualTo((trapping, saved, 26u)), $"trapping P {cells[0]:X}, saved P {cells[1]:X}");
        }

        /// <summary>
        /// The ordinary processor gives the handler the same two addresses.
        /// </summary>
        /// <param name="number">
        /// The number of the trap, table 10.
        /// </param>
        /// <param name="code">
        /// The instructions after W4 := 5.
        /// </param>
        /// <param name="trapping">
        /// Trapping P.
        /// </param>
        /// <param name="saved">
        /// Saved P.
        /// </param>
        /// <param name="low">
        /// The low limit for the address traps.
        /// </param>
        /// <param name="high">
        /// The high limit.
        /// </param>
        [TestCaseSource(nameof(Traps))]
        public void Addresses_OrdinaryProcessor(int number, byte[] code, uint trapping, uint saved, uint low, uint high)
        {
            byte[] all = Prepare(number, code, out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out uint enable2);
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(Frame + 20, 4, 0), new OracleRunner.MemCell(Frame + 24, 4, 0)];

            // The handler ends in a loop, so a number of instructions that is larger than needed does no harm. The time-out counts instructions.
            OracleState after = OracleRunner.RunFunctionalOnly(all, seed, memory, check, out uint[] cells, functionalInstructions: 400, functionalSetup: cpu =>
            {
                cpu.regs.OTE1 = enable1;
                cpu.regs.OTE2 = enable2;
                cpu.regs.LL = low;
                cpu.regs.HL = high;
                if (number == 31)
                {
                    cpu.regs.ST.DE = true;
                }
            });
            Assert.That((cells[0], cells[1], after.X[0]), Is.EqualTo((trapping, saved, 26u)), $"trapping P {cells[0]:X}, saved P {cells[1]:X}");
        }

        /// <summary>
        /// The memory management board keeps the address of the last data access, also with paging off: drawing 5005, sheet 6, makes the clock LACL from the address strobe alone. The real address is
        /// half of it (TST05 of ND-30.013.02, 12.4.3).
        /// </summary>
        /// <param name="code">
        /// Code byte of W2 := or W2 =:, with operand B.12.
        /// </param>
        [TestCase((byte)0x0D)]
        [TestCase((byte)0x21)]
        public void DataAccess_LeavesItsAddress(byte code)
        {
            uint logical = 0;
            uint real = 0;
            OracleRunner.RunMicroOnly([code, 0x43], new OracleState { B = Local }, null, null, out _, microInspect: cpu =>
            {
                logical = cpu.Regs.Dmm.LAddr;
                real = cpu.Regs.Dmm.RAddr;
            });
            Assert.That((logical, real), Is.EqualTo((Local + 12, (Local + 12) / 2)));
        }

        /// <summary>
        /// The word at B+16 of the frame is 0. 011027B takes the address of the last data access (DLADDR) and 011245B keeps it in the process block, but 011263B to 011270B make it 0 again for every
        /// number but 36, which never gets to a handler (011606B). The manual has the constant 62B there.
        /// </summary>
        /// <param name="number">
        /// The number of the trap.
        /// </param>
        /// <param name="code">
        /// The instructions: a load or store with operand B.12, then the one with the trap.
        /// </param>
        [TestCase(9, new byte[] { 0x0D, 0x43, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF })]
        [TestCase(9, new byte[] { 0x21, 0x43, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF })]
        [TestCase(12, new byte[] { 0x0D, 0x43, 0x78, 0x00 })]
        [TestCase(33, new byte[] { 0x0D, 0x43, 0x00 })]
        [TestCase(33, new byte[] { 0x21, 0x43, 0x00 })]
        public void NoDataAddressInTheFrame(int number, byte[] code)
        {
            byte[] all = Prepare(number, code, out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out _);
            OracleState after = OracleRunner.RunMicroOnly(all, seed, memory, [new OracleRunner.MemCell(Frame + 16, 4, 0)], out uint[] cells, microCompletions: 400, budgetOverride: 4000,
                microSetup: cpu => cpu.Regs.Te = enable1);
            Assert.That((cells[0], after.X[0]), Is.EqualTo((0u, 26u)));
        }

        /// <summary>
        /// The four returns are branches too (trap 18): trapping P is the return, saved P the address after the call. They are also when that address is the next one in the program
        /// (DESMODUR, TRAP-3, the RET at 45623B).
        /// </summary>
        /// <param name="code">
        /// RET, RETK, RETB or RETBK, or JUMPG 2100H, or GO to the instruction after it.
        /// </param>
        /// <param name="target">
        /// The address in the frame, and at 2100H.
        /// </param>
        [TestCase(new byte[] { 0x80 }, TestName = "BranchTrapAtAReturn_RET")]
        [TestCase(new byte[] { 0x81 }, TestName = "BranchTrapAtAReturn_RETK")]
        [TestCase(new byte[] { 0xFE, 0x1C }, TestName = "BranchTrapAtAReturn_RETB")]
        [TestCase(new byte[] { 0xFE, 0x1D }, TestName = "BranchTrapAtAReturn_RETBK")]
        [TestCase(new byte[] { 0x80 }, First + 1, TestName = "BranchTrapAtAReturn_RET_ToTheNextInstruction")]
        [TestCase(new byte[] { 0x80 }, First, TestName = "BranchTrapAtAReturn_RET_ToItself")]
        [TestCase(new byte[] { 0xFE, 0x1C }, First + 2, TestName = "BranchTrapAtAReturn_RETB_ToTheNextInstruction")]
        [TestCase(new byte[] { 0xB4, 0xC4, 0, 0, 0x21, 0 }, First + 6, TestName = "BranchTrapAtAReturn_JUMPG_ToTheNextInstruction")]
        [TestCase(new byte[] { 0xC0, 0x02 }, First + 2, TestName = "BranchTrapAtAReturn_GO_ToTheNextInstruction")]
        public void BranchTrapAtAReturn(byte[] code, uint target = Target)
        {
            byte[] all = Prepare(18, code, out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out _);
            // The frame: B of the caller, the return address, SP and the size of the element (3), which RETB puts back in the list of the heap.
            OracleRunner.MemCell[] frame = [new(Local, 4, 0x2800), new(Local + 4, 4, target), new(Local + 8, 4, 0x2900), new(Local + 12, 4, 3), new(0x2100, 4, target)];
            OracleState after = OracleRunner.RunMicroOnly(all, seed, [.. memory, .. frame], [new OracleRunner.MemCell(Frame + 20, 4, 0), new OracleRunner.MemCell(Frame + 24, 4, 0)], out uint[] cells,
                microCompletions: 400, budgetOverride: 4000, microSetup: cpu => cpu.Regs.Te = enable1);
            Assert.That((cells[0], cells[1], after.X[0]), Is.EqualTo((First, target, 26u)));
        }

        /// <summary>
        /// The descriptor of an instruction is read inside the limit area, and the index is outside the descriptor. The frame has the address trap bit as well, because it belongs to the
        /// instruction that trapped. The bit of the trap itself is taken away.
        /// </summary>
        /// <param name="next">
        /// The instruction, which comes after F1 SQRT F2, with F2 = -1.0.
        /// </param>
        /// <param name="afterReturn">
        /// True when SQRT traps, and its handler sets the limits and the enable register and starts the instruction with RETT.
        /// </param>
        /// <remarks>
        /// Source: DESMODUR, TRAP-2, the instruction at 31236B with only the descriptor trap enabled.
        /// </remarks>
        [TestCase(new byte[] { 0x4F, 0xF0, 0xC4, 0, 0, 0x20, 0x21 }, false, Description = "W INCR DESC(2021H)(W1)")]
        [TestCase(new byte[] { 0x0D, 0xF0, 0xC4, 0, 0, 0x20, 0x21 }, false, Description = "W2 := DESC(2021H)(W1)")]
        [TestCase(new byte[] { 0x4F, 0xF0, 0xC4, 0, 0, 0x20, 0x21 }, true, Description = "W INCR DESC(2021H)(W1)")]
        [TestCase(new byte[] { 0x0D, 0xF0, 0xC4, 0, 0, 0x20, 0x21 }, true, Description = "W2 := DESC(2021H)(W1)")]
        public void DescriptorTrap_KeepsTheAddressTrapOfItsOwnRead(byte[] next, bool afterReturn)
        {
            const uint FirstHandler = 0x5100;
            const uint InvalidOperation = 1u << 11;
            byte[] code = [0x11, 0xCF, 0xC0, 0x40, 0, 0, 0xFC, 0xD4, 0xD1, .. next];
            byte[] all = Prepare(25, code, out OracleState seed, out OracleRunner.MemCell[] memory, out uint descriptorTrap, out _);
            seed.X[0] = 1;
            OracleRunner.MemCell[] cells =
            [
                .. memory, new(0x74, 4, descriptorTrap | InvalidOperation), new(0x2020, 4, 0), new(0x2024, 4, 0x01000000), new(0x2028, 4, 0), new(TrapHandlers + 11 * 4, 4, FirstHandler),
                // ENTT 10H,20H ; LL:= 2020H ; HL:= 2021H ; LL=: B.68H ; HL=: B.6CH ; W CLR B.58H ; OTE1:= 2000000H ; RETT. The return takes LL, HL and ST1 from the frame.
                new(FirstHandler, 4, 0xBC1020FD), new(FirstHandler + 4, 4, 0xB8CF0000), new(FirstHandler + 8, 4, 0x2020FDB7), new(FirstHandler + 12, 4, 0xCF000020),
                new(FirstHandler + 16, 4, 0x21FDC25A), new(FirstHandler + 20, 4, 0xFDC15B4A), new(FirstHandler + 24, 4, 0x56FDBBCF), new(FirstHandler + 28, 4, 0x02000000),
                new(FirstHandler + 32, 4, 0x83030303),
            ];
            OracleState after = OracleRunner.RunMicroOnly(all, seed, cells, [new(Frame + 20, 4, 0), new(Frame + 88, 4, 0)], out uint[] frame, microCompletions: 400, budgetOverride: 6000,
                microSetup: cpu =>
                {
                    cpu.Regs.Te = afterReturn ? InvalidOperation : descriptorTrap;
                    cpu.Regs.Ll = afterReturn ? 0u : 0x2020;
                    cpu.Regs.Hl = afterReturn ? 0u : 0x2021;
                });
            const uint Conditions = (uint)(S1Status.DescriptorRange | S1Status.AddressTrapRead);
            Assert.That((frame[0], frame[1] & Conditions, after.X[0]), Is.EqualTo((First + 9, (uint)S1Status.AddressTrapRead, 26u)), $"trapping P {frame[0]:X}, ST1 {frame[1]:X8}");
        }

        /// <summary>
        /// RET with B = 0 and a previous B of 0 meets several trap conditions: stack underflow, address zero, branch, and the address traps when the limits are around it. Each of them gets its
        /// handler when it alone is enabled.
        /// </summary>
        /// <param name="number">
        /// The number of the trap that is enabled.
        /// </param>
        /// <param name="low">
        /// The low limit.
        /// </param>
        /// <param name="high">
        /// The high limit.
        /// </param>
        /// <remarks>
        /// Source: DESMODUR, TRAP-3, the instruction at 45623B and its table. The limits 782CH and 0 watch address 0 alone.
        /// </remarks>
        [TestCase(28, 0u, 0u)]
        [TestCase(24, 0u, 0u)]
        [TestCase(18, 0u, 0u)]
        [TestCase(21, First - 1, First)]
        [TestCase(22, 0x782Cu, 0u)]
        [TestCase(22, 3u, 4u)]
        public void ReturnFromTheLastFrame(int number, uint low, uint high)
        {
            byte[] all = Prepare(number, [0x80], out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out _);
            seed.B = 0;
            OracleState after = OracleRunner.RunMicroOnly(all, seed, [.. memory, new(0, 4, 0), new(4, 4, Target)],
                [new(Frame + 20, 4, 0), new(Frame + 24, 4, 0), new(Frame + 88, 4, 0)], out uint[] frame, microCompletions: 400, budgetOverride: 6000,
                microSetup: cpu =>
                {
                    cpu.Regs.Te = enable1;
                    cpu.Regs.Ll = low;
                    cpu.Regs.Hl = high;
                    cpu.Regs.WatchesOutsideLimits = high < low;
                });
            uint restart = number == 28 ? First : Target;
            Assert.That((frame[0], frame[1], after.X[0]), Is.EqualTo((First, restart, 26u)), $"ST1 {frame[2]:X8}, trapping P {frame[0]:X}, saved P {frame[1]:X}");
        }

        /// <summary>
        /// The handler returns with RETT, and the instruction that trapped after it was done does not trap a second time: ENTT 10,20 ; W INCR 2200H ; RETT.
        /// </summary>
        /// <param name="next">
        /// The instruction after F1 SQRT F2, with F2 = -1.0.
        /// </param>
        [TestCase(new byte[] { 0x4F, 0xF0, 0xC4, 0, 0, 0x20, 0x21 }, Description = "W INCR DESC(2021H)(W1), the element is at address 0")]
        [TestCase(new byte[] { 0x4F, 0xC4, 0, 0, 0x21, 0 }, Description = "W INCR 2100H")]
        [TestCase(new byte[] { 0x03 }, Description = "NOOP")]
        public void TheHandlerReturns_OneTrap(byte[] next)
        {
            byte[] code = [0x11, 0xCF, 0xC0, 0x40, 0, 0, 0xFC, 0xD4, 0xD1, .. next];
            byte[] all = Prepare(11, code, out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out _);
            seed.X[0] = 0;
            OracleRunner.MemCell[] cells = [.. memory, new(Handler, 4, 0xBC10204F), new(Handler + 4, 4, 0xC4000022), new(Handler + 8, 4, 0x00830303), new(0x2020, 4, 0), new(0x2024, 4, 0x01000000)];
            OracleState after = OracleRunner.RunMicroOnly(all, seed, cells, [new OracleRunner.MemCell(0x2200, 4, 0)], out uint[] count, microCompletions: 8, budgetOverride: 4000,
                microSetup: cpu => cpu.Regs.Te = enable1);
            Assert.That((count[0], after.X[3]), Is.EqualTo((1u, 5u)));
        }

        /// <summary>
        /// ST1 := 2100H, ST1 =: 2110H with the fetch trap (21) enabled, and an area that holds the first byte of the second instruction only as its high limit: the trap belongs to the
        /// second instruction. That the first one puts the status bit of the trap on makes no difference.
        /// </summary>
        /// <param name="status">
        /// What the first instruction puts in ST1.
        /// </param>
        /// <remarks>
        /// Source: DESMODUR, ERBE-ENTT, the fragment at 41D9H for the ND-500/1.
        /// </remarks>
        [TestCase(0x000001E0u)]
        [TestCase(0x002001E0u)]
        public void FetchTrapAtTheHighLimit(uint status)
        {
            byte[] all = Prepare(21, [0xFD, 0xB9, 0xC4, 0, 0, 0x21, 0, 0xFD, 0xC3, 0xC4, 0, 0, 0x21, 0x10], out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out _);
            OracleState after = OracleRunner.RunMicroOnly(all, seed, [.. memory, new(0x2100, 4, status)], [new(Frame + 20, 4, 0), new(Frame + 24, 4, 0)], out uint[] frame, microCompletions: 400,
                budgetOverride: 6000, microSetup: cpu =>
                {
                    cpu.Regs.Te = enable1;
                    cpu.Regs.Ll = First;
                    cpu.Regs.Hl = First + 7;
                });
            Assert.That((frame[0], frame[1], after.X[0]), Is.EqualTo((First + 7, First + 14, 26u)));
        }

        /// <summary>
        /// Without a jump there is no branch trap: JUMPG with an index outside its descriptor goes on with the next instruction (13.2), and so does IF K RET without K.
        /// </summary>
        /// <param name="code">
        /// The instruction.
        /// </param>
        /// <param name="after1">
        /// W1 afterwards. The handler would have put 26 there.
        /// </param>
        [TestCase(new byte[] { 0xB4, 0xF0, 0xC4, 0, 0, 0x21, 0x10 }, 6u, Description = "JUMPG DESC(2110H)(W1), which counts W1")]
        [TestCase(new byte[] { 0x9D }, 5u, Description = "IF K RET")]
        public void NoJump_NoBranchTrap(byte[] code, uint after1)
        {
            byte[] all = Prepare(18, code, out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out _);
            seed.X[0] = 5;
            OracleState after = OracleRunner.RunMicroOnly(all, seed, [.. memory, new(0x2110, 4, 2), new(0x2114, 4, 0x2100)], null, out _, microCompletions: 3, budgetOverride: 4000,
                microSetup: cpu => cpu.Regs.Te = enable1);
            Assert.That(after.X[0], Is.EqualTo(after1), "no handler has run");
        }

        /// <summary>
        /// Makes the program, the registers and the memory for one trap.
        /// </summary>
        /// <param name="number">
        /// The number of the trap.
        /// </param>
        /// <param name="code">
        /// The instructions after W4 := 5.
        /// </param>
        /// <param name="seed">
        /// The registers at the start.
        /// </param>
        /// <param name="memory">
        /// The memory at the start, with the handler.
        /// </param>
        /// <param name="enable1">
        /// The first trap enable register.
        /// </param>
        /// <param name="enable2">
        /// The second one.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        private static byte[] Prepare(int number, byte[] code, out OracleState seed, out OracleRunner.MemCell[] memory, out uint enable1, out uint enable2)
        {
            byte[] all = new byte[0x40];
            for (int i = 0; i < all.Length; i += 2)
            {
                all[i] = 0x0F;                              // W4 := 5
                all[i + 1] = 0x05;
            }

            code.CopyTo(all, 2);
            byte[] entry = number == 27 ? [0xB8, 0xCF, 0x00, 0x10, 0x00, 0x00] : [0xB8, 0x14];        // ENTS, too large or 20 bytes
            entry.CopyTo(all, 0x20);

            enable1 = number < 32 ? 1u << number : 0;
            enable2 = number < 32 ? 0 : 1u << (number - 32);
            seed = new OracleState { B = Local, Tos = 0x7000, Tha = TrapHandlers };
            seed.X[0] = 0x7FFFFFFF;
            seed.X[2] = 0x40000000;                         // the index
            memory =
            [
                new OracleRunner.MemCell(0x74, 4, enable1), new OracleRunner.MemCell(0x78, 4, enable2),
                new OracleRunner.MemCell(TrapHandlers + (uint)number * 4, 4, Handler),
                new OracleRunner.MemCell(Handler, 4, 0xBC10200C), new OracleRunner.MemCell(Handler + 4, 4, 0x1AC00000),
                new OracleRunner.MemCell(Data, 4, number == 25 ? 2u : number == 19 ? 0x6000u : 0), new OracleRunner.MemCell(Data + 4, 4, 0x2100),

                // Two descriptors of decimal fields at B.16 and B.24, and the number +1234.
                new OracleRunner.MemCell(Local + 16, 4, 6), new OracleRunner.MemCell(Local + 20, 4, 0x2300),
                new OracleRunner.MemCell(Local + 24, 4, 4), new OracleRunner.MemCell(Local + 28, 4, 0x2310), new OracleRunner.MemCell(0x2300, 4, 0x01234CFF),
            ];
            return all;
        }
    }
}
