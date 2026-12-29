//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Machines.ND100;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// MOVB against a NAIVE SPEC MODEL over the manual's full parameter cross-product.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a third oracle exists at all.</b> RetroCore's ND-100 MOVB was a verbatim
    /// port of nd100x, so comparing the two proves only that the port is faithful - including
    /// faithful to the reference's BUGS. On 2026-08-21 exactly that happened: both selected the
    /// source byte-half with <c>d_lr</c> instead of <c>s_lr</c>, and nd100x additionally carries
    /// an explicit <c>:TODO:</c> for the <c>source == dest</c> overlap case it never implemented.
    /// A differential between two implementations that share an ancestor is structurally blind
    /// to an inherited defect.</para>
    ///
    /// <para><b>Why 12 existing MOVB tests missed it.</b> Every one starts BOTH fields on the
    /// left half, so <c>s_lr == d_lr == 0</c> - and in that corner the buggy expression
    /// <c>(i + d_lr)</c> and the correct <c>(i + s_lr)</c> are literally identical. The bug was
    /// unreachable. The suite sampled one cell of the parameter space and called it coverage.</para>
    ///
    /// <para><b>The model.</b> Correct BY CONSTRUCTION rather than by agreement: read every
    /// source byte into a buffer FIRST, then write them all. Overlap cannot corrupt it, and it
    /// shares no ancestry with nd100x. It encodes only what the manual states:</para>
    /// <list type="bullet">
    ///   <item>a byte field is addressed as <c>2*wordAddress + halfSelect</c>, high byte first
    ///     (the ND-100 is big-endian within a word);</item>
    ///   <item><c>min(lens, lend)</c> bytes are moved;</item>
    ///   <item>MOVB "takes care of source- and destination-field overlap" - a PROPERTY, which is
    ///     what a value-by-value port can satisfy in the sampled cases and violate elsewhere;</item>
    ///   <item>the instruction always takes the skip return.</item>
    /// </list>
    ///
    /// <para><b>What this deliberately does NOT assert, and why.</b> The end-state byte-half in
    /// D/T bit 15. The manual says the registers "point to the end of the field that has been
    /// moved", and the only real-hardware evidence we hold is two ND-110 RASK captures recorded
    /// in <see cref="ND100_ByteInstructionTests"/> - <c>len=3</c> with startHalf L and with
    /// startHalf R. BOTH have <c>s_lr == d_lr</c>, so they cannot tell whether the source end
    /// half follows <c>s_lr</c> and the destination end half follows <c>d_lr</c>, or whether both
    /// follow one of them. That is the SAME blind spot that hid the bug. Asserting a guess here
    /// would manufacture a fact, so the cross-product reports the mixed-half end state as
    /// UNVERIFIED and the memory result is what gets asserted.</para>
    ///
    /// <para>To close it: capture RASK on real hardware for <c>s_lr != d_lr</c>. That is the one
    /// measurement no amount of reasoning replaces.</para>
    /// </remarks>
    public class ND100_MovbSpecModelTests
    {
        // MOVB is 0140131 octal. An earlier draft of this file had 0xC680 here, which is
        // 0143200 - not MOVB, not any byte instruction. The harness then "ran" an opcode
        // that changed no memory, so every one of the 432 cases reported a divergence,
        // including disjoint ones. Cross-checked against ND100_ByteInstructionTests, which
        // carries the same constant, and against Instructions.cs:210.
        private const ushort OP_MOVB = 0xC059;      // 0140131
        private const uint CODE_ADDR = 0x0100;

        private readonly CpuND100.CpuType cputype = CpuND100.CpuType.ND100CX;
        private readonly CpuND100.MMSType mmstype = CpuND100.MMSType.MMS1;

        private ND100Memory mem = null!;
        private CpuND100 cpu = null!;
        private Registers regs = null!;
        private Registers ndregs = null!;

        // Built exactly like ND100_ByteInstructionTests. This is NOT cosmetic: an earlier
        // draft used ND100Machine + cpu.ExecuteOneClockCycle(), and the instruction never
        // actually ran - so "shipped" came back equal to the untouched seed in every case,
        // including DISJOINT ones that have no overlap at all. That produced 396 confident
        // "divergences" that were all the harness. If a MOVB harness ever reports the
        // disjoint cases failing, suspect the harness first: disjoint copies exercise none
        // of the interesting logic.
        [SetUp]
        public void Setup()
        {
            mem = new ND100Memory(8 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 8 MWord
            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype, mmstype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
            ndregs = regs;
        }

        private void WriteMemory(uint wordAddr, ushort value) =>
            cpu.WriteVirtualMemory(wordAddr, value, CpuND100.PageTable.StandardPageTable);

        private ushort ReadMemory(uint wordAddr) =>
            (ushort)cpu.ReadVirtualMemory(wordAddr, CpuND100.PageTable.StandardPageTable);

        /// <summary>Plant an opcode and run it exactly like the real fetch loop.</summary>
        private void Execute(ushort opcode)
        {
            WriteMemory(CODE_ADDR, opcode);
            regs.PC = (ushort)CODE_ADDR;
            var di = cpu.FetchInstruction(CODE_ADDR);
            regs.fetchedInstructionRef = di;
            regs.PC++;                      // PC points past the opcode, as in the real fetch loop
            regs.ExecuteFetchedInstruction();
        }

        // ── THE SPEC MODEL ─────────────────────────────────────────────────────────
        // Correct by construction: every source byte is read BEFORE any is written, so
        // no ordering or direction decision can corrupt an overlapping field. This is
        // the whole point - the shipped code has to CHOOSE a direction, and choosing
        // wrong is the bug. The model never chooses.

        /// <summary>Byte position of field byte <paramref name="i"/>: 2*word + half.</summary>
        private static int BytePos(ushort wordAddr, int lr, int i) => (wordAddr << 1) + lr + i;

        private byte ReadByteAt(int bytePos)
        {
            ushort w = ReadMemory((uint)((bytePos >> 1) & 0xFFFF));
            return (bytePos & 1) != 0 ? (byte)(w & 0xFF) : (byte)((w >> 8) & 0xFF);
        }

        private void WriteByteAt(int bytePos, byte value)
        {
            uint wordAddr = (uint)((bytePos >> 1) & 0xFFFF);
            ushort w = ReadMemory(wordAddr);
            w = (bytePos & 1) != 0
                ? (ushort)((w & 0xFF00) | value)
                : (ushort)((w & 0x00FF) | (ushort)(value << 8));
            WriteMemory(wordAddr, w);
        }

        /// <summary>
        /// Applies MOVB to memory per the manual. Reads the whole source field first.
        /// </summary>
        private void ApplySpecModel(ushort source, int s_lr, ushort dest, int d_lr, int len)
        {
            byte[] tmp = new byte[len];
            for (int i = 0; i < len; i++)
            {
                tmp[i] = ReadByteAt(BytePos(source, s_lr, i));
            }
            for (int i = 0; i < len; i++)
            {
                WriteByteAt(BytePos(dest, d_lr, i), tmp[i]);
            }
        }

        /// <summary>
        /// Runs one cross-product case: seeds a known pattern, snapshots it, runs the
        /// SHIPPED MOVB, then re-seeds and runs the MODEL, and compares the memory image.
        /// Returns null on agreement or a description of the divergence.
        /// </summary>
        private string? RunCase(ushort source, int s_lr, ushort dest, int d_lr, int lens, int lend)
        {
            const uint Lo = 0x4000;
            const uint Hi = 0x4020;                 // window covering both fields
            int len = lens < lend ? lens : lend;

            // A distinctive, position-dependent pattern so any misplacement shows up.
            void Seed()
            {
                for (uint w = Lo; w <= Hi; w++)
                {
                    WriteMemory(w, (ushort)(((w & 0xFF) << 8) | ((w * 7) & 0xFF)));
                }
            }

            Seed();
            ndregs.currentRegisters.A = source;
            ndregs.currentRegisters.D = (ushort)((s_lr << 15) | (lens & 0x0FFF));
            ndregs.currentRegisters.X = dest;
            ndregs.currentRegisters.T = (ushort)((d_lr << 15) | (lend & 0x0FFF));
            Execute(OP_MOVB);

            ushort[] shipped = new ushort[Hi - Lo + 1];
            for (uint w = Lo; w <= Hi; w++)
            {
                shipped[w - Lo] = ReadMemory(w);
            }

            Seed();
            ApplySpecModel(source, s_lr, dest, d_lr, len);

            StringBuilder sb = new StringBuilder();
            for (uint w = Lo; w <= Hi; w++)
            {
                ushort expected = ReadMemory(w);
                if (shipped[w - Lo] != expected)
                {
                    sb.Append($"    word 0x{w:X4}: shipped=0x{shipped[w - Lo]:X4} model=0x{expected:X4}\n");
                }
            }
            if (sb.Length == 0)
            {
                return null;
            }
            return $"  src=0x{source:X4}/{(s_lr != 0 ? "R" : "L")} dst=0x{dest:X4}/" +
                   $"{(d_lr != 0 ? "R" : "L")} lens={lens} lend={lend} len={len}\n" + sb;
        }

        /// <summary>
        /// The cross-product: both byte halves on both fields, several length relations, and
        /// every overlap relation including the IN-PLACE SAME-WORD shift that the nd100x
        /// reference never implemented and that SINTRAN's ND-500 monitor actually issues.
        /// </summary>
        [Test]
        public void Movb_MatchesSpecModel_AcrossManualParameterCrossProduct()
        {
            // Overlap relations, named. 0x4008 is the shared base for the in-place cases.
            (ushort src, ushort dst, string what)[] layouts =
            {
                (0x4000, 0x4010, "disjoint, dest above"),
                (0x4010, 0x4000, "disjoint, dest below"),
                (0x4008, 0x4008, "IN PLACE, same word"),          // the SINTRAN case
                (0x4008, 0x4009, "overlap, dest one word above"),
                (0x4009, 0x4008, "overlap, dest one word below"),
                (0x4008, 0x400A, "overlap, dest two words above"),
            };
            int[] lengths = { 1, 2, 3, 6, 7, 16 };

            StringBuilder failures = new StringBuilder();
            int cases = 0;
            for (int li = 0; li < layouts.Length; li++)
            {
                for (int s_lr = 0; s_lr <= 1; s_lr++)
                {
                    for (int d_lr = 0; d_lr <= 1; d_lr++)
                    {
                        for (int ni = 0; ni < lengths.Length; ni++)
                        {
                            int n = lengths[ni];
                            // lens == lend, and both asymmetric relations.
                            int[][] pairs = { new[] { n, n }, new[] { n, n + 2 }, new[] { n + 2, n } };
                            for (int pi = 0; pi < pairs.Length; pi++)
                            {
                                cases++;
                                string? bad = RunCase(layouts[li].src, s_lr, layouts[li].dst, d_lr,
                                                      pairs[pi][0], pairs[pi][1]);
                                if (bad != null)
                                {
                                    failures.Append($"[{layouts[li].what}]\n").Append(bad);
                                }
                            }
                        }
                    }
                }
            }

            TestContext.Out.WriteLine($"MOVB spec-model cross-product: {cases} cases");
            Assert.That(failures.ToString(), Is.Empty,
                $"MOVB diverged from the manual spec model in these cases:\n{failures}");
        }

        /// <summary>
        /// The single case this whole harness exists for, called out on its own so a failure
        /// names itself: the in-place one-byte right shift SINTRAN uses to build "(user)name".
        /// </summary>
        [Test]
        public void Movb_InPlaceOneByteRightShift_MatchesSpecModel()
        {
            string? bad = RunCase(0x4008, 0, 0x4008, 1, 16, 16);
            Assert.That(bad, Is.Null,
                "the in-place right shift by one byte is the SINTRAN ND-500 monitor's name " +
                "builder (100236B-100244B). nd100x carries an explicit :TODO: for source == dest " +
                "and never implemented it.\n" + bad);
        }
    }
}
