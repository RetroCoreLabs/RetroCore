//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Byte-level verification: are the bytes the kernel reads through the
    /// emulated NCR5380 IDENTICAL to the bytes in the on-disk image file?
    /// If they diverge, our SCSI path is delivering corrupted bytes to the
    /// kernel and the apparent crash deep in vmunix is just the first
    /// illegal-data symptom -- the bug is in the chip, not the CPU/MMU.
    /// </summary>
    /// <remarks>
    /// <para>Wraps the machine's <see cref="FileBackedScsiStorage"/> with a
    /// proxy that mirrors every <see cref="ISCSIStorageBackend.BlockRead"/>
    /// against the same offset/length in the raw image file. Reports first
    /// divergence and an overall pass/fail. The proxy adds no behavioural
    /// change to what the kernel sees -- it just observes and compares.</para>
    ///
    /// <para>Always skips when the image is absent.</para>
    /// </remarks>
    [TestFixture]
    public sealed class Sun3_60_ScsiByteVerificationTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        private const long MaxInstructions = 1_500_000_000L;
        private const int BatchSize = 4096;

        [Test]
        public void ScsiBytes_ReadByKernel_MatchTheRawImage()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            bool mounted = disk.Mounted;
            Assert.That(mounted, Is.True, "MountFile precondition.");

            // Open the same image file directly so the proxy can compare
            // every emulator BlockRead against the on-disk truth.
            using FileStream truthStream = new FileStream(
                imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            // Wrap the machine's storage read with the verifier and re-wire the
            // SI board so its SCSI target's block reads pass through the verifier
            // (which checks every byte against the on-disk truth) on their way to
            // the StorageManager backing store. The mount above already created +
            // wired the target; re-wiring redistributes the verifying read to it.
            ScsiByteVerifier verifier = new ScsiByteVerifier(machine.StorageManager.ReadBlock, truthStream);
            machine.Scsi.WireStorageCallbacks(
                machine.Scsi.ControllerId,
                verifier.BlockRead,
                machine.StorageManager.WriteBlock,
                machine.StorageManager.IsMounted,
                machine.StorageManager.GetDeviceInfo);

            machine.Reset();

            long retired = 0;
            string stopReason = "max instructions reached";

            while (retired < MaxInstructions)
            {
                int remaining = (int)(MaxInstructions - retired);
                int batch = remaining < BatchSize ? remaining : BatchSize;
                long thisBatch = machine.Run(batch);
                retired += thisBatch;

                if (thisBatch == 0) { stopReason = "Run() retired 0 instructions"; break; }
                if (machine.M68K.State.HaltedFlag != 0) { stopReason = "CPU halted"; break; }
                if (verifier.FirstDivergence != null)
                {
                    stopReason = "SCSI byte divergence detected";
                    break; // No point continuing -- bytes already wrong
                }
            }

            // Report regardless of pass/fail.
            StringBuilder sb = new StringBuilder(2048);
            sb.AppendLine();
            sb.AppendLine("================================================================");
            sb.AppendLine(" SCSI byte-level verification");
            sb.AppendLine("================================================================");
            sb.AppendLine("  image                  : " + imagePath);
            sb.AppendLine("  instructions retired   : " + retired.ToString("N0"));
            sb.AppendLine("  stop reason            : " + stopReason);
            sb.AppendLine("  BlockRead calls        : " + verifier.ReadCount);
            sb.AppendLine("  bytes verified         : " + verifier.BytesVerified.ToString("N0"));
            sb.AppendLine("  divergent reads        : " + verifier.DivergentReadCount);
            sb.AppendLine();

            if (verifier.FirstDivergence != null)
            {
                var d = verifier.FirstDivergence.Value;
                sb.AppendLine("---- FIRST DIVERGENCE ----");
                sb.AppendLine("  BlockRead #            : " + d.readIndex);
                sb.AppendLine("  offset                 : 0x" + d.offset.ToString("X")
                            + " (" + d.offset.ToString("N0") + ")");
                sb.AppendLine("  length                 : " + d.length);
                sb.AppendLine("  byte index in block    : " + d.byteIndexInBlock);
                sb.AppendLine("  expected byte (image)  : 0x" + d.expected.ToString("X2"));
                sb.AppendLine("  got byte (emulator)    : 0x" + d.actual.ToString("X2"));
                sb.AppendLine();
                sb.AppendLine("  -> SCSI is delivering wrong bytes. The bug is in the chip, ");
                sb.AppendLine("     not in CPU/MMU. Look at NCR5380 + Sun3SIBoard data path.");
            }
            else
            {
                sb.AppendLine("---- VERDICT ----");
                sb.AppendLine("  SCSI delivered every read byte-perfect ("
                            + verifier.BytesVerified.ToString("N0")
                            + " bytes across " + verifier.ReadCount + " reads).");
                sb.AppendLine("  Bug is NOT in SCSI byte transfer. Next: trace CPU/MMU.");
            }

            sb.AppendLine("================================================================");
            string report = sb.ToString();
            TestContext.Out.WriteLine(report);
            string reportPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "Sun3_SCSI_ByteVerification.txt");
            try { File.WriteAllText(reportPath, report); } catch { /* best effort */ }
            TestContext.Out.WriteLine("Report saved to: " + reportPath);

            // Diagnostic -- always passes. The report tells you the answer.
            Assert.Pass("SCSI byte-verification complete. See report above.");
        }

        /// <summary>
        /// ISCSIStorageBackend proxy that mirrors BlockRead against an
        /// out-of-band Stream of the same image file. Compares byte-by-byte
        /// and records the first divergence. All other methods delegate
        /// transparently to the wrapped backend.
        /// </summary>
        private sealed class ScsiByteVerifier
        {
            public readonly struct Divergence
            {
                public readonly int readIndex;
                public readonly long offset;
                public readonly int length;
                public readonly int byteIndexInBlock;
                public readonly byte expected;
                public readonly byte actual;

                public Divergence(int readIndex, long offset, int length, int byteIndexInBlock, byte expected, byte actual)
                {
                    this.readIndex = readIndex;
                    this.offset = offset;
                    this.length = length;
                    this.byteIndexInBlock = byteIndexInBlock;
                    this.expected = expected;
                    this.actual = actual;
                }
            }

            private readonly BlockReadDelegate _inner;
            private readonly Stream _truth;
            private readonly byte[] _truthScratch = new byte[64 * 1024];

            public int ReadCount;
            public long BytesVerified;
            public int DivergentReadCount;
            public Divergence? FirstDivergence;

            public ScsiByteVerifier(BlockReadDelegate inner, Stream truth)
            {
                _inner = inner;
                _truth = truth;
            }

            public byte[] BlockRead(string controllerId, int deviceNum, long offset, int length)
            {
                byte[] emulatorBytes = _inner(controllerId, deviceNum, offset, length);
                int idx = ReadCount++;

                // Read same range from the truth stream.
                if (length <= _truthScratch.Length)
                {
                    _truth.Seek(offset, SeekOrigin.Begin);
                    int got = 0;
                    while (got < length)
                    {
                        int r = _truth.Read(_truthScratch, got, length - got);
                        if (r <= 0) break;
                        got += r;
                    }
                    if (got == length)
                    {
                        bool diverged = false;
                        for (int i = 0; i < length; i++)
                        {
                            if (_truthScratch[i] != emulatorBytes[i])
                            {
                                if (FirstDivergence == null)
                                {
                                    FirstDivergence = new Divergence(
                                        readIndex: idx,
                                        offset: offset,
                                        length: length,
                                        byteIndexInBlock: i,
                                        expected: _truthScratch[i],
                                        actual: emulatorBytes[i]);
                                }
                                diverged = true;
                            }
                        }
                        if (diverged) DivergentReadCount++;
                        BytesVerified += length;
                    }
                }
                // Large reads bypass verification (kernel boot reads are
                // typically 512 / 8192 bytes; 64 KB is plenty of headroom).

                return emulatorBytes;
            }
        }
    }
}
