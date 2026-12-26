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
    /// A fault on a segment-register load (MOV Sreg, POP Sreg, LDS / LES / LSS / LFS / LGS)
    /// saves the address of the instruction that faulted, with the stack pointer and the
    /// destination register as they were before it, so the handler can load the segment
    /// and run the instruction again.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986) section 9.1: a fault "is reported
    /// with the machine restored to a state that permits the instruction to be restarted",
    /// and the CS:EIP saved for a fault points at the faulting instruction. Section 9.8.11
    /// (segment not present, interrupt 11): the handler makes the segment present and
    /// returns, and the instruction is run again.</para>
    /// <para>Windows 3.11 in standard mode loads its segments on demand this way. PROGMAN
    /// ran mov es, dx at 0CCF:00C7 with a segment not yet in memory; the #NP was raised with
    /// the saved IP at 00C9, Windows loaded the segment and returned past the mov, the next
    /// instruction used ES = 0 and Windows showed "PROGMAN: an error has occurred" (traced
    /// 2026-11-09).</para>
    /// </remarks>
    [TestFixture]
    public class SegmentLoadFaultRestartTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const ushort StartIp = 0x0500;
        private const ushort StartSp = 0x1000;

        // GDT slots: 0x08 ring 0 code, 0x10 ring 0 data, 0x28 data NOT present, 0x30 system.
        private const ushort NotPresentData = 0x28;
        private const ushort SystemDescriptor = 0x30;

        [Test]
        public void MovEsDx_SegmentNotPresent_SavesTheMovItself()
        {
            // 8E C2 - mov es, dx (the PROGMAN instruction).
            var (cpu, bus) = MakePm(0x8E, 0xC2);
            cpu.Registers.DX = NotPresentData;

            cpu.ExecuteOne();

            AssertFaultFrame(cpu, bus, 0x1100, NotPresentData, "#NP on mov es, dx");
        }

        [Test]
        public void MovDsAx_SystemDescriptor_SavesTheMovItself()
        {
            // 8E D8 - mov ds, ax.
            var (cpu, bus) = MakePm(0x8E, 0xD8);
            cpu.Registers.AX = SystemDescriptor;

            cpu.ExecuteOne();

            AssertFaultFrame(cpu, bus, 0x1300, SystemDescriptor, "#GP on mov ds, ax");
        }

        [Test]
        public void MovSsDx_SegmentNotPresent_SavesTheMovItself()
        {
            // 8E D2 - mov ss, dx.
            var (cpu, bus) = MakePm(0x8E, 0xD2);
            cpu.Registers.DX = NotPresentData;

            cpu.ExecuteOne();

            AssertFaultFrame(cpu, bus, 0x1200, NotPresentData, "#SS on mov ss, dx");
        }

        [Test]
        public void PopEs_SegmentNotPresent_LeavesTheWordOnTheStack()
        {
            // 07 - pop es, with the not-present selector on top of the stack.
            var (cpu, bus) = MakePm(0x07);
            bus.Memory[StartSp] = (byte)NotPresentData;
            bus.Memory[StartSp + 1] = 0;

            cpu.ExecuteOne();

            // The frame is pushed below the ORIGINAL stack top, so the selector word is
            // still there for the restarted pop.
            AssertFaultFrame(cpu, bus, 0x1100, NotPresentData, "#NP on pop es");
            Assert.That(bus.Memory[StartSp], Is.EqualTo((byte)NotPresentData), "the selector word is still on the stack");
        }

        [Test]
        public void LesBx_SegmentNotPresent_LeavesBxUnchanged()
        {
            // C4 1E 00 06 - les bx, [0600]; the far pointer there is 0028:1234.
            var (cpu, bus) = MakePm(0xC4, 0x1E, 0x00, 0x06);
            bus.Memory[0x0600] = 0x34;
            bus.Memory[0x0601] = 0x12;
            bus.Memory[0x0602] = (byte)NotPresentData;
            bus.Memory[0x0603] = 0;
            cpu.Registers.BX = 0x5555;

            cpu.ExecuteOne();

            AssertFaultFrame(cpu, bus, 0x1100, NotPresentData, "#NP on les bx");
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x5555), "the faulting les does not write bx");
        }

        // Checks the handler was entered and the frame a 16-bit gate pushes at CPL 0:
        // error code, IP, CS, FLAGS, below the stack top the instruction started with.
        private static void AssertFaultFrame(Cpu8086 cpu, TestBus bus, ushort handlerIp, ushort selector, string what)
        {
            Assert.That(cpu.Registers.IP, Is.EqualTo(handlerIp), what + ": the handler is entered");
            Assert.That(cpu.Registers.SP, Is.EqualTo(StartSp - 8), what + ": four words pushed below the starting stack top");
            int sp = StartSp - 8;
            int errorCode = bus.Memory[sp] | (bus.Memory[sp + 1] << 8);
            int savedIp = bus.Memory[sp + 2] | (bus.Memory[sp + 3] << 8);
            int savedCs = bus.Memory[sp + 4] | (bus.Memory[sp + 5] << 8);
            Assert.That(errorCode, Is.EqualTo(selector), what + ": the error code is the selector");
            Assert.That(savedIp, Is.EqualTo(StartIp), what + ": the saved IP is the faulting instruction");
            Assert.That(savedCs, Is.EqualTo(0x08), what + ": the saved CS");
        }

        private static (Cpu8086 cpu, TestBus bus) MakePm(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0x9A);   // ring 0 code
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0x92);   // ring 0 data, present, writable
            SeedSeg(bus, GdtBase + 0x28, 0xFFFF, 0x12);   // data, writable, NOT present
            SeedSeg(bus, GdtBase + 0x30, 0xFFFF, 0x82);   // system descriptor (S=0)

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x00FF;

            InstallGate(bus, 11, 0x1100);   // #NP
            InstallGate(bus, 12, 0x1200);   // #SS
            InstallGate(bus, 13, 0x1300);   // #GP

            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            // CPL 0: CS, SS and DS are the ring 0 descriptors (all base 0).
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x08);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x10);
            SegmentLoader.Load(ref cpu.Registers.State, 3, 0x10);
            cpu.Registers.State.SP = StartSp;
            cpu.Registers.State.IP = StartIp;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[StartIp + i] = code[i];
            }
            return (cpu, bus);
        }

        private static void InstallGate(TestBus bus, int vector, ushort offset)
        {
            uint g = IdtBase + (uint)vector * 8u;
            bus.Memory[g + 0] = (byte)(offset & 0xFF);
            bus.Memory[g + 1] = (byte)(offset >> 8);
            bus.Memory[g + 2] = 0x08;     // ring 0 code selector
            bus.Memory[g + 3] = 0x00;
            bus.Memory[g + 5] = 0x86;     // present, DPL 0, 16-bit interrupt gate
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, byte access)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)((limit >> 16) & 0x0F);
        }
    }
}
