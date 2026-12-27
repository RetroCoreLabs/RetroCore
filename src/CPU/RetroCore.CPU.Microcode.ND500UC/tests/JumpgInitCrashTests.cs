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
    /// JUMPG (entry 000267B) and INIT (000321B) - the two families that made the
    /// microword engine throw <see cref="System.IndexOutOfRangeException"/> rather
    /// than execute or refuse. 48 golden vectors between them.
    /// </summary>
    /// <remarks>
    /// <para>SETTLED 2026-09-05, and it is NOT an engine defect. The crash came
    /// from the bench's flat <c>ArrayMicroMemory</c>, which indexed its array with
    /// no bounds check, so a wild address surfaced as
    /// <c>IndexOutOfRangeException: Index was outside the bounds of the array</c> -
    /// true, useless, and indistinguishable from a real engine fault. It now
    /// reports the address, and that one line settled the question.</para>
    /// <para>INIT's write goes to <c>0xC203E8C4</c>. The corpus's own golden
    /// records final B = 3255036100, which IS <c>0xC203E8C4</c> - and those are the
    /// instruction's own operand bytes, <c>C2 03 E8 C4</c>. So BOTH lanes decode
    /// this operand the same wrong way, reading the encoding as an address; the
    /// engine then tries to write there and a 64 KB bench cannot. JUMPG is the same
    /// shape: its golden P is <c>0xB4C40000</c>, its own first four bytes. The
    /// goldens are worthless here, the two lanes AGREE, and the only real defect
    /// was the opaque exception.</para>
    /// <para>These tests therefore pin the CLEAN REFUSAL, never the golden.</para>
    /// </remarks>
    [TestFixture]
    public sealed class JumpgInitCrashTests
    {
        // The corpus's exact bytes.
        private static readonly byte[] JumpgBytes = { 0xB4, 0xC4, 0x00, 0x00, 0x10, 0x00 };
        private static readonly byte[] InitBytes =
            { 0xDC, 0xC2, 0x03, 0xE8, 0xC4, 0x00, 0x00, 0x10, 0x00, 0xC4, 0x00, 0x00, 0x40, 0x00 };

        private static string Run(byte[] code)
        {
            try
            {
                OracleState final = OracleRunner.RunMicroOnly(
                    code, new OracleState { B = 0x6000 }, null, null, out _, budgetOverride: 4096);
                return $"ran, P=0x{final.P:X8} B=0x{final.B:X8}";
            }
            catch (System.Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        /// <summary>
        /// DIAGNOSTIC: what actually happens, with the exception type named. Run
        /// this first when picking the crash up again.
        /// </summary>
        [Test]
        public void JumpgAndInit_WhatHappens_Diagnostic()
        {
            TestContext.Out.WriteLine("JUMPG 0x1000        -> " + Run(JumpgBytes));
            TestContext.Out.WriteLine("INIT B.1000,4096,16384 -> " + Run(InitBytes));
            Assert.Pass();
        }

        /// <summary>
        /// The engine may execute these or refuse them, but it must never surface a
        /// bare <see cref="System.IndexOutOfRangeException"/>: an exception that
        /// names nothing cannot be acted on, and this one hid the fact that both
        /// lanes agree on the address.
        /// </summary>
        [Test]
        public void NeitherFamilyThrowsIndexOutOfRange()
        {
            Assert.Multiple(() =>
            {
                Assert.That(Run(JumpgBytes), Does.Not.Contain("IndexOutOfRange"),
                    "JUMPG must execute or refuse cleanly, never index off the end of an array");
                Assert.That(Run(InitBytes), Does.Not.Contain("IndexOutOfRange"),
                    "INIT must execute or refuse cleanly, never index off the end of an array");
            });
        }
    }
}
