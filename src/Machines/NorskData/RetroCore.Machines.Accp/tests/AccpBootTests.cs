//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Machines.Accp;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Phase 2 boot tests: CPU + ROM + SRAM only, no DUART.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The oracle is the firmware's OWN power-on RAM walk-test. The reset routine at
    /// 0x0BD6 write/read-back tests both 16 KB halves of the SRAM, zero-fills the whole
    /// 32 KB, then stores two error counts and a completion flag. Asserting those three
    /// words validates the MC68K core, the ROM mapping, the reset-vector fetch and the
    /// SRAM mapping in one shot, with no peripheral in the way.
    /// </para>
    /// <para>
    /// Evidence for every address:
    /// <c>E:\Dev\Ronny\NDInsight\SINTRAN\ND5000\ACCP-COMPLETE-REFERENCE.md</c> part 1
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpBootTests
    {
        /// <summary>
        /// The machine holds no firmware bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the EPROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(AccpMachine));
        }

        // The walk-test writes and reads back every longword in 32 KB twice, then
        // zero-fills. That is well under a million instructions; 8M is generous
        // headroom while still bounding a runaway.
        private const int BootBudget = 8_000_000;

        // The EPROM is a file in the machine's ROMs folder; the package holds no bytes
        // of it. The fixture's RequireRoms FAILS every test with a plain message when
        // the file is not installed. It never skips: an Assert.Ignore guard would
        // silently skip this whole fixture if the image went missing, which is worse
        // than no test at all - a green run would mean nothing.
        private static AccpMachine NewMachine() => new AccpMachine();

        /// <summary>
        /// Address of the instruction immediately after the RAM-test result stores —
        /// the firmware's own init entry point. Stopping here is the ONLY reliable
        /// moment to read the walk-test verdict.
        /// </summary>
        private const uint RamTestStoresComplete = AccpMachine.RestartWithoutRamTest;

        // Measured: the walk test publishes its result at ~139,276 single steps.
        // 2M is generous headroom while still bounding a runaway.
        private const int RamTestStepBudget = 2_000_000;

        /// <summary>
        /// Single-steps until the CPU reaches <see cref="RamTestStoresComplete"/>,
        /// i.e. the instant after the firmware stored its RAM-test verdict.
        /// </summary>
        /// <remarks>
        /// <b>Why single-step to an exact PC instead of polling the flag?</b> Because
        /// the completion flag at 0x00113132 is <b>transient</b>. The firmware sets it
        /// to 1 at 0x0C66 and something later in init clears it again — measured: set
        /// at step 139,274, back to 0 well before the boot settles. Polling it in
        /// coarse batches therefore reports "never completed" even on a perfectly
        /// healthy boot. The verdict must be read at the moment it is published.
        /// </remarks>
        /// <returns>Steps retired, or -1 if the landmark was never reached.</returns>
        private static long RunToRamTestVerdict(AccpMachine machine)
        {
            for (long step = 0; step < RamTestStepBudget; step++)
            {
                if (machine.MC68K.State.PC == RamTestStoresComplete) return step;
                if (machine.Run(1) == 0) return -1;
            }
            return -1;
        }

        /// <summary>Runs a fixed instruction budget, for tests that want a settled machine.</summary>
        private static long RunBootBudget(AccpMachine machine)
        {
            long total = 0;
            while (total < BootBudget)
            {
                long ran = machine.Run(64 * 1024);
                if (ran == 0) break;
                total += ran;
            }
            return total;
        }

        /// <summary>
        /// Precondition for everything else: the ROM really is mapped at 0x000000 and
        /// the 68000 reset vectors read back the documented values.
        /// </summary>
        /// <remarks>
        /// This runs first on purpose. A mis-pathed or wrong-sized ROM otherwise shows
        /// up as a baffling fault rather than an obvious mapping failure.
        /// </remarks>
        [Test]
        public void ResetVectors_MatchFirmwareImage()
        {
            AccpMachine machine = NewMachine();

            Assert.That(machine.ReadLongBE(0x00000000), Is.EqualTo(AccpMachine.ExpectedResetSsp),
                "SSP reset vector at 0x000000 must read 0x00113FFC — if not, the ROM is not mapped at 0x000000.");
            Assert.That(machine.ReadLongBE(0x00000004), Is.EqualTo(AccpMachine.ExpectedResetPc),
                "PC reset vector at 0x000004 must read 0x00000BD6 — the firmware entry point.");
        }

        /// <summary>
        /// The CPU must actually take the reset vectors, not merely have them readable.
        /// </summary>
        [Test]
        public void AfterReset_CpuStartsAtFirmwareEntryPoint()
        {
            AccpMachine machine = NewMachine();

            Assert.That(machine.MC68K.State.PC, Is.EqualTo(AccpMachine.ExpectedResetPc),
                "the 68000 must fetch PC from 0x000004 at reset and land on the firmware entry point");
        }

        /// <summary>
        /// TEST 1 — the RAM walk-test is the oracle.
        /// </summary>
        /// <remarks>
        /// Widths are NOT uniform and that matters: the two error counts are written
        /// with <c>move.l</c> (32-bit) at firmware 0x0C5A / 0x0C60, the completion flag
        /// with <c>move.w</c> (16-bit) at 0x0C66. Asserting the flag as a longword
        /// would read the following word too and pass or fail for the wrong reason.
        /// </remarks>
        [Test]
        public void RamWalkTest_ReportsNoErrors()
        {
            AccpMachine machine = NewMachine();
            long steps = RunToRamTestVerdict(machine);

            Assert.That(steps, Is.GreaterThanOrEqualTo(0),
                "the CPU never reached 0x00000C72 — the firmware did not finish its RAM walk-test");

            Assert.That(machine.ReadWordBE(AccpMachine.RamTestCompleteFlag), Is.EqualTo(1),
                $"RAM-test completion flag (16-bit at 0x00113132) must be 1 at the verdict point (reached after {steps:N0} steps)");

            Assert.That(machine.ReadLongBE(AccpMachine.RamErrorCountFirstHalf), Is.EqualTo(0u),
                "first-half RAM error count (D2, 32-bit at 0x0011312A) must be zero");

            Assert.That(machine.ReadLongBE(AccpMachine.RamErrorCountSecondHalf), Is.EqualTo(0u),
                "second-half RAM error count (D3, 32-bit at 0x0011312E) must be zero");
        }

        /// <summary>
        /// TEST 2 — no unexpected 68000 exception fired during the boot.
        /// </summary>
        /// <remarks>
        /// If this fails, read the whole block: the fault code says which exception
        /// (0x20 unused TRAP, 0x2A TRAP #10, 0x4D reserved vector) and the SR/SP/PC/A6
        /// words say where. Note the TRAP #10 handler rewinds the stacked PC by 2 so it
        /// points at the trapping instruction — do not re-adjust it.
        /// </remarks>
        [Test]
        public void Boot_RaisesNoUnexpectedException()
        {
            AccpMachine machine = NewMachine();
            RunBootBudget(machine);

            ushort code = machine.ReadWordBE(AccpMachine.FaultCode);
            if (code != 0)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("68000 exception during boot. code=0x").Append(code.ToString("X4"));
                sb.Append(" SR=0x").Append(machine.ReadWordBE(AccpMachine.FaultSr).ToString("X4"));
                sb.Append(" SP=0x").Append(machine.ReadLongBE(AccpMachine.FaultSp).ToString("X8"));
                sb.Append(" PC=0x").Append(machine.ReadLongBE(AccpMachine.FaultPc).ToString("X8"));
                sb.Append(" A6=0x").Append(machine.ReadLongBE(AccpMachine.FaultA6).ToString("X8"));
                Assert.Fail(sb.ToString());
            }
        }

        /// <summary>
        /// The card must not silently restart itself during the RAM test.
        /// </summary>
        /// <remarks>
        /// Three firmware paths jump to 0x00000C72 — the init entry *after* the walk
        /// test: the IRQ3 remote master clear, the IRQ7/NMI path, and the 0x660000
        /// bit-5 branch. A stub returning 0xFF instead of 0 trips these, and the
        /// symptom is a machine that looks hung rather than one that reports an error.
        /// Reaching 0x0C72 with the completion flag still clear is the signature.
        /// </remarks>
        [Test]
        public void Boot_DoesNotRestartBeforeRamTestCompletes()
        {
            AccpMachine machine = NewMachine();

            // Step to the first arrival at 0x0C72 — that one is the legitimate
            // fall-through out of the RAM test. Anything that gets there without
            // having set the flag first came via one of the three restart paths.
            long steps = RunToRamTestVerdict(machine);

            Assert.That(steps, Is.GreaterThanOrEqualTo(0), "never reached the init entry at 0x00000C72");
            Assert.That(machine.ReadWordBE(AccpMachine.RamTestCompleteFlag), Is.EqualTo(1),
                "the firmware arrived at 0x00000C72 without the RAM-test flag set, which means it got there via one of " +
                "the three restart paths (IRQ3 master clear / IRQ7 NMI / 0x660000 bit 5) rather than by finishing the " +
                "walk test — check that every logging stub returns 0 and not 0xFF");
        }

        /// <summary>
        /// TEST 3 — stub access census.
        /// </summary>
        /// <remarks>
        /// This is how an unmodelled peripheral surfaces. It deliberately does NOT
        /// pin exact counts: the point is to notice the SHAPE of what the firmware
        /// reaches for. The RAM walk-test itself touches no peripheral at all, so any
        /// access recorded here happened after it, during DUART/octobus init.
        /// </remarks>
        [Test]
        public void StubCensus_ReportsWhatTheFirmwareTouches()
        {
            AccpMachine machine = NewMachine();
            RunBootBudget(machine);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("ACCP stub access census after boot to RAM-test completion:");
            long grandTotal = 0;
            for (int i = 0; i < machine.Stubs.Length; i++)
            {
                AccpLoggingStub stub = machine.Stubs[i];
                grandTotal += stub.AccessCount;
                sb.Append("  ").Append(stub.Name.PadRight(12))
                  .Append(" accesses=").Append(stub.AccessCount.ToString("N0"));
                if (stub.Wrapped) sb.Append("  (ring wrapped — oldest entries lost)");
                sb.AppendLine();
            }
            TestContext.Out.Write(sb.ToString());

            // No assertion on the total: at this stage we are characterising, not
            // gating. The gate is that the RAM test passed and nothing faulted, which
            // the other tests cover. Locking a count here would freeze an accidental
            // number before the DUART exists.
            Assert.That(grandTotal, Is.GreaterThanOrEqualTo(0));
        }

        /// <summary>
        /// Diagnostic: dumps where the CPU ended up and what the firmware's own
        /// bookkeeping words hold. Not a gate — it exists so a failure in the tests
        /// above can be read without attaching a debugger.
        /// </summary>
        [Test]
        public void Diag_BootState()
        {
            AccpMachine machine = NewMachine();
            long executed = RunBootBudget(machine);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("--- ACCP boot state ---");
            sb.Append("instructions retired : ").AppendLine(executed.ToString("N0"));
            sb.Append("PC                   : 0x").AppendLine(machine.MC68K.State.PC.ToString("X8"));
            sb.Append("A6                   : 0x").AppendLine(machine.MC68K.State.A6.ToString("X8"));
            sb.Append("SSP                  : 0x").AppendLine(machine.MC68K.State.SSP.ToString("X8"));
            sb.AppendLine();
            sb.Append("0x11312A err1 (long) : 0x").AppendLine(machine.ReadLongBE(AccpMachine.RamErrorCountFirstHalf).ToString("X8"));
            sb.Append("0x11312E err2 (long) : 0x").AppendLine(machine.ReadLongBE(AccpMachine.RamErrorCountSecondHalf).ToString("X8"));
            sb.Append("0x113132 flag (word) : 0x").AppendLine(machine.ReadWordBE(AccpMachine.RamTestCompleteFlag).ToString("X4"));
            sb.Append("0x113112 fault(word) : 0x").AppendLine(machine.ReadWordBE(AccpMachine.FaultCode).ToString("X4"));
            sb.Append("0x1131F8 identity    : 0x").AppendLine(machine.ReadWordBE(AccpMachine.IdentityWordAddress).ToString("X4"));
            sb.Append("0x1144EE latch33.0   : 0x").AppendLine(machine.Bus.ReadMemory(AccpMachine.Latch330000Shadow).ToString("X2"));
            sb.Append("0x1144EF latch33.1   : 0x").AppendLine(machine.Bus.ReadMemory(AccpMachine.Latch330001Shadow).ToString("X2"));
            sb.AppendLine();

            // Prove the SRAM itself is writable through the bus, independently of
            // anything the firmware did. If this fails the map is wrong, not the ROM.
            machine.Bus.WriteMemory(0x00110000, 0x5A);
            machine.Bus.WriteMemory(0x00117FFF, 0xA5);
            sb.Append("SRAM 0x110000 r/w    : 0x").AppendLine(machine.Bus.ReadMemory(0x00110000).ToString("X2"));
            sb.Append("SRAM 0x117FFF r/w    : 0x").AppendLine(machine.Bus.ReadMemory(0x00117FFF).ToString("X2"));

            // ROM must read back the image, and must ignore writes.
            sb.Append("ROM  0x000000 (long) : 0x").AppendLine(machine.ReadLongBE(0x00000000).ToString("X8"));
            machine.Bus.WriteMemory(0x00000000, 0xFF);
            sb.Append("ROM  0x000000 after w: 0x").AppendLine(machine.Bus.ReadMemory(0x00000000).ToString("X2"));

            TestContext.Out.Write(sb.ToString());
            Assert.Pass();
        }

        /// <summary>
        /// Diagnostic: single-steps the early boot and records whether the CPU ever
        /// reaches the RAM-test landmarks, and what the completion flag holds
        /// immediately afterwards.
        /// </summary>
        [Test]
        public void Diag_EarlyBootLandmarks()
        {
            AccpMachine machine = NewMachine();

            const uint StoreErr1 = 0x00000C5A;   // move.l D2,(0x11312A)
            const uint StoreFlag = 0x00000C66;   // move.w #1,(0x113132)
            const uint InitEntry = 0x00000C72;   // restart-without-RAM-test entry

            long hitStoreErr1 = -1, hitStoreFlag = -1, firstInitEntry = -1, initEntryCount = 0;
            ushort flagRightAfterStore = 0xFFFF;

            for (long step = 0; step < 3_000_000; step++)
            {
                uint pc = machine.MC68K.State.PC;
                if (pc == StoreErr1 && hitStoreErr1 < 0) hitStoreErr1 = step;
                if (pc == StoreFlag && hitStoreFlag < 0) hitStoreFlag = step;
                if (pc == InitEntry)
                {
                    initEntryCount++;
                    if (firstInitEntry < 0) firstInitEntry = step;
                }

                if (machine.Run(1) == 0) break;

                if (hitStoreFlag >= 0 && flagRightAfterStore == 0xFFFF && step == hitStoreFlag + 1)
                {
                    flagRightAfterStore = machine.ReadWordBE(AccpMachine.RamTestCompleteFlag);
                }
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("--- ACCP early-boot landmarks (3M single steps) ---");
            sb.Append("reached 0x0C5A (store err1) at step : ").AppendLine(hitStoreErr1 < 0 ? "NEVER" : hitStoreErr1.ToString("N0"));
            sb.Append("reached 0x0C66 (store flag) at step : ").AppendLine(hitStoreFlag < 0 ? "NEVER" : hitStoreFlag.ToString("N0"));
            sb.Append("flag value right after that store  : 0x").AppendLine(flagRightAfterStore.ToString("X4"));
            sb.Append("first 0x0C72 (init entry) at step  : ").AppendLine(firstInitEntry < 0 ? "NEVER" : firstInitEntry.ToString("N0"));
            sb.Append("0x0C72 entered N times             : ").AppendLine(initEntryCount.ToString("N0"));
            sb.Append("flag NOW                           : 0x").AppendLine(machine.ReadWordBE(AccpMachine.RamTestCompleteFlag).ToString("X4"));
            sb.Append("PC NOW                             : 0x").AppendLine(machine.MC68K.State.PC.ToString("X8"));
            TestContext.Out.Write(sb.ToString());
            Assert.Pass();
        }

        /// <summary>
        /// The firmware installed in the machine's ROMs folder must be the exact
        /// image the reverse engineering was done against.
        /// </summary>
        /// <remarks>
        /// Every carved address in this package — reset vectors, selftest entry
        /// points, the MFCRECEIVE gates, the buffer offsets — is an offset into
        /// THIS image. A different dump would leave the tests passing while the
        /// documented addresses silently pointed at the wrong instructions, so the
        /// hash is pinned rather than merely recorded in a comment.
        /// </remarks>
        [Test]
        public void InstalledRom_IsTheImageOfRecord()
        {
            // The image is the octo.bin in the machine's ROMs folder, read through the ROM lookup.
            Assert.That(AccpTestRoms.Octo.Length, Is.EqualTo(AccpMachine.RomSize),
                "the EPROM image must be exactly 128 KB");

            byte[] digest = System.Security.Cryptography.SHA256.HashData(AccpTestRoms.Octo);
            string hex = Convert.ToHexString(digest);

            Assert.That(hex, Is.EqualTo(
                "0EA81716AD81984B64675E9A8CCEB6C1909AB299BE0048857C58F85C3479C5F1").IgnoreCase,
                "the installed image is not the octo.bin the firmware carving was done against");
        }

        /// <summary>
        /// With no RomPath set the machine boots the octo.bin the ROM lookup finds in
        /// the machine's ROMs folder.
        /// </summary>
        [Test]
        public void DefaultConfig_BootsTheRomFromTheRomsFolder()
        {
            AccpMachine machine = new AccpMachine();

            Assert.That(machine.HasMissingRequiredRoms, Is.False, "the EPROM slot is found");

            // Reset vectors come straight out of the image, so matching them proves
            // the ROM region really was populated from the looked-up file.
            Assert.That(machine.ReadLongBE(0x00000000), Is.EqualTo(AccpMachine.ExpectedResetSsp),
                "longword 0 of the image is the initial SSP");
            Assert.That(machine.ReadLongBE(0x00000004), Is.EqualTo(AccpMachine.ExpectedResetPc),
                "longword 1 of the image is the initial PC");
            Assert.That(machine.MC68K.State.PC, Is.EqualTo(AccpMachine.ExpectedResetPc),
                "and the CPU actually fetched that vector at reset");
        }

        /// <summary>
        /// A missing ROM must fail loudly and specifically, not as a mystery fault.
        /// </summary>
        [Test]
        public void MissingRom_ThrowsFileNotFound()
        {
            AccpMachineConfig config = new AccpMachineConfig
            {
                RomPath = Path.Combine(Path.GetTempPath(), "accp-definitely-not-here.bin")
            };

            Assert.Throws<FileNotFoundException>(() => new AccpMachine(config));
        }

        /// <summary>
        /// A wrong-sized image must be rejected rather than silently padded, because
        /// the padding would land on the reset vectors.
        /// </summary>
        [Test]
        public void WrongSizedRom_ThrowsInvalidData()
        {
            string path = Path.Combine(Path.GetTempPath(), "accp-truncated-rom.bin");
            File.WriteAllBytes(path, new byte[1024]);
            try
            {
                AccpMachineConfig config = new AccpMachineConfig { RomPath = path };
                Assert.Throws<InvalidDataException>(() => new AccpMachine(config));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
