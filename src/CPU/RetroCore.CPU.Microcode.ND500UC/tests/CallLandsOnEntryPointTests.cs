//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// WHERE DOES P END UP AFTER A CALL? A discriminator, not an assertion of a fix.
    ///
    /// <para><b>The observation.</b> The 2026-09-22 golden sweep has
    /// <c>CALL_call.json</c> at 36 of 36 diverging, every one on <c>pc</c> alone and every one by
    /// exactly two: <c>CALL 0x1100, $0, B.0: pc=00001100!=00001102</c> (left = corpus,
    /// right = microword engine). ND-05.009.4 section 13.8 is unambiguous that the corpus number is
    /// the right one - "Jump to the subroutine entry point found at that address", and the target
    /// must hold an entry-point instruction or an ISE trap is raised.</para>
    ///
    /// <para><b>Two mechanisms predict exactly +2 and the corpus cannot separate them.</b>
    /// <list type="number">
    /// <item>The CALL's two trailing operand bytes - the argument count and one argument - are
    /// consumed AFTER the <c>002344 AD,PC B,AM#31</c> redirect, so they advance the
    /// already-redirected P.</item>
    /// <item>The engine simply runs on into the entry instruction. <c>002345 PRF,START</c> decodes
    /// the target and <c>002347 JMPMAP PRF,PCONT</c> dispatches it, and
    /// <see cref="CallFrameFamilyOracleTests"/> records the consequence outright: a five-instruction
    /// round trip is FOUR microword completions, "a CALL never executes its own PRF,EOP". The
    /// corpus target is unseeded, so the byte there is <c>0x00</c>; if that decodes as a two-byte
    /// instruction, P lands on +2 for this reason instead.</item>
    /// </list>
    /// All 36 vectors share one operand shape and one unseeded target, so every one of them is
    /// consistent with both stories. That is why this fixture exists rather than a fix.</para>
    ///
    /// <para><b>The discriminator.</b> Hold the target fixed - a real two-byte <c>ENTS</c>, which is
    /// what a CALL is required to point at - and VARY the number of trailing operand bytes in the
    /// CALL itself. The two mechanisms then predict different numbers:</para>
    /// <list type="bullet">
    /// <item>Mechanism 1 (operands consumed after the redirect): P = target + trailing byte count,
    /// so it CHANGES with the argument count - target+1, target+2, target+4.</item>
    /// <item>Mechanism 2 (ran on into the entry instruction): P = target + length of the
    /// instruction AT the target, so it is the SAME every time - target+2 for a two-byte ENTS.</item>
    /// </list>
    ///
    /// <para><b>MEASURED 2026-09-22, and it settles it: mechanism 2.</b> P came out
    /// <c>0x5102</c> - target+2 - for 1, 2 AND 4 trailing bytes, so P does not move with the
    /// argument count and mechanism 1 is out. And the ENTS is confirmed to have RUN, not merely
    /// inferred to: after one microword completion B is <c>0x7000</c>, the callee frame the ENTS
    /// builds, in all three cases.</para>
    ///
    /// <para><b>So CALL is not defective.</b> The 36 sweep divergences are a LANE BOUNDARY
    /// mismatch: on the microword lane a CALL and its entry instruction retire as ONE completion,
    /// so a <c>maxInstructions=1</c> vector executes both, while the functional lane counts the
    /// CALL as one instruction and stops on the entry point. "One instruction" is not the same
    /// unit on the two lanes. Plan item T4.5 carries the consequence.</para>
    /// </summary>
    [TestFixture]
    public sealed class CallLandsOnEntryPointTests
    {
        private const uint Program = OracleRunner.Program;       // 0x5000
        private const uint Target = 0x5100;                      // subroutine entry (a real ENTS)
        private const uint OldB = 0x6000;                        // caller frame base
        private const uint NewB = 0x7000;                        // callee frame base (old frame's SP)
        private const uint Tos = 0xF000;                         // stack limit (AM#7 / regs.TOS)

        /// <summary>
        /// CALL at <see cref="Program"/> with <paramref name="argBytes"/> single-byte arguments,
        /// and a real <c>ENTS 24</c> (two bytes: <c>0xB8 0x18</c>) at <see cref="Target"/>.
        /// Every argument is a short local operand so it occupies exactly one byte - that keeps the
        /// TRAILING BYTE COUNT equal to <c>1 + argBytes.Length</c>, which is the quantity the
        /// discriminator varies.
        /// </summary>
        private static byte[] CallProgram(byte[] argBytes, byte argCount, out int trailingBytes)
        {
            trailingBytes = 1 + argBytes.Length;                 // the count byte plus the arguments
            byte[] code = new byte[(int)(Target - Program) + 8];
            int i = 0;
            code[i++] = 0xC3;                                    // CALL (303B)
            code[i++] = (byte)(Target >> 24);                    // inline 4-byte absolute target
            code[i++] = (byte)(Target >> 16);
            code[i++] = (byte)(Target >> 8);
            code[i++] = (byte)(Target & 0xFF);
            code[i++] = argCount;                                // short constant 0-31
            for (int a = 0; a < argBytes.Length; a++)
            {
                code[i++] = argBytes[a];
            }
            code[i++] = 0x0D;                                    // W2 :=   (the fall-through path)
            code[i++] = 0x05;                                    // short constant 5
            while (i < Target - Program)
            {
                code[i++] = 0x03;                                // NOOP padding up to the target
            }
            code[i++] = 0xB8;                                    // ENTS (270B) - the entry point
            code[i++] = 0x18;                                    // stack demand 24 (short constant)
            code[i++] = 0x0C;                                    // W1 := 7   (callee body)
            code[i++] = 0x07;
            code[i++] = 0x80;                                    // RET (200B)
            return code;
        }

        private static OracleState Seed()
        {
            return new OracleState { B = OldB, Tos = Tos };
        }

        /// <summary>The old frame's SP cell points at the new frame base, so ENTS has somewhere
        /// to build. Without it the frame lands at 0 and the run tells you nothing.</summary>
        private static OracleRunner.MemCell[] FrameSeed()
        {
            return new[] { new OracleRunner.MemCell(OldB + 8, 4, NewB) };
        }

        /// <summary>
        /// Runs the CALL for ONE microword completion and reports P, for three different trailing
        /// operand byte counts against one fixed two-byte entry instruction.
        /// </summary>
        [Test]
        public void Call_p_after_one_completion_does_or_does_not_move_with_the_argument_count()
        {
            // 0 args -> 1 trailing byte, 1 arg -> 2 (the corpus shape), 3 args -> 4.
            // Short local operands: address code 0x40 is "B." with a short displacement, the same
            // one-byte form the corpus emits for "B.0".
            var cases = new[]
            {
                (args: Array.Empty<byte>(), count: (byte)0),
                (args: new byte[] { 0x40 }, count: (byte)1),
                (args: new byte[] { 0x40, 0x41, 0x42 }, count: (byte)3),
            };

            var measured = new uint[cases.Length];
            var trailing = new int[cases.Length];
            var frameBase = new uint[cases.Length];

            for (int c = 0; c < cases.Length; c++)
            {
                byte[] code = CallProgram(cases[c].args, cases[c].count, out trailing[c]);
                OracleState after = OracleRunner.RunMicroOnly(
                    code, Seed(), FrameSeed(), null, out _, microCompletions: 1);
                measured[c] = after.P;
                frameBase[c] = after.B;
                TestContext.Out.WriteLine(
                    $"CALL with {cases[c].count} arg(s), {trailing[c]} trailing byte(s): "
                    + $"P = 0x{after.P:X8}  (target = 0x{Target:X8}, "
                    + $"target+{(long)after.P - Target})   B = 0x{after.B:X8}");
            }

            TestContext.Out.WriteLine(
                "  mechanism 1 (operands consumed after the redirect) predicts P = target + trailing,"
                + $" i.e. 0x{Target + 1:X}, 0x{Target + 2:X}, 0x{Target + 4:X}");
            TestContext.Out.WriteLine(
                "  mechanism 2 (ran on into the 2-byte ENTS) predicts the SAME P every time,"
                + $" i.e. 0x{Target + 2:X} three times");

            bool movesWithArgCount = measured[0] != measured[1] || measured[1] != measured[2];
            TestContext.Out.WriteLine(
                movesWithArgCount
                    ? "  => P MOVES with the argument count: mechanism 1 survives, mechanism 2 is out."
                    : "  => P is CONSTANT across argument counts: mechanism 2 survives, mechanism 1 is out.");

            // The only load-bearing assertion. Whichever way it goes, the two mechanisms cannot
            // BOTH survive it, and that is the whole point of the fixture. A change that made the
            // three numbers disagree with the mechanism recorded in the plan fails here and sends
            // the reader back to T4.5 rather than letting the note rot.
            Assert.That(movesWithArgCount, Is.False,
                "MEASURED 2026-09-22: P was the same for 1, 2 and 4 trailing bytes, which is "
                + "mechanism 2 - the engine runs on into the entry instruction. If this now fails, "
                + "P has started moving with the argument count, so the calls must be checked again.");

            // POSITIVE CONFIRMATION, not elimination. The argument above only rules mechanism 1
            // out; on its own it leaves "P is target+2 for some third reason nobody named". So ask
            // the ENTS directly whether it ran: it builds the callee frame and sets B to the new
            // frame base. If B is the CALLER's frame the entry instruction did not execute and
            // mechanism 2 is wrong too, whatever P says. [an explanation that fits is not the cause]
            for (int c = 0; c < cases.Length; c++)
            {
                Assert.That(frameBase[c], Is.EqualTo(NewB),
                    $"case {c}: after ONE microword completion B should be the callee frame "
                    + $"(0x{NewB:X}) because the ENTS at the target has already executed. B is the "
                    + $"caller's 0x{OldB:X} instead, so the entry instruction did NOT run and the "
                    + "target+2 needs a different explanation.");
            }
        }
    }
}
