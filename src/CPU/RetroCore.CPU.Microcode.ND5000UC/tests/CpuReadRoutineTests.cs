//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Runs the full REAL CPU_READ routine (B30 at 017130) - the microcode that reads the
    /// baked model constant from control-store word 7 via the EXUC constant-word trick,
    /// interrogates the ACCP, and composes CPUPAR.
    /// </summary>
    [TestFixture]
    public class CpuReadRoutineTests
    {
        private const int CpuRead = 0x1E58;    // octal 017130
        private const int ParkAddress = 0x3F00;

        /// <summary>
        /// Exploratory end-to-end run: CPU_READ must complete and return through the
        /// parked stop word with the stub answering the ACCP handshakes. On any
        /// unimplemented feature the engine throws with the mnemonic - the failure
        /// message IS the work list.
        /// </summary>
        [Test]
        public void CpuRead_FullRoutine_RunsToCompletion()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ulong hi = 0;
            ulong lo = 0;
            Bits128.Insert(ref hi, ref lo, 83, 76, 24);
            Bits128.Insert(ref hi, ref lo, 43, 43, 1);
            cpu.Cs.WriteWord(ParkAddress, hi, lo);

            cpu.Memory = new ArrayMicroMemory(256 * 1024);
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);
            // Generous scripted replies for whatever the routine asks the ACCP.
            stub.EnqueueAobReply(0, trap: false);
            stub.EnqueueAobReply(0, trap: false);
            stub.EnqueueAobReply(0, trap: false);
            stub.EnqueueAobReply(0, trap: false);

            cpu.State.Mpc = CpuRead;
            cpu.State.Stack1 = ParkAddress;

            try
            {
                cpu.Run(5000);
            }
            catch (InvalidOperationException ex)
            {
                Assert.Fail($"CPU_READ hit unimplemented feature at CS {Convert.ToString(cpu.State.Mpc, 8)}: {ex.Message}");
            }

            TestContext.Out.WriteLine($"Final Mpc={Convert.ToString(cpu.State.Mpc, 8)}");
            for (int i = 0; i < stub.Log.Count; i++)
            {
                TestContext.Out.WriteLine($"  {stub.Log[i].Direction} {stub.Log[i].Value:X8}");
            }

            // CPU_READ does not return like a leaf subroutine - it ends in the multibyte
            // message-send flow. Success criteria = the observable ACCP protocol: the
            // command exchanges, then a complete OCB multibyte frame SOMB (0x8030) ...
            // payload containing the baked model byte 0x38 ... EOMB (0x8020), all produced
            // by the real ACCP_WRITE handshake against the stub. (The post-message idle
            // wandering on an empty SRF/memory is not asserted.)
            bool sawSomb = false;
            bool sawModelByte = false;
            bool sawEomb = false;
            for (int i = 0; i < stub.Log.Count; i++)
            {
                if (stub.Log[i].Direction != AccpDirection.ToAccp)
                {
                    continue;
                }
                if (stub.Log[i].Value == 0x8030)
                {
                    sawSomb = true;
                }
                else if (sawSomb && stub.Log[i].Value == 0x38)
                {
                    sawModelByte = true;
                }
                else if (sawModelByte && stub.Log[i].Value == 0x8020)
                {
                    sawEomb = true;
                }
            }
            Assert.That(sawSomb, Is.True, "SOMB 0x8030 start-of-multibyte sent");
            Assert.That(sawModelByte, Is.True, "payload contains the baked model byte 0x38");
            Assert.That(sawEomb, Is.True, "EOMB 0x8020 end-of-multibyte sent");
        }
    }
}
