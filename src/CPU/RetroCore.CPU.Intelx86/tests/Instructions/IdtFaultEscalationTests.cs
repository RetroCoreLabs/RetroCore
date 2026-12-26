//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase 2 (2026-09-06) — faults the IDT cannot deliver must not loop
    /// silently. MEASURED on pcat386 / pcat486 with the Bochs rombios: with
    /// IDTR limit 0 a #UD was raised 85,788 times at the same EIP because the
    /// IDT walk logged and returned, so the CPU re-executed the faulting
    /// instruction forever. Silicon (Intel SDM Vol 3A §6.12 / §6.13 / §6.15
    /// Table 6-5) does #UD → #GP(vector*8 + 2, IDT bit) → #DF → shutdown, and a
    /// PC/AT board resets on shutdown. These tests pin every link of that chain:
    /// the exact vector sequence, the error codes, the #NP arm, the real-mode
    /// 80286+ IDTR limit check, and that a shut-down CPU executes nothing more.
    /// </summary>
    [TestFixture]
    public class IdtFaultEscalationTests
    {
        private const uint IdtBase = 0x00080000u;
        private const uint GdtBase = 0x00020000u;
        private const uint CodeBase = 0x000A0000u;   // GDT[1] = selector 0x0008
        private const uint StackBase = 0x00030000u;
        private const ushort StackTop = 0x0100;

        // Every vector RaiseInterrupt dispatched during the test, in order.
        private readonly List<byte> _vectors = new List<byte>();

        [SetUp]
        public void SetUp()
        {
            _vectors.Clear();
            Cpu8086.DebugVectorRaised = RecordVector;
        }

        [TearDown]
        public void TearDown()
        {
            Cpu8086.DebugVectorRaised = null;
        }

        private void RecordVector(byte vector)
        {
            _vectors.Add(vector);
        }

        /// <summary>
        /// 80386 in protected mode, CPL 0, CS = GDT[1] (base 0xA0000), SS flat
        /// at 0x30000, IDTR at 0x80000 with the given limit. UD2 (0F 0B) is
        /// planted at CS:0.
        /// </summary>
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386PmWithUd2(ushort idtLimit)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            SeedSeg(bus, GdtBase + 0x08, limit: 0xFFFF, baseAddr: CodeBase, access: 0x9A);
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = idtLimit;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            cpu.Registers.State.CS = 0x0008;
            cpu.Registers.State.EIP = 0;
            cpu.Registers.State.CsBase = CodeBase;
            cpu.Registers.State.CsLimit = 0xFFFFu;
            cpu.Registers.State.CsAccess = 0x9A;
            cpu.Registers.State.SS = 0x0010;
            cpu.Registers.State.SP = StackTop;
            cpu.Registers.State.SsBase = StackBase;
            cpu.Registers.State.SsLimit = 0xFFFFu;
            cpu.Registers.State.SsAccess = 0x93;
            cpu.Registers.State.InterruptInhibit = false;

            // UD2 — 0F 0B: the documented always-#UD opcode.
            bus.Memory[CodeBase] = 0x0F;
            bus.Memory[CodeBase + 1] = 0x0B;
            return (cpu, bus);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)((limit >> 16) & 0x0F);
            bus.Memory[addr + 7] = (byte)(baseAddr >> 24);
        }

        private static void SeedGate(TestBus bus, uint addr, uint offset, ushort selector, byte access)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = 0;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(offset >> 16);
            bus.Memory[addr + 7] = (byte)(offset >> 24);
        }

        // ── IDT limit 0: #UD → #GP → #DF → shutdown ─────────────────────────

        /// <summary>
        /// The measured pcat386 stall, now the silicon chain: with IDTR limit 0
        /// no gate is reachable, so #UD → #GP (gate 6 out of range) → #DF (the
        /// #GP gate is out of range too, contributory-while-contributory) →
        /// shutdown (the #DF gate is out of range: a fault while delivering #DF).
        /// Exactly three vectors, then the CPU stops, EIP still at the UD2.
        /// </summary>
        [Test]
        public void IdtLimit0_Ud2_ProtectedMode_Raises_UD_GP_DF_ThenShutdown()
        {
            var (cpu, _) = MakeCpu386PmWithUd2(idtLimit: 0);
            int shutdownEvents = 0;
            cpu.OnShutdown = () => shutdownEvents++;

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 6, 13, 8 }),
                "the exact chain is #UD, #GP, #DF — nothing else, in that order");
            Assert.That(cpu.Registers.State.Shutdown, Is.True, "a fault while delivering #DF is shutdown");
            Assert.That(cpu.Registers.State.Halted, Is.True, "shutdown also reads as halted (Phase C-8 behaviour kept)");
            Assert.That(shutdownEvents, Is.EqualTo(1), "OnShutdown fires exactly once");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0u), "the fault rewind leaves EIP at the UD2");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0008), "no gate was entered");
            Assert.That(cpu.Registers.State.DeliveringFaultClass, Is.EqualTo(CpuState8086.FaultClassNone),
                "the per-instruction latch is released after delivery");
        }

        /// <summary>
        /// After shutdown the CPU executes nothing: 1000 more ExecuteOne calls
        /// raise no vector, leave EIP alone, and retire no instruction. Only
        /// Reset brings it back, at the reset vector.
        /// </summary>
        [Test]
        public void Shutdown_CpuExecutesNothingFurther_UntilReset()
        {
            var (cpu, _) = MakeCpu386PmWithUd2(idtLimit: 0);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.Shutdown, Is.True);
            long retired = cpu.Registers.State.TotalInstructionsExecuted;
            _vectors.Clear();

            // Even a pending NMI does not wake a shut-down core here.
            cpu.Registers.State.NmiPending = true;
            for (int i = 0; i < 1000; i++)
            {
                cpu.ExecuteOne();
            }

            Assert.That(_vectors.Count, Is.EqualTo(0), "no vector is dispatched while shut down");
            Assert.That(cpu.Registers.State.TotalInstructionsExecuted, Is.EqualTo(retired), "nothing retires while shut down");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.Shutdown, Is.True);

            cpu.Reset();
            Assert.That(cpu.Registers.State.Shutdown, Is.False, "RESET leaves shutdown");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0xFFFF));
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0u));
            Assert.That((cpu.Registers.State.CR0 & 0x1u), Is.EqualTo(0u), "back in real mode");
        }

        // ── IDT with a present #GP gate: the #GP handler runs with the gate error code ──

        /// <summary>
        /// Vector 6 cannot be past a limit that still covers vector 13, so
        /// vector 6 is made unusable by its TYPE: a gate whose type nibble is 2
        /// (an LDT descriptor, not a gate) → #GP with error code (6 &lt;&lt; 3) | 2 =
        /// 0x32, delivered through the present 32-bit #GP gate at IDT[13]. The
        /// handler frame holds EFLAGS / CS / EIP(=0, the UD2) / error code 0x32.
        /// </summary>
        [Test]
        public void BadGateType_Ud2_DeliversGpWithGateErrorCode_0x32()
        {
            var (cpu, bus) = MakeCpu386PmWithUd2(idtLimit: 0x07FF);
            SeedGate(bus, IdtBase + 6 * 8, offset: 0x1111, selector: 0x0008, access: 0x82);     // present, type 2 = not a gate
            SeedGate(bus, IdtBase + 13 * 8, offset: 0xAABB, selector: 0x0008, access: 0x8E);    // present 32-bit interrupt gate

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 6, 13 }), "#UD then #GP, and the #GP is delivered");
            Assert.That(cpu.Registers.State.Shutdown, Is.False);
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0xAABBu), "in the #GP handler");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0008));
            // 32-bit gate frame: [SP] = error code, [SP+4] = EIP, [SP+8] = CS, [SP+12] = EFLAGS.
            int sp = cpu.Registers.State.SP;
            Assert.That(sp, Is.EqualTo(StackTop - 16), "four dwords pushed");
            Assert.That(bus.ReadMemory32(StackBase + (uint)sp), Is.EqualTo(0x32u), "error code = (6 << 3) | IDT bit");
            Assert.That(bus.ReadMemory32(StackBase + (uint)sp + 4), Is.EqualTo(0u), "return EIP = the faulting UD2");
            Assert.That(bus.ReadMemory32(StackBase + (uint)sp + 8), Is.EqualTo(0x0008u), "return CS");
        }

        /// <summary>
        /// Same as above but the #UD gate is genuinely past the IDTR limit
        /// (limit 0x2F covers vectors 0..5 only) — that cannot deliver the #GP
        /// through the IDT either, so the chain must run #UD → #GP(0x32) → #DF →
        /// shutdown. This pins that "out of range" takes the #GP arm, and that a
        /// limit which excludes vector 13 as well does not hang the core.
        /// </summary>
        [Test]
        public void GateBeyondLimit_Ud2_TakesGpArm_ThenEscalates()
        {
            var (cpu, bus) = MakeCpu386PmWithUd2(idtLimit: 0x2F);
            SeedGate(bus, IdtBase + 13 * 8, offset: 0xAABB, selector: 0x0008, access: 0x8E);    // present but beyond the limit

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 6, 13, 8 }));
            Assert.That(cpu.Registers.State.Shutdown, Is.True);
        }

        /// <summary>
        /// The #NP arm feeding the Table 6-5 escalation: the #UD gate is NOT
        /// PRESENT, the #NP slot (11) is all zero (so not present either), and a
        /// present #DF gate sits at IDT[8]. #NP is contributory, so the second
        /// #NP raised during the first #NP's delivery is contributory-while-
        /// contributory → #DF, delivered through the present #DF gate with
        /// error code 0.
        /// </summary>
        [Test]
        public void GateNotPresent_Ud2_RaisesNp_ThenDfThroughPresentDfGate()
        {
            var (cpu, bus) = MakeCpu386PmWithUd2(idtLimit: 0x07FF);
            SeedGate(bus, IdtBase + 6 * 8, offset: 0x1111, selector: 0x0008, access: 0x0E);     // NOT present 32-bit interrupt gate
            SeedGate(bus, IdtBase + 8 * 8, offset: 0xEEFF, selector: 0x0008, access: 0x8E);     // present #DF gate

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 6, 11, 8 }),
                "#UD → #NP (gate 6 not present) → the second #NP (gate 11 absent: IDT slot is zero) is escalated to #DF before dispatch, so the hook sees 8");
            Assert.That(cpu.Registers.State.Shutdown, Is.False);
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0xEEFFu), "in the #DF handler");
            int sp = cpu.Registers.State.SP;
            Assert.That(bus.ReadMemory32(StackBase + (uint)sp), Is.EqualTo(0u), "#DF error code is always 0");
        }

        /// <summary>
        /// The #NP arm on its own: #UD gate not present, #NP gate present → the
        /// #NP handler runs with error code (6 &lt;&lt; 3) | 2 = 0x32.
        /// </summary>
        [Test]
        public void GateNotPresent_Ud2_DeliversNpWithGateErrorCode()
        {
            var (cpu, bus) = MakeCpu386PmWithUd2(idtLimit: 0x07FF);
            SeedGate(bus, IdtBase + 6 * 8, offset: 0x1111, selector: 0x0008, access: 0x0E);     // NOT present
            SeedGate(bus, IdtBase + 11 * 8, offset: 0xCCDD, selector: 0x0008, access: 0x8E);    // present #NP gate

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 6, 11 }));
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0xCCDDu), "in the #NP handler");
            int sp = cpu.Registers.State.SP;
            Assert.That(bus.ReadMemory32(StackBase + (uint)sp), Is.EqualTo(0x32u), "#NP error code = (6 << 3) | IDT bit");
        }

        // ── External interrupt: the EXT bit ──────────────────────────────────

        /// <summary>
        /// An IRQ acknowledged from the PIC whose gate is out of range raises
        /// #GP with the EXT bit set: (vector &lt;&lt; 3) | 2 | 1. Vector 0x20 is
        /// beyond a limit of 0xFF (vectors 0..31); the #GP gate at 13 is inside.
        /// </summary>
        [Test]
        public void ExternalIrq_GateBeyondLimit_GpErrorCodeHasExtBit()
        {
            var (cpu, bus) = MakeCpu386PmWithUd2(idtLimit: 0x00FF);
            SeedGate(bus, IdtBase + 13 * 8, offset: 0xAABB, selector: 0x0008, access: 0x8E);
            cpu.Registers.State.IF = true;
            cpu.Registers.State.IntrPending = true;
            cpu.OnInterruptAcknowledge = () => 0x20;

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 0x20, 13 }));
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0xAABBu), "in the #GP handler");
            int sp = cpu.Registers.State.SP;
            Assert.That(bus.ReadMemory32(StackBase + (uint)sp), Is.EqualTo((uint)((0x20 << 3) | 2 | 1)),
                "error code carries IDT + EXT bits for an external event");
        }

        // ── Real mode: vector beyond the IDTR limit (80286+) ─────────────────

        private static (Cpu8086 cpu, TestBus bus) MakeRealMode(CpuLevel level)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.CS = 0x1000;
            s.IP = 0x0100;
            s.SS = 0x2000;
            s.SP = 0x0200;
            // IVT[3] and IVT[13] both point at recognisable handlers.
            bus.WriteMemory16(3 * 4, 0x0040);
            bus.WriteMemory16(3 * 4 + 2, 0x3000);
            bus.WriteMemory16(13 * 4, 0x0050);
            bus.WriteMemory16(13 * 4 + 2, 0x3000);
            bus.Memory[0x10100] = 0xCC;   // INT 3
            return (cpu, bus);
        }

        /// <summary>
        /// 80286 real mode, IDTR limit 0x0B (vectors 0..2 only): INT 3 is past
        /// the limit → #GP (Intel SDM Vol 2A "INT n", real-address-mode
        /// exceptions). Vector 13 is past the limit too → #DF → shutdown.
        /// Real mode pushes no error code, so the only thing to see is the
        /// vector chain and the shutdown.
        /// </summary>
        [Test]
        public void RealMode_286_VectorBeyondIdtrLimit_RaisesGp_ThenEscalates()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80286);
            cpu.Registers.State.IdtrLimit = 0x0B;

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 3, 13, 8 }));
            Assert.That(cpu.Registers.State.Shutdown, Is.True);
        }

        /// <summary>
        /// 80286 real mode, IDTR limit 0x3F (vectors 0..15): INT 0x10 is past
        /// the limit → #GP, and the #GP handler at IVT[13] RUNS in real mode.
        /// The frame is the plain FLAGS / CS / IP of the faulting INT (IP at the
        /// INT itself — #GP is a fault), no error code.
        /// </summary>
        [Test]
        public void RealMode_286_VectorBeyondIdtrLimit_GpHandlerRuns()
        {
            var (cpu, bus) = MakeRealMode(CpuLevel.Intel80286);
            cpu.Registers.State.IdtrLimit = 0x3F;
            bus.Memory[0x10100] = 0xCD;   // INT 10h
            bus.Memory[0x10101] = 0x10;

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 0x10, 13 }));
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x3000));
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)0x0050), "in the real-mode #GP handler");
            Assert.That(cpu.Registers.State.SP, Is.EqualTo((ushort)(0x0200 - 6)), "FLAGS, CS, IP — no error code in real mode");
            Assert.That(bus.ReadMemory16(0x20000 + 0x0200 - 6), Is.EqualTo((ushort)0x0100), "return IP = the faulting INT (fault, not trap)");
            Assert.That(bus.ReadMemory16(0x20000 + 0x0200 - 4), Is.EqualTo((ushort)0x1000), "return CS");
        }

        /// <summary>
        /// 8086: no IDTR exists, so a lowered IdtrLimit changes nothing — INT 3
        /// dispatches through IVT[3] as always.
        /// </summary>
        [Test]
        public void RealMode_8086_IdtrLimitIgnored_Int3Dispatches()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel8086);
            cpu.Registers.State.IdtrLimit = 0x0B;

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 3 }));
            Assert.That(cpu.Registers.State.Shutdown, Is.False);
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x3000));
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)0x0040));
        }

        /// <summary>
        /// 80286 real mode with the reset IDTR limit 0x3FF: every vector is in
        /// range, INT 3 dispatches normally — the check never fires on a stock
        /// real-mode machine.
        /// </summary>
        [Test]
        public void RealMode_286_ResetIdtrLimit_Int3Dispatches()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80286);
            Assert.That(cpu.Registers.State.IdtrLimit, Is.EqualTo((ushort)0x3FF), "reset value");

            cpu.ExecuteOne();

            Assert.That(_vectors, Is.EqualTo(new List<byte> { 3 }));
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)0x0040));
        }
    }
}
