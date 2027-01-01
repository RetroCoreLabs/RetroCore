//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;
using Insn = RetroCore.CPU.Intelx86.Instructions.Instructions;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Which flags POPF, POPFD, IRET, IRETD and a task switch may change: every mode, privilege level,
    /// I/O privilege level and operand size on the 80286, 80386 and 80486.
    /// </summary>
    /// <remarks>
    /// <para>Documents:</para>
    ///  - 80286 and 80287 Programmer's Reference Manual (210498-005, 1987): POPF (page B-86), IRET (page
    ///    B-51), section 10.1.
    ///  - 80386 Programmer's Reference Manual (1986): POPF, IRET, sections 8.3.1, 14.7 and 15.3.
    ///  - i486 Programmer's Reference Manual (1992): section 3.8.2, POPF (page 26-235), IRET (pages
    ///    26-173 to 26-177), sections 7.5, 9.7.1.2, 23.3 and 23.4.
    /// <para>Each case starts with flags that all differ from the image popped, so the flags that changed
    /// are exactly the flags that may change. Not covered: RF of an IRETD, which the processor clears again
    /// after the next instruction (80386 section 12.3.1.1) and this model does not load.</para>
    /// </remarks>
    [TestFixture]
    public class FlagRightsTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const uint TssBase = 0x00040000u;
        private const uint NextTssBase = 0x00041000u;
        private const uint StackTop = 0x0200u;

        // Bit positions, from the EFLAGS figure (i486 figure 4-1, page 4-2).
        private const uint StatusAndControl = 0x0DD5u;   // CF PF AF ZF SF TF DF OF
        private const uint InterruptFlag = 0x0200u;
        private const uint IoPrivilege = 0x3000u;
        private const uint NestedTask = 0x4000u;
        private const uint Resume = 0x00010000u;
        private const uint Virtual8086 = 0x00020000u;
        private const uint AlignmentCheck = 0x00040000u;

        // Every bit a stack image can bring; the reserved ones must never take.
        private const uint AllBits = 0x003FFFFFu;

        /// <summary>
        /// Where the program runs.
        /// </summary>
        public enum Mode
        {
            /// <summary>
            /// Real mode.
            /// </summary>
            Real,

            /// <summary>
            /// Protected mode.
            /// </summary>
            Protected,

            /// <summary>
            /// Virtual-8086 mode.
            /// </summary>
            Virtual,
        }

        /// <summary>
        /// POPF and POPFD change the flags the manual gives them and no others.
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        /// <param name="mode">
        /// The mode.
        /// </param>
        /// <param name="privilege">
        /// The privilege level the program runs at.
        /// </param>
        /// <param name="iopl">
        /// The I/O privilege level.
        /// </param>
        /// <param name="bits">
        /// The operand size.
        /// </param>
        [TestCaseSource(nameof(SameLevelCases))]
        public void Popf_changes_only_what_its_level_may(CpuLevel level, Mode mode, int privilege, int iopl, int bits)
        {
            uint expected = Changeable(level, mode, privilege, iopl, bits);
            for (int start = 0; start < 2; start++)
            {
                (Cpu8086 cpu, TestBus bus) = Make(level, mode, privilege);
                ref CpuState8086 s = ref cpu.Registers.State;
                uint before = SetStartFlags(ref s, start == 1, iopl, nested: start == 1);
                uint image = ~before & AllBits;
                s.OperandSize = (byte)(bits / 8);
                Push(ref s, bus, bits, image);

                Insn.OpPopf_9D(ref s);

                if (mode == Mode.Virtual && iopl < 3)
                {
                    // "#GP(0) fault if IOPL is less than 3, to permit emulation."
                    Assert.That(s.Vm, Is.False, "the monitor was entered");
                    continue;
                }
                CheckChanged(ref s, before, image, expected);
                Assert.That(s.SP, Is.EqualTo((ushort)StackTop), "the image is popped");
            }
        }

        /// <summary>
        /// IRET and IRETD to the same level change the flags the manual gives them and no others.
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        /// <param name="mode">
        /// The mode.
        /// </param>
        /// <param name="privilege">
        /// The privilege level the program runs at.
        /// </param>
        /// <param name="iopl">
        /// The I/O privilege level.
        /// </param>
        /// <param name="bits">
        /// The operand size.
        /// </param>
        [TestCaseSource(nameof(SameLevelCases))]
        public void Iret_changes_only_what_its_level_may(CpuLevel level, Mode mode, int privilege, int iopl, int bits)
        {
            CheckIret(level, mode, privilege, privilege, iopl, bits);
        }

        /// <summary>
        /// An IRET to a less privileged level goes by the level it leaves: "The IOPL field of the EFLAGS
        /// register is restored only if the CPL is 0. The IF flag is changed only if CPL is at most IOPL"
        /// (i486, section 9.7.1.2), and CPL is set to the outer level after the flags are loaded (page 26-176).
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        /// <param name="privilege">
        /// The privilege level the program runs at.
        /// </param>
        /// <param name="outer">
        /// The level returned to.
        /// </param>
        /// <param name="iopl">
        /// The I/O privilege level.
        /// </param>
        /// <param name="bits">
        /// The operand size.
        /// </param>
        [TestCaseSource(nameof(OuterLevelCases))]
        public void Iret_to_an_outer_level_goes_by_the_level_it_leaves(CpuLevel level, int privilege, int outer, int iopl, int bits)
        {
            CheckIret(level, Mode.Protected, privilege, outer, iopl, bits);
        }

        /// <summary>
        /// An IRETD at level 0 with VM set in the image loads the whole image: "EFLAGS := SS:[ESP + 8];
        /// (* Sets VM in interrupted routine *)" (i486, IRET, page 26-174; 80386, IRET).
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        /// <param name="iopl">
        /// The I/O privilege level before.
        /// </param>
        [Test]
        public void Iretd_to_virtual_8086_mode_loads_the_whole_image(
            [Values(CpuLevel.Intel80386, CpuLevel.Intel80486)] CpuLevel level, [Values(0, 1, 2, 3)] int iopl)
        {
            for (int start = 0; start < 2; start++)
            {
                (Cpu8086 cpu, TestBus bus) = Make(level, Mode.Protected, 0);
                ref CpuState8086 s = ref cpu.Registers.State;
                uint before = SetStartFlags(ref s, start == 1, iopl, nested: false);
                uint image = (~before & AllBits & ~Resume) | Virtual8086;
                s.OperandSize = 4;
                Push(ref s, bus, 32, 0x5000);      // GS
                Push(ref s, bus, 32, 0x5000);      // FS
                Push(ref s, bus, 32, 0x5000);      // DS
                Push(ref s, bus, 32, 0x5000);      // ES
                Push(ref s, bus, 32, 0x6000);      // SS
                Push(ref s, bus, 32, 0x0100);      // ESP
                Push(ref s, bus, 32, image);
                Push(ref s, bus, 32, 0x7000);      // CS
                Push(ref s, bus, 32, 0x0010);      // EIP

                Insn.OpIret_CF(ref s);

                Assert.That(s.Vm, Is.True, "VM");
                uint expected = StatusAndControl | InterruptFlag | IoPrivilege | NestedTask | Virtual8086;
                if (level == CpuLevel.Intel80486)
                {
                    expected |= AlignmentCheck;
                }
                CheckChanged(ref s, before, image, expected);
            }
        }

        /// <summary>
        /// A task switch loads EFLAGS from the task state segment whatever the level it starts at: "no
        /// privilege checks are needed to perform a task switch" (i486, section 7.5). The reserved bits
        /// of the processor do not take.
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        /// <param name="privilege">
        /// The privilege level the old task runs at.
        /// </param>
        /// <param name="iopl">
        /// The I/O privilege level of the old task.
        /// </param>
        [Test]
        public void A_task_switch_loads_every_flag_the_processor_has(
            [Values(CpuLevel.Intel80386, CpuLevel.Intel80486)] CpuLevel level, [Values(0, 1, 2, 3)] int privilege,
            [Values(0, 1, 2, 3)] int iopl)
        {
            (Cpu8086 cpu, TestBus bus) = Make(level, Mode.Protected, privilege);
            ref CpuState8086 s = ref cpu.Registers.State;
            // NT set: this IRET is the return to the task in the back link.
            uint before = SetStartFlags(ref s, false, iopl, nested: true);
            uint image = ~before & AllBits & ~Virtual8086;
            SeedDescriptor(bus, 0x60, NextTssBase, 0x67, 0x8B);      // the task to return to, busy
            bus.WriteMemory16(TssBase, 0x60);                        // back link
            bus.WriteMemory32(NextTssBase + 0x20, 0x0100);           // EIP
            bus.WriteMemory32(NextTssBase + 0x24, image);            // EFLAGS
            bus.WriteMemory32(NextTssBase + 0x38, 0x0100);           // ESP
            bus.WriteMemory16(NextTssBase + 0x4C, 0x08);             // CS
            bus.WriteMemory16(NextTssBase + 0x50, 0x10);             // SS

            Insn.OpIret_CF(ref s);

            Assert.That(s.TrSelector, Is.EqualTo((ushort)0x60), "the task is switched");
            uint expected = StatusAndControl | InterruptFlag | IoPrivilege | NestedTask | Resume;
            if (level == CpuLevel.Intel80486)
            {
                expected |= AlignmentCheck;
            }
            CheckChanged(ref s, before, image, expected);
        }

        /// <summary>
        /// The 8086 and the 80186 have the nine flags only; bits 12 to 15 are stored as ones (80386,
        /// section 14.7, "Flags in stack").
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        /// <param name="iret">
        /// <c>true</c> for IRET, <c>false</c> for POPF.
        /// </param>
        [Test]
        public void The_first_processors_change_their_nine_flags(
            [Values(CpuLevel.Intel8086, CpuLevel.Intel8088, CpuLevel.Intel80186)] CpuLevel level, [Values] bool iret)
        {
            for (int start = 0; start < 2; start++)
            {
                (Cpu8086 cpu, TestBus bus) = Make(level, Mode.Real, 0);
                ref CpuState8086 s = ref cpu.Registers.State;
                uint before = SetStartFlags(ref s, start == 1, 0, nested: false);
                uint image = ~before & 0xFFFFu;
                Push(ref s, bus, 16, image);
                if (iret)
                {
                    Push(ref s, bus, 16, 0x7000);
                    Push(ref s, bus, 16, 0x0010);
                    Insn.OpIret_CF(ref s);
                }
                else
                {
                    Insn.OpPopf_9D(ref s);
                }
                CheckChanged(ref s, before, image, StatusAndControl | InterruptFlag);
                Assert.That(FlagCompute.PackFlags(ref s) & 0xF000, Is.EqualTo(0xF000), "bits 12 to 15");
            }
        }

        // ── The rules, from the manuals ──────────────────────────────────────────────

        private static uint Changeable(CpuLevel level, Mode mode, int privilege, int iopl, int bits)
        {
            // "Only bits 14, 11, 10, 8, 7, 6, 4, 2, and 0 are affected with all uses of this instruction."
            uint flags = StatusAndControl | NestedTask;
            // "The I/O privilege level is altered only when executing at privilege level 0."
            if (privilege == 0)
            {
                flags |= IoPrivilege;
            }
            // "The interrupt flag is altered only when executing at a level at least as privileged as the
            // I/O privilege level. (Real-address mode is equivalent to privilege level 0.)"
            if (privilege <= iopl)
            {
                flags |= InterruptFlag;
            }
            // 80286: "In real mode the NT and IOPL bits will not be modified."
            if (level == CpuLevel.Intel80286 && mode == Mode.Real)
            {
                flags &= ~(NestedTask | IoPrivilege);
            }
            // "The POPFD instruction ... can change the state of the AC bit (bit 18) as well."
            if (level == CpuLevel.Intel80486 && bits == 32)
            {
                flags |= AlignmentCheck;
            }
            return flags;
        }

        // Every combination of processor, mode, privilege level, IOPL and operand size there is.
        private static IEnumerable<TestCaseData> SameLevelCases()
        {
            for (CpuLevel level = CpuLevel.Intel80286; level <= CpuLevel.Intel80486; level++)
            {
                for (Mode mode = Mode.Real; mode <= Mode.Virtual; mode++)
                {
                    for (int privilege = 0; privilege < 4; privilege++)
                    {
                        for (int iopl = 0; iopl < 4; iopl++)
                        {
                            for (int bits = 16; bits <= 32; bits += 16)
                            {
                                if (Exists(level, mode, privilege, bits))
                                {
                                    yield return new TestCaseData(level, mode, privilege, iopl, bits);
                                }
                            }
                        }
                    }
                }
            }
        }

        // The same in protected mode, with every less privileged level to return to.
        private static IEnumerable<TestCaseData> OuterLevelCases()
        {
            for (CpuLevel level = CpuLevel.Intel80286; level <= CpuLevel.Intel80486; level++)
            {
                for (int privilege = 0; privilege < 3; privilege++)
                {
                    for (int outer = privilege + 1; outer < 4; outer++)
                    {
                        for (int iopl = 0; iopl < 4; iopl++)
                        {
                            for (int bits = 16; bits <= 32; bits += 16)
                            {
                                if (Exists(level, Mode.Protected, privilege, bits))
                                {
                                    yield return new TestCaseData(level, privilege, outer, iopl, bits);
                                }
                            }
                        }
                    }
                }
            }
        }

        // Real mode is level 0, virtual-8086 mode is level 3; the 80286 has neither virtual-8086 mode nor
        // 32-bit operands. The other combinations are no case.
        private static bool Exists(CpuLevel level, Mode mode, int privilege, int bits)
        {
            if (level == CpuLevel.Intel80286 && (mode == Mode.Virtual || bits == 32))
            {
                return false;
            }
            return mode == Mode.Protected || privilege == (mode == Mode.Real ? 0 : 3);
        }

        private static void CheckIret(CpuLevel level, Mode mode, int privilege, int returnTo, int iopl, int bits)
        {
            uint expected = Changeable(level, mode, privilege, iopl, bits);
            for (int start = 0; start < 2; start++)
            {
                (Cpu8086 cpu, TestBus bus) = Make(level, mode, privilege);
                ref CpuState8086 s = ref cpu.Registers.State;
                // In protected mode NT set would make the IRET a task return.
                uint before = SetStartFlags(ref s, start == 1, iopl, nested: start == 1 && mode != Mode.Protected);
                uint image = ~before & AllBits & ~Resume;
                if (mode == Mode.Real || (mode == Mode.Protected && privilege == 0))
                {
                    // At level 0 VM in the image is the return to virtual-8086 mode, a test of its own.
                    image &= ~Virtual8086;
                }
                s.OperandSize = (byte)(bits / 8);
                if (returnTo != privilege)
                {
                    Push(ref s, bus, bits, StackSelector(returnTo));
                    Push(ref s, bus, bits, 0x0100);
                }
                Push(ref s, bus, bits, image);
                Push(ref s, bus, bits, mode == Mode.Protected ? CodeSelector(returnTo) : 0x7000u);
                Push(ref s, bus, bits, 0x0010);

                Insn.OpIret_CF(ref s);

                if (mode == Mode.Virtual && iopl < 3)
                {
                    // "#GP(0) fault if the I/O privilege level is less than 3, to permit emulation."
                    Assert.That(s.Vm, Is.False, "the monitor was entered");
                    continue;
                }
                Assert.That(s.EIP, Is.EqualTo(0x0010u), "the return was made");
                CheckChanged(ref s, before, image, expected);
            }
        }

        private static void CheckChanged(ref CpuState8086 s, uint before, uint image, uint mayChange)
        {
            uint after = FlagCompute.PackEFlags(ref s);
            Assert.That(after.ToString("X8"), Is.EqualTo(((before & ~mayChange) | (image & mayChange)).ToString("X8")),
                $"before {before:X8} image {image:X8} may change {mayChange:X8}");
        }

        // ── The machine ──────────────────────────────────────────────────────────────

        // Sets every flag the processor can hold to one value, but IOPL, NT, VM and RF; returns the image.
        private static uint SetStartFlags(ref CpuState8086 s, bool on, int iopl, bool nested)
        {
            s.CF = s.PF = s.AF = s.ZF = s.SF = s.TF = s.IF = s.DF = s.OF = on;
            s.Ac = on && s.Level >= (byte)CpuLevel.Intel80486;
            s.Iopl = (byte)iopl;
            s.Nt = nested;
            if (!s.Pmode && s.Level == (byte)CpuLevel.Intel80286)
            {
                // An 80286 in real mode has never had these set.
                s.Iopl = 0;
                s.Nt = false;
            }
            return FlagCompute.PackEFlags(ref s);
        }

        private static uint CodeSelector(int privilege) => (uint)(0x08 + privilege * 0x10 + privilege);

        private static uint StackSelector(int privilege) => (uint)(0x10 + privilege * 0x10 + privilege);

        // GDT: code 08h + 10h * level, stack 10h + 10h * level, TSS 58h. IDT: 0Dh to level 0.
        private static (Cpu8086 Cpu, TestBus Bus) Make(CpuLevel level, Mode mode, int privilege)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            if (mode != Mode.Real)
            {
                for (int i = 0; i < 4; i++)
                {
                    SeedDescriptor(bus, CodeSelector(i) & 0xFFF8u, 0x000A0000, 0xFFFF, (byte)(0x9A | (i << 5)));
                    SeedDescriptor(bus, StackSelector(i) & 0xFFF8u, 0x000B0000, 0xFFFF, (byte)(0x92 | (i << 5)));
                }
                SeedDescriptor(bus, 0x58, TssBase, 0x67, 0x8B);
                s.GdtrBase = GdtBase;
                s.GdtrLimit = 0xFFFF;
                s.IdtrBase = IdtBase;
                s.IdtrLimit = 0x07FF;
                bus.WriteMemory32(IdtBase + 0x0D * 8, 0x00082000u);
                bus.WriteMemory32(IdtBase + 0x0D * 8 + 4, 0x00008E00u);
                s.CR0 |= 1u;
                cpu.OnCr0Changed();
                s.TrSelector = 0x58;
                s.TrBase = TssBase;
                s.TrLimit = 0x67;
                s.TrAccess = 0x8B;
                bus.WriteMemory32(TssBase + 4, 0x0800);
                bus.WriteMemory16(TssBase + 8, 0x10);
            }
            if (mode == Mode.Protected)
            {
                SegmentLoader.Load(ref s, 1, (ushort)CodeSelector(privilege));
                SegmentLoader.Load(ref s, 2, (ushort)StackSelector(privilege));
            }
            else
            {
                s.Vm = mode == Mode.Virtual;
                SegmentLoader.Load(ref s, 1, 0x7000);
                SegmentLoader.Load(ref s, 2, 0x6000);
            }
            s.EIP = 0x0100;
            s.ESP = StackTop;
            s.OperandSize = 2;
            s.InterruptInhibit = false;
            return (cpu, bus);
        }

        private static void Push(ref CpuState8086 s, TestBus bus, int bits, uint value)
        {
            s.SP = (ushort)(s.SP - bits / 8);
            if (bits == 32)
            {
                bus.WriteMemory32(s.SsBase + s.SP, value);
            }
            else
            {
                bus.WriteMemory16(s.SsBase + s.SP, (ushort)value);
            }
        }

        private static void SeedDescriptor(TestBus bus, uint selector, uint start, uint limit, byte access)
        {
            uint a = GdtBase + selector;
            bus.WriteMemory16(a, (ushort)limit);
            bus.WriteMemory16(a + 2, (ushort)start);
            bus.WriteMemory(a + 4, (byte)(start >> 16));
            bus.WriteMemory(a + 5, access);
            bus.WriteMemory16(a + 6, 0);
        }
    }
}
