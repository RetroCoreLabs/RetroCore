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
    /// Trace facility, Piece 2: the macro trail can freeze on a VALUE anchor, not just a PC. A wrong
    /// address (e.g. the LINKER's 0x3B45BD2 seg-0 data address) is a value you can see but a PC you
    /// would have had to know in advance, so freezing when W1 (X[0]) reaches the target keeps the
    /// run-up to WHERE THE VALUE APPEARED. This is the value-anchored twin of
    /// <c>MacroTrailFreezeAt</c>; see docs/TRACE-FACILITY-PLAN.md.
    /// </summary>
    [TestFixture]
    public sealed class MacroTrailValueFreezeTests
    {
        // Four back-to-back "d1 + d2" (0x5C 0xD1) - the same instruction DTwoOpArithmeticOracleTests
        // runs, so it is known to execute. It touches the D (float) registers, never W1 (X[0]), so a
        // W1 value seeded before the run persists across all four decodes.
        private static readonly byte[] FourDAdds =
            { 0x5C, 0xD1, 0x5C, 0xD1, 0x5C, 0xD1, 0x5C, 0xD1 };

        private const uint TargetW1 = 0xABCD1234u;

        [Test]
        public void FreezeOnW1Value_StopsRecordingAtTheAnchor_ControlRecordsAll()
        {
            OracleState seed = new OracleState();

            // CONTROL: seed W1, freeze DISABLED - the trail records all four decodes.
            int controlCount = -1;
            OracleRunner.RunMicroOnly(
                FourDAdds, seed, null, null, out _, microCompletions: 4,
                microSetup: cpu => { cpu.Regs.X[0] = TargetW1; },
                microInspect: cpu =>
                {
                    cpu.Prefetch.MacroTrail(out _, out _, out _, out uint[] _);
                    controlCount = cpu.Prefetch.MacroTrail().Length;
                });
            // 4 completed decodes, plus the engine may begin a 5th before the budget stops; the
            // point is only that the control records MANY decodes so the freeze can shorten it.
            Assert.That(controlCount, Is.GreaterThanOrEqualTo(4), "control run must record all decodes");

            // FROZEN: same seed, freeze ENABLED on W1 == TargetW1. W1 already holds the target at the
            // first decode, so the trail freezes there and records exactly one entry - the anchor.
            int frozenCount = -1;
            uint lastW1 = 0;
            OracleRunner.RunMicroOnly(
                FourDAdds, seed, null, null, out _, microCompletions: 4,
                microSetup: cpu =>
                {
                    cpu.Regs.X[0] = TargetW1;
                    cpu.Prefetch.MacroTrailFreezeOnW1Enabled = true;
                    cpu.Prefetch.MacroTrailFreezeOnW1Value = TargetW1;
                },
                microInspect: cpu =>
                {
                    cpu.Prefetch.MacroTrail(out _, out _, out _, out uint[] w1);
                    frozenCount = w1.Length;
                    lastW1 = w1.Length > 0 ? w1[w1.Length - 1] : 0;
                });

            Assert.That(frozenCount, Is.EqualTo(1), "the trail must freeze at the first W1==target decode");
            Assert.That(lastW1, Is.EqualTo(TargetW1), "the frozen trail's anchor entry must carry the target W1");
            Assert.That(frozenCount, Is.LessThan(controlCount), "freezing must record fewer decodes than the control");
        }
    }
}
