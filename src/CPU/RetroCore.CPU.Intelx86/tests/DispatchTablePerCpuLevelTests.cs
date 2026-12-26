//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// Wave 4.5b.1 — verify the per-<see cref="Cpu8086"/>-instance
    /// <see cref="DispatchTable"/> is populated for the requested
    /// <see cref="CpuLevel"/> at construction. The hot-path dispatch never
    /// branches on <see cref="CpuLevel"/>; the divergence between silicon
    /// variants lives in <i>which delegate</i> sits in each opcode slot at
    /// init time. These tests assert that filtering happened (not the
    /// correctness of the eventual handler bodies — those land in later
    /// Wave 4.5b sub-waves).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The asserted divergences mirror the canonical 8088-vs-80186 opcode
    /// chart differences and the 80286+ <c>0x0F</c> two-byte escape:
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x60..0x6F</c> — 8088 silicon aliases to Jcc rel8; 80186+ replaces with PUSHA / POPA / BOUND / new PUSH-imm / three-operand IMUL / INSB / INSW / OUTSB / OUTSW.</description></item>
    ///   <item><description><c>0xC0 / 0xC1 / 0xC8 / 0xC9</c> — 8088 silicon RET aliases (RETN imm16 / RETN / RETF imm16 / RETF); 80186+ replaces with shift-by-imm8 / ENTER / LEAVE.</description></item>
    ///   <item><description><c>0x0F</c> — 8086 / 80186 silicon decoded as POP CS (left OpInvalid); 80286+ becomes the two-byte instruction escape.</description></item>
    ///   <item><description><c>0x0F 0xA2</c> — CPUID; no modelled CPU populates the Secondary slot (the 80486 is the early SX, which has none).</description></item>
    ///   <item><description><c>0x0F 0xC8..0xCF</c> — BSWAP r32; only 80486+ silicon populates the Secondary slots.</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public class DispatchTablePerCpuLevelTests
    {
        [Test]
        public void Cpu8088_Slot_0x60_IsJccAliasHandler()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8088);
            DispatchTable table = cpu.Table;

            // On 8088 silicon, byte 0x60 decodes as Jcc rel8 (alias of 0x70).
            // The Jcc handler is the SAME named delegate wired into 0x70.
            Assert.That(table.Primary[0x60], Is.SameAs(table.Primary[0x70]),
                "On 8088, slot 0x60 must be the same Jcc handler as 0x70 (silicon alias).");
        }

        [Test]
        public void Cpu80186_Slot_0x60_IsNotJccAliasHandler()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // On 80186 silicon, byte 0x60 is PUSHA — a brand new instruction.
            // The slot must NOT be the Jcc handler.
            Assert.That(table.Primary[0x60], Is.Not.SameAs(table.Primary[0x70]),
                "On 80186+, slot 0x60 (PUSHA) must NOT be the Jcc alias handler.");

            // It must also not be OpInvalid — the filter wired SOMETHING
            // there (currently the Op186Placeholder; real handler lands in
            // a later Wave 4.5b sub-wave).
            Assert.That(table.Primary[0x60], Is.Not.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 80186+, slot 0x60 (PUSHA) must be filled by the 80186+ filter, not left as OpInvalid.");
        }

        [Test]
        public void Cpu8088_Slot_0xC0_IsRetImmAlias()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8088);
            DispatchTable table = cpu.Table;

            // On 8088, 0xC0 is an alias for 0xC2 (RETN imm16).
            Assert.That(table.Primary[0xC0], Is.SameAs(table.Primary[0xC2]),
                "On 8088, slot 0xC0 must be the same RETN-imm16 handler as 0xC2 (silicon alias).");
        }

        [Test]
        public void Cpu80186_Slot_0xC0_IsNotRetAlias()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // On 80186, 0xC0 is shift / rotate r/m8, imm8 — NOT a RET alias.
            Assert.That(table.Primary[0xC0], Is.Not.SameAs(table.Primary[0xC2]),
                "On 80186+, slot 0xC0 (shift imm8) must NOT be the RETN-imm16 alias.");
        }

        [Test]
        public void Cpu80186_Slot_0xC8_IsNotRetFarAlias()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // On 80186, 0xC8 is ENTER imm16, imm8 — NOT a RETF alias.
            Assert.That(table.Primary[0xC8], Is.Not.SameAs(table.Primary[0xCA]),
                "On 80186+, slot 0xC8 (ENTER) must NOT be the RETF-imm16 alias.");
        }

        [Test]
        public void Cpu8086_Slot_0x0F_IsOpInvalid_NotTwoByteEscape()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8086);
            DispatchTable table = cpu.Table;

            // On 8086 / 80186 silicon byte 0x0F was POP CS (left as OpInvalid
            // for v1 — undocumented; no production code uses it). The
            // 80286+ two-byte instruction escape MUST NOT be wired here.
            Assert.That(table.Primary[0x0F], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 8086, slot 0x0F must be OpInvalid (POP CS placeholder), not the 80286+ two-byte escape.");
        }

        [Test]
        public void Cpu80186_Slot_0x0F_IsOpInvalid_NotTwoByteEscape()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // 80186 still treats 0x0F as POP CS (the two-byte escape arrived
            // with the 80286). Filter must NOT promote it.
            Assert.That(table.Primary[0x0F], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 80186, slot 0x0F must remain OpInvalid (the 80286 introduced the two-byte escape).");
        }

        [Test]
        public void Cpu80286_Slot_0x0F_IsTwoByteEscape()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x0F], Is.EqualTo((OpHandler)DispatchTable.OpTwoByteEscape),
                "On 80286+, slot 0x0F must be the two-byte instruction escape dispatcher.");
        }

        [Test]
        public void Cpu80486_Slot_0x0F_IsTwoByteEscape()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x0F], Is.EqualTo((OpHandler)DispatchTable.OpTwoByteEscape),
                "On 80486, slot 0x0F must remain the two-byte instruction escape dispatcher.");
        }

        [Test]
        public void Cpu8086_Secondary_0xA2_IsOpInvalid_NoCpuid()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8086);
            DispatchTable table = cpu.Table;

            // CPUID arrived with 80486. Pre-486 silicon must leave the slot OpInvalid.
            Assert.That(table.Secondary[0xA2], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 8086, Secondary[0xA2] (CPUID) must be OpInvalid — CPUID is 80486+.");
        }

        [Test]
        public void Cpu80386_Secondary_0xA2_IsOpInvalid_NoCpuid()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            DispatchTable table = cpu.Table;

            // CPUID arrived with 80486. 80386 must still see OpInvalid.
            Assert.That(table.Secondary[0xA2], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 80386, Secondary[0xA2] (CPUID) must be OpInvalid — CPUID is 80486+.");
        }

        [Test]
        public void Cpu80486_Secondary_0xA2_IsOpInvalid_NoCpuid()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            DispatchTable table = cpu.Table;

            // CpuLevel.Intel80486 is the early i486 SX of the i486 Programmer's Reference
            // Manual (1992), which has no CPUID instruction page; it tells a 486 from a 386 by
            // the AC flag (486prm.txt lines 5225-5227). Decided by the owner on 2026-11-10;
            // a later 486 DX with CPUID is a separate CPU type
            // (src/docs/architecture/i486dx-later-cpu-plan.md). Until then this test
            // expected the CPUID handler (Wave 4.5b).
            Assert.That(table.Secondary[0xA2], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On the early 80486 SX, Secondary[0xA2] (CPUID) must be OpInvalid.");
        }

        [Test]
        public void Cpu80486_Secondary_0xC8_To_0xCF_AreBswapHandler()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            DispatchTable table = cpu.Table;

            // Wave 4.5b promoted Secondary[0xC8..0xCF] from Op486Placeholder
            // to the real BSWAP r32 handler shipped in InstructionsX486.cs.
            // One handler covers all eight register encodings; the low 3
            // bits of CurrentOpcode select the GPR.
            for (int op = 0xC8; op <= 0xCF; op++)
            {
                Assert.That(table.Secondary[op],
                    Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpBswap_0FC8),
                    $"On 80486, Secondary[0x{op:X2}] (BSWAP r32) must be the real BSWAP handler (Wave 4.5b).");
                Assert.That(table.Secondary[op], Is.Not.EqualTo((OpHandler)DispatchTable.Op486Placeholder),
                    $"On 80486, Secondary[0x{op:X2}] (BSWAP r32) must no longer be the Wave 4.5b.1 placeholder.");
            }
        }

        [Test]
        public void Cpu80286_Secondary_0xC8_IsOpInvalid_NoBswap()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            DispatchTable table = cpu.Table;

            // BSWAP arrived with 80486. 80286 must leave OpInvalid.
            Assert.That(table.Secondary[0xC8], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 80286, Secondary[0xC8] (BSWAP) must be OpInvalid — BSWAP is 80486+.");
        }

        [Test]
        public void TableLevel_RecordsConstructionCpuLevel()
        {
            var bus = new TestBus();
            var cpu186 = new Cpu8086(bus, CpuLevel.Intel80186);
            var cpu486 = new Cpu8086(bus, CpuLevel.Intel80486);

            Assert.That(cpu186.Table.Level, Is.EqualTo(CpuLevel.Intel80186),
                "DispatchTable.Level must reflect the CpuLevel passed to the Cpu8086 ctor.");
            Assert.That(cpu486.Table.Level, Is.EqualTo(CpuLevel.Intel80486),
                "DispatchTable.Level must reflect the CpuLevel passed to the Cpu8086 ctor.");
        }

        // ── Wave 4.5b.2 — ENTER / LEAVE / BOUND real-handler filter ─────
        // On 8086 / 8088 silicon: 0xC8 / 0xC9 alias RETF imm16 / RETF (the
        // 0xCA / 0xCB handlers), and 0x62 falls in the 0x60..0x6F Jcc-alias
        // range. On 80186+: 0xC8 is ENTER, 0xC9 is LEAVE, 0x62 is BOUND r16,
        // m32 (real handlers from InstructionsControlFlow.cs).

        [Test]
        public void Cpu8086_Slot_0xC8_IsRetFarImm16Alias_NotEnter()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8086);
            DispatchTable table = cpu.Table;

            // Pre-80186 silicon: 0xC8 must alias the RETF imm16 handler at 0xCA.
            Assert.That(table.Primary[0xC8], Is.SameAs(table.Primary[0xCA]),
                "On 8086, slot 0xC8 must be the RETF-imm16 alias handler (ENTER is 80186+).");
        }

        [Test]
        public void Cpu80186_Slot_0xC8_IsEnterHandler_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // On 80186+, slot 0xC8 must be wired to the real ENTER handler
            // (Wave 4.5b.2 promoted it from Op186Placeholder).
            Assert.That(table.Primary[0xC8], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpEnter_C8),
                "On 80186, slot 0xC8 must be the real ENTER handler (Wave 4.5b.2).");
            Assert.That(table.Primary[0xC8], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186, slot 0xC8 must no longer be the Wave 4.5b.1 placeholder.");
        }

        [Test]
        public void Cpu80186_Slot_0xC9_IsLeaveHandler_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // On 80186+, slot 0xC9 must be wired to the real LEAVE handler.
            Assert.That(table.Primary[0xC9], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpLeave_C9),
                "On 80186, slot 0xC9 must be the real LEAVE handler (Wave 4.5b.2).");
            Assert.That(table.Primary[0xC9], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186, slot 0xC9 must no longer be the Wave 4.5b.1 placeholder.");
        }

        [Test]
        public void Cpu80186_Slot_0x62_IsBoundHandler_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // On 80186+, slot 0x62 must be wired to the real BOUND handler.
            Assert.That(table.Primary[0x62], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpBound_62),
                "On 80186, slot 0x62 must be the real BOUND handler (Wave 4.5b.2).");
            Assert.That(table.Primary[0x62], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186, slot 0x62 must no longer be the Wave 4.5b.1 placeholder.");
        }

        [Test]
        public void Cpu8088_Slot_0x62_IsJccAlias_NotBound()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8088);
            DispatchTable table = cpu.Table;

            // Pre-80186 silicon: 0x62 falls in the 0x60..0x6F Jcc-alias range.
            Assert.That(table.Primary[0x62], Is.SameAs(table.Primary[0x72]),
                "On 8088, slot 0x62 must be the Jcc-alias handler (BOUND is 80186+).");
        }

        // ── Wave 4.5b — INS / OUTS (80186+ block I/O) filter tests ──────
        // On 8088 silicon 0x6C..0x6F alias Jcc rel8 (same handler as 0x70).
        // On 80186+ they become INSB / INSW / OUTSB / OUTSW (real handlers
        // wired by Wave 4.5b). Verify both ends of the filter.

        [Test]
        public void Cpu8088_Slot_0x6C_To_0x6F_AreJccAliasHandlers()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8088);
            DispatchTable table = cpu.Table;

            // On 8088 silicon 0x6C..0x6F decode as Jcc rel8 — same handler
            // as the canonical 0x70 slot.
            Assert.That(table.Primary[0x6C], Is.SameAs(table.Primary[0x70]),
                "On 8088, slot 0x6C must be the same Jcc handler as 0x70 (silicon alias).");
            Assert.That(table.Primary[0x6D], Is.SameAs(table.Primary[0x70]),
                "On 8088, slot 0x6D must be the same Jcc handler as 0x70 (silicon alias).");
            Assert.That(table.Primary[0x6E], Is.SameAs(table.Primary[0x70]),
                "On 8088, slot 0x6E must be the same Jcc handler as 0x70 (silicon alias).");
            Assert.That(table.Primary[0x6F], Is.SameAs(table.Primary[0x70]),
                "On 8088, slot 0x6F must be the same Jcc handler as 0x70 (silicon alias).");
        }

        [Test]
        public void Cpu80186_Slot_0x6C_Is_InsByte_NotJccAliasOrPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // INSB on 80186+ — must be the real handler, NOT the Jcc alias
            // and NOT the Wave 4.5b.1 placeholder.
            Assert.That(table.Primary[0x6C], Is.Not.SameAs(table.Primary[0x70]),
                "On 80186+, slot 0x6C (INSB) must NOT be the Jcc alias handler.");
            Assert.That(table.Primary[0x6C], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186+, slot 0x6C (INSB) must be the real handler — not the Wave 4.5b.1 placeholder.");
            Assert.That(table.Primary[0x6C], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpIns_6C_Byte),
                "On 80186+, slot 0x6C must be wired to OpIns_6C_Byte.");
        }

        [Test]
        public void Cpu80186_Slot_0x6D_Is_InsWord()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x6D], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpIns_6D_Word),
                "On 80186+, slot 0x6D must be wired to OpIns_6D_Word.");
            Assert.That(table.Primary[0x6D], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186+, slot 0x6D (INSW) must be the real handler — not the placeholder.");
        }

        [Test]
        public void Cpu80186_Slot_0x6E_Is_OutsByte()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x6E], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpOuts_6E_Byte),
                "On 80186+, slot 0x6E must be wired to OpOuts_6E_Byte.");
            Assert.That(table.Primary[0x6E], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186+, slot 0x6E (OUTSB) must be the real handler — not the placeholder.");
        }

        [Test]
        public void Cpu80186_Slot_0x6F_Is_OutsWord()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x6F], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpOuts_6F_Word),
                "On 80186+, slot 0x6F must be wired to OpOuts_6F_Word.");
            Assert.That(table.Primary[0x6F], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186+, slot 0x6F (OUTSW) must be the real handler — not the placeholder.");
        }

        [Test]
        public void Cpu80286_Slot_0x6C_To_0x6F_StillBlockIo()
        {
            // The 80186+ block-I/O handlers must persist on every later
            // silicon (80286, 80386, 80486) — they are NOT 80186-specific.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x6C], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpIns_6C_Byte),
                "On 80286, slot 0x6C must still be INSB (handler does not disappear above 80186).");
            Assert.That(table.Primary[0x6F], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpOuts_6F_Word),
                "On 80286, slot 0x6F must still be OUTSW.");
        }

        [Test]
        public void DispatchTable_WiredIntoCpuState_ForTwoByteEscapeChaining()
        {
            // OpTwoByteEscape needs to reach the per-instance Secondary
            // table via CpuState8086.DispatchTable. The Cpu8086 ctor must
            // have wired it; this guards against regression where the
            // field is left null and the 0x0F escape silently logs.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);

            Assert.That(cpu.Registers.State.DispatchTable, Is.SameAs(cpu.Table),
                "Cpu8086 ctor must wire its DispatchTable into CpuState8086.DispatchTable so OpTwoByteEscape can chain through.");
        }

        // ── Wave 4.5b.2 — Shift-by-imm8 (0xC0/0xC1) real-handler filter ─

        [Test]
        public void Cpu8086_Slot_0xC0_IsRetImm16Alias_NotShiftImm8()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8086);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0xC0], Is.SameAs(table.Primary[0xC2]),
                "On 8086, slot 0xC0 must be the RETN-imm16 alias handler (shift-by-imm8 is 80186+).");
        }

        [Test]
        public void Cpu80186_Slot_0xC0_IsShiftRm8Imm8_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0xC0], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpShift_C0_Rm8_Imm8),
                "On 80186, slot 0xC0 must be the real OpShift_C0_Rm8_Imm8 handler (Wave 4.5b.2).");
            Assert.That(table.Primary[0xC0], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186, slot 0xC0 must no longer be the Wave 4.5b.1 placeholder.");
        }

        [Test]
        public void Cpu80186_Slot_0xC1_IsShiftRm16Imm8_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0xC1], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpShift_C1_Rm16_Imm8),
                "On 80186, slot 0xC1 must be the real OpShift_C1_Rm16_Imm8 handler (Wave 4.5b.2).");
            Assert.That(table.Primary[0xC1], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186, slot 0xC1 must no longer be the Wave 4.5b.1 placeholder.");
        }

        [Test]
        public void Cpu80286_Slot_0xC0_StillShiftRm8Imm8()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0xC0], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpShift_C0_Rm8_Imm8),
                "On 80286, slot 0xC0 must still be the shift-by-imm8 byte handler.");
            Assert.That(table.Primary[0xC1], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpShift_C1_Rm16_Imm8),
                "On 80286, slot 0xC1 must still be the shift-by-imm8 word handler.");
        }

        // ── Wave 4.5b.2 — three-operand IMUL (0x69/0x6B) real-handler ───

        [Test]
        public void Cpu8088_Slot_0x69_IsJccAlias_NotImulImm16()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8088);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x69], Is.SameAs(table.Primary[0x70]),
                "On 8088, slot 0x69 must be the Jcc-alias handler (three-operand IMUL is 80186+).");
        }

        [Test]
        public void Cpu80186_Slot_0x69_IsImulImm16_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x69], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpImul_69_R16_Rm16_Imm16),
                "On 80186, slot 0x69 must be the real three-operand IMUL imm16 handler (Wave 4.5b.2).");
            Assert.That(table.Primary[0x69], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186, slot 0x69 must no longer be the Wave 4.5b.1 placeholder.");
        }

        [Test]
        public void Cpu8088_Slot_0x6B_IsJccAlias_NotImulImm8()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8088);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x6B], Is.SameAs(table.Primary[0x70]),
                "On 8088, slot 0x6B must be the Jcc-alias handler (three-operand IMUL is 80186+).");
        }

        [Test]
        public void Cpu80186_Slot_0x6B_IsImulImm8_NotPlaceholder()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x6B], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpImul_6B_R16_Rm16_Imm8),
                "On 80186, slot 0x6B must be the real three-operand IMUL imm8 handler (Wave 4.5b.2).");
            Assert.That(table.Primary[0x6B], Is.Not.EqualTo((OpHandler)DispatchTable.Op186Placeholder),
                "On 80186, slot 0x6B must no longer be the Wave 4.5b.1 placeholder.");
        }

        [Test]
        public void Cpu80286_Slot_0x69_And_0x6B_StillImulHandlers()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            DispatchTable table = cpu.Table;

            Assert.That(table.Primary[0x69], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpImul_69_R16_Rm16_Imm16),
                "On 80286, slot 0x69 must still be the three-operand IMUL imm16 handler.");
            Assert.That(table.Primary[0x6B], Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpImul_6B_R16_Rm16_Imm8),
                "On 80286, slot 0x6B must still be the three-operand IMUL imm8 handler.");
        }

        // ── Wave 4.5b — system instructions (SLDT/STR/LLDT/LTR/VERR/VERW) ──

        [Test]
        public void Cpu8086_Secondary_0x00_IsOpInvalid_NoGroup6()
        {
            // Pre-80286 silicon never reaches Secondary[] because 0x0F is
            // OpInvalid. Verify the Secondary slot itself stays OpInvalid
            // so a future refactor that wires 0x0F unconditionally doesn't
            // silently dispatch system instructions on pre-286 hardware.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel8086);
            DispatchTable table = cpu.Table;

            Assert.That(table.Secondary[0x00], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 8086, Secondary[0x00] (Group 6 — SLDT/STR/LLDT/LTR/VERR/VERW) must be OpInvalid — Group 6 is 80286+.");
        }

        [Test]
        public void Cpu80186_Secondary_0x00_IsOpInvalid_NoGroup6()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            Assert.That(table.Secondary[0x00], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 80186, Secondary[0x00] (Group 6) must remain OpInvalid — the 80286 introduced Group 6.");
        }

        [Test]
        public void Cpu80286_Secondary_0x00_IsGroup6Handler()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            DispatchTable table = cpu.Table;

            Assert.That(table.Secondary[0x00],
                Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpGroup6_0F00_Rm16),
                "On 80286, Secondary[0x00] must be the Group 6 sub-dispatch handler (Wave 4.5b).");
        }

        [Test]
        public void Cpu80386_Secondary_0x00_IsGroup6Handler()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            DispatchTable table = cpu.Table;

            Assert.That(table.Secondary[0x00],
                Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpGroup6_0F00_Rm16),
                "On 80386, Secondary[0x00] must be the Group 6 sub-dispatch handler.");
        }

        [Test]
        public void Cpu80486_Secondary_0x00_IsGroup6Handler()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            DispatchTable table = cpu.Table;

            Assert.That(table.Secondary[0x00],
                Is.EqualTo((OpHandler)global::RetroCore.CPU.Intelx86.Instructions.Instructions.OpGroup6_0F00_Rm16),
                "On 80486, Secondary[0x00] must be the Group 6 sub-dispatch handler.");
        }

        // ── Wave 4.5b — CPUID + BSWAP CpuLevel filter exhaustive ─────────

        [Test]
        public void Cpu80186_Secondary_0xA2_IsOpInvalid_NoCpuid()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80186);
            DispatchTable table = cpu.Table;

            // Pre-80486 silicon must leave Secondary[0xA2] OpInvalid.
            Assert.That(table.Secondary[0xA2], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 80186, Secondary[0xA2] (CPUID) must be OpInvalid — CPUID is 80486+.");
        }

        [Test]
        public void Cpu80286_Secondary_0xA2_IsOpInvalid_NoCpuid()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            DispatchTable table = cpu.Table;

            // 80286 reaches Secondary via the two-byte escape, but CPUID
            // is 80486+ — the slot must still be OpInvalid here.
            Assert.That(table.Secondary[0xA2], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 80286, Secondary[0xA2] (CPUID) must be OpInvalid — CPUID is 80486+.");
        }

        [Test]
        public void Cpu80386_Secondary_0xC8_IsOpInvalid_NoBswap()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            DispatchTable table = cpu.Table;

            // BSWAP is 80486+. 80386 reaches Secondary but slots stay OpInvalid.
            Assert.That(table.Secondary[0xC8], Is.EqualTo((OpHandler)DispatchTable.OpInvalid),
                "On 80386, Secondary[0xC8] (BSWAP) must be OpInvalid — BSWAP is 80486+.");
        }
    }
}
