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
    /// Returns that have no address to go back to, with the trap for it not enabled (ND-05.009.4, chapter on domains, and 13.8): the return goes to address 0 of the current domain and the status gets
    /// the bit for stack underflow (28), unless there is another domain to go back to.
    /// </summary>
    [TestFixture]
    public sealed class ReturnWithoutAddressTests
    {
        private const uint Frame = 0x4000;
        private const uint OldBase = 0x4800;
        private const uint StackUnderflow = 1u << 28;
        private const uint K = 1u << 8;
        private const int OtherDomain = 0xFDE;              // 007736B

        /// <summary>
        /// The saved base is there but the return address is 0 (002547B), and for RETD the link register is 0 (002552B). The calling domain is none, or the one that runs: both mean that there is no other
        /// domain (012615B to 012617B).
        /// </summary>
        /// <param name="code">
        /// The return instruction.
        /// </param>
        /// <param name="callingDomain">
        /// What the register for the calling domain holds; the current domain is 5.
        /// </param>
        /// <param name="endBase">
        /// The base register afterwards.
        /// </param>
        /// <param name="flag">
        /// The K status afterwards; it is the opposite before.
        /// </param>
        [TestCase((byte)0x80, 0u, OldBase, false, Description = "RET")]
        [TestCase((byte)0x80, 5u, OldBase, false, Description = "RET, called from its own domain")]
        [TestCase((byte)0x81, 0u, OldBase, true, Description = "RETK")]
        [TestCase((byte)0x81, 5u, OldBase, true, Description = "RETK, called from its own domain")]
        [TestCase((byte)0x82, 0u, Frame, true, Description = "RETD")]
        [TestCase((byte)0x82, 5u, Frame, true, Description = "RETD, called from its own domain")]
        public void GoesToAddressZero(byte code, uint callingDomain, uint endBase, bool flag)
        {
            uint status = 0;
            bool direct = code == 0x82;
            OracleRunner.MemCell[] frame = [new OracleRunner.MemCell(Frame, 4, OldBase), new OracleRunner.MemCell(Frame + 4, 4, 0)];
            OracleState after = OracleRunner.RunMicroOnly([code], new OracleState { B = Frame, L = direct ? 0u : 0x1234u }, frame, null, out _,
                microSetup: cpu =>
                {
                    cpu.Regs.Am[13] = 5;
                    cpu.Regs.Am[12] = callingDomain;
                    // RETD leaves K alone, so it is given what is expected
                    cpu.Regs.S1 = flag == direct ? cpu.Regs.S1 | K : cpu.Regs.S1 & ~K;
                },
                microInspect: cpu => status = cpu.Regs.S1);
            Assert.That((after.P, after.B, after.L, status & (StackUnderflow | K)), Is.EqualTo((0u, endBase, 0u, StackUnderflow | (flag ? K : 0u))));
        }

        /// <summary>
        /// Another domain has called. The manual says that the return goes there, but this microprogram stands still at 007736B, a word that jumps to itself: it has no return to another domain.
        /// </summary>
        /// <param name="code">
        /// The return instruction.
        /// </param>
        /// <param name="oldBase">
        /// The saved base.
        /// </param>
        [TestCase((byte)0x80, 0u, Description = "RET, no saved base")]
        [TestCase((byte)0x80, OldBase, Description = "RET, no return address")]
        [TestCase((byte)0x82, OldBase, Description = "RETD")]
        public void AnotherDomainHasCalled(byte code, uint oldBase)
        {
            CpuND500UC? used = null;
            OracleRunner.MemCell[] frame = [new OracleRunner.MemCell(Frame, 4, oldBase), new OracleRunner.MemCell(Frame + 4, 4, 0)];
            Assert.That(() => OracleRunner.RunMicroOnly([code], new OracleState { B = Frame }, frame, null, out _,
                microSetup: cpu =>
                {
                    used = cpu;
                    cpu.Regs.Am[13] = 5;
                    cpu.Regs.Am[12] = 6;
                }), Throws.Exception);
            Assert.That(used!.State.Mpc, Is.EqualTo(OtherDomain));
        }
    }
}
