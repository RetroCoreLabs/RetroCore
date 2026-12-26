//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Fetch-pipeline tests — validate prefix dispatch + operand pre-fetch
    /// <b>before</b> any instruction handlers land. Because no opcodes are
    /// registered yet, every fetch produces a <c>Z80FetchedInstruction</c>
    /// whose <c>instruction</c> field is null (the dispatch tables are
    /// empty), but the pipeline's structural fields — InstructionSize,
    /// HasPrefix, DisplacementOperand, EffectiveAddress — can all be
    /// asserted directly.
    ///
    /// <para>These tests persist: once handlers land they keep verifying the
    /// fetch-layer side of every prefix path stays correct.</para>
    /// </summary>
    [TestFixture]
    public class CpuZ80FetchPipelineTests : CpuZ80TestFixture
    {
        [Test]
        public void Fetch_NoPrefix_SingleByte_ReadsOneByte()
        {
            // Root opcode 0x00 (NOP on a real Z80).
            Z80FetchedInstruction? di = LoadAndFetch(0x00);

            Assert.That(di, Is.Not.Null);
            Assert.That(di!.InstructionSize, Is.EqualTo((byte)1));
            Assert.That(di.HasPrefix, Is.False);
            Assert.That(di.OpCode, Is.EqualTo((ushort)0x00));
        }

        [Test]
        public void Fetch_CB_Prefix_ReadsTwoBytes_AndFlagsHasPrefix()
        {
            // 0xCB 0x47 = BIT 0,A on a real Z80.
            Z80FetchedInstruction? di = LoadAndFetch(0xCB, 0x47);

            Assert.That(di, Is.Not.Null);
            Assert.That(di!.InstructionSize, Is.EqualTo((byte)2));
            Assert.That(di.HasPrefix, Is.True);
            Assert.That(di.OpCode, Is.EqualTo((ushort)0x47));
        }

        [Test]
        public void Fetch_ED_Prefix_ReadsTwoBytes_AndFlagsHasPrefix()
        {
            // 0xED 0x44 = NEG on a real Z80.
            Z80FetchedInstruction? di = LoadAndFetch(0xED, 0x44);

            Assert.That(di!.InstructionSize, Is.EqualTo((byte)2));
            Assert.That(di.HasPrefix, Is.True);
            Assert.That(di.OpCode, Is.EqualTo((ushort)0x44));
        }

        [Test]
        public void Fetch_DD_Prefix_InvalidOpcode_FallsBackToRoot()
        {
            // DD 0x00 — there is no DD-prefixed NOP; the legacy behavior is "DD wastes 4 T-states, 0x00 executes from root".
            Z80FetchedInstruction? di = LoadAndFetch(0xDD, 0x00);

            Assert.That(di!.HasPrefix, Is.True);
            Assert.That(di.IsPrefixFallback, Is.True,
                "DD + unknown opcode must flag the fallback so cycle accounting can add the 4-state prefix cost.");
            Assert.That(di.InstructionSize, Is.EqualTo((byte)2));
            Assert.That(di.OpCode, Is.EqualTo((ushort)0x00));
        }

        [Test]
        public void Fetch_FD_Prefix_InvalidOpcode_FallsBackToRoot()
        {
            Z80FetchedInstruction? di = LoadAndFetch(0xFD, 0x00);

            Assert.That(di!.HasPrefix, Is.True);
            Assert.That(di.IsPrefixFallback, Is.True);
            Assert.That(di.OpCode, Is.EqualTo((ushort)0x00));
        }

        [Test]
        public void Fetch_DDCB_Prefix_ReadsFourBytes_WithDisplacement()
        {
            // DDCB {displacement} {opcode}
            // 0xDD 0xCB 0x05 0x46 = BIT 0,(IX+5)
            Z80FetchedInstruction? di = LoadAndFetch(0xDD, 0xCB, 0x05, 0x46);

            Assert.That(di!.HasPrefix, Is.True);
            Assert.That(di.InstructionSize, Is.EqualTo((byte)4));
            Assert.That(di.DisplacementOperand, Is.EqualTo((sbyte)5));
            Assert.That(di.OpCode, Is.EqualTo((ushort)0x46), "Opcode comes AFTER the displacement byte in DDCB encoding.");
        }

        [Test]
        public void Fetch_DDCB_NegativeDisplacement_SignExtended()
        {
            // 0xDD 0xCB 0xFB 0x46 = BIT 0,(IX-5)
            Z80FetchedInstruction? di = LoadAndFetch(0xDD, 0xCB, 0xFB, 0x46);

            Assert.That(di!.DisplacementOperand, Is.EqualTo((sbyte)-5),
                "Displacement is a signed byte — 0xFB must decode to -5, not 251.");
        }

        [Test]
        public void Fetch_FDCB_Prefix_ReadsFourBytes_WithDisplacement()
        {
            Z80FetchedInstruction? di = LoadAndFetch(0xFD, 0xCB, 0x10, 0x7E);

            Assert.That(di!.InstructionSize, Is.EqualTo((byte)4));
            Assert.That(di.DisplacementOperand, Is.EqualTo((sbyte)0x10));
            Assert.That(di.OpCode, Is.EqualTo((ushort)0x7E));
        }

        [Test]
        public void Fetch_PrefixChain_DD_DD_IsHandled()
        {
            // A DD prefix immediately followed by another DD prefix — Z80 silicon discards the first, treats the second as the start of a new fetch.
            Z80FetchedInstruction? di = LoadAndFetch(0xDD, 0xDD);

            Assert.That(di!.HasPrefix, Is.True);
            Assert.That(di.IsPrefixFallback, Is.True,
                "Prefix chain flags as fallback so the 4 T-states of the discarded DD are accounted for.");
        }

        [Test]
        public void Instructionset_Exposes_All_SevenTables()
        {
            CpuZ80 c = new CpuZ80(bus);
            Assert.That(c.Instructionset.RootTable, Has.Length.EqualTo(256));
            Assert.That(c.Instructionset.CbTable, Has.Length.EqualTo(256));
            Assert.That(c.Instructionset.DdTable, Has.Length.EqualTo(256));
            Assert.That(c.Instructionset.EdTable, Has.Length.EqualTo(256));
            Assert.That(c.Instructionset.FdTable, Has.Length.EqualTo(256));
            Assert.That(c.Instructionset.DdcbTable, Has.Length.EqualTo(256));
            Assert.That(c.Instructionset.FdcbTable, Has.Length.EqualTo(256));
        }

        [Test]
        public void FetchedInstruction_Pooled_SameInstanceReused()
        {
            // Fetching twice should return the same pooled instance — zero-alloc proof.
            Z80FetchedInstruction? a = LoadAndFetch(0x00);
            Z80FetchedInstruction? b = LoadAndFetch(0xCB, 0x47);
            Assert.That(a, Is.SameAs(b),
                "CpuZ80 reuses one Z80FetchedInstruction across every fetch — zero allocation per instruction.");
        }

        [Test]
        public void Fetch_Clear_ResetsAllZ80SpecificFields()
        {
            // First fetch a DDCB (which sets HasPrefix + DisplacementOperand).
            Z80FetchedInstruction? first = LoadAndFetch(0xDD, 0xCB, 0x05, 0x46);
            Assert.That(first!.HasPrefix, Is.True);
            Assert.That(first.DisplacementOperand, Is.Not.EqualTo((sbyte)0));

            // Now fetch a plain NOP — every Z80-specific field must be reset to default.
            Z80FetchedInstruction? second = LoadAndFetch(0x00);
            Assert.That(second!.HasPrefix, Is.False);
            Assert.That(second.DisplacementOperand, Is.EqualTo((sbyte)0));
            Assert.That(second.IsPrefixFallback, Is.False);
            Assert.That(second.OperandData, Is.EqualTo((ushort)0));
        }
    }
}
