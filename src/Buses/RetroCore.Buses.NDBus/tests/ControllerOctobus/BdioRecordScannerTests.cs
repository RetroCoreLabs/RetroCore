//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Tests for <see cref="BdioRecordScanner"/> - the S4-2 tool that finds a BDIO
    /// record in MPM by its byte-verified signature.
    /// </summary>
    [TestFixture]
    public class BdioRecordScannerTests
    {
        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 0x10000;

        private RAM _ram = null!;
        private MpmWindow _mpm = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _ram = new RAM(MpmStart, MpmSize, "scanner-mpm");
            _mpm = new MpmWindow();
            _mpm.Attach(_ram, MpmStart, MpmSize);
        }

        private void PutWord(uint recordBase, int wordIndex, ushort value)
            => _mpm.TryWriteWord(recordBase + (uint)(wordIndex * 2), value);

        private void PlantRecord(uint recordBase, ushort function)
        {
            for (int i = 0; i < BdioRecord.MinWords; i++)
                PutWord(recordBase, i, 0);
            PutWord(recordBase, 2, 1);                            // DSOW1 = abstrans marker
            PutWord(recordBase, BdioRecord.WordDsCmd, function);  // DSCMD
            PutWord(recordBase, BdioRecord.WordDmyAd, 0x8000);    // DMYAD high word, bit 31 set
        }

        [Test]
        public void Finds_A_Planted_Record()
        {
            uint recordBase = MpmStart + 0x1000;
            PlantRecord(recordBase, 0x77); // write

            List<uint> hits = BdioRecordScanner.Scan(_mpm);

            Assert.That(hits, Does.Contain(recordBase));
        }

        [Test]
        public void Ignores_Records_Without_The_Abstrans_Marker()
        {
            uint recordBase = MpmStart + 0x1000;
            PlantRecord(recordBase, 0x76);
            PutWord(recordBase, 2, 0); // clear DSOW1 marker

            Assert.That(BdioRecordScanner.LooksLikeRecord(_mpm, recordBase), Is.False);
        }

        [Test]
        public void Ignores_Unknown_Function_Codes()
        {
            uint recordBase = MpmStart + 0x1000;
            PlantRecord(recordBase, 0x00FF); // not a BDIO function

            Assert.That(BdioRecordScanner.LooksLikeRecord(_mpm, recordBase), Is.False);
        }

        [Test]
        public void Ignores_Records_Without_Dmyad_Bit31()
        {
            uint recordBase = MpmStart + 0x1000;
            PlantRecord(recordBase, 0x76);
            PutWord(recordBase, BdioRecord.WordDmyAd, 0x0000); // clear bit 31

            Assert.That(BdioRecordScanner.LooksLikeRecord(_mpm, recordBase), Is.False);
        }

        [Test]
        public void Empty_Window_Yields_No_Hits()
        {
            Assert.That(BdioRecordScanner.Scan(new MpmWindow()), Is.Empty);
        }
    }
}
