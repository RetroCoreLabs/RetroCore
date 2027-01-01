//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Intelx86.Translation;
using Insn = RetroCore.CPU.Intelx86.Instructions.Instructions;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Which flags POPF, POPFD, IRET, IRETD and a task switch change, for every processor,
    /// privilege level and IOPL.
    /// </summary>
    /// <remarks>
    /// <para>The expected masks are worked out by hand from Intel's text, not taken from
    /// <see cref="FlagCompute"/>:</para>
    ///  - "Only bits 14, 11, 10, 8, 7, 6, 4, 2, and 0 are affected with all uses of this
    ///    instruction" (i486 Processor Programmer's Reference Manual (1990), page 3-38): 4DD5h.
    ///  - "The I/O privilege level is altered only when executing at privilege level 0" (page
    ///    26-236): + 3000h. "The interrupt flag is altered only when executing at a level at least
    ///    as privileged as the I/O privilege level": + 0200h.
    ///  - "Real-address mode is equivalent to privilege level 0" (same page). On the 80286 bits 12
    ///    to 15 are "always clear in real-address mode", on the 8086 always set (Pentium manual,
    ///    Volume 3 (1995), page 23-23).
    ///  - POPFD: + AC (40000h) on the i486 (page 3-38), + ID (200000h) where CPUID exists (Pentium
    ///    manual, page 4-39). VM and RF never (i486 manual, page 26-236).
    ///  - IRET and IRETD: the same rule for IOPL and IF (386 DX manual (1990), page 9-8). IRETD
    ///    also RF (10000h; Pentium manual, page 14-4) on the real chip; RetroCore does not load it,
    ///    because its processor does not clear RF after the next instruction (see FlagCompute). The
    ///    tests hold RF unchanged, so they show it when that is built. VM only from level 0 (i486 manual, page
    ///    23-5), tested by itself below.
    /// <para>Every case loads the opposite of every flag and looks at which ones turned over, so a
    /// flag too many and a flag too few both fail.</para>
    /// </remarks>
    [TestFixture]
    public class FlagsByPrivilegeLevelTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint StackTop = 0x00001000u;
        private const uint NtBit = 0x00004000u;
        private const uint RfBit = 0x00010000u;
        private const uint VmBit = 0x00020000u;
        private const uint AcBit = 0x00040000u;
        private const uint IdBit = 0x00200000u;

        // Low word, protected mode: [CPL, IOPL].
        private static readonly uint[,] s_protectedLowWord =
        {
            // IOPL 0    1        2        3
            { 0x7FD5u, 0x7FD5u, 0x7FD5u, 0x7FD5u },   // CPL 0: everything
            { 0x4DD5u, 0x4FD5u, 0x4FD5u, 0x4FD5u },   // CPL 1: no IOPL; IF from IOPL 1 on
            { 0x4DD5u, 0x4DD5u, 0x4FD5u, 0x4FD5u },   // CPL 2
            { 0x4DD5u, 0x4DD5u, 0x4DD5u, 0x4FD5u },   // CPL 3
        };

        /// <summary>
        /// The mode the processor is put in.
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
            Virtual8086,
        }

        // ── The expected masks ───────────────────────────────────────────

        private static uint RealLowWord(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel8086:
                case CpuLevel.Intel8088:
                case CpuLevel.Intel80186:
                case CpuLevel.Intel80286:
                    return 0x0FD5u;
                default:
                    return 0x7FD5u;
            }
        }

        private static uint PopfdUpperWord(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel80486: return AcBit;
                case CpuLevel.Intel80486DX: return AcBit | IdBit;
                default: return 0u;
            }
        }

        // ── Building the processor ───────────────────────────────────────

        private static void SeedSegment(TestBus bus, int selector, byte access, byte flags)
        {
            uint at = GdtBase + (uint)selector;
            bus.Memory[at + 0] = 0xFF;
            bus.Memory[at + 1] = 0xFF;
            bus.Memory[at + 2] = 0;
            bus.Memory[at + 3] = 0;
            bus.Memory[at + 4] = 0;
            bus.Memory[at + 5] = access;
            bus.Memory[at + 6] = flags;
            bus.Memory[at + 7] = 0;
        }

        // The code segment of privilege level n is selector 08h + 8n, the stack segment 28h + 8n.
        private static ushort CodeSelector(int level) => (ushort)(0x08 + (8 * level) + level);

        private static ushort StackSelector(int level) => (ushort)(0x28 + (8 * level) + level);

        private static (Cpu8086 cpu, TestBus bus) Make(CpuLevel level, Mode mode, int cpl)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            if (mode == Mode.Real)
            {
                SegmentLoader.Load(ref s, 1, 0);
                SegmentLoader.Load(ref s, 2, 0);
                return (cpu, bus);
            }
            for (int dpl = 0; dpl < 4; dpl++)
            {
                SeedSegment(bus, 0x08 + (8 * dpl), (byte)(0x9A | (dpl << 5)), 0);
                SeedSegment(bus, 0x28 + (8 * dpl), (byte)(0x92 | (dpl << 5)), 0);
            }
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0x00FF;
            s.CR0 |= 1u;
            cpu.OnCr0Changed();
            if (mode == Mode.Virtual8086)
            {
                s.Vm = true;
                SegmentLoader.Load(ref s, 1, 0);
                SegmentLoader.Load(ref s, 2, 0);
            }
            else
            {
                SegmentLoader.Load(ref s, 1, CodeSelector(cpl));
                SegmentLoader.Load(ref s, 2, StackSelector(cpl));
            }
            Assert.That(Insn.CurrentCpl(ref s), Is.EqualTo(mode == Mode.Virtual8086 ? 3 : cpl), "FIXTURE: the privilege level");
            return (cpu, bus);
        }

        private static void Put(TestBus bus, ref uint at, uint value, bool doubleword)
        {
            int bytes = doubleword ? 4 : 2;
            for (int i = 0; i < bytes; i++)
            {
                bus.Memory[at + (uint)i] = (byte)(value >> (8 * i));
            }
            at += (uint)bytes;
        }

        // Sets every flag the processor has to one value (IOPL to the one asked for), pops the
        // opposite of all of them, and returns the flags that turned over.
        private static uint ChangedFlags(CpuLevel level, Mode mode, int cpl, int iopl, bool iret, bool doubleword, bool startSet, int returnLevel)
        {
            (Cpu8086 cpu, TestBus bus) = Make(level, mode, cpl);
            ref CpuState8086 s = ref cpu.Registers.State;

            uint start = startSet ? 0x0FD5u | NtBit : 0u;
            if (startSet && level >= CpuLevel.Intel80386) start |= RfBit | PopfdUpperWord(level);
            if (level < CpuLevel.Intel80286 || (level == CpuLevel.Intel80286 && mode == Mode.Real)) start &= 0x0FD5u;
            // With NT set, a protected-mode IRET is a task return and not the instruction tested.
            if (iret && mode == Mode.Protected) start &= ~NtBit;
            if (mode == Mode.Virtual8086) start |= VmBit;
            FlagCompute.UnpackEFlags(ref s, start | ((uint)iopl << 12));
            uint before = FlagCompute.PackEFlags(ref s);

            uint image = ~before;
            // From level 0 an image with VM set is the return to virtual-8086 mode.
            if (iret && mode == Mode.Protected && cpl == 0) image &= ~VmBit;

            uint at = StackTop;
            if (iret)
            {
                Put(bus, ref at, 0x0100u, doubleword);
                Put(bus, ref at, mode == Mode.Protected ? CodeSelector(returnLevel) : 0u, doubleword);
            }
            Put(bus, ref at, image, doubleword);
            if (iret && returnLevel != cpl)
            {
                Put(bus, ref at, 0x2000u, doubleword);
                Put(bus, ref at, StackSelector(returnLevel), doubleword);
            }
            s.ESP = StackTop;
            s.OperandSize = (byte)(doubleword ? 4 : 2);

            if (iret)
            {
                Insn.OpIret_CF(ref s);
                Assert.That(s.EIP, Is.EqualTo(0x0100u), "FIXTURE: the IRET was carried out");
            }
            else
            {
                Insn.OpPopf_9D(ref s);
                Assert.That(s.ESP, Is.EqualTo(at), "FIXTURE: the POPF was carried out");
            }
            return before ^ FlagCompute.PackEFlags(ref s);
        }

        private static void Check(CpuLevel level, Mode mode, int cpl, int iopl, uint lowWord)
        {
            bool has32Bit = level >= CpuLevel.Intel80386;
            uint popfd = lowWord | PopfdUpperWord(level);
            for (int set = 0; set < 2; set++)
            {
                bool startSet = set != 0;
                string what = $"{level} {mode} CPL {cpl} IOPL {iopl}, flags {(startSet ? "set" : "clear")} before: ";
                Assert.That(ChangedFlags(level, mode, cpl, iopl, false, false, startSet, cpl).ToString("X"), Is.EqualTo(lowWord.ToString("X")), what + "POPF");
                if (has32Bit)
                {
                    Assert.That(ChangedFlags(level, mode, cpl, iopl, false, true, startSet, cpl).ToString("X"), Is.EqualTo(popfd.ToString("X")), what + "POPFD");
                }
                int lastReturnLevel = mode == Mode.Protected ? 3 : cpl;
                for (int to = cpl; to <= lastReturnLevel; to++)
                {
                    Assert.That(ChangedFlags(level, mode, cpl, iopl, true, false, startSet, to).ToString("X"), Is.EqualTo(lowWord.ToString("X")), what + "IRET to level " + to);
                    if (has32Bit)
                    {
                        Assert.That(ChangedFlags(level, mode, cpl, iopl, true, true, startSet, to).ToString("X"), Is.EqualTo(popfd.ToString("X")), what + "IRETD to level " + to);
                    }
                }
            }
        }

        // ── The tables ───────────────────────────────────────────────────

        /// <summary>
        /// Real mode: everything the processor has, whatever IOPL holds.
        /// </summary>
        [Test]
        public void RealMode([Values] CpuLevel level, [Range(0, 3)] int iopl)
        {
            if (level <= CpuLevel.Intel80286)
            {
                // IOPL cannot be anything but 0 (80286), or does not exist.
                iopl = 0;
            }
            Check(level, Mode.Real, 0, iopl, RealLowWord(level));
        }

        /// <summary>
        /// Protected mode: every level with every IOPL, IRET to every level it can return to.
        /// </summary>
        [Test]
        public void ProtectedMode(
            [Values(CpuLevel.Intel80286, CpuLevel.Intel80386, CpuLevel.Intel80486, CpuLevel.Intel80486DX)] CpuLevel level,
            [Range(0, 3)] int cpl,
            [Range(0, 3)] int iopl)
        {
            Check(level, Mode.Protected, cpl, iopl, s_protectedLowWord[cpl, iopl]);
        }

        /// <summary>
        /// Virtual-8086 mode with IOPL 3 is level 3: IF changes, IOPL and VM do not (Pentium manual,
        /// Volume 3 (1995), pages 25-252 and 25-185). With a lower IOPL both fault (V86TrapRestartTests).
        /// </summary>
        [Test]
        public void Virtual8086Mode([Values(CpuLevel.Intel80386, CpuLevel.Intel80486, CpuLevel.Intel80486DX)] CpuLevel level)
        {
            Check(level, Mode.Virtual8086, 3, 3, 0x4FD5u);
        }

        // ── Level 0 to virtual-8086 mode ─────────────────────────────────

        private static void PutVirtual8086Frame(TestBus bus, uint eip, uint eflags)
        {
            // 386 DX manual (1990), page 17-79. The upper halves of the segment doublewords are
            // thrown away, so they hold something here.
            uint at = StackTop;
            Put(bus, ref at, eip, true);
            Put(bus, ref at, 0xAAAA3000u, true);
            Put(bus, ref at, eflags, true);
            Put(bus, ref at, 0x1234FFF0u, true);
            Put(bus, ref at, 0xAAAA4000u, true);
            Put(bus, ref at, 0xAAAA5000u, true);
            Put(bus, ref at, 0xAAAA6000u, true);
            Put(bus, ref at, 0xAAAA7000u, true);
            Put(bus, ref at, 0xAAAA8000u, true);
        }

        /// <summary>
        /// The return loads all flags of the image, and every register from its own place in the frame.
        /// </summary>
        [TestCase(CpuLevel.Intel80386, 0x00027FD7u)]
        [TestCase(CpuLevel.Intel80486, 0x00067FD7u)]
        [TestCase(CpuLevel.Intel80486DX, 0x00267FD7u)]
        public void IretdFromLevel0_ToVirtual8086Mode(CpuLevel level, uint expected)
        {
            (Cpu8086 cpu, TestBus bus) = Make(level, Mode.Protected, 0);
            ref CpuState8086 s = ref cpu.Registers.State;
            PutVirtual8086Frame(bus, 0x0000FFFFu, 0xFFFFFFFFu);
            s.ESP = StackTop;
            s.OperandSize = 4;
            s.FaultDepth = 1;
            s.InterruptInhibit = true;

            Insn.OpIret_CF(ref s);

            // The later 486 DX has AC too.
            if (level == CpuLevel.Intel80486DX) expected |= AcBit | VmBit;
            Assert.That(FlagCompute.PackEFlags(ref s).ToString("X8"), Is.EqualTo(expected.ToString("X8")));
            Assert.That(Insn.CurrentCpl(ref s), Is.EqualTo(3));
            Assert.That(s.EIP, Is.EqualTo(0xFFFFu));
            Assert.That(s.ESP, Is.EqualTo(0x1234FFF0u));
            Assert.That(new[] { s.CS, s.SS, s.ES, s.DS, s.FS, s.GS }, Is.EqualTo(new ushort[] { 0x3000, 0x4000, 0x5000, 0x6000, 0x7000, 0x8000 }));
            Assert.That(new[] { s.CsBase, s.SsBase, s.EsBase, s.DsBase, s.FsBase, s.GsBase }, Is.EqualTo(new uint[] { 0x30000, 0x40000, 0x50000, 0x60000, 0x70000, 0x80000 }));
            Assert.That(s.InterruptInhibit, Is.False);
            Assert.That(s.FaultDepth, Is.EqualTo((byte)0));
        }

        /// <summary>
        /// "IF instruction pointer not within code segment limit THEN #GP(0)", before anything is loaded.
        /// </summary>
        [Test]
        public void IretdToVirtual8086Mode_OffsetPast64K_IsGeneralProtection()
        {
            (Cpu8086 cpu, TestBus bus) = Make(CpuLevel.Intel80386, Mode.Protected, 0);
            PutVirtual8086Frame(bus, 0x00010000u, VmBit | 2u);
            cpu.Registers.State.ESP = StackTop;
            cpu.Registers.State.OperandSize = 4;

            Cpu8086FaultException? fault = Assert.Throws<Cpu8086FaultException>(() => Insn.OpIret_CF(ref cpu.Registers.State));

            Assert.That(fault!.Vector, Is.EqualTo((byte)13));
            Assert.That(fault.ErrorCode, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.State.Vm, Is.False, "still at level 0 in protected mode");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(CodeSelector(0)));
            Assert.That(cpu.Registers.State.SS, Is.EqualTo(StackSelector(0)));
        }

        /// <summary>
        /// "IF top 36 bytes of stack not within limits THEN #SS(0)": here the last four are not.
        /// </summary>
        [Test]
        public void IretdToVirtual8086Mode_FrameOutsideTheStackLimit_IsStackFault()
        {
            (Cpu8086 cpu, TestBus bus) = Make(CpuLevel.Intel80386, Mode.Protected, 0);
            PutVirtual8086Frame(bus, 0x00000100u, VmBit | 2u);
            uint limit = StackTop + 31;
            bus.Memory[GdtBase + StackSelector(0)] = (byte)limit;
            bus.Memory[GdtBase + StackSelector(0) + 1u] = (byte)(limit >> 8);
            SegmentLoader.Load(ref cpu.Registers.State, 2, StackSelector(0));
            cpu.Registers.State.ESP = StackTop;
            cpu.Registers.State.OperandSize = 4;

            Cpu8086FaultException? fault = Assert.Throws<Cpu8086FaultException>(() => Insn.OpIret_CF(ref cpu.Registers.State));

            Assert.That(fault!.Vector, Is.EqualTo((byte)12));
            Assert.That(fault.ErrorCode, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.State.Vm, Is.False);
        }

        // ── The task switch ──────────────────────────────────────────────

        /// <summary>
        /// A 32-bit TSS loads every flag the processor has, at any level.
        /// </summary>
        [TestCase(CpuLevel.Intel80386, 0x00037FD5u)]
        [TestCase(CpuLevel.Intel80486, 0x00077FD5u)]
        [TestCase(CpuLevel.Intel80486DX, 0x00277FD5u | 0x00040000u)]
        public void TaskSwitch_32BitTss(CpuLevel level, uint expected)
        {
            (Cpu8086 cpu, TestBus _) = Make(level, Mode.Protected, 3);
            ref CpuState8086 s = ref cpu.Registers.State;
            FlagCompute.SetFlagsMasked(ref s, 0xFFFFFFFFu, FlagCompute.TaskSwitchFlags(in s));
            Assert.That(FlagCompute.PackEFlags(ref s).ToString("X8"), Is.EqualTo((expected | 2u).ToString("X8")), "all set");
            FlagCompute.SetFlagsMasked(ref s, 0u, FlagCompute.TaskSwitchFlags(in s));
            Assert.That(FlagCompute.PackEFlags(ref s).ToString("X8"), Is.EqualTo("00000002"), "all clear");
        }
    }
}
