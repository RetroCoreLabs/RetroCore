//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Traps of a process that the ND-100 starts, with paging of the data on: which number the ND-100 gets, or what the handler sees.
    /// </summary>
    /// <remarks>
    /// The process has no capability for data segment 0; everything it uses is in segment 1. Instructions are not paged, but for the tests that say so. A program and a handler end in an instruction code that
    /// does not exist (trap 33), so the place where the process stops tells which of them ran.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class TrapOfAProcessTests
    {
        private const int IdleLow = 0x120C;                 // 011014B
        private const int IdleHigh = 0x1211;                // 011021B
        private const uint Message = 0x40;
        private const ushort X5Cpu = 2;
        private const uint Context = (X5Cpu + 1) * 0x100;
        private const uint Program = 0x600;
        private const uint Handler = 0x700;
        private const uint Segment = 0x08000000;            // data segment 1
        private const uint Frame = Segment + 0x2000;
        private const uint TrapHandlers = Segment + 0x2800;

        private const uint IndexPage = 1;
        private const uint CapabilityPage = 2;
        private const uint PhysicalSegment = 3;
        private const uint Moved = 8;
        private const uint ProgramIndexPage = 3;
        private const uint PhysicalProgramSegment = 4;
        private const uint ProgramPage = 16;

        // Runs the process until it stops. Gives the number of the trap that the ND-100 gets and P.
        private static (uint Number, uint P) Run(byte[] program, byte[] handler, int number, uint enable1, uint enable2, uint status, uint capabilityOfSegment0, out CpuND500UC cpu, uint mother = 0, uint count = 0, uint modify = 0, int second = -1, byte[]? secondHandler = null, uint[]? data = null, bool paged = false)
        {
            cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Nd3022Model card = new Nd3022Model();
            cpu.IoSink = card;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the microprogram did not reach IDLE");
            cpu.Run(10);
            ArrayMicroMemory memory = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = memory;

            memory.Write(1 * 2, 2, CapabilityPage);
            memory.Write(PhysicalSegment * 2, 2, 0x4000 | IndexPage);
            memory.Write(CapabilityPage * 2048 + 64, 2, capabilityOfSegment0);
            memory.Write(CapabilityPage * 2048 + 66, 2, 0x8000 | PhysicalSegment);
            for (uint page = 0; page < 8; page++)
            {
                memory.Write(IndexPage * 2048 + page * 2, 2, page + Moved);
            }

            // With paged instructions the program and the handlers are in program segment 1, which is one page of memory. The microprogram reads the
            // capability of program segment n at 2n in the capability page (012246B to 012250B) and that of data segment n at 64 + 2n (012106B to
            // 012110B), and takes the paging bits of the data side and of the instruction side from bits 16 to 23 and 24 to 31 of word 18 of the
            // process block (011507B to 011515B).
            uint code = paged ? ProgramPage * 2048 : 0;
            uint inSegment = paged ? Segment : 0;
            if (paged)
            {
                memory.Write(CapabilityPage * 2048 + 2, 2, PhysicalProgramSegment);
                memory.Write(PhysicalProgramSegment * 2, 2, 0x4000 | ProgramIndexPage);
                memory.Write(ProgramIndexPage * 2048, 2, ProgramPage);
            }

            memory.Write(Context, 4, inSegment + Program);
            memory.Write(Context + 2 * 4, 4, Frame);        // B
            memory.Write(Context + 16 * 4, 4, status);      // S1
            memory.Write(Context + 18 * 4, 4, (paged ? MmsChannel.ProccPon << 24 : 0) | (MmsChannel.ProccPon << 16) | 1);
            memory.Write(Context + 19 * 4, 4, Frame + 0x400);
            memory.Write(Context + 22 * 4, 4, TrapHandlers);
            memory.Write(Context + 29 * 4, 4, enable1);
            memory.Write(Context + 30 * 4, 4, enable2);
            memory.Write(Context + 33 * 4, 4, mother);
            memory.Write(Context + 0xA8, 4, count);
            memory.Write(Context + 35 * 4, 4, modify);
            memory.Write(Moved * 2048 + (TrapHandlers & 0xFFFF) + (uint)number * 4, 4, inSegment + Handler);
            program.CopyTo(memory.Bytes, (int)(code + Program));
            handler.CopyTo(memory.Bytes, (int)(code + Handler));
            // Words of data in segment 1, as pairs of address and value.
            for (int i = 0; data != null && i < data.Length; i += 2)
            {
                memory.Write(Moved * 2048 + (data[i] & 0xFFFF), 4, data[i + 1]);
            }

            if (secondHandler != null)
            {
                memory.Write(Moved * 2048 + (TrapHandlers & 0xFFFF) + (uint)second * 4, 4, inSegment + Handler + 0x80);
                secondHandler.CopyTo(memory.Bytes, (int)(code + Handler) + 0x80);
            }


            ushort[] m = card.Nd100Memory;
            m[Message] = 0xFFFF;
            m[Message + 1] = 0xFFFF;
            m[Message + 2] = 1;
            m[Message + 4] = X5Cpu;
            m[Message + 6] = 0x13;                          // 23B, start
            card.Activate(Message);
            cpu.Regs.S2 = 1u << 5;
            for (int left = 20; cpu.State.Mpc != 0xF78; left--)
            {
                Assert.That(left, Is.Positive, "the message was not taken");
                cpu.Tick();
            }

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 60000), Is.True, $"stands at {Convert.ToString(cpu.State.Mpc, 8)}B");
            return (m[Message + 14], ((uint)m[Message + 12] << 16) | m[Message + 13]);
        }

        private static uint InTheFrame(CpuND500UC cpu, uint offset)
        {
            return cpu.Memory!.Read(Moved * 2048 + (TrapHandlers & 0xFFFF) + 0x100 + offset, 4);
        }

        /// <summary>
        /// Address zero (trap 24) and a segment without a capability (trap 36): the protect violation is the one that is reported, also when trap 24 is enabled. The status bit for
        /// address zero stays on. With a capability, address zero goes to the handler, or on to the next instruction when it is not enabled.
        /// </summary>
        /// <param name="capability">
        /// True when the process has a capability for segment 0.
        /// </param>
        /// <param name="enabled">
        /// True when trap 24 is enabled.
        /// </param>
        /// <param name="address">
        /// The address that the program reads.
        /// </param>
        /// <param name="number">
        /// The trap that the ND-100 gets.
        /// </param>
        /// <param name="place">
        /// Where the process stopped.
        /// </param>
        /// <param name="zero">
        /// True when the status bit for address zero is on at the end.
        /// </param>
        [TestCase(false, false, 0u, 36u, Program, true)]
        [TestCase(false, true, 0u, 36u, Program, true)]
        [TestCase(false, true, 4u, 36u, Program, false)]
        [TestCase(true, false, 0u, 33u, Program + 6, true)]
        [TestCase(true, true, 0u, 33u, Handler + 3, false)]
        [TestCase(true, true, 4u, 33u, Program + 6, false)]
        [TestCase(false, true, Segment, 33u, Program + 6, false)]
        public void AddressZeroWithoutACapability(bool capability, bool enabled, uint address, uint number, uint place, bool zero)
        {
            const uint AddressZero = (uint)S1Status.AddressZeroAccess;
            byte[] program = [0x0C, 0xC4, (byte)(address >> 24), 0, 0, (byte)address, 0];
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x20, 0x00], 24, enabled ? AddressZero : 0, 0, 0, capability ? 0x8000u | PhysicalSegment : 0, out CpuND500UC cpu);
            Assert.That((end.Number, end.P, (cpu.Regs.S1 & AddressZero) != 0), Is.EqualTo((number, place, zero)));
        }

        /// <summary>
        /// A handler has to begin with ENTT. Another entry instruction is an illegal instruction sequence (trap 35); when 35 is enabled the report is trap handler missing (37), 011617B.
        /// </summary>
        /// <param name="handler">
        /// The first bytes of the handler.
        /// </param>
        /// <param name="sequenceEnabled">
        /// True when trap 35 is enabled.
        /// </param>
        /// <param name="number">
        /// The trap that the ND-100 gets.
        /// </param>
        /// <param name="place">
        /// Where the process stopped: the trapping instruction, or the end of the handler.
        /// </param>
        [TestCase(new byte[] { 0xBC, 0x10, 0x20, 0x00 }, false, 33u, Handler + 3, TestName = "FirstInstructionOfAHandler_ENTT")]
        [TestCase(new byte[] { 0xBC, 0x10, 0x20, 0x00 }, true, 33u, Handler + 3, TestName = "FirstInstructionOfAHandler_ENTT_35Enabled")]
        [TestCase(new byte[] { 0xB8, 0x14, 0x00 }, false, 35u, Program + 12, TestName = "FirstInstructionOfAHandler_ENTS")]
        [TestCase(new byte[] { 0xB8, 0x14, 0x00 }, true, 37u, Program + 12, TestName = "FirstInstructionOfAHandler_ENTS_35Enabled")]
        [TestCase(new byte[] { 0x9C, 0x00 }, false, 35u, Program + 12, TestName = "FirstInstructionOfAHandler_ENTD")]
        [TestCase(new byte[] { 0x9C, 0x00 }, true, 37u, Program + 12, TestName = "FirstInstructionOfAHandler_ENTD_35Enabled")]
        public void FirstInstructionOfAHandler(byte[] handler, bool sequenceEnabled, uint number, uint place)
        {
            // W1 := largest number, W1 + largest number: overflow, trap 9
            byte[] program = [0x0C, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0];
            (uint Number, uint P) end = Run(program, handler, 9, (uint)S1Status.Overflow, sequenceEnabled ? 1u << 3 : 0, 0, 0, out _);
            Assert.That(end, Is.EqualTo((number, place)));
        }

        /// <summary>
        /// Overflow enabled by the mother only (MTE1, 204B in the process block): the enable register is OTE or MTE (011603B), so the trap comes, but the own handler runs only with the bit in OTE (011615B).
        /// The ND-100 gets the number of the trap itself, and the status bit is cleared (011355B).
        /// </summary>
        /// <param name="own">
        /// True when the process has it enabled itself too.
        /// </param>
        /// <param name="mother">
        /// True when the mother has it enabled.
        /// </param>
        /// <param name="number">
        /// The trap that the ND-100 gets.
        /// </param>
        /// <param name="place">
        /// Where the process stopped.
        /// </param>
        /// <param name="left">
        /// True when the status bit is still on.
        /// </param>
        [TestCase(false, false, 33u, Program + 12, true)]
        [TestCase(false, true, 9u, Program + 12, false)]
        [TestCase(true, false, 33u, Handler + 3, false)]
        [TestCase(true, true, 33u, Handler + 3, false)]
        public void TrapEnabledByTheMother(bool own, bool mother, uint number, uint place, bool left)
        {
            const uint Overflow = (uint)S1Status.Overflow;
            // W1 := largest number, W1 + largest number, an illegal code
            byte[] program = [0x0C, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0];
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x20, 0x00], 9, own ? Overflow : 0, 0, 0, 0, out CpuND500UC cpu, mother ? Overflow : 0);
            Assert.That((end.Number, end.P, (cpu.Regs.S1 & Overflow) != 0), Is.EqualTo((number, place, left)));
        }

        /// <summary>
        /// Inside a trap handler the enable register holds the mother's bits only, and the own bits stay in the process block for the return.
        /// </summary>
        /// <remarks>
        /// ENTT sets the word at 234B of the process block to 1 (011731B to 011733B) and loads the enable register again (011734B, 011575B): 011603B gives it
        /// MTE or OTE when that word is 0 and MTE alone when it is not. The word OTE at 164B is not written. ENTT also clears L (011703B).
        /// </remarks>
        /// <param name="mother">
        /// True when the mother has overflow enabled too.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void OwnEnablesAreOffInsideAHandler(bool mother)
        {
            const uint Overflow = (uint)S1Status.Overflow;
            // W1 := largest number, W1 + largest number, an illegal code. The handler: ENTT, an illegal code.
            byte[] program = [0x0C, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0];
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x20, 0x00], 9, Overflow, 0, 0, 0, out CpuND500UC cpu, mother ? Overflow : 0);
            Assert.That(end, Is.EqualTo((33u, Handler + 3)));
            Assert.That(cpu.Regs.Te, Is.EqualTo(mother ? Overflow : 0u), "the enable register");
            Assert.That(cpu.Memory!.Read(Context + 29 * 4, 4), Is.EqualTo(Overflow), "OTE1 in the process block");
            Assert.That(cpu.Memory!.Read(Context + 0x9C, 4), Is.EqualTo(1u), "the word at 234B");
            Assert.That(cpu.Memory!.Read(Context + 1 * 4, 4), Is.EqualTo(0u), "L");
        }

        /// <summary>
        /// The word B.20 of the trap handler area is 0 after an overflow trap, whatever stood at 250B of the process block, and the stack pointer word is B plus the
        /// first operand of ENTT.
        /// </summary>
        /// <remarks>
        /// The microprogram has no count of its own for this word: 011720B reads the word at 250B of the process block and 011724B stores it. On the way to the
        /// handler 011270B has written 0 to 250B. Norsk Data's test program (module ERBE-ENTT) expects 0 in B.20.
        /// </remarks>
        /// <param name="count">
        /// The word at 250B of the process block before the trap.
        /// </param>
        [TestCase(0u)]
        [TestCase(0x1234u)]
        public void WordAfterTheAuxiliaryWord(uint count)
        {
            const uint Overflow = (uint)S1Status.Overflow;
            byte[] program = [0x0C, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0];
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x20, 0x00], 9, Overflow, 0, 0, 0, out CpuND500UC cpu, count: count);
            Assert.That(end, Is.EqualTo((33u, Handler + 3)));
            Assert.That((InTheFrame(cpu, 0x10), InTheFrame(cpu, 8)), Is.EqualTo((0u, TrapHandlers + 0x100 + 0x10)));
            Assert.That(cpu.Memory!.Read(Context + 0xA8, 4), Is.EqualTo(0u), "the word at 250B");
        }

        /// <summary>
        /// The overflow trap switched on by SETE while the overflow bit is already on: the trap is taken before the next instruction runs. Without a handler address
        /// the ND-100 gets trap handler missing (37), and the overflow bit stays on.
        /// </summary>
        /// <remarks>
        /// A handler address of 0 sends the microprogram from 011626B to 011633B and 011162B. There it reads the word at 224B of the process block (011164B, 011165B)
        /// while paging is still on for the read of the handler address (011340B to 011342B), so the read goes through the data segment of the process. When the
        /// process may not read that segment, the protect violation (36) is what the ND-100 gets.
        /// </remarks>
        /// <param name="handler">
        /// True when trap 9 has a handler.
        /// </param>
        /// <param name="readable">
        /// True when the process has a capability for data segment 0.
        /// </param>
        /// <param name="number">
        /// The trap that the ND-100 gets.
        /// </param>
        /// <param name="place">
        /// Where the process stopped.
        /// </param>
        /// <param name="left">
        /// True when the overflow bit is still on.
        /// </param>
        [TestCase(true, true, 33u, Handler + 3, false)]
        [TestCase(false, true, 37u, Program + 16, true)]
        [TestCase(false, false, 36u, Program + 16, true)]
        public void TrapSwitchedOnWithItsBitAlreadyOn(bool handler, bool readable, uint number, uint place, bool left)
        {
            const uint Overflow = (uint)S1Status.Overflow;
            // W1 := largest number, W1 + largest number, SETE 9, W2 := 7, an illegal code
            byte[] program = [0x0C, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0xFD, 0x39, 0xCD, 9, 0x0D, 0x07, 0];
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x20, 0x00], handler ? 9 : 10, 0, 0, 0, readable ? 0x8000u | PhysicalSegment : 0, out CpuND500UC cpu, modify: Overflow);
            Assert.That((end.Number, end.P, (cpu.Regs.S1 & Overflow) != 0, cpu.Regs.X[1], cpu.Memory!.Read(Context + 29 * 4, 4)), Is.EqualTo((number, place, left, 0u, Overflow)));
        }

        /// <summary>
        /// A trap bit loaded into the status register with <c>ST1 :=</c> while its trap is enabled: the handler is entered after that instruction, and the frame is as
        /// Norsk Data's test program wants it.
        /// </summary>
        /// <remarks>
        /// The test program (module ERBE-ENTT) does this for one bit at a time: it enables the trap, loads 1E0 hexadecimal with the bit, and checks in the handler
        /// that L is 0, B is the frame, TOS is the frame plus an operand of ENTT, and the status is 1E0 without the bit; and in the frame that words 0 and 4
        /// are 0, word 8 is the stack pointer, word 16 is 0, word 20 the address of the <c>ST1 :=</c>, word 24 the address after it, and then the registers from
        /// before the trap, with the status 1E0. The bits here are the ones that <c>ST1 :=</c> can turn on and that trap by that alone.
        /// <para>
        /// The test program gives ENTT the same number twice, so it cannot tell the operands apart. The microprogram can: word 8 of the frame is the frame plus the
        /// first operand (011642B, stored by 011644B and 011645B), and TOS is the frame plus the second (011643B, 011727B). The handler here has 16 and 24.
        /// </para>
        /// </remarks>
        /// <param name="bit">
        /// The number of the trap and of its status bit.
        /// </param>
        [TestCase(9)]
        [TestCase(11)]
        [TestCase(12)]
        [TestCase(13)]
        [TestCase(14)]
        [TestCase(15)]
        [TestCase(16)]
        [TestCase(22)]
        [TestCase(23)]
        [TestCase(24)]
        [TestCase(26)]
        [TestCase(29)]
        public void TrapBitLoadedIntoTheStatus(int bit)
        {
            const uint Rest = 0x1E0;
            const uint TheFrame = TrapHandlers + 0x100;
            uint mask = 1u << bit;
            uint value = Rest | mask;
            // W1 := 5, ST1 := the value, W2 := 7, an illegal code. The handler: ENTT with 16 and 24, an illegal code.
            byte[] program = [0x0C, 0x05, 0xFD, 0xB9, 0xCF, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value, 0x0D, 0x07, 0];
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x18, 0x00], bit, mask, 0, 0, 0x8000u | PhysicalSegment, out CpuND500UC cpu, modify: 0xFFFFFFFF);
            Assert.That((end, cpu.Regs.X[1]), Is.EqualTo(((33u, Handler + 3), 0u)), "the handler ran, the next instruction did not");
            Assert.That((cpu.Regs.L, cpu.Regs.B, cpu.Regs.Am[7], cpu.Regs.S1.ToString("X")), Is.EqualTo((0u, TheFrame, TheFrame + 0x18, Rest.ToString("X"))), "in the handler");
            Assert.That((InTheFrame(cpu, 0), InTheFrame(cpu, 4), InTheFrame(cpu, 8), InTheFrame(cpu, 16)), Is.EqualTo((0u, 0u, TheFrame + 0x10, 0u)), "the head of the frame");
            Assert.That((InTheFrame(cpu, 0x14), InTheFrame(cpu, 0x18), InTheFrame(cpu, 0x20), InTheFrame(cpu, 0x28), InTheFrame(cpu, 0x58).ToString("X")),
                Is.EqualTo((Program + 2, Program + 9, Frame, 5u, Rest.ToString("X"))), "the two addresses, B, W1 and the status from before the trap");
        }

        /// <summary>
        /// Every word of the frame that Norsk Data's test program checks after a trap, and the registers inside the handler.
        /// </summary>
        /// <remarks>
        /// The test program (module ERBE-ENTT, the check at 2303H to 268DH) compares 38 words of the frame, from word 20 on, with a block it filled before the
        /// trap: the trapping address, the restart address, and then the registers in the order of the process block: L, B, R, W1 to W4, the four A and the four E
        /// registers, ST1, a word it does not check, PS, TOS, LL, HL, THA, CED, CAD, two words it overwrites, two it does not check, OTE1, OTE2, CTE1, CTE2, MTE1,
        /// MTE2, TEMM1 and TEMM2. TOS in the frame is the one from before the trap. In the handler it wants the registers as before, apart from L, B, TOS and the
        /// status. The words 0, 4, 8 and 16 of the frame are in <see cref="TrapBitLoadedIntoTheStatus"/>.
        /// </remarks>
        /// <param name="bit">
        /// The number of the trap and of its status bit.
        /// </param>
        [TestCase(9)]
        [TestCase(26)]
        public void WholeFrameOfATrap(int bit)
        {
            const uint TheFrame = TrapHandlers + 0x100;
            uint mask = 1u << bit;
            uint value = 0x1E0 | mask;
            byte[] program =
            [
                0x0C, 0xCF, 0x11, 0x11, 0x11, 0x11,                 // W1 := 11111111H
                0x0D, 0xCF, 0x22, 0x22, 0x22, 0x22,                 // W2 := 22222222H
                0x0E, 0xCF, 0x33, 0x33, 0x33, 0x33,                 // W3 := 33333333H
                0x0F, 0xCF, 0x44, 0x44, 0x44, 0x44,                 // W4 := 44444444H
                0x18, 0xCF, 0x08, 0x00, 0x23, 0x00,                 // R := 08002300H
                0xFD, 0x3B, 0xCF, 0x00, 0x00, 0x06, 0x55,           // L := 655H
                0xFD, 0xB8, 0xCF, 0x00, 0x00, 0x70, 0x00,           // LL := 7000H
                0xFD, 0xB7, 0xCF, 0x00, 0x00, 0x70, 0x01,           // HL := 7001H
                0xFD, 0xB9, 0xCF, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value,
                0x0D, 0x07, 0,
            ];
            const uint Load = Program + 51;
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x18, 0x00], bit, mask, 0, 0, 0x8000u | PhysicalSegment, out CpuND500UC cpu, modify: 0xFFFFFFFF);
            Assert.That(end, Is.EqualTo((33u, Handler + 3)));
            uint[] expected =
            [
                Load, Load + 7, 0x655, Frame, 0x08002300, 0x11111111, 0x22222222, 0x33333333, 0x44444444,
                0, 0, 0, 0, 0, 0, 0, 0,
                0x1E0, 0, (MmsChannel.ProccPon << 16) | 1, Frame + 0x400, 0x7000, 0x7001, TrapHandlers, 0, 0, 0, 0, 0, 0,
                mask, 0, 0, 0, 0, 0, 0xFFFFFFFF, 0,
            ];
            Assert.That(expected, Has.Length.EqualTo(38));
            for (uint word = 0; word < expected.Length; word++)
            {
                // The word after ST1, CES and CAS, and the two words after them are the ones the test program leaves out.
                if (word == 18 || (word >= 26 && word <= 29))
                {
                    continue;
                }

                Assert.That(InTheFrame(cpu, 0x14 + word * 4).ToString("X"), Is.EqualTo(expected[word].ToString("X")), $"word {20 + word * 4} of the frame");
            }

            Assert.That((cpu.Regs.L, cpu.Regs.B, cpu.Regs.Am[7], cpu.Regs.S1.ToString("X")), Is.EqualTo((0u, TheFrame, TheFrame + 0x18, "1E0")), "L, B, TOS and ST1 in the handler");
            Assert.That((cpu.Regs.R, cpu.Regs.X[0], cpu.Regs.X[1], cpu.Regs.X[2], cpu.Regs.X[3], cpu.Regs.Ll, cpu.Regs.Hl),
                Is.EqualTo((0x08002300u, 0x11111111u, 0x22222222u, 0x33333333u, 0x44444444u, 0x7000u, 0x7001u)), "R, W1 to W4, LL and HL in the handler");
        }

        /// <summary>
        /// <c>OTE1 =:</c> inside a trap handler stores the own enable bits from before the trap, although the enable register holds only the mother's there.
        /// </summary>
        /// <remarks>
        /// Norsk Data's test program (module ERBE-ENTT) stores OTE1 in its handler (228CH) and compares the word with the one it loaded before the trap (the
        /// check at 2303H to 268DH, word 30 of its block).
        /// </remarks>
        [Test]
        public void OwnEnablesReadInsideAHandler()
        {
            const uint Overflow = (uint)S1Status.Overflow;
            // W1 := largest number, W1 + largest number, an illegal code. The handler: ENTT, OTE1 =: B.40, an illegal code.
            byte[] program = [0x0C, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0];
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x18, 0xFD, 0xC5, 0xC1, 0x28, 0x00], 9, Overflow, 0, 0, 0x8000u | PhysicalSegment, out CpuND500UC cpu);
            Assert.That(end, Is.EqualTo((33u, Handler + 7)));
            Assert.That((InTheFrame(cpu, 0x28).ToString("X"), cpu.Regs.Te.ToString("X")), Is.EqualTo((Overflow.ToString("X"), "0")));
        }

        /// <summary>
        /// <c>OTE1 :=</c> inside a trap handler writes the kept own enable bits, not the register the trap test looks at: the register stays at the mother's
        /// bits until RETT, and after RETT the program reads the value the handler loaded.
        /// </summary>
        /// <remarks>
        /// Microprogram 10611: the load writes the word at 164B of the process block (012516B) and builds the register again (012517B to 011575B), which
        /// takes the own bits only when the word at 234B is 0 (011602B, 011603B). RETT clears 234B (011757B) and builds the register again (011763B).
        /// </remarks>
        [Test]
        public void OwnEnablesLoadedInsideAHandler()
        {
            const uint Overflow = (uint)S1Status.Overflow;
            const uint Loaded = 0x1000;
            // W1 := largest number, W1 + largest number, OTE1 =: B.40, an illegal code. The handler: ENTT, OTE1 := 1000H, OTE1 =: B.44, RETT.
            byte[] program = [0x0C, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0x54, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF, 0xFD, 0xC5, 0xC1, 0x28, 0];
            byte[] handler = [0xBC, 0x10, 0x18, 0xFD, 0xBB, 0xCF, 0x00, 0x00, 0x10, 0x00, 0xFD, 0xC5, 0xC1, 0x2C, 0x83];
            (uint Number, uint P) end = Run(program, handler, 9, Overflow, 0, 0, 0x8000u | PhysicalSegment, out CpuND500UC cpu, modify: 0xFFFFFFFF);
            Assert.That(end, Is.EqualTo((33u, Program + 16)));
            Assert.That((InTheFrame(cpu, 0x2C).ToString("X"), cpu.Memory!.Read(Moved * 2048 + (Frame & 0xFFFF) + 0x28, 4).ToString("X"), cpu.Regs.Te.ToString("X")),
                Is.EqualTo((Loaded.ToString("X"), Loaded.ToString("X"), Loaded.ToString("X"))));
        }

        /// <summary>
        /// A CALL with one argument that has an illegal operand specifier: both program counters in the trap frame are that of the CALL.
        /// </summary>
        /// <remarks>
        /// Source: Norsk Data's test program DESMODUR, module TRAP-N-4, cases 40 to 42 and 45 to 47 of the table for the ND-500/I (INIT, then CALLG or CALL
        /// of a routine that starts with ENTS, with a register, a constant or an alternative address as the argument).
        /// </remarks>
        /// <param name="call">
        /// The call up to the argument: CALL with the address of the routine, or CALLG with the address of a word that has it.
        /// </param>
        /// <param name="argument">
        /// The bytes of the argument.
        /// </param>
        [TestCase(new byte[] { 0xB5, 0xC4, 0x08, 0x00, 0x2E, 0x10, 0xCD, 0x01 }, new byte[] { 0xD0 }, Description = "case 40: CALLG, a register")]
        [TestCase(new byte[] { 0xB5, 0xC4, 0x08, 0x00, 0x2E, 0x10, 0xCD, 0x01 }, new byte[] { 0xCF, 0x00, 0x00, 0x00, 0x02 }, Description = "case 41: CALLG, a constant")]
        [TestCase(new byte[] { 0xB5, 0xC4, 0x08, 0x00, 0x2E, 0x10, 0xCD, 0x01 }, new byte[] { 0xC8, 0xC4, 0x08, 0x00, 0x20, 0x08 }, Description = "case 42: CALLG, an address with the prefix C8")]
        [TestCase(new byte[] { 0xC3, 0x00, 0x00, 0x06, 0x40, 0xCD, 0x01 }, new byte[] { 0xD0 }, Description = "case 45: CALL, a register")]
        [TestCase(new byte[] { 0xC3, 0x00, 0x00, 0x06, 0x40, 0xCD, 0x01 }, new byte[] { 0xCF, 0x00, 0x00, 0x00, 0x02 }, Description = "case 46: CALL, a constant")]
        [TestCase(new byte[] { 0xC3, 0x00, 0x00, 0x06, 0x40, 0xCD, 0x01 }, new byte[] { 0xC8, 0xC4, 0x08, 0x00, 0x20, 0x08 }, Description = "case 47: CALL, an address with the prefix C8")]
        public void IllegalArgumentOfACall(byte[] call, byte[] argument)
        {
            // INIT 08002500H, 14H, 64H; the call of the routine with one argument; an illegal code. The routine at 40H: ENTS 28H, NOOP, RET.
            byte[] program = new byte[0x48];
            byte[] start = [0xDC, 0x08, 0x00, 0x25, 0x00, 0xCF, 0x00, 0x00, 0x00, 0x14, 0xCF, 0x00, 0x00, 0x00, 0x64, .. call];
            start.CopyTo(program, 0);
            argument.CopyTo(program, start.Length);
            byte[] routine = [0xB8, 0xCF, 0x00, 0x00, 0x00, 0x28, 0x03, 0x80];
            routine.CopyTo(program, 0x40);
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x18, 0x00], 34, 0, 1u << 2, 0, 0x8000u | PhysicalSegment, out CpuND500UC cpu,
                data: [0x08002E10, Program + 0x40]);
            Assert.That(end, Is.EqualTo((33u, Handler + 3)));
            Assert.That((InTheFrame(cpu, 0x14).ToString("X"), InTheFrame(cpu, 0x18).ToString("X")), Is.EqualTo(((Program + 15).ToString("X"), (Program + 15).ToString("X"))));
        }

        /// <summary>
        /// The trap bits that need an event after they are loaded: the handler is entered at the instruction that gives the event, with the two addresses in the
        /// frame that Norsk Data's test program wants.
        /// </summary>
        /// <remarks>
        /// The test program has two parts for each trap, chosen by the kind of processor. These are the values of the first part, the one without status bit 29.
        /// For the fetch trap the second part expects the trap one instruction earlier.
        /// <para>
        /// The test program (module ERBE-ENTT) loads the bit with <c>ST1 :=</c> like the others and then does what the trap is for. The two addresses it expects
        /// in words 20 and 24 of the frame:
        ///  - single instruction (17), enabled by an <c>OTE1 :=</c> after the load: that instruction and the one after it, and the status is the one it left.
        ///  - branch (18), a GO: the GO and where it goes.
        ///  - call (19), a CALL of a routine that starts with ENTD: the CALL and the instruction after the ENTD.
        ///  - breakpoint (20), a BP: the BP twice.
        ///  - fetch in the watched area (21), with LL at the <c>ST1 :=</c> and HL at the instruction after it: the instruction after it and the one after
        ///    that. LL is not in the area and HL is, so the second instruction is the watched one, and it has run when the trap comes.
        ///  - descriptor range (25), a load through a descriptor of length 0: that instruction twice.
        ///  - stack overflow (27), a CALL of a routine whose ENTS asks for more than there is, after the stack pointer of the frame is set: the CALL twice.
        ///  - stack underflow (28), a RET with no frame to return to: the RET twice, and the status has lost the flag K.
        /// </para>
        /// </remarks>
        /// <param name="bit">
        /// The number of the trap and of its status bit.
        /// </param>
        /// <param name="after">
        /// The instructions after the <c>ST1 :=</c>.
        /// </param>
        /// <param name="trapping">
        /// The trapping address in the frame, counted from the <c>ST1 :=</c>.
        /// </param>
        /// <param name="restart">
        /// The restart address in the frame, counted from the <c>ST1 :=</c>. Not used for the call trap, where it is the address after the ENTD.
        /// </param>
        /// <param name="status">
        /// The status in the frame and in the handler.
        /// </param>
        [TestCase(17, new byte[] { 0xFD, 0xBB, 0xCF, 0x00, 0x02, 0x00, 0x00, 0x0D, 0x07, 0 }, 7u, 14u, 0x100u, Description = "single instruction, enabled afterwards")]
        [TestCase(18, new byte[] { 0xC0, 0x02, 0x0D, 0x07, 0 }, 7u, 9u, 0x1E0u, Description = "branch, GO")]
        [TestCase(19, new byte[] { 0xC3, 0x00, 0x00, 0x06, 0x40, 0x00, 0x0D, 0x07, 0 }, 7u, 0u, 0x1E0u, Description = "call, CALL of ENTD")]
        [TestCase(20, new byte[] { 0x02, 0x0D, 0x07, 0 }, 7u, 7u, 0x1E0u, Description = "breakpoint, BP")]
        [TestCase(21, new byte[] { 0x0D, 0x07, 0x0E, 0x09, 0 }, 7u, 9u, 0x100u, Description = "fetch in the watched area; the W2 := 7 that is watched leaves only K")]
        [TestCase(25, new byte[] { 0x0C, 0xF0, 0x42, 0x0D, 0x07, 0 }, 7u, 7u, 0x1E0u, Description = "descriptor range")]
        [TestCase(27, new byte[] { 0x0C, 0xCF, 0x08, 0x00, 0x21, 0x00, 0x20, 0x42, 0xC3, 0x00, 0x00, 0x06, 0x50, 0x00, 0x0D, 0x07, 0 }, 15u, 15u, 0x100u, Description = "stack overflow, CALL of ENTS; the W1 := before it leaves only K")]
        [TestCase(28, new byte[] { 0x80, 0x0D, 0x07, 0 }, 7u, 7u, 0xE0u, Description = "stack underflow, RET")]
        public void TrapBitThatNeedsAnEvent(int bit, byte[] after, uint trapping, uint restart, uint status)
        {
            uint mask = 1u << bit;
            uint value = 0x1E0 | mask;
            // W1 := 5, ST1 := the value, then the instructions of the case. For bit 21 two instructions stand in front: LL := the address of the ST1 := and
            // HL := the address after it.
            uint start = bit == 21 ? 14u : 0u;
            uint load = Program + start + 2;
            byte[] program = new byte[0x60];
            if (bit == 21)
            {
                byte[] limits = [0xFD, 0xB8, 0xCF, 0, 0, (byte)(load >> 8), (byte)(load & 0xFF), 0xFD, 0xB7, 0xCF, 0, 0, (byte)((load + 7) >> 8), (byte)((load + 7) & 0xFF)];
                limits.CopyTo(program, 0);
            }

            byte[] head = [0x0C, 0x05, 0xFD, 0xB9, 0xCF, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
            head.CopyTo(program, (int)start);
            after.CopyTo(program, (int)start + head.Length);
            program[0x40] = 0x9C;                                                   // ENTD
            program[0x41] = 0x82;                                                   // RETD
            byte[] stack = [0xB8, 0xCF, 0x00, 0x10, 0x00, 0x00, 0x01, 0x00];        // ENTS that asks for a megabyte
            stack.CopyTo(program, 0x50);
            bool call = bit == 19;
            (uint Number, uint P) end = Run(program, [0xBC, 0x10, 0x18, 0x00], bit, bit == 17 ? 0 : mask, 0, 0, 0x8000u | PhysicalSegment, out CpuND500UC cpu, modify: 0xFFFFFFFF);
            Assert.That((end, cpu.Regs.X[bit == 21 ? 2 : 1]), Is.EqualTo(((33u, Handler + 3), 0u)), "the handler ran, the instruction after the trap did not");
            Assert.That((InTheFrame(cpu, 0x14).ToString("X"), InTheFrame(cpu, 0x18).ToString("X"), InTheFrame(cpu, 0x58).ToString("X"), cpu.Regs.S1.ToString("X")),
                Is.EqualTo(((load + trapping).ToString("X"), (call ? Program + 0x41 : load + restart).ToString("X"), status.ToString("X"), status.ToString("X"))));
        }

        /// <summary>
        /// The programmed trap (29) already on in the status when the process starts: taken before the first instruction, which is both the trapping and the restart address.
        /// </summary>
        /// <param name="enabled">
        /// True when trap 29 is enabled.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void ProgrammedTrapWhenAProcessStarts(bool enabled)
        {
            const uint Programmed = (uint)S1Status.ProgrammedTrap;
            // W1 := 5, W2 := 6
            (uint Number, uint P) end = Run([0x0C, 0x05, 0x0D, 0x06, 0], [0xBC, 0x10, 0x20, 0x00], 29, enabled ? Programmed : 0, 0, Programmed, 0, out CpuND500UC cpu);
            uint start = enabled ? Program : 0;
            Assert.That((end.Number, end.P, cpu.Regs.X[1], (cpu.Regs.S1 & Programmed) != 0, InTheFrame(cpu, 20), InTheFrame(cpu, 24)),
                Is.EqualTo((33u, enabled ? Handler + 3 : Program + 4, enabled ? 0u : 6u, !enabled, start, start)));
        }

        /// <summary>
        /// A load after SOLO from a segment without a capability: the protect violation (trap 36) comes although the process switch is disabled, and it has the error bit of the disabled switch.
        /// The prefetch asks for the data in the last word of the SOLO, but the addresses in the frame are those of the load.
        /// </summary>
        /// <param name="disabled">
        /// True when SOLO is the instruction before the load. Else it is a NOOP.
        /// </param>
        /// <param name="longAddress">
        /// True when the address of the load is absolute, false when it is IND(B.0).
        /// </param>
        /// <remarks>
        /// Source: DESMODUR, TRAP-N-7, the load at 01000024552B.
        /// </remarks>
        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void ProtectViolationAfterSolo(bool disabled, bool longAddress)
        {
            byte[] before = disabled ? [0xFE, 0x00] : [0x03, 0x03];
            byte[] load = longAddress ? [0x0C, 0xC4, 0, 0, 0, 4] : [0x0C, 0xC5, 0];
            (uint Number, uint P) end = Run([.. before, .. load, 0x03, 0], [0xBC, 0x10, 0x20, 0x00], 36, 0, 1u << 4, 0, 0, out CpuND500UC cpu);
            bool error = (InTheFrame(cpu, 88) & (uint)S1Status.DisableProcessSwitchError) != 0;
            Assert.That((end.Number, end.P, InTheFrame(cpu, 20), InTheFrame(cpu, 24), error), Is.EqualTo((33u, Handler + 3, Program + 2, Program + 2, disabled)));
        }

        /// <summary>
        /// SOLO and then an instruction that traps: the handler of that trap gets the error bit of the disabled process switch in the saved status, and when
        /// it returns, the trap for that error (31) comes, with the bit off and both program counters at the same instruction again.
        /// </summary>
        /// <remarks>
        /// Source: Norsk Data's test program DESMODUR, module TRAP-N-7, table for the ND-500/I (data 5600H), cases 0 to 11, with the
        /// program's own bytes but for the addresses. The program wants two entries of a handler for each case and compares the trap number, the two program
        /// counters and the status of both (not bits 5 to 7). Cases 0, 5 and 10 have the instructions the program runs before SOLO, and its data at
        /// 08002E00H on. In case 4 the program works out an address in a segment after its own; here it is segment 3, which the process has no capability
        /// for. Not compared here: the segment number that the program reads with CES before and in the handler. Cases 12 and 13 are in
        /// <see cref="TrapAfterSolo_WithPagedInstructions"/>.
        /// </remarks>
        /// <param name="number">
        /// The trap of the instruction.
        /// </param>
        /// <param name="before">
        /// The instructions before SOLO.
        /// </param>
        /// <param name="instruction">
        /// The instruction after SOLO.
        /// </param>
        /// <param name="more">
        /// The other bits of the status at the first entry.
        /// </param>
        [TestCase(33, new byte[0], new byte[] { 0x00 }, 0u, Description = "case 1: an instruction code that does not exist")]
        [TestCase(34, new byte[0], new byte[] { 0xFC, 0x11, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0u, Description = "case 2: H2 =: a constant")]
        [TestCase(35, new byte[0], new byte[] { 0x9C }, 0u, Description = "case 3: ENTD without a call")]
        [TestCase(33, new byte[0], new byte[] { 0x02 }, 0x100000u, Description = "case 6: BP, with the breakpoint bit")]
        [TestCase(33, new byte[0], new byte[] { 0xFF, 0x16 }, 0u, Description = "case 7: the code FF 16, without privilege")]
        [TestCase(34, new byte[0], new byte[] { 0xFD, 0x31, 0x00, 0x00, 0x00, 0x06 }, 0x10000u, Description = "case 8: LOOP with constants, with the bit for an illegal value")]
        [TestCase(34, new byte[0], new byte[] { 0xDC, 0x08, 0x00, 0x25, 0x00, 0xCC, 0x41, 0x50, 0, 0, 0, 0, 0, 0, 0xCC, 0x41, 0x90, 0, 0, 0, 0, 0, 0 }, 0u, Description = "case 9: INIT with two double constants")]
        [TestCase(35, new byte[0], new byte[] { 0xC3, 0x00, 0x00, 0x06, 0x10, 0x00, 3, 3, 3, 3, 3, 3, 3, 3, 0xC3, 0x00, 0x00, 0x06, 0x20, 0x00, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 0x9C, 0x82 }, 0u,
            Description = "case 11: a CALL of a CALL")]
        [TestCase(32, new byte[] { 0xFC, 0x08, 0xCF, 0x08, 0x00, 0x2E, 0x00, 0x0C, 0xCF, 0x80, 0x00, 0x00, 0x00 }, new byte[] { 0x09, 0xD4, 0x00 }, 0u,
            Description = "case 0: H2 := with R1 = 80000000H as the index")]
        [TestCase(32, new byte[] { 0x0D, 0xCF, 0x10, 0x00, 0x00, 0x00, 0x84, 0x86, 0x87, 0xFC, 0x08, 0xCF, 0x08, 0x00, 0x2E, 0x00 }, new byte[] { 0x28, 0xE5, 0x00 }, 0u,
            Description = "case 5: D1 =: through an address, with R2 = 10000000H as the index")]
        [TestCase(34, new byte[] { 0x84 }, new byte[] { 0xFD, 0xB2, 0xC4, 0x08, 0x00, 0x2E, 0x40, 0xC4, 0x08, 0x00, 0x2E, 0x3C, 0x00 }, 0u, Description = "case 10: BY SSPAN to a constant")]
        [TestCase(36, new byte[] { 0xFC, 0x08, 0xCF, 0x18, 0x00, 0x2E, 0x00 }, new byte[] { 0x0C, 0x40 }, 0u, Description = "case 4: W1 := B.0 with B in a segment the process does not have")]
        public void TrapAfterSolo_ThenTheSwitchError(int number, byte[] before, byte[] instruction, uint more)
        {
            AfterSolo(number, before, instruction, more, false);
        }

        /// <summary>
        /// The same as <see cref="TrapAfterSolo_ThenTheSwitchError"/>, with the instructions paged: a call into a program segment that the process has no
        /// capability for is a protect violation (trap 36) at the call, and the switch error comes after the handler.
        /// </summary>
        /// <remarks>
        /// Source: Norsk Data's test program DESMODUR, module TRAP-N-7, table for the ND-500/I, cases 12 and 13. The program works out the address of the
        /// routine in a segment after its own; here it is segment 3. In case 12 a word of data has the address. In case 13 the program first calls the
        /// monitor (call 60B) with the address of the address bytes of its CALL and the new address; what that call does is not read, and the CALL here has
        /// the address in its bytes. The first case is case 1 of the table, to show that a program with paged instructions runs as one without.
        /// </remarks>
        /// <param name="number">
        /// The trap of the instruction.
        /// </param>
        /// <param name="instruction">
        /// The instruction after SOLO.
        /// </param>
        [TestCase(33, new byte[] { 0x00 }, Description = "case 1: an instruction code that does not exist")]
        [TestCase(36, new byte[] { 0xB5, 0xC4, 0x08, 0x00, 0x2E, 0x20, 0x00 }, Description = "case 12: CALLG of a routine in a segment the process does not have")]
        [TestCase(36, new byte[] { 0xC3, 0x18, 0x00, 0x06, 0x40, 0x00 }, Description = "as case 13: CALL of a routine in a segment the process does not have")]
        public void TrapAfterSolo_WithPagedInstructions(int number, byte[] instruction)
        {
            AfterSolo(number, [], instruction, 0, true);
        }

        private static void AfterSolo(int number, byte[] before, byte[] instruction, uint more, bool paged)
        {
            const uint Error = (uint)S1Status.DisableProcessSwitchError;
            const uint TimeOut = (uint)S1Status.DisableProcessSwitchTimeout;
            // The first handler: ENTT, then the saved status and the two program counters of the frame to 08002F00H on, RETT.
            byte[] first =
            [
                0xBC, 0x10, 0x18,
                0x0C, 0xC1, 0x58, 0x20, 0xC4, 0x08, 0x00, 0x2F, 0x00,
                0x0D, 0xC1, 0x14, 0x21, 0xC4, 0x08, 0x00, 0x2F, 0x04,
                0x0E, 0xC1, 0x18, 0x22, 0xC4, 0x08, 0x00, 0x2F, 0x08,
                0x83,
            ];
            // The handler of trap 31: ENTT, then something no handler takes, so that the ND-100 gets it: a load from segment 0, which the process may not
            // read (trap 36), or, when trap 36 is the one under test, an instruction code that does not exist (trap 33).
            bool protect = number == 36;
            byte[] last = protect ? [0xBC, 0x10, 0x18, 0x00] : [0xBC, 0x10, 0x18, 0x0C, 0xC4, 0x00, 0x00, 0x00, 0x04];
            (uint Number, uint P) end = Run([.. before, 0xFE, 0x00, .. instruction, 0x03, 0xFE, 0x01, 0x03], first, number, Error | TimeOut, 0x1F & ~(protect ? 1u << 1 : 1u << 4), 0, 0,
                out CpuND500UC cpu, second: 31, secondHandler: last, data: [0x08002E00, 0x08002E00, 0x08002E40, 2, 0x08002E44, 0x08002E48, 0x08002E20, 0x18000640],
                paged: paged);
            uint inSegment = paged ? Segment : 0;
            uint at = inSegment + Program + (uint)before.Length + 2;
            uint kept = Moved * 2048 + 0x2F00;
            Assert.That(end, Is.EqualTo((protect ? 33u : 36u, inSegment + Handler + 0x83)));
            Assert.That(((cpu.Memory!.Read(kept, 4) & 0xFFFFFF1F).ToString("X"), cpu.Memory.Read(kept + 4, 4), cpu.Memory.Read(kept + 8, 4)),
                Is.EqualTo(((Error | more).ToString("X"), at, at)), "the first entry");
            Assert.That(((InTheFrame(cpu, 0x58) & 0xFFFFFF1F).ToString("X"), InTheFrame(cpu, 0x14), InTheFrame(cpu, 0x18)), Is.EqualTo((more.ToString("X"), at, at)),
                "the second entry");
        }

        /// <summary>
        /// The time-out of SOLO also stops a program with privilege: the counter (5109 sheet 6, 2E and 2B) counts with the status bit "process switch disabled" alone.
        /// </summary>
        /// <param name="privileged">
        /// True when the program has privilege.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void TimeOutWithPrivilege(bool privileged)
        {
            // SOLO, GO to itself
            (uint Number, uint P) end = Run([0xFE, 0x00, 0xC0, 0x00], [0], 30, 0, 0, privileged ? (uint)S1Status.PrivilegedInstructionAllowed : 0, 0, out _);
            Assert.That(end, Is.EqualTo((30u, Program + 2)));
        }

        /// <summary>
        /// W1 := DESC(B.8)(R3) counts R3 also when the element is outside the array. With trap 25 enabled the count is taken back before the handler gets the registers.
        /// </summary>
        /// <param name="index">
        /// R3 before the instruction. The array has two elements.
        /// </param>
        /// <param name="enabled">
        /// True when trap 25 is enabled.
        /// </param>
        /// <param name="after">
        /// R3 after the instruction or in the handler.
        /// </param>
        /// <param name="value">
        /// W1 at the end; 26 is what the handler puts there.
        /// </param>
        /// <param name="outside">
        /// True when the status bit of trap 25 is on at the end.
        /// </param>
        [TestCase(0u, true, 1u, 0x111u, false)]
        [TestCase(1u, true, 2u, 0x222u, false)]
        [TestCase(2u, false, 3u, 0x333u, true)]
        [TestCase(2u, true, 2u, 26u, false)]
        [TestCase(3u, true, 3u, 26u, false)]
        public void CountedIndexOfADescriptor(uint index, bool enabled, uint after, uint value, bool outside)
        {
            const uint Range = (uint)S1Status.DescriptorRange;
            OracleState seed = new OracleState { B = 0x2000, Tos = 0x7000, Tha = 0x3000 };
            seed.X[2] = index;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(0x74, 4, enabled ? Range : 0),
                new OracleRunner.MemCell(0x3000 + 25 * 4, 4, 0x3400),
                new OracleRunner.MemCell(0x3400, 4, 0xBC10200C),        // ENTT 10,20; W1 := 26; GO itself
                new OracleRunner.MemCell(0x3404, 4, 0x1AC00000),
                new OracleRunner.MemCell(0x2008, 4, 2),
                new OracleRunner.MemCell(0x200C, 4, 0x2100),
                new OracleRunner.MemCell(0x2100, 4, 0x111),
                new OracleRunner.MemCell(0x2104, 4, 0x222),
                new OracleRunner.MemCell(0x2108, 4, 0x333),
            ];
            uint status = 0;
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(0x3100 + 20, 4, 0), new OracleRunner.MemCell(0x3100 + 48, 4, 0)];
            OracleState end = OracleRunner.RunMicroOnly([0x0C, 0xF2, 0x42, 0x0F, 0x05, 0x0F, 0x05, 0xC0, 0x00], seed, memory, check, out uint[] frame, microCompletions: 12, budgetOverride: 4000,
                microSetup: cpu => cpu.Regs.Te = enabled ? Range : 0, microInspect: cpu => status = cpu.Regs.S1);
            bool trapped = value == 26;
            Assert.That((end.X[0], end.X[2], (status & Range) != 0, frame[0], frame[1]),
                Is.EqualTo((value, after, outside, trapped ? OracleRunner.Program : 0u, trapped ? index : 0u)));
        }

        /// <summary>
        /// Trap 25 at the second operand, when the first one has already counted its own index: both counts are taken back, and the element outside the array is
        /// not written.
        /// </summary>
        /// <param name="code">
        /// W MOVE or W COMP2.
        /// </param>
        [TestCase((byte)0x1A)]
        [TestCase((byte)0x2E)]
        public void CountedIndexOfTheFirstOperand(byte code)
        {
            const uint Range = (uint)S1Status.DescriptorRange;
            OracleState seed = new OracleState { B = 0x2000, Tos = 0x7000, Tha = 0x3000 };
            seed.X[2] = 1;
            seed.X[3] = 2;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(0x74, 4, Range),
                new OracleRunner.MemCell(0x3000 + 25 * 4, 4, 0x3400),
                new OracleRunner.MemCell(0x3400, 4, 0xBC10200C),        // ENTT 10,20; W1 := 26; GO itself
                new OracleRunner.MemCell(0x3404, 4, 0x1AC00000),
                new OracleRunner.MemCell(0x2008, 4, 2),
                new OracleRunner.MemCell(0x200C, 4, 0x2100),
                new OracleRunner.MemCell(0x2104, 4, 0x222),
                new OracleRunner.MemCell(0x2108, 4, 0x333),
            ];
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(0x3100 + 20, 4, 0), new OracleRunner.MemCell(0x2108, 4, 0)];
            OracleState end = OracleRunner.RunMicroOnly([code, 0xF2, 0x42, 0xF3, 0x42, 0xC0, 0x00], seed, memory, check, out uint[] cells, microCompletions: 12, budgetOverride: 4000,
                microSetup: cpu => cpu.Regs.Te = Range);
            Assert.That((end.X[0], end.X[2], end.X[3], cells[0], cells[1]), Is.EqualTo((26u, 1u, 2u, OracleRunner.Program, 0x333u)));
        }
    }
}
