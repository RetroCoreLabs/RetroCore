//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Wave 4.5b.2 — functional tests for the 80186+ high-level-language
    /// support trio: ENTER (0xC8), LEAVE (0xC9), and BOUND (0x62). These
    /// opcodes were placeholder slots on the dispatch table after Wave 4.5b.1
    /// and are wired to real handlers in Wave 4.5b.2.
    /// </summary>
    /// <remarks>
    /// Every CPU constructed here passes <see cref="CpuLevel.Intel80186"/> so
    /// the per-instance dispatch table populates these three slots. On
    /// <see cref="CpuLevel.Intel8086"/> or <see cref="CpuLevel.Intel8088"/>
    /// the same opcode bytes alias RET / Jcc and these tests would fail —
    /// that filter is asserted in <c>DispatchTablePerCpuLevelTests</c>.
    /// </remarks>
    [TestFixture]
    public class Enter80186Tests
    {
        private const int CodeBase = 0x10000;
        private const int StackBase = 0x30000;
        private const int DataBase = 0x20000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu186(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.ES = 0x4000;
            cpu.Registers.SP = 0x0100;
            cpu.Registers.BP = 0x0080;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── 0xC8 — ENTER imm16, imm8 ───────────────────────────────────

        [Test]
        public void OpC8_Enter_Level0_PushesBp_SetsBp_AllocatesLocals()
        {
            // ENTER 0x10, 0 — allocate 16 bytes for locals, no nesting.
            // Sequence: push old BP (0x0080) at SS:0x00FE,
            //           frame_pointer = post-push SP = 0x00FE,
            //           BP = 0x00FE,
            //           SP = 0x00FE - 0x10 = 0x00EE.
            var (cpu, bus) = MakeCpu186(0xC8, 0x10, 0x00, 0x00);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.BP, Is.EqualTo(0x00FE), "BP must point to the saved-old-BP slot.");
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00EE), "SP must be reduced by the local-storage immediate.");
            ushort savedBp = (ushort)(bus.Memory[StackBase + 0x00FE] | (bus.Memory[StackBase + 0x00FF] << 8));
            Assert.That(savedBp, Is.EqualTo(0x0080), "Old BP must be pushed at the frame-pointer slot.");
            // IP advanced past the 4-byte instruction (opcode + imm16 + imm8).
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0004));
        }

        [Test]
        public void OpC8_Enter_Level1_PushesBp_PushesFramePointer_NoStaticLinkWalk()
        {
            // ENTER 0x08, 1 — 8 bytes locals, nesting level 1.
            // For level 1 the inner FOR loop (i=1; i < 1) does not execute,
            // so we only push BP then push the frame_pointer, then BP=fp,
            // SP -= 8.
            //   push BP (0x0080) -> SS:0x00FE, SP=0x00FE
            //   fp = 0x00FE
            //   push fp -> SS:0x00FC, SP=0x00FC
            //   BP = 0x00FE
            //   SP = 0x00FC - 8 = 0x00F4
            var (cpu, bus) = MakeCpu186(0xC8, 0x08, 0x00, 0x01);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.BP, Is.EqualTo(0x00FE));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00F4));
            ushort savedBp = (ushort)(bus.Memory[StackBase + 0x00FE] | (bus.Memory[StackBase + 0x00FF] << 8));
            ushort framePtr = (ushort)(bus.Memory[StackBase + 0x00FC] | (bus.Memory[StackBase + 0x00FD] << 8));
            Assert.That(savedBp, Is.EqualTo(0x0080), "Old BP saved at fp slot.");
            Assert.That(framePtr, Is.EqualTo(0x00FE), "Frame pointer pushed as display anchor.");
        }

        [Test]
        public void OpC8_Enter_NestingLevelMasked_To_5_Bits()
        {
            // ENTER 0, 0xFF — second imm masked to 5 bits → 0x1F = 31.
            // With nesting level 31 the loop walks i=1..30 reading BP-2 each
            // time. Seed the memory so the walk reads predictable values.
            var (cpu, bus) = MakeCpu186(0xC8, 0x00, 0x00, 0xFF);
            // Fill SS:0x00 ... SS:0x7E with a pattern so the walk doesn't
            // read random zeros (avoid undefined comparison surprises).
            for (int i = 0; i < 0x80; i++)
            {
                bus.Memory[StackBase + i] = (byte)(i & 0xFF);
            }
            cpu.ExecuteOne();

            // Level 31 ran the loop 30 times so 30 static links + 1 frame_pointer
            // were pushed beyond the saved-BP word.
            // SP after: 0x100 - 2 (BP push) - 30*2 (static-link pushes) - 2 (fp push) = 0xC0.
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00C0),
                "Nesting level masked to 5 bits — level=31, loop runs 30 times then pushes fp.");
        }

        // ── 0xC9 — LEAVE ───────────────────────────────────────────────

        [Test]
        public void OpC9_Leave_RestoresSpAndBp()
        {
            // LEAVE — SP = BP; BP = pop(). Seed BP = 0x00FE and put the
            // "saved old BP" word at SS:0x00FE so the pop returns it.
            var (cpu, bus) = MakeCpu186(0xC9);
            cpu.Registers.BP = 0x00FE;
            cpu.Registers.SP = 0x0040; // anywhere below BP
            bus.Memory[StackBase + 0x00FE] = 0x80;  // low byte of saved BP value 0x0080
            bus.Memory[StackBase + 0x00FF] = 0x00;
            cpu.ExecuteOne();

            // Step 1: SP = BP = 0x00FE.  Step 2: pop into BP → 0x0080; SP increments to 0x0100.
            Assert.That(cpu.Registers.BP, Is.EqualTo(0x0080));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0100));
        }

        [Test]
        public void OpC8_C9_RoundTrip_RestoresOriginalSpAndBp()
        {
            // Combined ENTER + LEAVE must return SP / BP to their initial values.
            var (cpu, bus) = MakeCpu186(0xC8, 0x10, 0x00, 0x00, 0xC9);
            ushort initialSp = cpu.Registers.SP;
            ushort initialBp = cpu.Registers.BP;
            cpu.ExecuteOne(); // ENTER 0x10, 0
            cpu.ExecuteOne(); // LEAVE
            Assert.That(cpu.Registers.SP, Is.EqualTo(initialSp), "LEAVE must undo ENTER's SP adjustment.");
            Assert.That(cpu.Registers.BP, Is.EqualTo(initialBp), "LEAVE must restore the original BP.");
        }

        // ── 0x62 — BOUND r16, m32 ──────────────────────────────────────

        [Test]
        public void Op62_Bound_InRange_DoesNotInterrupt()
        {
            // BOUND BX, [bounds] — DS:bounds = lo=0, hi=99. BX=50 is in range.
            // ModR/M: mod=00 reg=011 (BX) rm=110 (disp16) → 0x1E.
            // disp16 = 0x0100 → bounds at DS:0x0100.
            var (cpu, bus) = MakeCpu186(0x62, 0x1E, 0x00, 0x01);
            cpu.Registers.BX = 50;
            // DS:0x0100 = lo bound 0; DS:0x0102 = hi bound 99.
            bus.Memory[DataBase + 0x0100] = 0; bus.Memory[DataBase + 0x0101] = 0;
            bus.Memory[DataBase + 0x0102] = 99; bus.Memory[DataBase + 0x0103] = 0;

            ushort originalCs = cpu.Registers.CS;
            ushort originalSp = cpu.Registers.SP;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.CS, Is.EqualTo(originalCs), "In-range BOUND must not vector through INT 5.");
            Assert.That(cpu.Registers.SP, Is.EqualTo(originalSp), "In-range BOUND must not push anything.");
            // IP advanced past the 4-byte instruction (opcode + mod/rm + disp16).
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0004));
        }

        [Test]
        public void Op62_Bound_BelowLower_RaisesInt5()
        {
            // Same shape as above, BX=-1 (signed) — below lower bound 0.
            var (cpu, bus) = MakeCpu186(0x62, 0x1E, 0x00, 0x01);
            cpu.Registers.BX = 0xFFFF; // -1 signed
            bus.Memory[DataBase + 0x0100] = 0; bus.Memory[DataBase + 0x0101] = 0;
            bus.Memory[DataBase + 0x0102] = 99; bus.Memory[DataBase + 0x0103] = 0;
            // Seed IVT[5] at physical 0x14 → CS:IP = 0x9000:0x1234.
            bus.Memory[0x14] = 0x34; bus.Memory[0x15] = 0x12;
            bus.Memory[0x16] = 0x00; bus.Memory[0x17] = 0x90;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.CS, Is.EqualTo(0x9000), "BOUND out-of-range must vector through IVT[5].");
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.IF, Is.False, "Interrupt entry must clear IF.");
            Assert.That(cpu.Registers.TF, Is.False, "Interrupt entry must clear TF.");
        }

        [Test]
        public void Op62_Bound_AboveUpper_RaisesInt5()
        {
            // BX=100 — above upper bound 99.
            var (cpu, bus) = MakeCpu186(0x62, 0x1E, 0x00, 0x01);
            cpu.Registers.BX = 100;
            bus.Memory[DataBase + 0x0100] = 0; bus.Memory[DataBase + 0x0101] = 0;
            bus.Memory[DataBase + 0x0102] = 99; bus.Memory[DataBase + 0x0103] = 0;
            bus.Memory[0x14] = 0x34; bus.Memory[0x15] = 0x12;
            bus.Memory[0x16] = 0x00; bus.Memory[0x17] = 0x90;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.CS, Is.EqualTo(0x9000));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x1234));
        }

        [Test]
        public void Op62_Bound_OnExactBounds_DoesNotInterrupt()
        {
            // BX = lower bound (== 0) must NOT raise; BX = upper bound (== 99) must NOT raise.
            // Inclusive on both ends per Intel: condition is value < lo OR value > hi.
            var (cpu, bus) = MakeCpu186(0x62, 0x1E, 0x00, 0x01);
            cpu.Registers.BX = 0;
            bus.Memory[DataBase + 0x0100] = 0; bus.Memory[DataBase + 0x0101] = 0;
            bus.Memory[DataBase + 0x0102] = 99; bus.Memory[DataBase + 0x0103] = 0;
            ushort cs = cpu.Registers.CS;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CS, Is.EqualTo(cs), "Value == lower bound must NOT trigger INT 5.");
        }
    }
}
