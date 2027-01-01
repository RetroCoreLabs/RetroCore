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
    /// Phase 3 (mode-handling fix, Finding 5) — access-time enforcement in the
    /// <see cref="ProtectedModeSegmenter"/>: a write to a read-only data segment
    /// or to a code segment faults, and an expand-down data segment inverts the
    /// limit check (the valid region lies ABOVE the limit). Reads and fetches are
    /// deliberately not re-validated (descriptor TYPE is checked at load time and
    /// the CS cache legitimately carries a non-code type during the PE→far-JMP
    /// handshake). 80386 PRM sections 6.3.1.1 (type) and 6.3.1.2 (limit).
    /// </summary>
    [TestFixture]
    public class SegmentAccessRightsTests
    {
        /// <summary>386 in protected mode (no paging), DS shadow set per the test.</summary>
        private static (Cpu8086 cpu, ProtectedModeSegmenter pms) MakePm(uint dsLimit, byte dsAccess)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            ref var s = ref cpu.Registers.State;
            s.CR0 = 0x0000_0001u;     // PE, no PG → linear == physical
            cpu.OnCr0Changed();
            s.DS = 0x0010;
            s.DsBase = 0;
            s.DsLimit = dsLimit;
            s.DsAccess = dsAccess;
            return (cpu, (ProtectedModeSegmenter)s.Translator!);
        }

        [Test]
        public void Write_ToReadOnlyData_Faults()
        {
            // 0x90 = P, S, data, read-only (writable bit clear).
            var (cpu, pms) = MakePm(0xFFFF, 0x90);
            bool ok = pms.Translate(0x0100, AccessKind.Write, 0x0010, out _, out _, out var fault);
            Assert.That(ok, Is.False, "write to RO data must fault");
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
        }

        [Test]
        public void Write_ToWritableData_Succeeds()
        {
            var (cpu, pms) = MakePm(0xFFFF, 0x92);   // P, S, data, writable
            bool ok = pms.Translate(0x0100, AccessKind.Write, 0x0010, out uint pa, out _, out var fault);
            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x0100u));
        }

        [Test]
        public void Write_ToCodeSegment_Faults()
        {
            var (cpu, pms) = MakePm(0xFFFF, 0x9A);   // P, S, code, readable
            bool ok = pms.Translate(0x0100, AccessKind.Write, 0x0010, out _, out _, out var fault);
            Assert.That(ok, Is.False, "write to code must fault");
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
        }

        [Test]
        public void Read_FromReadOnlyData_Succeeds()
        {
            // Reads are not re-validated for type — RO data is readable.
            var (cpu, pms) = MakePm(0xFFFF, 0x90);
            bool ok = pms.Translate(0x0100, AccessKind.Read, 0x0010, out _, out _, out var fault);
            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        [Test]
        public void ExpandDown_OffsetBelowLimit_Faults()
        {
            // 0x96 = P, S, data, expand-down, writable. Valid region is ABOVE
            // the limit, so an offset <= limit is a violation.
            var (cpu, pms) = MakePm(0x1000, 0x96);
            bool ok = pms.Translate(0x0500, AccessKind.Read, 0x0010, out _, out _, out var fault);
            Assert.That(ok, Is.False, "expand-down: offset <= limit faults");
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
        }

        [Test]
        public void ExpandDown_OffsetAboveLimit_Succeeds()
        {
            var (cpu, pms) = MakePm(0x1000, 0x96);
            bool ok = pms.Translate(0x2000, AccessKind.Read, 0x0010, out _, out _, out var fault);
            Assert.That(ok, Is.True, "expand-down: offset above limit is valid");
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }
    }
}
