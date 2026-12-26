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
    /// Wave 4.5b — functional tests for the 80486+ instructions CPUID
    /// (<c>0x0F 0xA2</c>) and BSWAP r32 (<c>0x0F 0xC8 + rd</c>).
    /// </summary>
    /// <remarks>
    /// <para>The CPUID tests call the handler directly instead of running <c>0F A2</c>:
    /// since 2026-11-10 <see cref="CpuLevel.Intel80486"/> is the early i486 SX, which has no
    /// CPUID instruction, and the dispatch table leaves that slot invalid (Early486Tests). The
    /// handler is kept for the later 486 DX CPU type in
    /// src/docs/architecture/i486dx-later-cpu-plan.md, so its answers stay pinned
    /// here.</para>
    /// <para>Since 2026-12-26 the fixture runs twice, once on each 486 type
    /// (<see cref="CpuLevel.Intel80486"/>, the early part, and
    /// <see cref="CpuLevel.Intel80486DX"/>, the later 486 DX): every 486 instruction is the
    /// same on both. What only the later one has is in <c>Later486DxTests</c>, where CPUID is
    /// run as <c>0F A2</c>.</para>
    /// Every CPU constructed here passes <see cref="CpuLevel.Intel80486"/> so
    /// the per-instance dispatch table wires the Secondary slots for these
    /// instructions. On pre-80486 silicon the Secondary slots stay
    /// OpInvalid — that filter is asserted in
    /// <c>DispatchTablePerCpuLevelTests</c>.
    /// </remarks>
    [TestFixture(CpuLevel.Intel80486)]
    [TestFixture(CpuLevel.Intel80486DX)]
    public class X486Tests
    {
        private const int CodeBase = 0x10000;

        // The 486 type this run of the fixture builds.
        private readonly CpuLevel _level;

        /// <summary>
        /// Build the fixture for one 486 type.
        /// </summary>
        /// <param name="level">
        /// The 486 type every test in this run uses.
        /// </param>
        public X486Tests(CpuLevel level)
        {
            _level = level;
        }

        private (Cpu8086 cpu, TestBus bus) MakeCpu486(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, _level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // Runs the CPUID handler the later 486 DX type will install at 0F A2.
        private static void RunCpuid(Cpu8086 cpu)
        {
            global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpCpuid_0FA2(ref cpu.Registers.State);
        }

        // ── CPUID Function 0 — vendor string + max basic function ────────

        [Test]
        public void OpCpuid_Function0_ReturnsGenuineIntelVendorString()
        {
            // 0x0F 0xA2 — CPUID. EAX=0 selects the vendor-ID function.
            var (cpu, _) = MakeCpu486();
            cpu.Registers.EAX = 0;

            RunCpuid(cpu);

            // EBX:EDX:ECX = "GenuineIntel" (4 bytes each, little-endian).
            // "Genu" = 0x756E6547, "ineI" = 0x49656E69, "ntel" = 0x6C65746E.
            Assert.That(cpu.Registers.EAX, Is.EqualTo((uint)1),
                "CPUID Function 0 must return max basic function = 1 in EAX (baseline 486).");
            Assert.That(cpu.Registers.EBX, Is.EqualTo((uint)0x756E6547),
                "CPUID Function 0 EBX must be \"Genu\".");
            Assert.That(cpu.Registers.EDX, Is.EqualTo((uint)0x49656E69),
                "CPUID Function 0 EDX must be \"ineI\".");
            Assert.That(cpu.Registers.ECX, Is.EqualTo((uint)0x6C65746E),
                "CPUID Function 0 ECX must be \"ntel\".");
        }

        // ── CPUID Function 1 — version + feature flags ───────────────────

        [Test]
        public void OpCpuid_Function1_ReturnsBaseline486DXVersionAndFpu()
        {
            // 0x0F 0xA2 — CPUID with EAX=1 selects version / feature flags.
            var (cpu, _) = MakeCpu486();
            cpu.Registers.EAX = 1;

            RunCpuid(cpu);

            // Family 4, model 1 (i486 DX) from Intel's SL Enhanced Intel486 addendum
            // (241696-002, section 5.4.1); stepping 5 is not Intel's (Instructions.
            // CpuidVersion486DX). Until 2026-12-26 this was 0x00000400.
            Assert.That(cpu.Registers.EAX, Is.EqualTo((uint)0x00000415),
                "CPUID Function 1 EAX must be the baseline 486DX version word.");
            Assert.That(cpu.Registers.EBX, Is.EqualTo((uint)0),
                "CPUID Function 1 EBX must be 0 on the baseline 486 (no brand index).");
            Assert.That(cpu.Registers.ECX, Is.EqualTo((uint)0),
                "CPUID Function 1 ECX (extended features) must be 0 on the baseline 486.");
            Assert.That(cpu.Registers.EDX, Is.EqualTo((uint)0x00000001),
                "CPUID Function 1 EDX must report only FPU (bit 0) on the baseline 486DX.");
        }

        // ── CPUID Function out of range — zeros ──────────────────────────

        [Test]
        public void OpCpuid_UnsupportedFunction_ReturnsZeros()
        {
            // EAX = 2 is out of range on the baseline 486 (max=1).
            var (cpu, _) = MakeCpu486();
            cpu.Registers.EAX = 2;
            cpu.Registers.EBX = 0xDEADBEEF;
            cpu.Registers.ECX = 0xCAFEBABE;
            cpu.Registers.EDX = 0xFEEDFACE;

            RunCpuid(cpu);

            // Legacy CPUID.cs default path zeros all four registers.
            Assert.That(cpu.Registers.EAX, Is.EqualTo((uint)0));
            Assert.That(cpu.Registers.EBX, Is.EqualTo((uint)0));
            Assert.That(cpu.Registers.ECX, Is.EqualTo((uint)0));
            Assert.That(cpu.Registers.EDX, Is.EqualTo((uint)0));
        }

        [Test]
        public void OpCpuid_DoesNotAffectFlags()
        {
            // 0x0F 0xA2. Pre-set flags; verify none change.
            var (cpu, _) = MakeCpu486();
            cpu.Registers.EAX = 0;
            cpu.Registers.CF = true;
            cpu.Registers.ZF = false;

            RunCpuid(cpu);

            Assert.That(cpu.Registers.CF, Is.True, "CPUID must not modify CF.");
            Assert.That(cpu.Registers.ZF, Is.False, "CPUID must not modify ZF.");
        }

        // ── BSWAP r32 — byte order reversal on full 32-bit register ─────

        [Test]
        public void OpBswap_Eax_ReversesAllFourBytes()
        {
            // 0x0F 0xC8 — BSWAP EAX (low 3 bits of 0xC8 = 0 → EAX).
            var (cpu, _) = MakeCpu486(0x0F, 0xC8);
            cpu.Registers.EAX = 0x12345678;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EAX, Is.EqualTo((uint)0x78563412),
                "BSWAP EAX must reverse all four bytes (0x12345678 -> 0x78563412).");
        }

        [Test]
        public void OpBswap_Ecx_ReversesAllFourBytes()
        {
            // 0x0F 0xC9 — BSWAP ECX (low 3 bits = 1 → ECX).
            var (cpu, _) = MakeCpu486(0x0F, 0xC9);
            cpu.Registers.ECX = 0xDEADBEEF;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.ECX, Is.EqualTo((uint)0xEFBEADDE),
                "BSWAP ECX must reverse all four bytes (0xDEADBEEF -> 0xEFBEADDE).");
        }

        [Test]
        public void OpBswap_Edi_ReversesAllFourBytes()
        {
            // 0x0F 0xCF — BSWAP EDI (low 3 bits = 7 → EDI).
            var (cpu, _) = MakeCpu486(0x0F, 0xCF);
            cpu.Registers.EDI = 0xAABBCCDD;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EDI, Is.EqualTo((uint)0xDDCCBBAA),
                "BSWAP EDI must reverse all four bytes (0xAABBCCDD -> 0xDDCCBBAA).");
        }

        [Test]
        public void OpBswap_AllEightRegisters_UsesCorrectIndex()
        {
            // Smoke-test the index decode for each of the 8 GPRs by
            // running 0x0F (0xC8 + i) and checking only the target was
            // swapped. Intel canonical order: A, C, D, B, SP, BP, SI, DI.
            for (int i = 0; i < 8; i++)
            {
                var (cpu, _) = MakeCpu486(0x0F, (byte)(0xC8 + i));
                // Set every register to a unique pattern then check.
                cpu.Registers.EAX = 0x11223344;
                cpu.Registers.ECX = 0x55667788;
                cpu.Registers.EDX = 0x99AABBCC;
                cpu.Registers.EBX = 0xDDEEFF00;
                cpu.Registers.ESP = 0x01020304;
                cpu.Registers.EBP = 0x05060708;
                cpu.Registers.ESI = 0x090A0B0C;
                cpu.Registers.EDI = 0x0D0E0F10;

                cpu.ExecuteOne();

                // Helper inline — compute expected swap.
                static uint Swap(uint v) =>
                    ((v & 0x000000FFu) << 24) |
                    ((v & 0x0000FF00u) << 8) |
                    ((v & 0x00FF0000u) >> 8) |
                    ((v & 0xFF000000u) >> 24);

                switch (i)
                {
                    case 0: Assert.That(cpu.Registers.EAX, Is.EqualTo(Swap(0x11223344))); break;
                    case 1: Assert.That(cpu.Registers.ECX, Is.EqualTo(Swap(0x55667788))); break;
                    case 2: Assert.That(cpu.Registers.EDX, Is.EqualTo(Swap(0x99AABBCC))); break;
                    case 3: Assert.That(cpu.Registers.EBX, Is.EqualTo(Swap(0xDDEEFF00))); break;
                    case 4: Assert.That(cpu.Registers.ESP, Is.EqualTo(Swap(0x01020304))); break;
                    case 5: Assert.That(cpu.Registers.EBP, Is.EqualTo(Swap(0x05060708))); break;
                    case 6: Assert.That(cpu.Registers.ESI, Is.EqualTo(Swap(0x090A0B0C))); break;
                    case 7: Assert.That(cpu.Registers.EDI, Is.EqualTo(Swap(0x0D0E0F10))); break;
                }
            }
        }

        [Test]
        public void OpBswap_DoesNotAffectFlags()
        {
            // 0x0F 0xC8 — BSWAP EAX. Pre-set flags; verify unchanged.
            var (cpu, _) = MakeCpu486(0x0F, 0xC8);
            cpu.Registers.EAX = 0x01020304;
            cpu.Registers.CF = true;
            cpu.Registers.ZF = true;
            cpu.Registers.OF = true;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.CF, Is.True, "BSWAP must not modify CF.");
            Assert.That(cpu.Registers.ZF, Is.True, "BSWAP must not modify ZF.");
            Assert.That(cpu.Registers.OF, Is.True, "BSWAP must not modify OF.");
        }
    }
}
