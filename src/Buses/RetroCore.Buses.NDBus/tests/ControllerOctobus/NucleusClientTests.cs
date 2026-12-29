//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Tests for the phase-S2 <see cref="NucleusClient"/> scaffold: the typed
    /// accessors over the byte-verified NUCLEUS descriptor / port / buffer layout,
    /// and the TSET port lock at the real 070000B value.
    /// </summary>
    [TestFixture]
    public class NucleusClientTests
    {
        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 0x10000;

        private RAM _ram = null!;
        private MpmWindow _mpm = null!;
        private NucleusClient _nuc = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _ram = new RAM(MpmStart, MpmSize, "nuc-mpm");
            _mpm = new MpmWindow();
            _mpm.Attach(_ram, MpmStart, MpmSize);
            _nuc = new NucleusClient(_mpm);
        }

        private void PutWord(uint byteBase, int wordIndex, ushort value)
            => _mpm.TryWriteWord(byteBase + (uint)(wordIndex * 2), value);

        private void PutDouble(uint byteBase, int wordIndex, uint value)
        {
            PutWord(byteBase, wordIndex, (ushort)(value >> 16));
            PutWord(byteBase, wordIndex + 1, (ushort)(value & 0xFFFF));
        }

        [Test]
        public void Reads_Descriptor_Type_And_Owner()
        {
            uint desc = MpmStart + 0x1000;
            PutWord(desc, NucleusStructures.DescType, NucleusStructures.TypePort);
            PutDouble(desc, NucleusStructures.DescOwner, 0x00120034);

            Assert.That(_nuc.ReadType(desc), Is.EqualTo(NucleusStructures.TypePort));
            Assert.That(_nuc.ReadOwner(desc), Is.EqualTo(0x00120034u));
        }

        [Test]
        public void Reads_Port_Kick_Dest_And_Mess_Head()
        {
            uint port = MpmStart + 0x1000;
            PutWord(port, NucleusStructures.DescType, NucleusStructures.TypePort);
            PutWord(port, NucleusStructures.PortKickDest, 11);      // DIOC station 13B
            PutDouble(port, NucleusStructures.PortMessHead, 0x0000ABCD);

            Assert.That(_nuc.ReadPortKickDest(port), Is.EqualTo(11));
            Assert.That(_nuc.ReadPortMessHead(port), Is.EqualTo(0x0000ABCDu));
        }

        [Test]
        public void Reads_Buffer_Size_Length_And_Data_Pointer()
        {
            uint buf = MpmStart + 0x2000;
            PutWord(buf, NucleusStructures.BufferSize, 2048);
            PutWord(buf, NucleusStructures.BufferLength, 512);

            Assert.That(_nuc.ReadBufferSize(buf), Is.EqualTo(2048));
            Assert.That(_nuc.ReadBufferLength(buf), Is.EqualTo(512));
            Assert.That(_nuc.BufferDataByteAddress(buf),
                Is.EqualTo(buf + (uint)(NucleusStructures.BufferData * 2)));
        }

        [Test]
        public void Tset_Lock_Uses_070000B_And_Is_Exclusive()
        {
            uint desc = MpmStart + 0x1000; // lock word starts 0

            Assert.That(_nuc.TryLock(desc), Is.True, "free lock acquired");
            Assert.That(_mpm.ReadWord(desc), Is.EqualTo(NucleusStructures.TsetLockValue),
                "lock word holds the real NUCLEUS value 070000B");
            Assert.That(_nuc.TryLock(desc), Is.False, "already held -> fails");

            _nuc.Unlock(desc);
            Assert.That(_mpm.ReadWord(desc), Is.EqualTo(0), "unlock clears the word");
            Assert.That(_nuc.TryLock(desc), Is.True, "re-acquire after unlock");
        }
    }
}
