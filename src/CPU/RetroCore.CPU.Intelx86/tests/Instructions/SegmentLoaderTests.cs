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
    /// Phase C-4 (2026-05-18) — verifies the central
    /// <see cref="SegmentLoader"/> path. Covers (1) real-mode shadow
    /// installation (selector shifted left 4 → Base, 0xFFFF → Limit,
    /// 0x93 → Access), (2) protected-mode GDT walk with a seeded GDT,
    /// (3) null-selector handling, (4) out-of-range selector rejection,
    /// (5) reset-state shadow priming, (6) integration via the existing
    /// MOV ES,r/m and POP DS opcodes.
    /// </summary>
    [TestFixture]
    public class SegmentLoaderTests
    {
        private const int CodeBase = 0x10000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu386()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            return (cpu, bus);
        }

        // ── Real-mode shadow installation ────────────────────────────

        [Test]
        public void Load_RealMode_PopulatesShadowBaseLimitAccess_ForAllSegments()
        {
            var (cpu, _) = MakeCpu386();
            // CR0.PE = 0 by default after Reset (CR0 == 0xFFF0).

            SegmentLoader.Load(ref cpu.Registers.State, segIndex: 0, selector: 0x1234);
            SegmentLoader.Load(ref cpu.Registers.State, segIndex: 3, selector: 0x2345);
            SegmentLoader.Load(ref cpu.Registers.State, segIndex: 4, selector: 0x3456);
            SegmentLoader.Load(ref cpu.Registers.State, segIndex: 5, selector: 0x4567);

            ref var s = ref cpu.Registers.State;
            Assert.That(s.ES, Is.EqualTo((ushort)0x1234));
            Assert.That(s.EsBase, Is.EqualTo(0x12340u));
            Assert.That(s.EsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.EsAccess, Is.EqualTo((ushort)0x93));

            Assert.That(s.DS, Is.EqualTo((ushort)0x2345));
            Assert.That(s.DsBase, Is.EqualTo(0x23450u));

            Assert.That(s.FS, Is.EqualTo((ushort)0x3456));
            Assert.That(s.FsBase, Is.EqualTo(0x34560u));

            Assert.That(s.GS, Is.EqualTo((ushort)0x4567));
            Assert.That(s.GsBase, Is.EqualTo(0x45670u));
        }

        [Test]
        public void Load_RealMode_SsLoad_DoesNotSetTheInterruptHoldOff()
        {
            // Only MOV SS and POP SS hold off interrupts; LSS, far RET, IRET and a task
            // switch also load SS and do not (i486 PRM 1992, 486prm.txt lines
            // 10087-10091). Until 2026-11-09 this test expected every SS load to set it.
            var (cpu, _) = MakeCpu386();
            cpu.Registers.State.InterruptInhibit = false;
            SegmentLoader.Load(ref cpu.Registers.State, segIndex: 2, selector: 0x5000);
            Assert.That(cpu.Registers.State.InterruptInhibit, Is.False);
        }

        [Test]
        public void Reset_PrimesAllSegmentShadows()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            ref var s = ref cpu.Registers.State;
            // Reset puts CS=0xFFFF, others=0. Shadows should follow.
            Assert.That(s.CsBase, Is.EqualTo(0xFFFF0u));
            Assert.That(s.CsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.CsAccess, Is.EqualTo((ushort)0x93));
            Assert.That(s.DsBase, Is.EqualTo(0u));
            Assert.That(s.DsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.SsBase, Is.EqualTo(0u));
            // Reset must NOT leave InterruptInhibit set even though SS
            // shadow priming flips it transiently.
            Assert.That(s.InterruptInhibit, Is.False);
        }

        // ── Protected-mode GDT walk ──────────────────────────────────

        [Test]
        public void Load_ProtectedMode_GdtSelector_PopulatesShadowFromDescriptor()
        {
            var (cpu, bus) = MakeCpu386();
            // Seed a GDT at linear 0x00010000 with a code descriptor at index 1.
            // Index 1 = byte offset 0x08. Code 32-bit, Base=0x00400000, Limit=0xFFFF.
            const uint gdtBase = 0x00010000u;
            bus.Memory[gdtBase + 0x08] = 0xFF; bus.Memory[gdtBase + 0x09] = 0xFF;  // limit lo
            bus.Memory[gdtBase + 0x0A] = 0x00; bus.Memory[gdtBase + 0x0B] = 0x00;  // base lo
            bus.Memory[gdtBase + 0x0C] = 0x40;                                     // base 16-23
            bus.Memory[gdtBase + 0x0D] = 0x9A;                                     // access
            bus.Memory[gdtBase + 0x0E] = 0x40;                                     // flags+limit hi
            bus.Memory[gdtBase + 0x0F] = 0x00;                                     // base 24-31

            // Install GDTR.
            cpu.Registers.State.GdtrBase = gdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            // Flip to protected mode.
            cpu.Registers.State.CR0 |= 0x1u;

            // Load CS with selector 0x0008 (index 1, TI=0, RPL=0).
            SegmentLoader.Load(ref cpu.Registers.State, segIndex: 1, selector: 0x0008);

            ref var s = ref cpu.Registers.State;
            Assert.That(s.CS, Is.EqualTo((ushort)0x0008));
            Assert.That(s.CsBase, Is.EqualTo(0x00400000u));
            Assert.That(s.CsLimit, Is.EqualTo(0x0000FFFFu));   // G=0 → byte-granular
            // Packed access: low byte = access (0x9A), high nibble = flags (0x4).
            Assert.That(s.CsAccess, Is.EqualTo((ushort)((0x4 << 8) | 0x9A)));
        }

        [Test]
        public void Load_ProtectedMode_NullSelector_ZeroesShadowAccess()
        {
            var (cpu, _) = MakeCpu386();
            cpu.Registers.State.CR0 |= 0x1u;
            // Pre-populate ES shadow with a non-zero pattern so we see the clear.
            cpu.Registers.State.EsBase = 0xDEADBEEFu;
            cpu.Registers.State.EsLimit = 0xCAFEBABEu;
            cpu.Registers.State.EsAccess = 0x9A;

            SegmentLoader.Load(ref cpu.Registers.State, segIndex: 0, selector: 0x0000);

            Assert.That(cpu.Registers.State.ES, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.State.EsAccess, Is.EqualTo((ushort)0),
                "Null selector clears the shadow Access so the segmenter sees not-present");
            Assert.That(cpu.Registers.State.EsBase, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.EsLimit, Is.EqualTo(0u));
        }

        [Test]
        public void Load_ProtectedMode_OutOfRangeSelector_AbortsLoad()
        {
            var (cpu, _) = MakeCpu386();
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.Registers.State.GdtrBase = 0x00010000u;
            cpu.Registers.State.GdtrLimit = 0x000F;     // only 16 bytes — selectors 0 and 8

            // Pre-populate DS shadow + selector.
            cpu.Registers.State.DS = 0x0008;
            cpu.Registers.State.DsBase = 0x11110000u;
            cpu.Registers.State.DsLimit = 0xAAAAu;
            cpu.Registers.State.DsAccess = 0x93;

            // Selector 0x0018 → index 3 → byte 0x18 → +7 = 0x1F, far past limit 0x0F.
            // Phase C-8 (2026-05-18): raises #GP(selector). With IDT not
            // wired (IdtrLimit == 0) the fault path logs and continues
            // WITHOUT updating either the selector or the shadow —
            // silicon-correct "fault prevents the load entirely".
            SegmentLoader.Load(ref cpu.Registers.State, segIndex: 3, selector: 0x0018);

            Assert.That(cpu.Registers.State.DS, Is.EqualTo((ushort)0x0008),
                "Out-of-range selector load is aborted; DS stays at its previous value");
            Assert.That(cpu.Registers.State.DsBase, Is.EqualTo(0x11110000u),
                "Shadow stays at its previous value");
        }

        // ── Integration through opcode dispatch ──────────────────────

        [Test]
        public void MovEsAx_8E_C0_UpdatesEsShadow_InRealMode()
        {
            // MOV ES, AX — bytes: 8E C0 (reg=000=ES rm=000=AX, mod=11)
            var (cpu, bus) = MakeCpu386();
            for (int i = 0; i < 2; i++) bus.Memory[CodeBase + i] = i == 0 ? (byte)0x8E : (byte)0xC0;
            cpu.Registers.AX = 0x7000;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.ES, Is.EqualTo((ushort)0x7000));
            Assert.That(cpu.Registers.State.EsBase, Is.EqualTo(0x70000u));
            Assert.That(cpu.Registers.State.EsLimit, Is.EqualTo(0xFFFFu));
        }

        [Test]
        public void PopDs_1F_UpdatesDsShadow_InRealMode()
        {
            // POP DS — byte: 1F. Plant 0xABCD at SS:SP.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            // Reset primed SS shadow to selector<<4 of WHATEVER SS was at
            // ResetRegs (== 0). Override now via the central loader so the
            // SS shadow base is correct for the pop-fetch's MemoryAccess.
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 2, 0x3000);
            bus.Memory[CodeBase + 0] = 0x1F;
            bus.Memory[0x30100] = 0xCD; bus.Memory[0x30101] = 0xAB;   // 0xABCD

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.DS, Is.EqualTo((ushort)0xABCD));
            Assert.That(cpu.Registers.State.DsBase, Is.EqualTo(0xABCD0u));
        }
    }
}
