//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase C-7 (2026-05-18) — verifies protected-mode interrupt
    /// delivery via the IDT. Covers (1) INT n in PE=1 reads the IDT
    /// gate, not the real-mode IVT; (2) interrupt gate clears IF,
    /// trap gate preserves IF; (3) error code push when applicable;
    /// (4) gate-not-present logs and leaves CPU state intact; (5)
    /// out-of-range vector beyond IDTR.Limit handled gracefully; (6)
    /// real-mode INT path (PE=0) is unchanged.
    /// </summary>
    [TestFixture]
    public class ProtectedModeInterruptTests
    {
        private const int CodeBase = 0x10000;
        private const uint IdtBase = 0x00080000u;
        private const uint GdtBase = 0x00020000u;

        // Build a 386 CPU in protected mode with:
        //   GDT[1] (sel 0x0008): code 32-bit, Base=0x000A0000, limit 0xFFFF
        //   IDT[0x21]: interrupt gate → selector 0x0008, offset 0x1234
        //   IDT[0x22]: trap gate      → selector 0x0008, offset 0x5678
        //   IDT[0x23]: gate with P=0
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;

            // Seed GDT[1] — code segment with target base.
            SeedSegmentDescriptor(bus, GdtBase + 0x08,
                limit: 0xFFFF, baseAddr: 0x000A0000, access: 0x9A, flags: 0);

            // Seed IDT gates.
            // Gate at vector 0x21 — 32-bit interrupt gate (type 0xE):
            //   offset = 0x00001234, selector = 0x0008, access = 0x8E (P=1, DPL=0, type=0xE)
            SeedGate(bus, IdtBase + 0x21 * 8, offset: 0x00001234, selector: 0x0008, access: 0x86);
            // Gate at vector 0x22 — 32-bit trap gate (type 0xF), access = 0x8F
            SeedGate(bus, IdtBase + 0x22 * 8, offset: 0x00005678, selector: 0x0008, access: 0x87);
            // Gate at vector 0x23 — not present (access = 0x0E)
            SeedGate(bus, IdtBase + 0x23 * 8, offset: 0x00009ABC, selector: 0x0008, access: 0x0E);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;     // 256 entries × 8 = 0x800 bytes

            // Flip to protected mode.
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            // Prime CS / SS shadows for INT delivery's PushWord and the
            // subsequent SegmentLoader.Load on the gate's target CS.
            cpu.Registers.State.CsBase = 0x00010000u;
            cpu.Registers.State.CsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.CsAccess = 0x93;
            cpu.Registers.State.SsBase = 0x00030000u;
            cpu.Registers.State.SsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.SsAccess = 0x93;
            cpu.Registers.State.InterruptInhibit = false;

            return (cpu, bus);
        }

        private static void SeedSegmentDescriptor(TestBus bus, uint addr, uint limit, uint baseAddr, byte access, byte flags)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4));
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

        // ── Interrupt gate ───────────────────────────────────────────────

        [Test]
        public void ProtectedInterrupt_InterruptGate_LoadsTargetCsIp_ClearsIf()
        {
            var (cpu, _) = MakeCpu386Pm();
            cpu.Registers.IF = true;
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(ref cpu.Registers.State, 0x21);

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x1234));
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x0008));
            Assert.That(cpu.Registers.State.CsBase, Is.EqualTo(0x000A0000u),
                "CS shadow base must come from GDT[1].Base via SegmentLoader");
            Assert.That(cpu.Registers.IF, Is.False, "Interrupt gate must clear IF");
            Assert.That(cpu.Registers.TF, Is.False, "Interrupt gate must clear TF");
        }

        // ── Trap gate ────────────────────────────────────────────────────

        [Test]
        public void ProtectedInterrupt_TrapGate_LoadsTargetCsIp_PreservesIf()
        {
            var (cpu, _) = MakeCpu386Pm();
            cpu.Registers.IF = true;
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(ref cpu.Registers.State, 0x22);

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x5678));
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x0008));
            Assert.That(cpu.Registers.IF, Is.True, "Trap gate must preserve IF");
        }

        // ── Stack frame ──────────────────────────────────────────────────

        [Test]
        public void ProtectedInterrupt_PushesFlagsCsIp_OnStack()
        {
            var (cpu, bus) = MakeCpu386Pm();
            ushort origIp = 0x5555;
            cpu.Registers.IP = origIp;
            cpu.Registers.IF = true;
            cpu.Registers.SP = 0x0100;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(ref cpu.Registers.State, 0x21);

            // After: SP decremented by 6 (FLAGS + CS + IP, 2 bytes each).
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x00FA));

            // Top of stack (SP=0x00FA) → IP
            ushort pushedIp = (ushort)(bus.Memory[0x300FA] | (bus.Memory[0x300FB] << 8));
            ushort pushedCs = (ushort)(bus.Memory[0x300FC] | (bus.Memory[0x300FD] << 8));
            ushort pushedFlags = (ushort)(bus.Memory[0x300FE] | (bus.Memory[0x300FF] << 8));
            Assert.That(pushedIp, Is.EqualTo(origIp));
            Assert.That(pushedCs, Is.EqualTo((ushort)0x1000));
            // Pushed FLAGS has bit 1 set (always-1 reserved) and IF=1 was set.
            Assert.That((pushedFlags & 0x200), Is.EqualTo(0x200), "Pushed FLAGS must reflect IF=1");
        }

        [Test]
        public void ProtectedInterrupt_WithErrorCode_PushesErrorCodeLast()
        {
            var (cpu, bus) = MakeCpu386Pm();
            cpu.Registers.SP = 0x0100;
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(ref cpu.Registers.State, 0x21, errorCode: 0x0042, hasErrorCode: true);

            // After: SP decremented by 8 (FLAGS + CS + IP + error code).
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x00F8));
            ushort topWord = (ushort)(bus.Memory[0x300F8] | (bus.Memory[0x300F9] << 8));
            Assert.That(topWord, Is.EqualTo((ushort)0x0042),
                "Error code must be the last word pushed (lowest stack address)");
        }

        // ── Bad gate / IDT range ────────────────────────────────────────

        [Test]
        public void ProtectedInterrupt_NotPresentGate_DoesNotJump()
        {
            var (cpu, _) = MakeCpu386Pm();
            ushort origIp = cpu.Registers.IP;
            ushort origCs = cpu.Registers.CS;
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(ref cpu.Registers.State, 0x23);

            Assert.That(cpu.Registers.IP, Is.EqualTo(origIp),
                "Not-present gate must not transfer control (Phase C-7 v1 logs + continues; no #NP delivery yet)");
            Assert.That(cpu.Registers.CS, Is.EqualTo(origCs));
        }

        [Test]
        public void ProtectedInterrupt_VectorBeyondIdtLimit_DoesNotJump()
        {
            var (cpu, _) = MakeCpu386Pm();
            cpu.Registers.State.IdtrLimit = 0x0007;     // Only 1 entry fits (slot 0).
            ushort origIp = cpu.Registers.IP;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(ref cpu.Registers.State, 0x21);

            Assert.That(cpu.Registers.IP, Is.EqualTo(origIp),
                "Vector beyond IDTR.Limit must not transfer control");
        }

        // ── Real mode INT path still works ──────────────────────────────

        [Test]
        public void RealMode_RaiseInterrupt_StillUsesIvt()
        {
            // Real-mode 386 CPU, IVT entry 0x21 at physical 0x84:
            //   IP = 0x9999, CS = 0xAAAA.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0010;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1000);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x3000);
            cpu.Registers.State.InterruptInhibit = false;

            // IVT[0x21] at linear 0x21*4 = 0x84.
            bus.Memory[0x84] = 0x99; bus.Memory[0x85] = 0x99;     // IP = 0x9999
            bus.Memory[0x86] = 0xAA; bus.Memory[0x87] = 0xAA;     // CS = 0xAAAA

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(ref cpu.Registers.State, 0x21);

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x9999));
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0xAAAA));
            Assert.That(cpu.Registers.IF, Is.False, "Real-mode INT clears IF");
        }
    }
}
