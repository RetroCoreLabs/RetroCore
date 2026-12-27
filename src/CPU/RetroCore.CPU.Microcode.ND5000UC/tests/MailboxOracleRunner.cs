//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Which mailbox engine services a message. The SAME unit test drives BOTH so any behavioural
    /// difference is a differential-oracle FINDING (the ND-5000 analogue of ND-100-vs-ND-110):
    ///  - <see cref="Microcode"/>: the REAL B30 microword CPU (<see cref="CpuND5000UC"/>) ticking
    ///    MICRO-5800-B30.DATA microword-by-microword. GROUND TRUTH.
    ///  - <see cref="Servicer"/>: the hand-written C# <see cref="Nd500MicrocodeServicer"/>
    ///    (Emulated.HW), the octobus path's approximation, over a ~15-line IServicerHost fake.
    /// </summary>
    public enum Engine
    {
        Microcode,
        Servicer,
    }

    /// <summary>
    /// Runs a prepared mailbox image (an <see cref="ArrayMicroMemory"/> that a test already built
    /// with the calibrated header/params) through the selected <see cref="Engine"/> until the
    /// message is answered, and returns. The test's message-build + assertions stay identical
    /// across engines; ONLY the engine differs - this is the differential oracle seam.
    ///
    /// The STANDARD mailbox geometry below matches MailboxCopyTests / MailboxStartTests exactly
    /// (they build at these same addresses); it is duplicated here in the same style those files
    /// already duplicate it, so the runner is self-contained.
    /// </summary>
    internal static class MailboxOracleRunner
    {
        public const int IdleAddress = 0x29B8;   // octal 024670 - microcode IDLE loop entry
        public const uint ExtBlock = 0x1000;     // per-CPU extension block (X5BEX@0, X5ACT@0x0A)
        public const uint HeaderBase = 0x2000;   // X500DF global header (X5SEM@0, X5FYL@8, X5MXF@10)
        public const uint Message = 0x2800;      // message byte address (X5BEX points here)
        public const uint RingBase = 0x3000;     // X5FIF answer ring

        /// <summary>
        /// Service the mailbox at <see cref="Message"/> with the chosen engine and return once the
        /// message is answered (N5STA=3) or the engine gives up. Both engines operate on the SAME
        /// backing bytes (the microcode via <paramref name="mem"/> directly, the servicer via a
        /// fake host that delegates to <paramref name="mem"/>), so a copy/answer done by either is
        /// observable to the caller's assertions.
        /// </summary>
        public static void RunToAnswer(ArrayMicroMemory mem, Engine engine)
        {
            switch (engine)
            {
                case Engine.Microcode:
                    RunMicrocodeToAnswer(mem);
                    return;
                case Engine.Servicer:
                    RunServicerToAnswer(mem);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(engine), engine, "unknown engine");
            }
        }

        /// <summary>
        /// Boot a real <see cref="CpuND5000UC"/> on the mailbox memory and tick the microcode servicer
        /// loop until N5STA=3. This is the canonical microword run (identical to the setup the copy
        /// tests used before the oracle was parameterised).
        /// </summary>
        public static CpuND5000UC BootMicrocode(ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(System.IO.Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Srf[0x40F] = ExtBlock;   // #CPUDF -> extension block
            cpu.Regs.Srf[0x402] = RingBase;   // FIFOB -> X5FIF ring
            cpu.Regs.Srf[0x401] = 8;          // X5MXF ring capacity
            cpu.Regs.Srf[0x406] = 0;          // SYSPAR word 1
            cpu.State.Mpc = IdleAddress;
            return cpu;
        }

        private static void RunMicrocodeToAnswer(ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = BootMicrocode(mem);
            bool answered = false;
            for (int tick = 0; tick < 40000; tick++)
            {
                cpu.Tick();
                // N5STA:=3 is written at MSG_END 017420 - the microword IMMEDIATELY BEFORE
                // GIVEINT (017421) does the answer-ring insert + ACCP doorbell. Stopping the
                // instant N5STA=3 would read the ring BEFORE it is written. So once answered,
                // keep ticking until the microcode has retired the message and returned to the
                // IDLE poll (CS back in the idle band) - GIVEINT has completed by then. This
                // mirrors MailboxIdleTests' proven full-cycle exit condition.
                if (!answered && mem.Read(Message + 4, 2) == 3)
                {
                    answered = true;
                }
                if (answered && cpu.State.Mpc >= 0x29B8 && cpu.State.Mpc <= 0x29D3)
                {
                    return;
                }
            }
            Assert.Fail($"microcode did not complete the answer cycle; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}"
                + $" (answered={answered})");
        }

        private static void RunServicerToAnswer(ArrayMicroMemory mem)
        {
            // The hand-written C# engine, driven inline/synchronously (no doorbell subscriber, per
            // the servicer's threading contract). ND-5000 generation = the octobus behaviour.
            var host = new OracleServicerHost(mem);
            var servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            // 3RMICV answers MicroVersion / CpuParameter; keep the defaults (MicroVersion=0x2E9A =
            // the B30 CS version the microcode CPU loads) so version parity is testable. NB the
            // servicer's CpuParameter defaults to 0 (NOT 0x03E1) - a known divergence to reconcile.
            servicer.ProcessMessage(Message);
        }

        /// <summary>
        /// Differential X5BEX CHAIN walk: X5BEX points at <paramref name="x5bexOffset"/>, a node whose
        /// N5STA may be 0 (a queue/list header, NOT a message), with the real message hanging off its
        /// LINK@0. Drives the SAME chain through both engines - the microcode via its native
        /// IDLE/ACTIVATE/MSG_NEXTL walk (X5BEX read from the ext block), the servicer via
        /// ProcessChain(resolved X5BEX). Runs until the watched node's N5STA becomes ANSWER(3) or the
        /// engine gives up. This reproduces the live "X5BEX-resolves-to-zeros" stall to reveal whether
        /// the two engines walk past a non-message head node differently.
        /// </summary>
        public static void RunChainToAnswer(ArrayMicroMemory mem, Engine engine, uint x5bexOffset, uint watchStaAddr)
        {
            switch (engine)
            {
                case Engine.Microcode:
                {
                    // X5BEX is set by the caller's memory build (ExtBlock+0); BootMicrocode leaves it.
                    CpuND5000UC cpu = BootMicrocode(mem);
                    bool answered = false;
                    for (int tick = 0; tick < 60000; tick++)
                    {
                        cpu.Tick();
                        if (!answered && mem.Read(watchStaAddr, 2) == 3)
                        {
                            answered = true;
                        }
                        if (answered && cpu.State.Mpc >= 0x29B8 && cpu.State.Mpc <= 0x29D3)
                        {
                            return;
                        }
                    }
                    Assert.Fail($"microcode did not answer the chained message; parked at CS "
                        + $"{Convert.ToString(cpu.State.Mpc, 8)} (answered={answered}, watched N5STA="
                        + $"{mem.Read(watchStaAddr, 2):X4})");
                    return;
                }
                case Engine.Servicer:
                {
                    var host = new OracleServicerHost(mem);
                    var servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
                    // ProcessChain follows LINK@0, skipping any node whose N5STA != MSGN500 - exactly
                    // the head-list-node case. Resolve X5BEX the same way the octobus station does.
                    servicer.ProcessChain(host.ResolveMailboxLink(x5bexOffset));
                    return;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(engine), engine, "unknown engine");
            }
        }

        /// <summary>
        /// The ~15-line IServicerHost fake: the whole seam over one big-endian byte array. Word R/W
        /// DELEGATES to the shared <see cref="ArrayMicroMemory"/> (mem.Read/Write with width 2) so
        /// the servicer and the microcode see byte-identical memory with identical endianness - no
        /// second backing store, no hand-rolled byte packing that could disagree with the microword
        /// side. Addressing: ND-500 address 0 = byte 0 of the shared array, matching the microcode's
        /// ArrayMicroMemory view (so Nd500AddressBase = 0 and the octobus window-relative
        /// ResolveMailboxLink convention applies).
        /// </summary>
        internal sealed class OracleServicerHost : IServicerHost
        {
            private readonly ArrayMicroMemory _mem;
            public OracleServicerHost(ArrayMicroMemory mem) => _mem = mem;

            public ushort ReadNd100Word(uint byteAddress) => (ushort)_mem.Read(byteAddress, 2);
            public void WriteNd100Word(uint byteAddress, ushort value) => _mem.Write(byteAddress, 2, value);

            // ND-500 address 0 == byte 0 of the shared array (same as the microcode's view).
            public uint Nd500AddressBase => 0;

            // Octobus convention (window-relative ND-500 D-space BYTE offset), matching the
            // OctobusND5000Station override: byte = Nd500AddressBase + offset. With base 0 this is
            // the identity used by the microcode's X5BEX/LINK walk on ArrayMicroMemory.
            public uint ResolveMailboxLink(uint linkValue) => Nd500AddressBase + (linkValue & 0xFFFFFF);
            public uint ToMailboxLink(uint messageByteAddress) => (messageByteAddress - Nd500AddressBase) & 0xFFFFFF;

            // Inline unit-test mode: no ND-100 thread to interrupt, so completion is just a flag.
            public bool Answered { get; private set; }
            public void AnswerWritten(uint messageByteAddress) => Answered = true;

            public void ServicerLog(string message) => TestContext.Out.WriteLine($"[servicer] {message}");

            // No concurrent ND-100 thread in the unit test, so a plain read-check-write is safe
            // (the interface's Interlocked requirement is for the live station, not this fake).
            public bool TryTakeSemaphore(uint byteAddress)
            {
                if (ReadNd100Word(byteAddress) != 0)
                {
                    return false;
                }
                WriteNd100Word(byteAddress, 0xFFFF);
                return true;
            }

            public void ReleaseSemaphore(uint byteAddress) => WriteNd100Word(byteAddress, 0);

            public uint MailboxHeaderBase => HeaderBase;
            public uint CpuExtensionBlockBase => ExtBlock;
        }
    }
}
