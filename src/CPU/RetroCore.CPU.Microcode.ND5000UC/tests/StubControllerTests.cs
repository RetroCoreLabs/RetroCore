//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Drives the REAL B30 ACCP routines through the stub controller: the microcode's
    /// ACCP_WRITE lands in the traffic log and a scripted reply satisfies ACCP_READ -
    /// the observe-and-inject loop the stub exists for.
    /// </summary>
    [TestFixture]
    public class StubControllerTests
    {
        private const int AccpWrite = 0x1D02;  // octal 016402
        private const int AccpRead = 0x1CF9;   // octal 016371
        private const int ParkAddress = 0x3F00;

        private static CpuND5000UC CreateWithB30()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ulong hi = 0;
            ulong lo = 0;
            Bits128.Insert(ref hi, ref lo, 83, 76, 24);
            Bits128.Insert(ref hi, ref lo, 43, 43, 1);
            cpu.Cs.WriteWord(ParkAddress, hi, lo);
            return cpu;
        }

        /// <summary>
        /// A command-response round trip: ACCP_WRITE sends a word (auto-consumed, logged),
        /// the scripted reply is delivered, and a following ACCP_READ picks it up -
        /// all through the real microcode routines.
        /// </summary>
        [Test]
        public void CommandResponse_RoundTrip_ThroughRealRoutines()
        {
            CpuND5000UC cpu = CreateWithB30();
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);
            stub.EnqueueAobReply(0xBEEF, trap: false);

            // Run ACCP_WRITE with SC12 = the command word.
            cpu.State.Mpc = AccpWrite;
            cpu.State.Stack1 = ParkAddress;
            cpu.Regs.Wrf[21] = 0x0101;
            cpu.Run(100);
            Assert.That(cpu.State.Stopped, Is.Not.Zero, "ACCP_WRITE returned");

            // The write was logged, auto-consumed (AIBF clear), and the reply delivered.
            Assert.That(stub.Log.Count, Is.EqualTo(2));
            Assert.That(stub.Log[0].Direction, Is.EqualTo(AccpDirection.ToAccp));
            Assert.That(stub.Log[0].Value, Is.EqualTo(0x0101u));
            Assert.That(stub.Log[1].Direction, Is.EqualTo(AccpDirection.ToCpu));
            Assert.That(cpu.Regs.Access.AibFull, Is.Zero, "stub auto-consumed AIB");
            Assert.That(cpu.Regs.Access.AobFull, Is.Not.Zero, "reply waiting in AOB");

            // Now run ACCP_READ: it must complete WITHOUT spinning (data already there).
            cpu.State.Stopped = 0;
            cpu.State.Mpc = AccpRead;
            cpu.State.Stack1 = ParkAddress;
            cpu.Run(100);

            Assert.That(cpu.State.Stopped, Is.Not.Zero, "ACCP_READ returned");
            Assert.That(cpu.Regs.Wrf[22], Is.EqualTo(0xBEEFu), "SC13 := scripted reply");
            Assert.That(cpu.Regs.Access.AobFull, Is.Zero);
        }
    }
}
