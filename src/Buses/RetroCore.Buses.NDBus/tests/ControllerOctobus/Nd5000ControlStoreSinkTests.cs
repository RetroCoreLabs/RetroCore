//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.CPU.Microcode.ND5000UC;
using RetroCore.Machines.Accp;
using RetroCore.Machines.Accp.Devices;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// The production join between the ACCP's control-store link and the ND-5000's real
    /// control store.
    /// </summary>
    /// <remarks>
    /// <para><b>What was missing</b></para>
    /// The ACCP package is written against <see cref="IControlStoreSink"/> so it never
    /// depends on the CPU package. Until <see cref="Nd5000ControlStoreSink"/> existed the
    /// only implementation that reached a genuine <see cref="ControlStore"/> lived inside a
    /// test, so nothing in a running system connected the firmware's microword loads to the
    /// store a CpuND5000UC executes from.
    /// <para><b>These drive the real machine on purpose</b></para>
    /// The words go in over the ACCP's own bus, through the real link, exactly as the
    /// firmware drives it - shift eight halfwords, then a ninth gated word carrying the
    /// address, then the perform command. A test that called the sink directly would prove
    /// the adapter and nothing about the path.
    /// </remarks>
    [TestFixture]
    public sealed class Nd5000ControlStoreSinkTests
    {
        private const uint CommandPort = 0x00220000;
        private const uint LatchPort = 0x00330000;
        private const uint DataHighPort = 0x00550000;

        /// <summary>
        /// Write a 16-bit word to an ACCP bus port, high byte first (68000 order).
        /// </summary>
        /// <param name="machine">
        /// The ACCP machine.
        /// </param>
        /// <param name="address">
        /// Byte address of the port.
        /// </param>
        /// <param name="value">
        /// The word to write.
        /// </param>
        private static void MoveWord(AccpMachine machine, uint address, ushort value)
        {
            machine.Bus.WriteMemory(address, (byte)(value >> 8));
            machine.Bus.WriteMemory(address + 1, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Drive one addressed control-store write over the ACCP bus.
        /// </summary>
        /// <param name="machine">
        /// The ACCP machine.
        /// </param>
        /// <param name="address">
        /// Target microword address.
        /// </param>
        /// <param name="words">
        /// The eight halfwords, most significant first.
        /// </param>
        private static void PerformWrite(AccpMachine machine, ushort address, ushort[] words)
        {
            machine.Bus.WriteMemory(LatchPort, Nd5000ControlStoreLink.GateBit);
            for (int w = 0; w < words.Length; w++)
            {
                MoveWord(machine, DataHighPort, words[w]);
            }
            MoveWord(machine, DataHighPort, address);

            // WCS (0x0006), NOT the old CommandPerform. That constant was 0x0018, which is AMIRCK
            // - the control-store READ reclock - and committing on it meant every READ also wrote
            // the store. The write commit is CommandWriteControlStore; see the ROM replay in
            // Nd5000ControlStoreWritePathTests, where 0x73B2 (write, 24 callers) ends in WCS and
            // 0x741E (read, 17 callers) ends in AMIRCK. Renaming this to CommandReadReclockMir
            // would have preserved the byte and tested nothing, because this helper WRITES.
            MoveWord(machine, CommandPort, Nd5000ControlStoreLink.CommandWriteControlStore);
            machine.Bus.WriteMemory(LatchPort, 0);
        }

        [Test]
        public void FirmwareWrite_LandsInTheControlStoreTheCpuExecutesFrom()
        {
            ControlStore store = new ControlStore();
            Nd5000ControlStoreSink sink = new Nd5000ControlStoreSink(store);
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });

            ushort[] words = { 0x1122, 0x3344, 0x5566, 0x7788, 0x99AA, 0xBBCC, 0xDDEE, 0xF001 };
            const ushort Address = 0x0100;

            PerformWrite(machine, Address, words);

            Assert.Multiple(() =>
            {
                Assert.That(store.Hi[Address], Is.EqualTo(0x1122334455667788UL),
                    "the ND-5000's own control store must hold the high 64 bits");
                Assert.That(store.Lo[Address], Is.EqualTo(0x99AABBCCDDEEF001UL),
                    "and the low 64 bits");
                Assert.That(sink.Store, Is.SameAs(store),
                    "the sink must not be writing into a private copy");
            });
        }

        [Test]
        public void UnwrittenAddress_ReadsBackAsNothingThere()
        {
            // This is the property that stops a read-back verify confirming a load that
            // never happened: a control store is zero-filled, so without the written-map an
            // untouched slot is indistinguishable from one holding all-zero microcode.
            ControlStore store = new ControlStore();
            Nd5000ControlStoreSink sink = new Nd5000ControlStoreSink(store);

            Assert.That(sink.TryReadWord(0x0100, out ulong hi, out ulong lo), Is.False,
                "an untouched address must report that nothing is there");
            Assert.That(hi, Is.EqualTo(0UL));
            Assert.That(lo, Is.EqualTo(0UL));

            sink.WriteWord(0x0100, 0UL, 0UL);

            Assert.That(sink.TryReadWord(0x0100, out _, out _), Is.True,
                "an all-zero microword that WAS written must read back as present");
        }

        [Test]
        public void WordsWritten_CountsAddressesNotWrites()
        {
            // The 284-MIR-loads confusion in miniature: re-loading one slot must not look
            // like a healthy control-store load.
            ControlStore store = new ControlStore();
            Nd5000ControlStoreSink sink = new Nd5000ControlStoreSink(store);

            for (int i = 0; i < 50; i++)
            {
                sink.WriteWord(0x0040, (ulong)i, (ulong)i);
            }

            Assert.That(sink.WordsWritten, Is.EqualTo(1),
                "50 writes to one address is one address written, not 50");

            sink.WriteWord(0x0041, 1UL, 1UL);
            Assert.That(sink.WordsWritten, Is.EqualTo(2));
        }

        [Test]
        public void OnlyTheAddressedWordIsTouched()
        {
            // A link that wrote the right bits to the wrong place - or to every place -
            // would pass the first test.
            ControlStore store = new ControlStore();
            Nd5000ControlStoreSink sink = new Nd5000ControlStoreSink(store);
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });

            const ushort Address = 0x0200;
            PerformWrite(machine, Address, new ushort[] { 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF });

            int nonZero = 0;
            for (int i = 0; i < ControlStore.WordCount; i++)
            {
                if (store.Hi[i] != 0 || store.Lo[i] != 0)
                {
                    nonZero++;
                }
            }

            Assert.Multiple(() =>
            {
                Assert.That(store.Hi[Address], Is.EqualTo(0xFFFFFFFFFFFFFFFFUL));
                Assert.That(nonZero, Is.EqualTo(1), "exactly one microword should have been touched");
                Assert.That(sink.WordsWritten, Is.EqualTo(1));
            });
        }

        [Test]
        public void StationReadsTheRealControlStore_WithTheRightHalfwordOrder()
        {
            // The station used to read its own private ushort[] staging buffer for the mailbox
            // base, the MMS pointers and the CPU identity - a second control store alongside
            // the real one. It now reads whichever store is attached, and the slice order has
            // to be right or the CPU model and microcode version come out as plausible
            // nonsense: word 7 halfword 7 is the packed model byte, word 1 halfword 7 the
            // version.
            ControlStore store = new ControlStore();
            store.WriteWord(7, 0x1122334455667788UL, 0x99AABBCCDDEEF001UL);

            OctobusND5000Station station = new OctobusND5000Station();
            station.AttachControlStore(store);

            ushort[]? w = station.ControlStoreWord(7);

            Assert.That(w, Is.Not.Null, "an attached control store must be readable");
            Assert.Multiple(() =>
            {
                // Slice 0 is bits 127-112, slice 7 is bits 15-0.
                Assert.That(w![0], Is.EqualTo((ushort)0x1122), "slice 0 must be the MOST significant halfword");
                Assert.That(w[3], Is.EqualTo((ushort)0x7788), "slice 3 is the bottom of the high 64 bits");
                Assert.That(w[4], Is.EqualTo((ushort)0x99AA), "slice 4 is the top of the low 64 bits");
                Assert.That(w[7], Is.EqualTo((ushort)0xF001), "slice 7 must be the LEAST significant halfword");
            });
        }

        [Test]
        public void AccpFirmwareLoad_IsVisibleToTheStation()
        {
            // The whole point of the join: the ACCP writes a microword over its own bus, and
            // the station - which reads the control store for START_MESS, the MMS pointers
            // and the CPU identity - sees exactly that microword. Two stores would pass every
            // other test in this file and fail this one.
            ControlStore store = new ControlStore();
            Nd5000ControlStoreSink sink = new Nd5000ControlStoreSink(store);
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });

            OctobusND5000Station station = new OctobusND5000Station();
            station.AttachControlStore(store);

            const ushort Address = 0x0007;   // word 7 - where the packed CPU-model byte lives
            PerformWrite(machine, Address, new ushort[] { 0x1122, 0x3344, 0x5566, 0x7788, 0x99AA, 0xBBCC, 0xDDEE, 0x0038 });

            ushort[]? w = station.ControlStoreWord(Address);

            Assert.That(w, Is.Not.Null, "the station cannot see the store the firmware just loaded");
            Assert.Multiple(() =>
            {
                Assert.That(w![0], Is.EqualTo((ushort)0x1122));
                Assert.That(w[7], Is.EqualTo((ushort)0x0038),
                    "halfword 7 of word 7 is the packed CPU-model byte the ACCP cross-checks");
            });
        }

        [Test]
        public void StationWithNoControlStoreAtAll_ReportsNothingLoaded()
        {
            // The detached case must stay distinguishable from a loaded store full of zeros.
            OctobusND5000Station station = new OctobusND5000Station();

            Assert.That(station.ControlStoreWord(7), Is.Null,
                "with no store attached and nothing staged there is nothing to read");
        }

        [Test]
        public void AddressOutsideTheControlStoreIsRejected()
        {
            ControlStore store = new ControlStore();
            Nd5000ControlStoreSink sink = new Nd5000ControlStoreSink(store);

            Assert.Throws<System.ArgumentOutOfRangeException>(() => sink.WriteWord(ControlStore.WordCount, 0UL, 0UL));
            Assert.That(sink.TryReadWord(-1, out _, out _), Is.False);
        }
    }
}
