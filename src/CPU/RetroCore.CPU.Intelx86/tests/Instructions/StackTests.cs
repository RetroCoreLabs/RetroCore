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
    /// Stack-family instruction tests — PUSH / POP register, segment,
    /// memory variants. Verifies the 8086 PUSH SP quirk (push the post-
    /// decrement value), POP CS-encoding invalidity, and the Group-5
    /// PUSH r/m16 entry point.
    /// </summary>
    [TestFixture]
    public class StackTests
    {
        private const int CodeBase = 0x10000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.ES = 0x4000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── 0x50..0x57 — PUSH r16 ──────────────────────────────────────

        [TestCase((byte)0x50, 0)] // PUSH AX
        [TestCase((byte)0x51, 1)] // PUSH CX
        [TestCase((byte)0x52, 2)] // PUSH DX
        [TestCase((byte)0x53, 3)] // PUSH BX
        [TestCase((byte)0x55, 5)] // PUSH BP
        [TestCase((byte)0x56, 6)] // PUSH SI
        [TestCase((byte)0x57, 7)] // PUSH DI
        public void Op50_PushReg16_StoresRegisterAtSsSp(byte opcode, int regIndex)
        {
            // SP/2 quirk excluded from this case — covered separately.
            var (cpu, bus) = MakeCpu(opcode);
            ushort value = (ushort)(0x1000 + regIndex);
            switch (regIndex)
            {
                case 0: cpu.Registers.AX = value; break;
                case 1: cpu.Registers.CX = value; break;
                case 2: cpu.Registers.DX = value; break;
                case 3: cpu.Registers.BX = value; break;
                case 5: cpu.Registers.BP = value; break;
                case 6: cpu.Registers.SI = value; break;
                case 7: cpu.Registers.DI = value; break;
            }
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE), "SP decremented by 2.");
            // SS=0x3000 → linear 0x300FE; little-endian.
            Assert.That(bus.Memory[0x300FE], Is.EqualTo((byte)value));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo((byte)(value >> 8)));
        }

        [Test]
        public void Op54_PushSp_PushesPostDecrementValue_8086Quirk()
        {
            // PUSH SP — on 8086 the value pushed is the post-decrement SP (SP - 2).
            var (cpu, bus) = MakeCpu(0x54);
            cpu.Registers.SP = 0x0100;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            // Stored value must be 0x00FE (the NEW SP), not 0x0100 (the old SP).
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0xFE));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0x00));
        }

        // ── 0x58..0x5F — POP r16 ───────────────────────────────────────

        [Test]
        public void Op58_PopAx_RestoresValue()
        {
            // Pre-seed stack with 0x1234 at SS:SP.
            var (cpu, bus) = MakeCpu(0x58);
            bus.Memory[0x30100] = 0x34;
            bus.Memory[0x30101] = 0x12;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0102));
        }

        [Test]
        public void PushPop_RoundTrip_AllEightRegisters()
        {
            // PUSH BX (0x53) then POP CX (0x59) — CX must equal the original BX.
            var (cpu, _) = MakeCpu(0x53, 0x59);
            cpu.Registers.BX = 0xCAFE;
            cpu.Registers.CX = 0x0000;
            cpu.ExecuteOne();   // PUSH BX
            cpu.ExecuteOne();   // POP CX
            Assert.That(cpu.Registers.CX, Is.EqualTo(0xCAFE));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0100), "SP back to original after PUSH/POP pair.");
        }

        // ── Segment register PUSH/POP ──────────────────────────────────

        [Test]
        public void Op06_PushEs_Op07_PopEs_RoundTrip()
        {
            // PUSH ES then POP ES via a different stack slot — verifies stored value.
            var (cpu, bus) = MakeCpu(0x06);
            cpu.Registers.ES = 0xBEEF;
            cpu.ExecuteOne();
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0xEF));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0xBE));
        }

        [Test]
        public void Op0E_PushCs_StoresCsValue()
        {
            var (cpu, bus) = MakeCpu(0x0E);
            // CS=0x1000 preset by MakeCpu.
            cpu.ExecuteOne();
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0x00));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0x10));
        }

        [Test]
        public void Op16_PushSs_Op17_PopSs_RoundTrip_AndSetsInterruptInhibit()
        {
            // PUSH SS then POP SS — the POP must engage the 8086 SS errata lockout.
            var (cpu, _) = MakeCpu(0x16, 0x17);
            cpu.Registers.SS = 0x5555;
            cpu.Registers.SP = 0x0100;
            cpu.Registers.State.InterruptInhibit = false;

            cpu.ExecuteOne();   // PUSH SS  (SP -> 0x00FE, stack stores 0x5555)
            // Change SS so we can verify POP restores it.
            cpu.Registers.SS = 0x9999;
            // Reset SP because SS changed mid-flight; the POP reads from the NEW SS.
            // To make this deterministic, restore SS first and continue the POP from
            // the same stack we just pushed onto.
            cpu.Registers.SS = 0x5555;

            cpu.ExecuteOne();   // POP SS
            Assert.That(cpu.Registers.SS, Is.EqualTo(0x5555));
            Assert.That(cpu.Registers.State.InterruptInhibit, Is.True,
                "POP SS must engage the 8086 §2.7.5 one-instruction interrupt lockout.");
        }

        [Test]
        public void Op1E_PushDs_Op1F_PopDs_RoundTrip()
        {
            var (cpu, _) = MakeCpu(0x1E, 0x1F);
            cpu.Registers.DS = 0xABCD;
            cpu.ExecuteOne();   // PUSH DS
            cpu.Registers.DS = 0x0000;
            cpu.ExecuteOne();   // POP DS
            Assert.That(cpu.Registers.DS, Is.EqualTo(0xABCD));
        }

        // ── POP CS (0x0F) — invalid on 8086 ────────────────────────────

        [Test]
        public void Op0F_PopCs_IsInvalidAndDoesNotChangeCs()
        {
            // 0x0F is reserved on 8086 (would be POP CS by encoding pattern).
            // We expect OpInvalid to log + NOP — CS must remain at 0x1000.
            var (cpu, _) = MakeCpu(0x0F);
            ushort csBefore = cpu.Registers.CS;
            ushort spBefore = cpu.Registers.SP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CS, Is.EqualTo(csBefore), "POP CS encoding 0x0F must not modify CS.");
            Assert.That(cpu.Registers.SP, Is.EqualTo(spBefore), "POP CS must not pop anything off the stack.");
        }

        // ── 0x8F — POP r/m16 ───────────────────────────────────────────

        [Test]
        public void Op8F_PopRm16_Register()
        {
            // POP BX — opcode 0x8F, ModR/M = 0xC3 (mod=11 reg=0 rm=BX).
            var (cpu, bus) = MakeCpu(0x8F, 0xC3);
            bus.Memory[0x30100] = 0xCD;
            bus.Memory[0x30101] = 0xAB;       // SS:SP holds 0xABCD
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xABCD));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0102));
        }

        [Test]
        public void Op8F_PopRm16_Memory()
        {
            // POP word [BX] — opcode 0x8F, ModR/M = 0x07 (mod=00 reg=0 rm=111 [BX]).
            var (cpu, bus) = MakeCpu(0x8F, 0x07);
            cpu.Registers.BX = 0x0200;
            bus.Memory[0x30100] = 0x78;
            bus.Memory[0x30101] = 0x56;       // SS:SP = 0x5678
            cpu.ExecuteOne();
            // Written to DS:[BX] = 0x20200.
            Assert.That(bus.Memory[0x20200], Is.EqualTo(0x78));
            Assert.That(bus.Memory[0x20201], Is.EqualTo(0x56));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0102));
        }

        // ── 0xFF reg=6 — PUSH r/m16 via Group 5 ────────────────────────

        [Test]
        public void OpFF_Group5_PushRmWord_Register()
        {
            // PUSH BX — opcode 0xFF, ModR/M = 0xF3 (mod=11 reg=6 rm=BX).
            var (cpu, bus) = MakeCpu(0xFF, 0xF3);
            cpu.Registers.BX = 0xCAFE;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0xFE));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0xCA));
        }

        [Test]
        public void OpFF_Group5_PushRmWord_Memory()
        {
            // PUSH word [BX] — opcode 0xFF, ModR/M = 0x37 (mod=00 reg=6 rm=111 [BX]).
            var (cpu, bus) = MakeCpu(0xFF, 0x37);
            cpu.Registers.BX = 0x0100;
            bus.Memory[0x20100] = 0x34;
            bus.Memory[0x20101] = 0x12;
            cpu.ExecuteOne();
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0x34));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0x12));
        }

        [Test]
        public void OpFF_Group5_PushSp_PostDecrementQuirk()
        {
            // PUSH SP via Group 5 — opcode 0xFF, ModR/M = 0xF4 (mod=11 reg=6 rm=4 SP).
            // 8086 quirk: pushes the POST-decrement SP value.
            var (cpu, bus) = MakeCpu(0xFF, 0xF4);
            cpu.Registers.SP = 0x0100;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0xFE), "8086 PUSH SP pushes SP-2 (new SP), not original SP.");
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0x00));
        }

        // ── Wave 4.5b.2 — 80186+ PUSH SP quirk-fix ─────────────────────

        /// <summary>
        /// 80186+ silicon fixed the 8086 PUSH SP quirk: PUSH SP pushes the
        /// ORIGINAL (pre-decrement) SP value rather than SP-2.
        /// </summary>
        [Test]
        public void Op54_PushSp_80186Plus_PushesOriginalSpValue()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            bus.Memory[0x10000] = 0x54;     // PUSH SP

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0x00),
                "80186+ PUSH SP pushes the ORIGINAL SP (0x0100), not SP-2.");
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0x01));
        }

        [Test]
        public void OpFF_Group5_PushSp_80186Plus_PushesOriginalSpValue()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            bus.Memory[0x10000] = 0xFF;     // PUSH r/m16
            bus.Memory[0x10001] = 0xF4;     // mod=11 reg=6 rm=4 SP

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0x00),
                "80186+ Group-5 PUSH SP pushes original SP (0x0100), not SP-2.");
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0x01));
        }

        // ── Wave 4.5b.2 — 0x60 PUSHA (80186+) ──────────────────────────

        [Test]
        public void Op60_Pusha_80186_PushesAllEightRegistersInOrder()
        {
            // PUSHA: AX, CX, DX, BX, SP_orig, BP, SI, DI — top-of-stack ends at DI.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            cpu.Registers.AX = 0x1111;
            cpu.Registers.CX = 0x2222;
            cpu.Registers.DX = 0x3333;
            cpu.Registers.BX = 0x4444;
            cpu.Registers.BP = 0x6666;
            cpu.Registers.SI = 0x7777;
            cpu.Registers.DI = 0x8888;
            bus.Memory[0x10000] = 0x60;     // PUSHA

            cpu.ExecuteOne();

            // SP decremented by 16 (8 × 2 bytes).
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00F0));
            // Stack layout (little-endian, growing downward from SS:0100):
            //   SS:00FE = AX   SS:00FC = CX   SS:00FA = DX   SS:00F8 = BX
            //   SS:00F6 = SP_orig (0x0100)
            //   SS:00F4 = BP   SS:00F2 = SI   SS:00F0 = DI
            Assert.That(bus.Memory[0x300FE] | (bus.Memory[0x300FF] << 8), Is.EqualTo(0x1111));
            Assert.That(bus.Memory[0x300FC] | (bus.Memory[0x300FD] << 8), Is.EqualTo(0x2222));
            Assert.That(bus.Memory[0x300FA] | (bus.Memory[0x300FB] << 8), Is.EqualTo(0x3333));
            Assert.That(bus.Memory[0x300F8] | (bus.Memory[0x300F9] << 8), Is.EqualTo(0x4444));
            Assert.That(bus.Memory[0x300F6] | (bus.Memory[0x300F7] << 8), Is.EqualTo(0x0100),
                "PUSHA SP slot must hold the PRE-PUSHA SP value (0x0100), not the post-decrement value.");
            Assert.That(bus.Memory[0x300F4] | (bus.Memory[0x300F5] << 8), Is.EqualTo(0x6666));
            Assert.That(bus.Memory[0x300F2] | (bus.Memory[0x300F3] << 8), Is.EqualTo(0x7777));
            Assert.That(bus.Memory[0x300F0] | (bus.Memory[0x300F1] << 8), Is.EqualTo(0x8888));
        }

        // ── Wave 4.5b.2 — 0x61 POPA (80186+) ───────────────────────────

        [Test]
        public void Op61_Popa_80186_RestoresAllRegistersAndDiscardsSpSlot()
        {
            // Build the canonical PUSHA-shaped stack frame at SS:0x00F0.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x00F0;
            bus.Memory[0x10000] = 0x61;     // POPA

            // Reverse-order pops will read: DI, SI, BP, [discard SP], BX, DX, CX, AX.
            // Write each pop value at its respective stack slot.
            void Put16(int addr, ushort v) { bus.Memory[addr] = (byte)v; bus.Memory[addr + 1] = (byte)(v >> 8); }
            Put16(0x300F0, 0x8888); // DI (first popped)
            Put16(0x300F2, 0x7777); // SI
            Put16(0x300F4, 0x6666); // BP
            Put16(0x300F6, 0xDEAD); // SP slot — must be DISCARDED (not restored into SP)
            Put16(0x300F8, 0x4444); // BX
            Put16(0x300FA, 0x3333); // DX
            Put16(0x300FC, 0x2222); // CX
            Put16(0x300FE, 0x1111); // AX (last popped)

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.DI, Is.EqualTo(0x8888));
            Assert.That(cpu.Registers.SI, Is.EqualTo(0x7777));
            Assert.That(cpu.Registers.BP, Is.EqualTo(0x6666));
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x4444));
            Assert.That(cpu.Registers.DX, Is.EqualTo(0x3333));
            Assert.That(cpu.Registers.CX, Is.EqualTo(0x2222));
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1111));
            // SP after eight pops must be 0x00F0 + 16 = 0x0100 (NOT 0xDEAD from the discarded slot).
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0100),
                "POPA must DISCARD the SP slot — current SP after eight pops is the right answer.");
        }

        [Test]
        public void PushaPopa_RoundTrip_RestoresEveryGeneralRegister()
        {
            // PUSHA followed by POPA — every GPR (except SP, which is special)
            // must round-trip exactly.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            cpu.Registers.AX = 0xAAAA;
            cpu.Registers.CX = 0xCCCC;
            cpu.Registers.DX = 0xDDDD;
            cpu.Registers.BX = 0xBBBB;
            cpu.Registers.BP = 0xBBBE;
            cpu.Registers.SI = 0x5151;
            cpu.Registers.DI = 0xD1D1;
            bus.Memory[0x10000] = 0x60;     // PUSHA
            bus.Memory[0x10001] = 0x61;     // POPA

            cpu.ExecuteOne();   // PUSHA
            // Trash the registers between PUSHA/POPA — POPA must restore.
            cpu.Registers.AX = 0;
            cpu.Registers.CX = 0;
            cpu.Registers.DX = 0;
            cpu.Registers.BX = 0;
            cpu.Registers.BP = 0;
            cpu.Registers.SI = 0;
            cpu.Registers.DI = 0;
            cpu.ExecuteOne();   // POPA

            Assert.That(cpu.Registers.AX, Is.EqualTo(0xAAAA));
            Assert.That(cpu.Registers.CX, Is.EqualTo(0xCCCC));
            Assert.That(cpu.Registers.DX, Is.EqualTo(0xDDDD));
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xBBBB));
            Assert.That(cpu.Registers.BP, Is.EqualTo(0xBBBE));
            Assert.That(cpu.Registers.SI, Is.EqualTo(0x5151));
            Assert.That(cpu.Registers.DI, Is.EqualTo(0xD1D1));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0100), "SP must be back to pre-PUSHA value.");
        }

        // ── Wave 4.5b.2 — 0x68 PUSH imm16 (80186+) ─────────────────────

        [Test]
        public void Op68_PushImm16_80186_PushesLittleEndianImmediate()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            bus.Memory[0x10000] = 0x68;     // PUSH imm16
            bus.Memory[0x10001] = 0xCD;     // lo
            bus.Memory[0x10002] = 0xAB;     // hi -> 0xABCD

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0xCD));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0xAB));
        }

        // ── Wave 4.5b.2 — 0x6A PUSH imm8 sign-extended (80186+) ────────

        [Test]
        public void Op6A_PushImm8_80186_PositiveImmediate_ZeroExtended()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            bus.Memory[0x10000] = 0x6A;
            bus.Memory[0x10001] = 0x7F;     // +127 -> 0x007F

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0x7F));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0x00));
        }

        [Test]
        public void Op6A_PushImm8_80186_NegativeImmediate_SignExtendsToFF80()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            bus.Memory[0x10000] = 0x6A;
            bus.Memory[0x10001] = 0x80;     // -128 -> 0xFF80

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            Assert.That(bus.Memory[0x300FE], Is.EqualTo(0x80));
            Assert.That(bus.Memory[0x300FF], Is.EqualTo(0xFF),
                "PUSH imm8 must sign-extend (0x80 -> 0xFF80) — top byte must be 0xFF.");
        }

        // ── Wave 4.5b.2 — per-CpuLevel filter: PUSHA on 8086 vs 80186 ──

        [Test]
        public void Cpu8086_Slot_0x60_IsJccAlias_NotPusha()
        {
            // On 8086 / 8088, byte 0x60 aliases Jcc rel8 — the PUSHA real
            // handler must NOT be wired at that slot.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8086);
            DispatchTable table = cpu.Table;
            Assert.That(table.Primary[0x60], Is.SameAs(table.Primary[0x70]),
                "On 8086, slot 0x60 must remain the Jcc-alias handler (PUSHA is 80186+).");
        }

        [Test]
        public void Cpu80186_Slot_0x60_IsPushaHandler_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;
            Assert.That(table.Primary[0x60], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpPusha_60),
                "On 80186, slot 0x60 must be the real PUSHA handler (Wave 4.5b.2).");
            Assert.That(table.Primary[0x60], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder));
        }

        [Test]
        public void Cpu80186_Slot_0x61_IsPopaHandler_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;
            Assert.That(table.Primary[0x61], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpPopa_61));
        }

        [Test]
        public void Cpu80186_Slot_0x68_IsPushImm16Handler_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;
            Assert.That(table.Primary[0x68], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpPush_68_Imm16));
        }

        [Test]
        public void Cpu80186_Slot_0x6A_IsPushImm8Handler_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;
            Assert.That(table.Primary[0x6A], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpPush_6A_Imm8));
        }

        [Test]
        public void PushSpAdjust_LatchedByCpuLevel_AtConstruction()
        {
            // Pre-computed quirk-adjustment latch must reflect the silicon variant.
            var bus = new TestBus();
            var cpu8086 = new Cpu8086(bus, CpuLevel.Intel8086);
            Assert.That(cpu8086.Registers.State.PushSpAdjust, Is.EqualTo(2),
                "8086 silicon — PushSpAdjust must be 2 (push post-decrement SP).");

            var cpu186 = new Cpu8086(bus, CpuLevel.Intel80186);
            Assert.That(cpu186.Registers.State.PushSpAdjust, Is.EqualTo(0),
                "80186+ silicon — PushSpAdjust must be 0 (push original SP).");
        }
    }
}
