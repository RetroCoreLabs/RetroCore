using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Executes the real B30 microcode's monitor-call INLINE BUFFER COPY (the 504B DVOUTS /
    /// 511B DVIO / 512B screening: <c>CALL_5XX</c> 0o4013 -> <c>CALL_5_MATCH</c> 0o13667)
    /// against a hand-laid message, and records what it does. This settles by MEASUREMENT
    /// the two things a static read of the words could not: the exact byte-count boundary
    /// (the compare against BM13 = 2048) and the refusal behaviour (X1 / K).
    /// </summary>
    /// <remarks>
    /// Layout the routine expects (SINTRAN mailbox message, byte offsets from the message):
    /// <c>+0x48</c> = 5PPA3, the ADDRESS of argument 3 (the user's buffer);
    /// <c>+0x84</c> = 5AP2, the VALUE of argument 2 (the byte count);
    /// <c>+0xC0</c> = ABUFA, the ND-100 WORD address of the com-buffer (doubled to bytes).
    /// Registers: EA1 = message base, SC3 = MON number, SC4 = argument count.
    /// The routine ends with RETURN+POP, so the micro stack is seeded with a sentinel
    /// address and the run stops when Mpc reaches it.
    /// Companion doc: NDInsight SINTRAN/ND500/MICROCODE-ANSWER-MON-CALL-SCREENING-2026-09-26.md.
    /// </remarks>
    [TestFixture]
    public class MonCallInlineCopyTests
    {
        private const int Call5xx = 0x080B;          // 0o4013
        private const int Sentinel = 0x0802;         // 0o4002, the word CALL_MON9 continues at

        private const uint Message = 0x2800;
        private const uint UserBuffer = 0x4000;
        private const uint AbufaWords = 0x3000;      // com-buffer at byte 0x6000
        private const uint ComBuffer = AbufaWords * 2;

        private const int Wrf_X1 = 0;
        private const int Wrf_SC3 = 10;
        private const int Wrf_SC4 = 11;

        /// <summary>
        /// The ND-100 memory WINDOW. The copy's destination is not a plain ND-500 physical
        /// address: the constant-pool word ZERO_P (CS 0o27) ORs 0xFFF80000 into the ABUFA word
        /// address before it is doubled, so the physical writes land at 0xFFF00000 + ABUFA*2 -
        /// the top megabyte of the ND-5000 physical space, which the hardware routes to ND-100
        /// memory. This memory maps that window onto a second array so the writes can be read
        /// back; everything below it is ordinary ND-500 memory.
        /// </summary>
        private sealed class WindowedMemory : IMicroMemory
        {
            public const uint WindowBase = 0xFFF00000u;

            private readonly ArrayMicroMemory _low = new ArrayMicroMemory(256 * 1024);
            private readonly ArrayMicroMemory _nd100 = new ArrayMicroMemory(1024 * 1024);

            public readonly List<(uint Addr, int Width, uint Value)> Writes = new();

            public uint Read(uint byteAddress, int byteWidth)
            {
                return byteAddress >= WindowBase
                    ? _nd100.Read(byteAddress - WindowBase, byteWidth)
                    : _low.Read(byteAddress, byteWidth);
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                Writes.Add((byteAddress, byteWidth, value));
                if (byteAddress >= WindowBase)
                {
                    _nd100.Write(byteAddress - WindowBase, byteWidth, value);
                }
                else
                {
                    _low.Write(byteAddress, byteWidth, value);
                }
            }
        }

        private static CpuND5000UC Build(uint mon, uint argc, uint count, out WindowedMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            mem = new WindowedMemory();
            cpu.Memory = mem;

            // The message fields the routine reads.
            mem.Write(Message + 0x48, 4, UserBuffer);
            mem.Write(Message + 0x84, 4, count);
            mem.Write(Message + 0xC0, 4, AbufaWords);

            // A recognisable source pattern: byte i = (i + 1) & 0xFF, never zero at i < 255.
            for (uint i = 0; i < 4096; i++)
            {
                mem.Write(UserBuffer + i, 1, (i + 1) & 0xFF);
            }

            cpu.Regs.Ea[1] = Message;
            cpu.Regs.Wrf[Wrf_SC3] = mon;
            cpu.Regs.Wrf[Wrf_SC4] = argc;
            cpu.Regs.Wrf[Wrf_X1] = 0xDEADBEEF;       // so a refusal's X1 := 1003B is visible
            cpu.Regs.K = 0;

            cpu.State.Stack1 = Sentinel;
            cpu.State.Mpc = Call5xx;
            return cpu;
        }

        private static int RunToSentinel(CpuND5000UC cpu, int maxTicks)
        {
            int ticks = 0;
            for (; ticks < maxTicks; ticks++)
            {
                int mpcBefore = cpu.State.Mpc;
                try
                {
                    cpu.Tick();
                }
                catch (System.Exception ex)
                {
                    TestContext.Out.WriteLine(
                        $"tick {ticks}: threw {ex.GetType().Name} while executing CS "
                        + $"{Convert.ToString(mpcBefore, 8)}; EA1={cpu.Regs.Ea[1]:X8} EA2={cpu.Regs.Ea[2]:X8} "
                        + $"EA3={cpu.Regs.Ea[3]:X8} DPA={cpu.Regs.Dpa:X8} LC={cpu.Regs.Lc} Q={cpu.Regs.Q:X8} "
                        + $"SC10={cpu.Regs.Wrf[19]:X8} SC11={cpu.Regs.Wrf[20]:X8} SC13={cpu.Regs.Wrf[22]:X8}");
                    throw;
                }
                if (cpu.State.Mpc == Sentinel)
                {
                    return ticks;
                }
            }
            Assert.Fail($"did not return to the sentinel within {maxTicks} ticks; Mpc = "
                + Convert.ToString(cpu.State.Mpc, 8));
            return ticks;
        }

        /// <summary>
        /// Bytes written into the ND-100 window, from the recorded write list (not from
        /// reading memory back, because the pattern byte (i+1)&amp;0xFF is zero every 256th
        /// byte and unwritten memory is zero too). Also checks the copy is contiguous from
        /// the com-buffer start and byte-exact against the source pattern.
        /// </summary>
        private static int CountCopied(WindowedMemory mem, int max)
        {
            int bytes = 0;
            uint expectNext = WindowedMemory.WindowBase + ComBuffer;
            for (int i = 0; i < mem.Writes.Count; i++)
            {
                (uint addr, int width, uint value) = mem.Writes[i];
                if (addr < WindowedMemory.WindowBase)
                {
                    continue;                                    // test set-up writes below the window
                }
                Assert.That(addr, Is.EqualTo(expectNext), "copy must be contiguous");
                for (int b = 0; b < width; b++)
                {
                    uint got = (value >> (8 * (width - 1 - b))) & 0xFF;
                    uint want = ((uint)bytes + 1) & 0xFF;
                    Assert.That(got, Is.EqualTo(want), $"byte {bytes} of the copy");
                    bytes++;
                }
                expectNext += (uint)width;
            }
            return bytes;
        }

        [TestCase(0x144u /* 0o504 */)]
        [TestCase(0x149u /* 0o511 */)]
        [TestCase(0x14Au /* 0o512 */)]
        public void SelectedNumbers_CopyExactByteCount_WordsThenTail(uint mon)
        {
            const uint count = 13;   // 3 words + 1 byte
            CpuND5000UC cpu = Build(mon, 3, count, out WindowedMemory mem);
            int ticks = RunToSentinel(cpu, 5000);

            TestContext.Out.WriteLine($"MON {Convert.ToString(mon, 8)}: {ticks} ticks, "
                + $"copied = {CountCopied(mem, 64)} bytes, X1 = {cpu.Regs.Wrf[Wrf_X1]:X8}, K = {cpu.Regs.K}");

            Assert.That(CountCopied(mem, 64), Is.EqualTo((int)count), "exact byte count copied");
            Assert.That(cpu.Regs.Wrf[Wrf_X1], Is.EqualTo(0xDEADBEEFu), "X1 untouched on success");
            Assert.That(cpu.Regs.K, Is.EqualTo(0), "K clear on success");
        }

        [Test]
        public void OtherNumber_513_IsNotCopied()
        {
            CpuND5000UC cpu = Build(0x14Bu /* 0o513 */, 3, 13, out WindowedMemory mem);
            RunToSentinel(cpu, 5000);
            Assert.That(CountCopied(mem, 64), Is.EqualTo(0), "513B must not be pre-copied");
            Assert.That(cpu.Regs.Wrf[Wrf_X1], Is.EqualTo(0xDEADBEEFu));
            Assert.That(cpu.Regs.K, Is.EqualTo(0));
        }

        [Test]
        public void ArgcBelowThree_IsRefused_X1_1003B_K_Set()
        {
            CpuND5000UC cpu = Build(0x149u, 2, 13, out WindowedMemory mem);
            RunToSentinel(cpu, 5000);
            TestContext.Out.WriteLine($"argc=2: X1 = {Convert.ToString(cpu.Regs.Wrf[Wrf_X1], 8)}, K = {cpu.Regs.K}");
            Assert.That(CountCopied(mem, 64), Is.EqualTo(0));
            Assert.That(cpu.Regs.Wrf[Wrf_X1], Is.EqualTo(0x203u /* 0o1003 */));
            Assert.That(cpu.Regs.K, Is.EqualTo(1));
        }

        /// <summary>The boundary question: 2048 exactly, and one over.</summary>
        [TestCase(2047u, true)]
        [TestCase(2048u, true)]
        [TestCase(2049u, false)]
        public void CountBoundary_At2048(uint count, bool expectCopied)
        {
            CpuND5000UC cpu = Build(0x149u, 3, count, out WindowedMemory mem);
            int ticks = RunToSentinel(cpu, 40000);
            int copied = CountCopied(mem, 4096);
            TestContext.Out.WriteLine($"count={count}: {ticks} ticks, copied={copied}, "
                + $"X1 = {Convert.ToString(cpu.Regs.Wrf[Wrf_X1], 8)}, K = {cpu.Regs.K}");

            if (expectCopied)
            {
                Assert.That(copied, Is.EqualTo((int)count));
                Assert.That(cpu.Regs.K, Is.EqualTo(0));
            }
            else
            {
                Assert.That(copied, Is.EqualTo(0));
                Assert.That(cpu.Regs.Wrf[Wrf_X1], Is.EqualTo(0x203u));
                Assert.That(cpu.Regs.K, Is.EqualTo(1));
            }
        }
    }
}
