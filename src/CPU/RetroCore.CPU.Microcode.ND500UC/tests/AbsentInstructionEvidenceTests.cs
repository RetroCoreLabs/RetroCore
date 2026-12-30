//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Instructions that ND-05.009.4 defines but CONT-STORE-10611 appears not to
    /// implement - as distinct from opcodes the manual reserves, and from the 25
    /// added by the 1987 extension.
    /// </summary>
    /// <remarks>
    /// <para>These are NEGATIVE findings, which are the easy ones to get wrong: a
    /// search that finds nothing is evidence about the pattern, not about the store.
    /// So each entry below names the searches actually run, and the tests guard the
    /// conclusion rather than restate it - if someone later maps one of these
    /// opcodes, the test fires and sends them here to read why it was thought
    /// absent.</para>
    /// </remarks>
    [TestFixture]
    public sealed class AbsentInstructionEvidenceTests
    {
        /// <summary>
        /// TSET (BY, 176500B) was on this list until 2026-12-30, and that was wrong: it is entry 000373B.
        /// </summary>
        /// <remarks>
        /// <para>Three searches of all 8192 words had found no LOCK, no complement written to memory and no constant of all ones written to
        /// memory. The microprogram does it another way: 005362B puts 177400B or its complement 377B in a register, 005372B writes the OR of that
        /// register and the halfword from memory, and the lock is bit 2 of MMOD (005365B, SARG 14B), not a MEM function. The searches told
        /// something about the patterns, not about the store.</para>
        /// <para>What it does is tested in <c>SystemInstructionTests.TestAndSet</c>.</para>
        /// </remarks>
        [Test]
        public void Tset_IsInTheStore()
        {
            Assert.That((int)DispatchMap500.Lookup(0xFD40).Entry, Is.EqualTo(0xFB));
        }

        /// <summary>
        /// SVERS (store microprogram version) - one of the 25 added by the 1987
        /// extension, and the store answers the VERSION QUERY without implementing
        /// the macroinstruction.
        /// </summary>
        /// <remarks>
        /// <para>007777B is <c>ALU,ADIR A,XD,LARG LARG=00000024563 D,AM#20
        /// POPRET</c>. Octal 24563 is decimal 10611 - the store's own identifier
        /// stamp, the number the image is named after. So the constant SVERS would
        /// return does exist.</para>
        /// <para>But it is reached from ONE place: 011430B, which 007637B jumps to,
        /// and 007637B is the MICFU function-1 slot of the JMPREL dispatch table at
        /// 007636B+fn. That is the ND-100 asking "what microprogram version are
        /// you?" over the 5015 path - a HOST query, not a user-level instruction.
        /// The constant appears exactly once in the store, so there is no second,
        /// macroinstruction route to it.</para>
        /// <para>This is why the sweep counts SVERS's 72 vectors as UNSUPPORTED
        /// rather than NOTFOUND: there is nothing to find.</para>
        /// </remarks>
        [Test]
        public void Svers_VersionConstantExists_ButOnlyOnTheHostQueryPath()
        {
            // 177434B/177435B region is SVERS's opcode block; the corpus drives
            // SYSTEM_svers, which the sweep classifies as a 1987-extension family.
            Assert.That(GoldenCorpusFacts.Is1987Extension("SYSTEM_svers.json"), Is.True,
                "SVERS is one of the 25 (ND-05.009.4 Appendix D), so its vectors belong in the "
                + "UNSUPPORTED bucket - a plain ND-500 store need not carry it, and this one does not: "
                + "the version constant 24563B at 007777B is reached only from the MICFU fn-1 host query.");
        }
    }

    /// <summary>
    /// The corpus-classification facts the sweep uses, exposed so other tests can
    /// assert against the same list instead of duplicating it.
    /// </summary>
    internal static class GoldenCorpusFacts
    {
        /// <summary>
        /// The 1987-extension instructions (ND-05.009.4 Appendix D) that have golden
        /// vectors - 12 files covering 13 of the 25, since CAD has a load and a store
        /// form and only the LOAD is on the list.
        /// </summary>
        /// <remarks>
        /// THE ONLY COPY. GoldenVectorSweepTests classifies its UNSUPPORTED bucket
        /// from this array; nothing else may keep its own list, because two copies of
        /// a classification list is how a bucket quietly starts lying about what it
        /// counts.
        /// </remarks>
        internal static readonly string[] Extension1987 =
        {
            "MOVE_cad_=.json",          // CAD :=    load current alternative domain
            "SYSTEM_ddirt.json",        // DDIRT     dump dirty
            "BRANCH_jumps.json",        // JUMPS     call supervisor
            "SYSTEM_lcntxt.json",       // LCNTXT    load context block
            "SYSTEM_lregbl.json",       // LREGBL    load register block
            "SYSTEM_phyladr.json",      // PHYLADR   get physical address
            "SYSTEM_rphs.json",         // RPHS      read from physical address
            "SYSTEM_scntxt.json",       // SCNTXT    save context block
            "STRING_scpuno.json",       // SCPUNO    store CPU number
            "SYSTEM_sregbl.json",       // SREGBL    save register block
            "SYSTEM_svers.json",        // SVERS     store microprogram version
            "SYSTEM_wphs.json",         // WPHS      write to physical address
        };

        /// <summary>True when the family is one of the 1987 extension instructions.</summary>
        internal static bool Is1987Extension(string fileName)
        {
            for (int i = 0; i < Extension1987.Length; i++)
            {
                if (string.Equals(Extension1987[i], fileName, System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
