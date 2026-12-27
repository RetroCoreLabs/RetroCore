//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Builds a microword CPU sitting on a MSG_START mailbox message, with a PCB ready to load.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The SHARED home for the octobus start setup. It was written inline inside
    /// <c>MailboxStartTests</c>; a second test (<c>PcbLimitRegisterDiagTests</c>) needed the same
    /// geography, and copying it would have left the mailbox layout, the PCB base formula and the
    /// SRF seeding duplicated in two places to drift apart. Extracted rather than copied.
    /// </para>
    /// <para><b>PCB geometry</b>, decoded from B30 CNTXTLOAD (<c>014742</c>-<c>015011</c>):
    ///  - base = SRF17 * 256 + 0x800   (the x256 scaling plus the OFFSET constant 0o4000).
    ///  - SRF17 = X5CPU + 1            (dispatch prologue 015211).
    ///  - Offsets are ORCON-4: CNTXTLOAD reads P at ORCON=0x04, so P lives at base+0.
    ///  - +0x00 P, +0x04 L, +0x08 SC5, +0x0C SC6, +0x10.. X1-X4, +0x20.. A1-A4, +0x30.. E1-E4.
    /// All PCB access is RD,POF / WR,POF - the same physical path the copy engine uses.
    /// </para>
    /// </remarks>
    public sealed class Nd5000StartHarness
    {
        /// <summary>Microprogram idle entry - where a start message is picked up.</summary>
        public const int IdleAddress = 0x29B8;

        /// <summary>Per-CPU mailbox extension block.</summary>
        public const uint ExtBlock = 0x1000;

        /// <summary>Mailbox header.</summary>
        public const uint HeaderBase = 0x2000;

        /// <summary>The MSG_START message itself.</summary>
        public const uint Message = 0x2800;

        /// <summary>Message ring base.</summary>
        public const uint RingBase = 0x3000;

        /// <summary>Where the loaded macro program lives (physical).</summary>
        public const uint Program = 0x6000;

        /// <summary>Guest memory, so a caller can seed PCB fields before running.</summary>
        public ArrayMicroMemory Memory { get; private set; } = null!;

        /// <summary>The engine, so a caller can read registers after running.</summary>
        public CpuND5000UC Cpu { get; private set; } = null!;

        /// <summary>
        /// PCB base for the context this message starts: X5CPU 0 -> SRF17 1 -> 1*256 + 0x800.
        /// </summary>
        public uint PcbBase => 0x900;

        /// <summary>
        /// Builds the mailbox geography, a zeroed PCB whose P points at a NOOP field, and a CPU
        /// parked at the idle entry with a MSG_START message waiting.
        /// </summary>
        /// <returns>
        /// The harness, ready for the caller to seed PCB fields and then call <see cref="Run"/>.
        /// </returns>
        public static Nd5000StartHarness BuildStartMessage()
        {
            Nd5000StartHarness h = new Nd5000StartHarness();
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);

            // Mailbox geography (mirrors MailboxIdleTests).
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF); // LINK = -1
            mem.Write(Message + 4, 2, 1);          // N5STA = MSGN500
            mem.Write(Message + 8, 2, 0);          // X5CPU = 0 -> SRF17 = 1 -> PCB base 0x900
            mem.Write(Message + 12, 2, 0x13);      // MICFU = 0o23 START

            for (uint off = 0; off <= 0x40; off += 4)
            {
                mem.Write(h.PcbBase + off, 4, 0);
            }
            mem.Write(h.PcbBase + 0x00, 4, Program);   // P -> the program below

            // A field of NOOPs, so execution after the context load never runs off the end.
            for (uint i = 0; i < 0x100; i++)
            {
                mem.Write(Program + i, 1, 0x03);
            }

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(System.IO.Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40B] = 0xFFFFFFFF; // SRF11 = no current process (skip CNTXTSAVE)
            cpu.State.Mpc = IdleAddress;

            h.Memory = mem;
            h.Cpu = cpu;
            return h;
        }

        /// <summary>
        /// Ticks until the loaded program is reached or the budget runs out.
        /// </summary>
        /// <param name="maxTicks">
        /// Tick ceiling. A bound, not a timeout - it is checked every iteration, so it always fires.
        /// </param>
        /// <returns>
        /// The engine, for register inspection.
        /// </returns>
        public CpuND5000UC Run(int maxTicks)
        {
            for (int tick = 0; tick < maxTicks; tick++)
            {
                Cpu.Tick();
                if (Cpu.Regs.P >= Program && Cpu.Regs.P < Program + 0x100)
                {
                    break;
                }
            }

            return Cpu;
        }
    }
}
