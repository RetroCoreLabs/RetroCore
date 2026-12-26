//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase C-5 (2026-05-18) — verifies the
    /// <see cref="ProtectedModeSegmenter"/> end-to-end:
    /// (1) PE-flip on <c>MOV CR0, r32</c> swaps <see cref="CpuState8086.Translator"/>
    /// from <see cref="RealModeSegmenter"/> to <see cref="ProtectedModeSegmenter"/>;
    /// (2) the segmenter consults the shadow descriptor (populated by
    /// Phase C-4 <see cref="SegmentLoader"/>) to compute linear address
    /// = shadow.Base + offset; (3) limit and not-present faults are raised
    /// correctly; (4) <c>LMSW</c> with PE=1 also flips; (5) clearing PE
    /// via <c>MOV CR0, r32</c> switches back to the real-mode segmenter.
    /// </summary>
    [TestFixture]
    public class ProtectedModeSegmenterTests
    {
        private const int CodeBase = 0x10000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu386(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            // The selector writes above bypass SegmentLoader (test code
            // sets the field directly via the Registers property setters).
            // Prime real-mode shadows by re-loading through SegmentLoader so
            // memory accesses can resolve.
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1000);
            SegmentLoader.Load(ref cpu.Registers.State, 3, 0x2000);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x3000);
            cpu.Registers.State.InterruptInhibit = false;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── PE-flip wires the protected segmenter ────────────────────────

        [Test]
        public void MovCr0_SetsPE_SwapsToProtectedModeSegmenter()
        {
            // MOV EAX, <imm32> then MOV CR0, EAX — but the latter is
            // 0F 22 C0 with the source coming from EAX. We pre-seed EAX
            // and execute only the MOV CR0, EAX so the test isolates the
            // PE flip.
            var (cpu, _) = MakeCpu386(0x0F, 0x22, 0xC0);
            cpu.Registers.EAX = 0x0000FFF1u;     // CR0 = 0xFFF0 OR 0x01 — PE bit set
            // Sanity: before exec, translator is real-mode.
            Assert.That(cpu.Registers.State.Translator, Is.InstanceOf<RealModeSegmenter>());

            cpu.ExecuteOne();

            Assert.That((cpu.Registers.State.CR0 & 1u), Is.EqualTo(1u),
                "MOV CR0 must store the PE bit");
            Assert.That(cpu.Registers.State.Translator, Is.InstanceOf<ProtectedModeSegmenter>(),
                "PE-flip from 0 to 1 must swap to the protected-mode segmenter");
        }

        [Test]
        public void MovCr0_ClearsPE_SwapsBackToRealModeSegmenter()
        {
            // First enter protected mode, then clear PE.
            var (cpu, _) = MakeCpu386(0x0F, 0x22, 0xC0);
            cpu.Registers.EAX = 0x0000FFF1u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.Translator, Is.InstanceOf<ProtectedModeSegmenter>());

            // Reset IP and re-write a fresh MOV CR0, EAX with PE cleared.
            cpu.Registers.IP = 0x0010;
            cpu.Registers.State.Bus.WriteMemory(CodeBase + 0x10, 0x0F);
            cpu.Registers.State.Bus.WriteMemory(CodeBase + 0x11, 0x22);
            cpu.Registers.State.Bus.WriteMemory(CodeBase + 0x12, 0xC0);
            cpu.Registers.EAX = 0x0000FFF0u;     // PE cleared

            cpu.ExecuteOne();

            Assert.That((cpu.Registers.State.CR0 & 1u), Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.Translator, Is.InstanceOf<RealModeSegmenter>(),
                "Clearing PE must swap back to the real-mode segmenter");
        }

        [Test]
        public void Lmsw_SetsPE_SwapsToProtectedModeSegmenter()
        {
            // LMSW BX — 0F 01 F3. BX low 4 bits = 0001 → CR0 |= 0x1.
            var (cpu, _) = MakeCpu386(0x0F, 0x01, 0xF3);
            cpu.Registers.BX = 0x0001;
            cpu.ExecuteOne();
            Assert.That((cpu.Registers.State.CR0 & 1u), Is.EqualTo(1u));
            Assert.That(cpu.Registers.State.Translator, Is.InstanceOf<ProtectedModeSegmenter>());
        }

        // ── Protected-mode translation produces shadow-based linear ──────

        [Test]
        public void Translate_ProtectedMode_ReturnsShadowBasePlusOffset()
        {
            var (cpu, _) = MakeCpu386();
            // Set up a custom DS shadow as if a protected-mode segment
            // load had happened: Base = 0x12345000, Limit = 0xFFFFFFFF
            // (granular flat segment), Access = 0x93 (present, data, RW).
            cpu.Registers.State.DS = 0x0010;     // arbitrary selector
            cpu.Registers.State.DsBase = 0x12345000u;
            cpu.Registers.State.DsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.DsAccess = 0x93;
            // Flip to protected mode.
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(
                virtualAddr: 0x100,
                kind: AccessKind.Read,
                sideChannel: 0x0010,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x12345100u));
            Assert.That(space, Is.EqualTo(0));
        }

        [Test]
        public void Translate_ProtectedMode_OffsetBeyondLimit_RaisesSegmentLimit()
        {
            var (cpu, _) = MakeCpu386();
            cpu.Registers.State.ES = 0x0008;
            cpu.Registers.State.EsBase = 0x00010000u;
            cpu.Registers.State.EsLimit = 0x0000FFFFu;  // 64 KB segment
            cpu.Registers.State.EsAccess = 0x93;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(
                virtualAddr: 0x10000,                // one byte past limit
                kind: AccessKind.Read,
                sideChannel: 0x0008,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
            Assert.That(pa, Is.EqualTo(0u));
        }

        [Test]
        public void Translate_ProtectedMode_NotPresentSegment_RaisesSegmentNotPresent()
        {
            var (cpu, _) = MakeCpu386();
            // ES holds a non-null selector but the shadow Access has P=0
            // (modeling a descriptor with P bit clear).
            cpu.Registers.State.ES = 0x0020;
            cpu.Registers.State.EsBase = 0x00040000u;
            cpu.Registers.State.EsLimit = 0x0000FFFFu;
            cpu.Registers.State.EsAccess = 0x13;     // P=0, S=1, type=data/RW
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(
                virtualAddr: 0x10,
                kind: AccessKind.Read,
                sideChannel: 0x0020,
                out uint pa, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
            Assert.That(pa, Is.EqualTo(0u));
        }

        // ── End-to-end: read memory through the segmenter ────────────────

        [Test]
        public void ReadByte_ProtectedMode_RoutesThroughShadowBase()
        {
            var (cpu, bus) = MakeCpu386();
            // DS shadow points at 0x00030000. We read offset 5 → should
            // pull byte from physical 0x00030005.
            cpu.Registers.State.DS = 0x0018;
            cpu.Registers.State.DsBase = 0x00030000u;
            cpu.Registers.State.DsLimit = 0x0000FFFFu;
            cpu.Registers.State.DsAccess = 0x93;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            bus.Memory[0x00030005] = 0xAB;

            // ActiveSegment is what MemoryAccess.ReadByte uses as the
            // sideChannel; in normal opcode dispatch it's set by the
            // ModR/M decode helpers. We set it explicitly here.
            cpu.Registers.State.ActiveSegment = 0x0018;
            byte b = MemoryAccess.ReadByte(ref cpu.Registers.State, offset: 5);

            Assert.That(b, Is.EqualTo((byte)0xAB),
                "Protected-mode byte read must come from shadow.Base + offset");
        }

        [Test]
        public void ReadByte_RealMode_StillUsesFlatBusShortcut()
        {
            // Sanity: when PE=0, the flat-bus shortcut path is taken — the
            // segmenter is not consulted. Reading offset 5 with DS=0x2000
            // hits physical 0x20005 (= selector<<4 + offset).
            var (cpu, bus) = MakeCpu386();
            // CR0 still 0xFFF0 — PE=0.
            bus.Memory[0x20005] = 0xCD;
            cpu.Registers.State.ActiveSegment = 0x2000;
            byte b = MemoryAccess.ReadByte(ref cpu.Registers.State, offset: 5);
            Assert.That(b, Is.EqualTo((byte)0xCD));
        }
    }
}
