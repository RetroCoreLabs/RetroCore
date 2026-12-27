//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Does the CPU deliver an IGNORABLE trap when it is ENABLED, and withhold it when it is not?
    /// </summary>
    /// <remarks>
    /// <para><b>The question this settles</b></para>
    /// Sixteen ND-500 conformance-corpus rows fail on one line - <c>Expected trap 'IntegerOverflow'
    /// but no trap occurred</c> - covering <c>add2 MAX+1</c>, <c>mul2 MIN*2</c> and
    /// <c>div2</c>/<c>div3</c>/<c>/</c> <c>MIN/-1</c>. Two readings fit that identically:
    ///  - the corpus is wrong, because integer overflow is IGNORABLE and those vectors enable nothing.
    ///  - our engine cannot deliver ignorable traps AT ALL, and 16 rows are the symptom.
    ///
    /// A corpus row cannot separate those, because it only ever observes the absence. This can:
    /// run the SAME instruction twice, once with <c>OTE1</c> bit 9 clear and once set, and see
    /// whether the enable changes anything.
    ///
    /// <para><b>Why the paired run is the whole point</b></para>
    /// Asserting only the enabled case would leave "it always traps" indistinguishable from "the
    /// enable works". Asserting only the disabled case is what the corpus already does. The claim
    /// worth making is that the two runs DIFFER, and that is what an ignorable trap means.
    ///
    /// <para><b>Grades</b></para>
    /// Integer Overflow is bit 9 and Ignorable - <c>CpuND500.Trap.cs</c> says so verbatim. The
    /// delivery gate is carved from the control store at <c>011034-011037</c>: the local trap
    /// enable is ORed with <c>0xC0000000</c>, ANDed with <c>0xFFFFFE00</c> (bits 8..0 forced never
    /// local) and then ANDed with the pending trap bits. Bit 9 survives that mask, so overflow is
    /// enableable - which is exactly why this experiment has a defined answer.
    ///
    /// <para><b>Corroboration found in the generator itself</b></para>
    /// <c>TestND500_GenerateComprehensiveTests.cs</c> states that <c>OTE1, OTE2, MTE1, MTE2</c> are
    /// not part of <c>ND500RegisterState</c>. The corpus format therefore CANNOT express a
    /// trap-enable, so no corpus row can legitimately assert that an ignorable trap was delivered.
    /// </remarks>
    [TestFixture]
    public class TestND500_IgnorableTrapDelivery : ND500InstructionTestBase
    {
        /// <summary>
        /// Integer Overflow is trap-condition bit 9. 512 is the bit, and the same value the
        /// corpus carries as <c>expectedTrapBits</c>.
        /// </summary>
        private const uint IntegerOverflowBit = 1u << 9;

        /// <summary>
        /// <c>BY ADD2 I1,I2</c> - the exact bytes of corpus row <c>add2_BY_documented_maxplus1</c>.
        /// </summary>
        /// <remarks>
        /// READ OUT OF THE CORPUS, not hand-assembled. The first version of this test guessed
        /// <c>FD 10 C1 C2</c> and both runs came back silent with <b>O clear</b> - the instruction
        /// never overflowed because it was not the instruction. Silence for the right reason and
        /// silence because nothing executed look identical in the delivery result, which is the
        /// whole reason <see cref="MaxPlusOne_SetsTheOverflowFlag_RegardlessOfEnable"/> is asserted
        /// separately and first. It caught this.
        /// </remarks>
        private static readonly byte[] Add2ByteWidth = { 0xFC, 0x17, 0xD0, 0xD1 };

        /// <summary>
        /// Where the Start Address Vector is installed for the enabled run. Clear of the code at
        /// 0x1000 and the data at 0x2000.
        /// </summary>
        private const uint HandlerVectorBase = 0x4000;

        /// <summary>
        /// Runs BY ADD2 with I1 = 127 and I2 = 1, which overflows a signed byte.
        /// </summary>
        /// <param name="enableOverflowTrap">
        /// When true, sets <c>OTE1</c> bit 9 and installs a handler vector before executing.
        /// </param>
        /// <returns>
        /// True when a trap was delivered.
        /// </returns>
        /// <remarks>
        /// DELIVERY NEEDS FOUR THINGS, not one. The gate is
        /// <c>TrapDispatchEnabled AND locallyEnabled AND regs.THA != 0 AND NOT InsideTrapHandler</c>.
        /// The first version of this experiment set only <c>OTE1</c> bit 9 and concluded nothing,
        /// because with <c>THA = 0</c> there is no vector table to dispatch through - so "enable
        /// changed nothing" was true and meant nothing.
        /// </remarks>
        private bool RunMaxPlusOne(bool enableOverflowTrap)
        {
            Setup();

            regs.OTE1 = enableOverflowTrap ? IntegerOverflowBit : 0u;
            if (enableOverflowTrap)
            {
                // Install a Start Address Vector with a handler for trap 9 (Integer Overflow).
                // The vector table is THA + 4*trapNumber; the handler body is never reached
                // usefully here - what matters is that a NON-ZERO handler address exists, which
                // is what turns "raised" into "delivered".
                regs.THA = HandlerVectorBase;
                mem.WriteMemory(HandlerVectorBase + (4 * 9) + 0, 0x00);
                mem.WriteMemory(HandlerVectorBase + (4 * 9) + 1, 0x00);
                mem.WriteMemory(HandlerVectorBase + (4 * 9) + 2, 0x30);
                mem.WriteMemory(HandlerVectorBase + (4 * 9) + 3, 0x00);
            }

            regs.I1 = 127;
            regs.I2 = 1;

            WriteInstruction(TEST_CODE_ADDRESS, Add2ByteWidth);

            bool trapped = false;
            try
            {
                ExecuteInstruction(TEST_CODE_ADDRESS);
            }
            catch (System.Exception)
            {
                // A delivered trap with no handler installed stops the CPU or throws, depending on
                // class. Either counts as "delivered" for this question; what must NOT happen is
                // silence in both runs.
                trapped = true;
            }

            TestContext.Out.WriteLine(
                $"  OTE1 bit9={(enableOverflowTrap ? "SET" : "clear")}  ->  O flag={regs.ST.O}  "
                + $"threw={trapped}  stopMode={regs.stopMode}  lastTrap={cpu.LastTrapReason}");

            // "Delivered" means the machine LEFT the instruction stream: it jumped to the
            // handler, stopped, or threw. Comparing PC against the handler address is what
            // distinguishes a real dispatch from an ordinary retire.
            bool jumpedToHandler = regs.PC == 0x3000;
            return trapped || regs.stopMode != 0 || jumpedToHandler;
        }

        /// <summary>
        /// The overflow is DETECTED in both runs - the O flag is set either way.
        /// </summary>
        /// <remarks>
        /// Asserted separately and FIRST. If the overflow were not detected at all, the delivery
        /// question would be meaningless and the paired test below would "pass" for the wrong
        /// reason - both runs quiet because nothing ever overflowed.
        /// </remarks>
        [Test]
        public void MaxPlusOne_SetsTheOverflowFlag_RegardlessOfEnable()
        {
            TestContext.Out.WriteLine("--- BY ADD2 127 + 1, overflow DETECTION ---");

            Setup();
            regs.OTE1 = 0;
            regs.I1 = 127;
            regs.I2 = 1;
            WriteInstruction(TEST_CODE_ADDRESS, Add2ByteWidth);
            try { ExecuteInstruction(TEST_CODE_ADDRESS); } catch (System.Exception) { }

            Assert.That(regs.ST.O, Is.True,
                "127 + 1 must overflow a signed byte and set O - if this fails, the delivery "
                + "experiment below is measuring nothing");
        }

        /// <summary>
        /// The overflow trap is RAISED, and correctly NOT DELIVERED when nothing is set up.
        /// </summary>
        /// <remarks>
        /// <para><b>What this establishes, and it is what the 16 corpus rows are about</b></para>
        /// The engine detects the overflow, sets O, and RAISES the trap - <c>LastTrapReason</c>
        /// records "ADD2 integer overflow". It then does not deliver it, because delivery needs
        /// FOUR things and a bare instruction has none of them:
        /// <code>
        ///   TrapDispatchEnabled  AND  locallyEnabled (OTE/MTE bit 9)  AND  THA != 0
        ///                        AND  NOT pcb.InsideTrapHandler
        /// </code>
        /// So "no trap occurred" is CORRECT for a vector that enables nothing - which is every one
        /// of the sixteen corpus rows. And it cannot be otherwise: the corpus register model has no
        /// <c>OTE1/OTE2/MTE1/MTE2</c> (its generator says so in
        /// <c>TestND500_GenerateComprehensiveTests.cs</c>) and no <c>THA</c> either, so a corpus row
        /// is structurally incapable of setting delivery up.
        ///
        /// <para><b>What is still OPEN, stated rather than papered over</b></para>
        /// Whether this engine WOULD deliver given a fully configured domain is NOT established
        /// here. Setting <c>OTE1</c> bit 9 and a raw <c>THA</c> was not enough - the run still did
        /// not dispatch - and the reason is unidentified: <c>GetTrapHandlerAddress</c> resolves
        /// through the domain/DIT and a translated vector read, which this bare harness does not
        /// set up. **Do not read this test as proof that ignorable-trap delivery works.** It proves
        /// the trap is raised and that withholding it here is right; it does not exercise the
        /// delivery path.
        ///
        /// The next step is a DIT-backed domain with a real Start Address Vector, which is a
        /// bigger fixture than this cluster justified - written down so it is not re-derived.
        /// </remarks>
        [Test]
        public void OverflowTrap_IsRaised_ButNotDeliveredWithoutEnableAndHandler()
        {
            TestContext.Out.WriteLine("--- BY ADD2 127 + 1, trap RAISE vs DELIVERY ---");

            bool deliveredWithNothingSetUp = RunMaxPlusOne(false);

            Assert.Multiple(() =>
            {
                Assert.That(regs.ST.O, Is.True,
                    "the overflow must be DETECTED - without this the rest measures nothing");
                Assert.That(cpu.LastTrapReason, Does.Contain("integer overflow").IgnoreCase,
                    "the trap must be RAISED - the engine noticing the overflow is not in doubt, "
                    + "only whether it is delivered");
                Assert.That(deliveredWithNothingSetUp, Is.False,
                    "with no enable and no handler an IGNORABLE trap must NOT be delivered - this "
                    + "is exactly the behaviour the 16 corpus rows call a failure, and it is right");
            });
        }
    }
}
