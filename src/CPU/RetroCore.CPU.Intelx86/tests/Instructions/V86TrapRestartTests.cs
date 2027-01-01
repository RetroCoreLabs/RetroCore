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
    /// The instructions a virtual-8086 monitor traps (IN, OUT, CLI, STI, PUSHF, POPF, IRET,
    /// INT n, and the privileged ones) raise a general-protection FAULT: the CS:EIP saved for
    /// the monitor names the trapped instruction itself, and no register (ESP included) has
    /// changed.
    /// </summary>
    /// <remarks>
    /// <para>i486 Programmer's Reference Manual (1992), section 9.1 and 9.8.13: a #GP is a
    /// fault, and "the saved contents of CS and EIP registers point to the instruction which
    /// generated the exception". INT n in virtual-8086 mode with IOPL below 3 is "#GP(0)"
    /// (486prm.txt line 29212), error code 0.</para>
    /// <para>Windows 3.11 in 386 enhanced mode runs DOS in virtual-8086 mode with IOPL below
    /// 3 and an I/O permission map, and emulates each trapped instruction by reading its bytes
    /// at the saved CS:EIP. These faults saved the address of the NEXT instruction: for the
    /// BIOS's in al,A1 at F000:A3CA Windows was handed F000:A3CC, and plain win went back to
    /// DOS soon after (traced 2026-11-09). Each test runs through
    /// <see cref="Cpu8086.ExecuteOne"/>, where EIP has moved past the opcode before the check
    /// runs.</para>
    /// </remarks>
    [TestFixture]
    public class V86TrapRestartTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const uint TssBase = 0x00040000u;
        private const uint IoMapOffset = 0x68u;
        private const uint V86Code = 0x00010100u;   // 1000:0100

        // The monitor frame on the ring 0 stack (ESP0 = 0800), with an error code: error
        // code 07D8, EIP 07DC, CS 07E0, EFLAGS 07E4, ESP 07E8, SS 07EC.
        private const uint FrameError = 0x07D8u;
        private const uint FrameEip = 0x07DCu;
        private const uint FrameCs = 0x07E0u;
        private const uint FrameEsp = 0x07E8u;

        [Test]
        public void In_DeniedByTheIoMap_SavesTheIn()
        {
            var (cpu, bus) = MakeV86(0xE4, 0x60);   // in al,60
            DenyPort(bus, 0x60);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "IN AL,60");
        }

        [Test]
        public void InDx_DeniedByTheIoMap_SavesTheIn()
        {
            var (cpu, bus) = MakeV86(0xEC);   // in al,dx
            DenyPort(bus, 0xA1);
            cpu.Registers.State.EDX = 0xA1;

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "IN AL,DX");
        }

        [Test]
        public void Out_DeniedByTheIoMap_SavesTheOut()
        {
            var (cpu, bus) = MakeV86(0xE6, 0x21);   // out 21,al
            DenyPort(bus, 0x21);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "OUT 21,AL");
        }

        [Test]
        public void In_PortInTheLastMapByte_WithNoByteAfterItInTheTss_IsDenied()
        {
            // "the processor has been designed to read two bytes for every access to an I/O
            // port. To prevent exceptions from being generated when the ports with the highest
            // addresses are accessed, an extra byte needs to come after the table. This byte
            // must have all of its bits set, and it must be within the segment limit" (i486
            // PRM 1992, section 8.3.2, 486prm.txt lines 9849-9855). Here the map is one byte
            // (ports 0-7, all allowed) and the TSS ends with it, so the second byte read is
            // past the limit. Until 2026-11-10 only the bytes holding the port's own bits were
            // read, and the access went through.
            var (cpu, bus) = MakeV86(0xE4, 0x00);   // in al,00
            cpu.Registers.State.TrLimit = 0x68;

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "IN AL,00 with the map's last byte at the TSS limit");
        }

        [Test]
        public void In_PortInTheLastMapByte_WithTheEndByteInTheTss_IsAllowed()
        {
            // The same map with the all-ones end byte inside the limit: the port is allowed.
            var (cpu, bus) = MakeV86(0xE4, 0x00);   // in al,00
            cpu.Registers.State.TrLimit = 0x69;
            bus.Memory[TssBase + 0x69] = 0xFF;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.Vm, Is.True, "no fault");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x0102u), "IN ran");
        }

        [Test]
        public void Cli_AtIoplBelow3_SavesTheCli()
        {
            var (cpu, bus) = MakeV86(0xFA);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "CLI");
        }

        [Test]
        public void Sti_AtIoplBelow3_SavesTheSti()
        {
            var (cpu, bus) = MakeV86(0xFB);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "STI");
        }

        [Test]
        public void Pushf_AtIoplBelow3_SavesThePushfAndPushesNothing()
        {
            var (cpu, bus) = MakeV86(0x9C);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "PUSHF");
        }

        [Test]
        public void Popf_AtIoplBelow3_SavesThePopfAndPopsNothing()
        {
            var (cpu, bus) = MakeV86(0x9D);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "POPF");
        }

        [Test]
        public void Iret_AtIoplBelow3_SavesTheIret()
        {
            var (cpu, bus) = MakeV86(0xCF);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "IRET");
        }

        [Test]
        public void Iret_AtIopl3_WithNtSet_IsAPlainReturnNotATaskReturn()
        {
            // i486 PRM 1992, IRET, Operation (486prm.txt lines 29340-29352): in protected mode
            // "IF VM = 1 THEN #GP(0) ELSE IF NT = 1 THEN GOTO TASK-RETURN": the nested task flag
            // is looked at only outside virtual-8086 mode. At IOPL 3 the virtual-8086 IRET runs
            // as an 8086 IRET (chapter 23). Until 2026-11-10 NT was checked first, so this IRET
            // tried a task switch through the back link of the current TSS.
            var (cpu, bus) = MakeV86(0xCF);
            ref CpuState8086 s = ref cpu.Registers.State;
            s.Iopl = 3;
            s.Nt = true;
            // The 8086 IRET frame at 2000:FFF0: IP 0200, CS 1000, FLAGS 0202.
            bus.Memory[0x2FFF0] = 0x00;
            bus.Memory[0x2FFF1] = 0x02;
            bus.Memory[0x2FFF2] = 0x00;
            bus.Memory[0x2FFF3] = 0x10;
            bus.Memory[0x2FFF4] = 0x02;
            bus.Memory[0x2FFF5] = 0x02;

            cpu.ExecuteOne();

            Assert.That(s.Vm, Is.True, "still in virtual-8086 mode");
            Assert.That(s.CS, Is.EqualTo((ushort)0x1000));
            Assert.That(s.EIP, Is.EqualTo(0x0200u), "returned to the popped IP");
            Assert.That(s.ESP, Is.EqualTo(0xFFF6u), "three words popped");
            Assert.That(s.IF, Is.True, "FLAGS popped");
        }

        [Test]
        public void IntN_AtIoplBelow3_SavesTheIntWithErrorCodeZero()
        {
            var (cpu, bus) = MakeV86(0xCD, 0x21);   // int 21
            // IDT[21h]: a usable 32-bit interrupt gate, privilege 3. The gate is read and
            // checked before the virtual-8086 IOPL check (an unusable gate gives
            // #GP(21h * 8 + 2) instead). The i486 manual does not state the order; the INT operation
            // in the SDM Vol 2A (page 3-473) puts the IOPL check first. With this gate both give #GP(0).
            uint gate = IdtBase + 0x21u * 8u;
            bus.Memory[gate + 0] = 0x00;
            bus.Memory[gate + 1] = 0x30;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0xEE;

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "INT 21");
        }

        [Test]
        public void IntN_AtIoplBelow3_ThroughATaskGate_IsStillTrapped()
        {
            // "#GP(0) fault if IOPL is less than 3, for the INT n instruction only" (486prm.txt
            // line 29219) names no gate type: a task gate is no exception. Until 2026-11-10 the
            // task switch was made before the IOPL check.
            var (cpu, bus) = MakeV86(0xCD, 0x21);   // int 21
            SeedGate(bus, 0x21, 0xE5);              // present, privilege 3, task gate

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "INT 21 through a task gate");
        }

        [Test]
        public void Interrupt_WithNoTssLoaded_ShutsDownInsteadOfBeingDropped()
        {
            // An interrupt from virtual-8086 mode goes through INTERRUPT-TO-INNER-PRIVILEGE,
            // which first reads "the new stack in current TSS" (486prm.txt lines 29029-29031).
            // With no TSS loaded (TR limit 0) that read is outside the TSS: #TS, which is
            // raised from virtual-8086 mode again, so #DF and then shutdown. Until 2026-11-10
            // the interrupt was dropped and virtual-8086 mode went on past the INT.
            var (cpu, bus) = MakeV86(0xCD, 0x21);   // int 21
            ref CpuState8086 s = ref cpu.Registers.State;
            s.Iopl = 3;
            SeedGate(bus, 0x21, 0xEE);
            s.TrLimit = 0;

            cpu.ExecuteOne();

            Assert.That(s.Shutdown, Is.True, "no monitor stack: the processor shuts down");
        }

        [Test]
        public void Interrupt_MonitorStackWithoutRoom_ShutsDownWithTheV86StateKept()
        {
            // "IF 32-bit gate THEN New stack must have room for 20 bytes else #SS(0)"
            // (486prm.txt lines 29057-29059), checked before "SS <- TSS.SS0" (line 29105). SS0
            // = 18h has limit 0Fh and ESP0 = 10h, so there are 16 bytes. The #SS is raised
            // from virtual-8086 mode again and fails the same way, so #DF and shutdown, and
            // nothing was written below the 16 bytes. Until 2026-11-10 SS0:ESP0 was loaded
            // unchecked and the frame pushed into it.
            var (cpu, bus) = MakeV86(0xCD, 0x21);   // int 21
            ref CpuState8086 s = ref cpu.Registers.State;
            s.Iopl = 3;
            SeedGate(bus, 0x21, 0xEE);
            uint small = GdtBase + 0x18;
            bus.Memory[small] = 0x0F;               // limit 0Fh, byte granular, base 0
            bus.Memory[small + 5] = 0x92;           // ring 0 writable data
            bus.Memory[small + 6] = 0x40;           // 32-bit
            bus.Memory[TssBase + 8] = 0x18;
            WriteDword(bus, TssBase + 4, 0x00000010);
            bus.Memory[0x0C] = 0xA5;                // a byte the frame would overwrite

            cpu.ExecuteOne();

            Assert.That(s.Shutdown, Is.True, "no room on the monitor stack: the processor shuts down");
            Assert.That(bus.Memory[0x0C], Is.EqualTo((byte)0xA5), "nothing pushed onto the stack that failed its check");
        }

        [Test]
        public void Interrupt_ThroughAGateToAPrivilege3Handler_IsAGeneralProtectionFault()
        {
            // The i486 manual lists among the #GP causes "Interrupt or exception through an
            // interrupt or trap gate from virtual-8086 mode to a handler at a privilege level
            // other than 0" (486prm.txt lines 10950-10951), and "If loading a descriptor
            // causes the exception, the error code contains a selector to the descriptor"
            // (lines 10954-10955): the gate's code selector, 20h. The gate at IDT[21h] points
            // to 0020:00003000, a privilege 3 code segment. Until 2026-11-10 the handler was
            // entered at privilege 0 with the V86 frame.
            var (cpu, bus) = MakeV86(0xCD, 0x21);   // int 21
            ref CpuState8086 s = ref cpu.Registers.State;
            s.Iopl = 3;
            SeedSeg(bus, GdtBase + 0x20, 0xFA);     // ring 3 32-bit code
            SeedGate(bus, 0x21, 0xEE);
            bus.Memory[IdtBase + 0x21u * 8u + 2] = 0x20;

            cpu.ExecuteOne();

            ref CpuState8086 after = ref cpu.Registers.State;
            Assert.That(after.EIP, Is.EqualTo(0x00002000u), "the #GP handler");
            Assert.That(bus.ReadMemory32(FrameError), Is.EqualTo(0x20u), "the error code names the code selector");
            Assert.That(bus.ReadMemory32(FrameEip), Is.EqualTo(0x0100u), "the saved IP is the INT");
        }

        [Test]
        public void Interrupt_ThroughAGateToAConformingLevel0Segment_IsAGeneralProtectionFault()
        {
            // A conforming segment runs at the caller's privilege, 3 here, so its handler is
            // "at a privilege level other than 0" (486prm.txt lines 10950-10951). Section
            // 23.3.1 says the gate "must point to a nonconforming, privilege-level 0" code
            // segment (lines 20996-20997).
            var (cpu, bus) = MakeV86(0xCD, 0x21);   // int 21
            ref CpuState8086 s = ref cpu.Registers.State;
            s.Iopl = 3;
            SeedSeg(bus, GdtBase + 0x20, 0x9E);     // ring 0 32-bit conforming code
            SeedGate(bus, 0x21, 0xEE);
            bus.Memory[IdtBase + 0x21u * 8u + 2] = 0x20;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00002000u), "the #GP handler");
            Assert.That(bus.ReadMemory32(FrameError), Is.EqualTo(0x20u), "the error code names the code selector");
        }

        [Test]
        public void Int3_AtIoplBelow3_GoesToTheBreakpointGate()
        {
            // The IOPL check is "for the INT n instruction only"; "Interrupt 3 (0CCH)
            // generates a breakpoint exception" (i486 PRM 1992, INT, virtual-8086 mode
            // exceptions, 486prm.txt lines 29219-29221). INT 3 is a trap: the saved IP is the
            // next instruction.
            var (cpu, bus) = MakeV86(0xCC);
            SeedGate(bus, 0x03, 0xEE);

            cpu.ExecuteOne();

            AssertDelivered(cpu, bus, "INT 3", 0x0101u);
        }

        [Test]
        public void Into_AtIoplBelow3_GoesToTheOverflowGate()
        {
            // "the INTO instruction generates an overflow exception if the OF flag is set"
            // (486prm.txt line 29221), with no IOPL check.
            var (cpu, bus) = MakeV86(0xCE);
            cpu.Registers.State.OF = true;
            SeedGate(bus, 0x04, 0xEE);

            cpu.ExecuteOne();

            AssertDelivered(cpu, bus, "INTO", 0x0101u);
        }

        [Test]
        public void IntN_AtIopl3_GateOfPrivilege0_IsAGeneralProtectionFault()
        {
            // "IF software interrupt (* i.e. caused by INT n, INT 3, or INTO *) THEN IF gate
            // descriptor DPL < CPL THEN #GP(vector number * 8 + 2 + EXT)" (486prm.txt lines
            // 28993-28996). CPL is 3 in virtual-8086 mode, so a privilege 0 gate faults.
            var (cpu, bus) = MakeV86(0xCD, 0x21);   // int 21
            cpu.Registers.State.Iopl = 3;
            SeedGate(bus, 0x21, 0x8E);

            cpu.ExecuteOne();

            AssertGateFault(cpu, bus, "INT 21 at IOPL 3", 0x21);
        }

        [Test]
        public void Int3_GateOfPrivilege0_IsAGeneralProtectionFault()
        {
            var (cpu, bus) = MakeV86(0xCC);
            SeedGate(bus, 0x03, 0x8E);

            cpu.ExecuteOne();

            AssertGateFault(cpu, bus, "INT 3", 0x03);
        }

        [Test]
        public void MovFromCr0_InV86_SavesTheMov()
        {
            var (cpu, bus) = MakeV86(0x0F, 0x20, 0xC0);   // mov eax,cr0

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "MOV EAX,CR0");
        }

        [Test]
        public void Hlt_InV86_IsPrivileged()
        {
            // "#GP(0); the HLT instruction is a privileged instruction" (i486 PRM 1992, HLT,
            // 486prm.txt line 28486); CPL is 3 in virtual-8086 mode.
            var (cpu, bus) = MakeV86(0xF4);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "HLT");
        }

        [Test]
        public void Lmsw_InV86_IsPrivileged()
        {
            // "#GP(0) if the current privilege level is not 0" (i486 PRM 1992, LMSW, 486prm.txt
            // lines 30588 and 30601 for virtual-8086 mode).
            var (cpu, bus) = MakeV86(0x0F, 0x01, 0xF0);   // lmsw ax
            cpu.Registers.State.EAX = 0x000F;

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "LMSW AX");
            Assert.That(cpu.Registers.State.CR0 & 0xFu, Is.EqualTo(0x1u), "CR0 MP, EM, TS unchanged");
        }

        [Test]
        public void Invd_InV86_IsPrivileged()
        {
            // INVD and WBINVD are privileged (i486 PRM 1992, 486prm.txt lines 21338-21340).
            var (cpu, bus) = MakeV86(0x0F, 0x08);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "INVD");
        }

        [Test]
        public void Wbinvd_InV86_IsPrivileged()
        {
            var (cpu, bus) = MakeV86(0x0F, 0x09);

            cpu.ExecuteOne();

            AssertTrapped(cpu, bus, "WBINVD");
        }

        // The #GP(0) handler was entered, and its frame names 1000:0100 with the V86 stack
        // pointer unchanged (FFF0).
        internal static void AssertTrapped(Cpu8086 cpu, TestBus bus, string what)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.Vm, Is.False, what + ": the monitor was entered");
            Assert.That(s.EIP, Is.EqualTo(0x00002000u), what + ": the #GP handler");
            Assert.That(bus.ReadMemory32(FrameError), Is.EqualTo(0u), what + ": error code 0");
            Assert.That(bus.ReadMemory32(FrameEip), Is.EqualTo(0x0100u), what + ": the saved IP is the trapped instruction");
            Assert.That(bus.ReadMemory32(FrameCs) & 0xFFFF, Is.EqualTo(0x1000u), what + ": the saved CS");
            Assert.That(bus.ReadMemory32(FrameEsp), Is.EqualTo(0xFFF0u), what + ": the saved SP is unchanged");
        }

        // The gate for the vector was entered (handler 0008:00003000) with the saved IP given.
        // Nine dwords are pushed (GS, FS, DS, ES, SS, ESP, EFLAGS, CS, EIP), so EIP is at
        // 0800 - 24h = 07DC, the same place as in a #GP frame; there is no error code.
        private static void AssertDelivered(Cpu8086 cpu, TestBus bus, string what, uint savedIp)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.Vm, Is.False, what + ": the monitor was entered");
            Assert.That(s.EIP, Is.EqualTo(0x00003000u), what + ": its own gate, not the #GP handler");
            Assert.That(bus.ReadMemory32(FrameEip), Is.EqualTo(savedIp), what + ": the saved IP");
        }

        // The #GP handler was entered with the gate error code vector * 8 + 2 and the saved
        // IP naming the INT itself.
        private static void AssertGateFault(Cpu8086 cpu, TestBus bus, string what, int vector)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.Vm, Is.False, what + ": the monitor was entered");
            Assert.That(s.EIP, Is.EqualTo(0x00002000u), what + ": the #GP handler");
            Assert.That(bus.ReadMemory32(FrameError), Is.EqualTo((uint)(vector * 8 + 2)), what + ": the gate error code");
            Assert.That(bus.ReadMemory32(FrameEip), Is.EqualTo(0x0100u), what + ": the saved IP is the INT");
        }

        // IDT[vector] = a 32-bit gate to 0008:00003000 with the given access byte.
        private static void SeedGate(TestBus bus, int vector, byte access)
        {
            uint gate = IdtBase + (uint)vector * 8u;
            bus.Memory[gate + 0] = 0x00;
            bus.Memory[gate + 1] = 0x30;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = access;
        }

        private static void DenyPort(TestBus bus, int port)
        {
            uint at = TssBase + IoMapOffset + (uint)(port >> 3);
            bus.Memory[at] = (byte)(bus.Memory[at] | (1 << (port & 7)));
        }

        // Protected mode, paging off, a 32-bit TSS (ESP0 = 0800, SS0 = 10) with an I/O map at
        // TSS+68h (all ports allowed until DenyPort), IDT[0Dh] = a 32-bit interrupt gate to
        // 0008:00002000, and virtual-8086 mode at IOPL 0: CS = 1000, IP = 0100, SS = 2000,
        // SP = FFF0, DS = ES = 3000.
        internal static (Cpu8086 cpu, TestBus bus) MakeV86(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0x9A);   // ring 0 32-bit code
            SeedSeg(bus, GdtBase + 0x10, 0x92);   // ring 0 32-bit data / stack
            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0xFFFF;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            s.TrBase = TssBase;
            s.TrLimit = 0x2069;
            s.TrAccess = 0x8B;
            WriteDword(bus, TssBase + 4, 0x00000800);
            bus.Memory[TssBase + 8] = 0x10;
            bus.Memory[TssBase + 0x66] = (byte)IoMapOffset;
            bus.Memory[TssBase + 0x67] = 0x00;

            uint gate = IdtBase + 0x0Du * 8u;
            bus.Memory[gate + 0] = 0x00;
            bus.Memory[gate + 1] = 0x20;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0x8E;

            s.Vm = true;
            s.Iopl = 0;
            SegmentLoader.Load(ref s, 1, 0x1000);
            SegmentLoader.Load(ref s, 2, 0x2000);
            SegmentLoader.Load(ref s, 3, 0x3000);
            SegmentLoader.Load(ref s, 0, 0x3000);
            s.EIP = 0x0100;
            s.ESP = 0xFFF0;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[V86Code + i] = code[i];
            }
            return (cpu, bus);
        }

        // Base 0, limit 4 GB, 32-bit.
        private static void SeedSeg(TestBus bus, uint addr, byte access)
        {
            bus.Memory[addr] = 0xFF;
            bus.Memory[addr + 1] = 0xFF;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = 0xCF;
        }

        private static void WriteDword(TestBus bus, uint addr, uint v)
        {
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
            bus.Memory[addr + 2] = (byte)(v >> 16);
            bus.Memory[addr + 3] = (byte)(v >> 24);
        }
    }
}
