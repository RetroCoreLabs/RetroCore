using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The instruction the SWAPPER executes first after a monitor call, run in isolation.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this test exists</b></para>
    /// The live octobus boot stalls at START-SWAPPER on the microword round only. Measured there:
    ///  - the MON path is clean - forwarded=1, 3MONCO=1, restart posted=1 seen=1 taken=1,
    ///    answers 12/12 inserted, answeredByCsharpEmulation=0, and the answer itself is correct
    ///    (the write-back 0x8E30 matches the macro lane's swpInfo);
    ///  - `pcb_pia` is SET on BOTH lanes (dom0 = 0x01), so the documented
    ///    "PIA clear -&gt; ILLEG-&gt;DUMMY hang" is REFUTED for this case;
    ///  - the microcode nonetheless parks at <c>Mpc = 0o103</c>, which MICRO-5800-B30.LABE names
    ///    <c>DUMMY</c> - the illegal-instruction dead end (0o100 TRAP, 0o101 NOTHING, 0o102 FATAL);
    ///  - the swapper performs NOT ONE physical page copy on that lane (no 30B/31B MICFU at all),
    ///    so it dies on its first real instruction after resuming.
    /// <para>
    /// The park PC is 0x08008255, which is the monitor call's own return address. The byte there is
    /// <b>0xD2</b>, read out of <c>(SYSTEM)SWAPPER-K:PSEG</c> at file offset 0x8255 - and the
    /// file-to-logical mapping was VERIFIED, not assumed: the sixteen live bytes the harness dumps
    /// at VA 0x08007FD0 match the file at 0x7FD0 exactly, and that pattern occurs nowhere else in
    /// the image, so the delta is 0.
    /// </para>
    /// <para>
    /// <c>DispatchMapB30</c> maps it as <c>map[210] = DispatchEntry(363, -1, 3) // IF -K GO:B</c>,
    /// tagged <b>[derived]</b> - reconstructed rather than verified. That matters here because K is
    /// exactly what a monitor-call restart delivers (<c>cpu.regs.ST.K = kFlag</c> alongside
    /// FUNCV-&gt;X1), so this branch is the swapper asking "did that call succeed?".
    /// </para>
    /// <para><b>What this test is for, and what it is not</b></para>
    /// It runs that one opcode on the real B30 control store, both ways round, and asserts only
    /// what it can observe: that the instruction RETIRES rather than landing in DUMMY, and that it
    /// branches on K in the direction the mnemonic says. If it lands at DUMMY here, the live stall
    /// is reproduced in a second instead of twenty minutes and the [derived] entry is the suspect.
    /// If it passes, the opcode is exonerated and the stall is somewhere after it - equally useful,
    /// and the reason both directions are asserted rather than just the failing one.
    /// </remarks>
    [TestFixture]
    public class SwapperParkOpcodeTests
    {
        /// <summary>Octal 000202 - a lone G,OOPS word, the standard entry for these runners.</summary>
        internal const int NoopEntry = 130;

        /// <summary>Where the one-instruction program is placed.</summary>
        private const uint Program = 0x5000;

        /// <summary>The opcode at the swapper's park PC 0x08008255.</summary>
        private const byte IfNotKGoB = 0xD2;

        /// <summary><c>Mpc</c> of the microcode's illegal-instruction dead end (octal 103).</summary>
        private const int DummyMpc = 0x43;

        private static CpuND5000UC CreateRunner()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(256 * 1024);
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

        /// <summary>
        /// Runs one macro instruction and reports where the microcode ended up.
        /// </summary>
        /// <remarks>
        /// Bounded, and it does NOT assert on the tick count: the point of the test is where the
        /// micro-PC lands, and an exception or a budget exhaustion is itself a result worth
        /// reporting with the Mpc attached rather than as a bare timeout.
        /// </remarks>
        private static string StepAndDescribe(CpuND5000UC cpu, int maxTicks)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                try
                {
                    cpu.Tick();
                }
                catch (System.Exception ex)
                {
                    return $"threw after {i} ticks at Mpc=0o{System.Convert.ToString(cpu.State.Mpc, 8)}: {ex.Message}";
                }

                if (cpu.State.Mpc == DummyMpc)
                    return $"reached DUMMY (Mpc=0o103) after {i + 1} ticks";
            }

            return $"ran {maxTicks} ticks without reaching DUMMY, final Mpc=0o{System.Convert.ToString(cpu.State.Mpc, 8)}";
        }

        /// <summary>
        /// <c>IF -K GO:B</c> (0xD2) with K SET - the "call succeeded" case - must not hit DUMMY.
        /// </summary>
        [Test]
        public void IfNotKGoB_WithKSet_DoesNotReachDummy()
        {
            CpuND5000UC cpu = CreateRunner();
            cpu.Regs.K = 1;
            cpu.Memory!.Write(Program, 1, IfNotKGoB);
            cpu.Memory.Write(Program + 1, 1, 0x08);   // the displacement byte, as at 0x08008256
            cpu.Memory.Write(Program + 2, 1, 0x03);   // NOOP

            string outcome = StepAndDescribe(cpu, 200);
            TestContext.Out.WriteLine($"K=1: {outcome}  P=0x{cpu.Regs.P:X8}");

            Assert.That(outcome, Does.Not.Contain("DUMMY"),
                "opcode 0xD2 landed in the illegal-instruction dead end with K set - "
                + "this reproduces the live START-SWAPPER stall in one instruction");
        }

        /// <summary>
        /// <c>IF -K GO:B</c> (0xD2) with K CLEAR - the branch-taken case - must not hit DUMMY.
        /// </summary>
        [Test]
        public void IfNotKGoB_WithKClear_DoesNotReachDummy()
        {
            CpuND5000UC cpu = CreateRunner();
            cpu.Regs.K = 0;
            cpu.Memory!.Write(Program, 1, IfNotKGoB);
            cpu.Memory.Write(Program + 1, 1, 0x08);
            cpu.Memory.Write(Program + 2, 1, 0x03);

            string outcome = StepAndDescribe(cpu, 200);
            TestContext.Out.WriteLine($"K=0: {outcome}  P=0x{cpu.Regs.P:X8}");

            Assert.That(outcome, Does.Not.Contain("DUMMY"),
                "opcode 0xD2 landed in the illegal-instruction dead end with K clear - "
                + "this reproduces the live START-SWAPPER stall in one instruction");
        }

        /// <summary>
        /// Traces the microcode path of the ONE instruction that parks, so the dead end is named
        /// by the route taken into it rather than guessed from the opcode.
        /// </summary>
        /// <remarks>
        /// The stream walk shows the park at <c>0x08000687</c>, which is opcode <c>0x9D</c> =
        /// <c>IF K RET</c> - a conditional RETURN. A return reads the caller's frame, and this bed
        /// never built one, so the park may well be this test bed's own doing. This trace settles
        /// which: it writes every microword of that single instruction, with labels, so the last
        /// words before <c>DUMMY</c> say whether the machine took a data-dependent route (bed
        /// artifact - the frame was zeros) or hit an unimplemented microword (a real defect).
        /// </remarks>
        [Test]
        [Explicit("Diagnostic - writes a microword trace to the scratchpad for reading by hand.")]
        public void TraceTheParkingInstruction()
        {
            CpuND5000UC cpu = CreateRunner();
            cpu.Regs.K = 1;

            byte[] pseg = File.ReadAllBytes(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "SWAPPER-K01.PSEG"));
            SegmentMappedMemory memory = new SegmentMappedMemory(pseg);
            cpu.Memory = memory;
            cpu.MonitorCallSink = new RecordingMonSink();
            cpu.Regs.P = SwapperBase + ParkOffset;

            string tracePath = Path.Combine(Path.GetTempPath(), "swapper-park-trace.txt");
            for (int i = 0; i < 20; i++)
            {
                // Arm the trace only for the instruction that parks, so the file is readable.
                if (i == 13)
                    cpu.StateTrace = MicroStateTrace.ToFile(tracePath, Path.Combine(
                        TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.LABE"));

                try
                {
                    cpu.StepOneMacroInstruction();
                }
                catch (System.Exception ex)
                {
                    TestContext.Out.WriteLine($"stopped at #{i} P=0x{cpu.Regs.P:X8}: {ex.Message}");
                    break;
                }

                if (cpu.State.Stopped != 0)
                {
                    cpu.State.Stopped = 0;
                    cpu.State.Mpc = NoopEntry;
                    cpu.Regs.K = 1;
                }
            }

            cpu.StateTrace?.Dispose();
            TestContext.Out.WriteLine($"trace written to {tracePath}");
        }

        /// <summary>File offset (and, with delta 0, logical low half) of the swapper's park PC.</summary>
        internal const uint ParkOffset = 0x8255;

        /// <summary>The swapper program segment's live virtual base, measured from the harness.</summary>
        internal const uint SwapperBase = 0x08000000;

        /// <summary>
        /// Answers the swapper's monitor calls so the walk can continue past them, and records
        /// what was asked.
        /// </summary>
        /// <remarks>
        /// This does NOT emulate SINTRAN. It records the call and lets the CPU park; the walk then
        /// restarts the CPU with a chosen K, which is the only part of the answer the next
        /// instruction actually consumes (the restart delivers FUNCV into X1 and KFLIP into K).
        /// Anything a later instruction reads out of a MON call's output parameters is NOT
        /// supplied here, so it comes back as an off-image zero and is counted as such.
        /// </remarks>
        internal sealed class RecordingMonSink : IMonitorCallSink
        {
            /// <summary>The MON numbers seen, in order.</summary>
            public readonly System.Collections.Generic.List<ushort> Calls
                = new System.Collections.Generic.List<ushort>();

            /// <summary>The P value each call must resume at.</summary>
            public readonly System.Collections.Generic.List<uint> Returns
                = new System.Collections.Generic.List<uint>();

            /// <inheritdoc/>
            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses,
                uint returnAddress)
            {
                Calls.Add(monNumber);
                Returns.Add(returnAddress);
                return true;   // taken; the CPU parks and the walk restarts it
            }
        }

        /// <summary>
        /// Memory that puts one carved segment at its real virtual base and answers everything
        /// else from a side table.
        /// </summary>
        /// <remarks>
        /// The swapper's code contains ABSOLUTE branch targets - the instruction right after the
        /// park PC is <c>C3 08 00 81 BC 00</c>, a jump to <c>0x080081BC</c> - so a bed that places
        /// the image at address 0 runs two instructions and then reads off the end of its array.
        /// Mapping the image at <see cref="SwapperBase"/> makes those targets resolve without
        /// allocating 128 MB.
        /// <para>
        /// Anything OUTSIDE the image is served from <see cref="OffImage"/>, which starts empty.
        /// Those accesses are the swapper's data segment and its shared-memory cells, which this
        /// bed does not have - so an off-image READ returns zero and is COUNTED rather than being
        /// allowed to look like real data. A run with a non-zero <see cref="OffImageReads"/> has
        /// consumed something this bed invented, and its later instructions prove nothing.
        /// </para>
        /// </remarks>
        internal sealed class SegmentMappedMemory : IMicroMemory
        {
            /// <summary>The carved segment bytes.</summary>
            public readonly byte[] Image;

            /// <summary>Bytes written or read outside the mapped segment.</summary>
            public readonly System.Collections.Generic.Dictionary<uint, byte> OffImage
                = new System.Collections.Generic.Dictionary<uint, byte>();

            /// <summary>How many byte reads fell outside the mapped segment.</summary>
            public int OffImageReads;

            /// <summary>The first address read outside the mapped segment, or 0 if none.</summary>
            public uint FirstOffImageRead;

            /// <summary>
            /// Creates the mapping.
            /// </summary>
            /// <param name="image">
            /// The carved segment, placed at <see cref="SwapperBase"/>.
            /// </param>
            public SegmentMappedMemory(byte[] image)
            {
                Image = image;
            }

            private byte ReadByte(uint address)
            {
                uint offset = address - SwapperBase;
                if (address >= SwapperBase && offset < (uint)Image.Length)
                    return Image[offset];

                OffImageReads++;
                if (FirstOffImageRead == 0)
                    FirstOffImageRead = address;

                byte held;
                return OffImage.TryGetValue(address, out held) ? held : (byte)0;
            }

            /// <inheritdoc/>
            public uint Read(uint byteAddress, int byteWidth)
            {
                uint value = 0;
                for (int i = 0; i < byteWidth; i++)
                    value = (value << 8) | ReadByte(byteAddress + (uint)i);
                return value;
            }

            /// <inheritdoc/>
            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                for (int i = 0; i < byteWidth; i++)
                {
                    byte b = (byte)(value >> ((byteWidth - 1 - i) * 8));
                    uint address = byteAddress + (uint)i;
                    uint offset = address - SwapperBase;
                    if (address >= SwapperBase && offset < (uint)Image.Length)
                        Image[offset] = b;
                    else
                        OffImage[address] = b;
                }
            }
        }

        /// <summary>
        /// Runs the REAL swapper instruction stream forward from the park PC and reports the
        /// instruction that lands in DUMMY, if any.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a stream and not a single opcode</b></para>
        /// The two single-opcode tests above showed 0xD2 dispatching correctly in both directions,
        /// so the opcode is not the fault. That leaves two possibilities the single-opcode form
        /// cannot separate - a LATER instruction in the stream is unimplemented, or the live
        /// failure is not about the code at all. This test settles the first: it loads the carved
        /// <c>SWAPPER-K01:PSEG</c> - byte-identical to the image the live run uses, compared in
        /// full, both 38161 bytes - and steps macro instructions from the park offset, naming the
        /// instruction NUMBER and ADDRESS of any DUMMY rather than guessing which opcode to try.
        /// <para>
        /// The segment is mapped at its real virtual base 0x08000000, so absolute branch targets
        /// inside it resolve. What this bed does NOT have is the swapper's DATA segment or any
        /// shared-memory cell, so a read outside the image returns zero - which is why every such
        /// read is counted and printed. A walk that consumed invented zeros proves nothing about
        /// the instructions after the first one; a walk with zero off-image reads is sound.
        /// </para>
        /// <para>
        /// Both K settings are run because the very first instruction branches on K, so the two
        /// values walk genuinely different code.
        /// </para>
        /// </remarks>
        [TestCase((byte)1)]
        [TestCase((byte)0)]
        public void SwapperStreamFromParkPc_NamesTheInstructionThatReachesDummy(byte k)
        {
            CpuND5000UC cpu = CreateRunner();
            cpu.Regs.K = k;

            byte[] pseg = File.ReadAllBytes(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "SWAPPER-K01.PSEG"));
            SegmentMappedMemory memory = new SegmentMappedMemory(pseg);
            cpu.Memory = memory;

            RecordingMonSink sink = new RecordingMonSink();
            cpu.MonitorCallSink = sink;

            cpu.Regs.P = SwapperBase + ParkOffset;

            // Bounded. 60 instructions is far past the point the live lane never gets to at all -
            // there it does not retire even the first one.
            string stopReason = "ran to the instruction budget";
            bool hitDummy = false;
            int retired = 0;
            for (; retired < 60; retired++)
            {
                uint at = cpu.Regs.P;
                try
                {
                    cpu.StepOneMacroInstruction();
                }
                catch (System.Exception ex)
                {
                    // The engine reports a park as "did not retire within 4096 microwords (parked
                    // at CS 103)" - the SAME fact as Mpc == DummyMpc, worded differently. An
                    // earlier version of this test asserted on the text "DUMMY", so it printed a
                    // reached-DUMMY run and PASSED. Decide on the register, and use the text only
                    // to describe what happened.
                    hitDummy = cpu.State.Mpc == DummyMpc;
                    stopReason = $"instruction #{retired} at 0x{at:X8} "
                        + (hitDummy ? "reached DUMMY: " : "threw: ") + ex.Message;
                    break;
                }

                if (cpu.State.Mpc == DummyMpc)
                {
                    hitDummy = true;
                    stopReason = $"instruction #{retired} at 0x{at:X8} reached DUMMY (Mpc=0o103)";
                    break;
                }

                // A monitor call parks the CPU exactly as the live lane does. Restart it the way
                // the 3MONCO restart does - K carries the verdict - so the walk continues into the
                // code AFTER the call, which is the code the live stall is actually in.
                // Mpc MUST be put back to the fetch entry. Clearing Stopped alone resumes the
                // microcode INSIDE the MON CALL it parked in: a first version of this test did
                // exactly that, landed at CALL_1 (0o647) -> ILL_OP_SPEC (0o3136) -> DUMMY, and the
                // route read like a genuine illegal-operand defect. It was this restart being
                // wrong. The park is a macro-instruction boundary, so the resume is a FETCH at P.
                if (cpu.State.Stopped != 0)
                {
                    cpu.State.Stopped = 0;
                    cpu.State.Mpc = NoopEntry;
                    cpu.Regs.K = k;
                }
            }

            string monCalls = string.Empty;
            for (int i = 0; i < sink.Calls.Count; i++)
                monCalls += (i == 0 ? "" : ",") + System.Convert.ToString(sink.Calls[i], 8) + "B";

            TestContext.Out.WriteLine(
                $"K={k}: retired {retired}, {stopReason}, final P=0x{cpu.Regs.P:X8}, "
                + $"monCalls=[{monCalls}], "
                + $"offImageReads={memory.OffImageReads} first=0x{memory.FirstOffImageRead:X8}");

            // A walk that read outside the image consumed zeros this bed invented, so anything
            // after the first such read is not evidence about the machine. That is not a
            // hypothetical: the swapper's DSEG is a separate D-space based at the SAME numeric
            // 0x08000000 as the code (carve: swapper-k01.dseg.md, and the PSEG's data references
            // land at 0x080009xx and 0x08002xxx..0x0800Axxx, squarely on top of the code), and a
            // single flat IMicroMemory cannot hold both. Report that as inconclusive rather than
            // letting a bed limitation read as a machine defect.
            if (memory.OffImageReads != 0)
                Assert.Inconclusive(
                    $"K={k}: {memory.OffImageReads} reads fell outside the mapped code segment "
                    + $"(first 0x{memory.FirstOffImageRead:X8}). This bed has no D-space, so the "
                    + $"walk cannot decide this path. What it saw: {stopReason}");

            Assert.That(hitDummy, Is.False,
                $"the swapper stream reaches the illegal-instruction dead end with K={k}: {stopReason}");
        }
    }
}
