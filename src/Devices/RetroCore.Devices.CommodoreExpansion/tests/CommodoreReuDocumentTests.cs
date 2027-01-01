//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// The finer behaviour of the RAM Expansion Controller as tests on real units found it. REC is
    /// "Technical Reference Documentation, Commodore RAM Expansion Unit Controller, 8726R1" by
    /// Wolfgang Moser, version 1.0. QUICK is his test program QuickReuTest 1.1.1 with its table of
    /// expected registers. FLOAT is the public C64 test programs REU/floatingbus.
    /// </summary>
    [TestFixture]
    public class CommodoreReuDocumentTests
    {
        private const uint Status = 0xDF00;
        private const uint Command = 0xDF01;
        private const uint Bank = 0xDF06;
        private const uint InterruptMask = 0xDF09;
        private const uint AddressControl = 0xDF0A;

        private const byte StashNow = 0x90;
        private const byte FetchNow = 0x91;
        private const byte SwapNow = 0x92;
        private const byte VerifyNow = 0x93;
        private const byte Autoload = 0x20;

        private LoopbackPort _port = null!;
        private CommodoreReu _reu = null!;

        /// <summary>
        /// A 1750 plugged into the made-up port.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            Plug(CommodoreReuModel.Reu1750);
        }

        // ── Start values and counters ──

        /// <summary>
        /// REC section 3.2: writing one half of a pair after a transfer without autoload puts the
        /// other half back to what was written before the transfer, for each of the three pairs
        /// and for either half.
        /// </summary>
        /// <param name="low">
        /// Address of the pair's low register.
        /// </param>
        [TestCase(0xDF02u)]
        [TestCase(0xDF04u)]
        [TestCase(0xDF07u)]
        public void WritingOneHalf_ReloadsTheOtherHalf(uint low)
        {
            // Start values with both halves different from what the transfer leaves.
            SetBlock(0x42F0, 0x51F0, 0, 0x0320);
            _reu.WriteIo(Command, StashNow);
            int start = low == 0xDF02 ? 0x42F0 : low == 0xDF04 ? 0x51F0 : 0x0320;
            Assert.That(Pair(low), Is.Not.EqualTo(start), "the transfer moved the counter");

            _reu.WriteIo(low, 0x77);
            Assert.That(Pair(low), Is.EqualTo((start & 0xFF00) | 0x77), "low written, high reloaded");

            SetBlock(0x42F0, 0x51F0, 0, 0x0320);
            _reu.WriteIo(Command, StashNow);
            _reu.WriteIo(low + 1, 0x66);
            Assert.That(Pair(low), Is.EqualTo(0x6600 | (start & 0xFF)), "high written, low reloaded");
        }

        /// <summary>
        /// REC section 3.2: there is no such coupling between the bank register and <c>$DF04/$DF05</c>.
        /// </summary>
        [Test]
        public void TheBankRegister_IsNotCoupledToTheAddressPair()
        {
            SetBlock(0x4000, 0xFFF0, 2, 0x20);
            _reu.WriteIo(Command, StashNow);
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xFB), "counted into bank 3");

            _reu.WriteIo(0xDF04, 0x55);
            Assert.That(Pair(0xDF04), Is.EqualTo(0xFF55));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xFB), "a write of the address left the bank");

            _reu.WriteIo(Command, StashNow);
            int counted = Pair(0xDF04);
            _reu.WriteIo(Bank, 5);
            Assert.That(Pair(0xDF04), Is.EqualTo(counted), "a write of the bank left the address");
        }

        /// <summary>
        /// REC section 2.3.5: transfers do not change the start values, so a later transfer with
        /// autoload brings back what was written before the earlier ones.
        /// </summary>
        [Test]
        public void Autoload_AfterTransfersWithoutIt_BringsBackTheValuesWrittenFirst()
        {
            SetBlock(0x4000, 0xFFF8, 1, 0x10);
            _reu.WriteIo(Command, StashNow);                  // leaves $4010, $2:0008, length 1
            _reu.WriteIo(Command, StashNow | Autoload);

            Assert.That(_port.Reads, Is.EqualTo(0x11), "the second one moved a single byte");
            Assert.That(Pair(0xDF02), Is.EqualTo(0x4000));
            Assert.That(Pair(0xDF04), Is.EqualTo(0xFFF8));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xF9));
            Assert.That(Pair(0xDF07), Is.EqualTo(0x10));
        }

        /// <summary>
        /// The user's guide of the 1700 and 1750, page 22: with autoload the address where a compare
        /// found a difference is lost.
        /// </summary>
        [Test]
        public void Autoload_AlsoAfterACompareThatFoundADifference()
        {
            _port.Ram[0x3004] = 1;
            SetBlock(0x3000, 0x0000, 0, 0x20);
            _reu.WriteIo(Command, VerifyNow | Autoload);

            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x30));
            Assert.That(Pair(0xDF02), Is.EqualTo(0x3000));
            Assert.That(Pair(0xDF04), Is.EqualTo(0x0000));
            Assert.That(Pair(0xDF07), Is.EqualTo(0x20));
        }

        // ── Command register ──

        /// <summary>
        /// REC section 2.4.2: bits 6, 3 and 2 keep what is written, also through a transfer.
        /// </summary>
        [Test]
        public void ReservedCommandBits_KeepWhatIsWritten()
        {
            SetBlock(0x1000, 0, 0, 4);
            _reu.WriteIo(Command, 0x4C);
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x4C));
            _reu.WriteIo(Command, 0xCC | FetchNow);
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x5D));
        }

        /// <summary>
        /// REC section 2.3.3: a waiting command is taken back by clearing bit 7.
        /// </summary>
        [Test]
        public void AWaitingCommand_CanBeTakenBack()
        {
            SetBlock(0x1000, 0, 0, 4);
            _reu.WriteIo(Command, 0x80);
            _reu.WriteIo(Command, 0x00);
            _reu.FF00Written(0);
            Assert.That(_port.Reads, Is.Zero);
        }

        // ── Compare ──

        /// <summary>
        /// QUICK tests 4, 5 and 7: flags, addresses and length for a difference in the last byte, in
        /// the one before it, and in both.
        /// </summary>
        /// <param name="beforeLast">
        /// The byte before the last differs.
        /// </param>
        /// <param name="last">
        /// The last byte differs.
        /// </param>
        /// <param name="flags">
        /// Status bits 7-5.
        /// </param>
        /// <param name="counted">
        /// How far the addresses count.
        /// </param>
        [TestCase(false, false, 0x40, 8)]
        [TestCase(false, true, 0x60, 8)]
        [TestCase(true, false, 0x60, 7)]
        [TestCase(true, true, 0x20, 7)]
        public void Compare_DifferenceAtTheEnd(bool beforeLast, bool last, int flags, int counted)
        {
            _port.Ram[0x3006] = (byte)(beforeLast ? 1 : 0);
            _port.Ram[0x3007] = (byte)(last ? 1 : 0);
            SetBlock(0x3000, 0x0000, 0, 8);
            _reu.WriteIo(Command, VerifyNow);

            Assert.That(_reu.ReadIo(Status) & 0xE0, Is.EqualTo(flags));
            Assert.That(Pair(0xDF02), Is.EqualTo(0x3000 + counted));
            Assert.That(Pair(0xDF04), Is.EqualTo(counted));
            Assert.That(Pair(0xDF07), Is.EqualTo(1));
            Assert.That(_port.Reads, Is.EqualTo(8), "the last byte is looked at each time: the cycle counts of the tests");
        }

        /// <summary>
        /// QUICK test 5, its second half: with the flags of a compare up, enabling only the end of
        /// block source interrupts at once, and the status shows both flags.
        /// </summary>
        [Test]
        public void EnablingEndOfBlock_AfterACompareWithADifferenceBeforeTheLastByte()
        {
            _port.Ram[0x3006] = 1;
            SetBlock(0x3000, 0x0000, 0, 8);
            _reu.WriteIo(Command, VerifyNow);
            Assert.That(_port.Irq, Is.False);
            _reu.WriteIo(InterruptMask, 0xC0);
            Assert.That(_port.Irq, Is.True);
            Assert.That(_reu.ReadIo(Status) & 0xE0, Is.EqualTo(0xE0));
        }

        /// <summary>
        /// REC section 2.3.9: a transfer after a failed compare leaves the fault flag up.
        /// </summary>
        [Test]
        public void TheFlags_AreAddedUp_ByAFollowingTransferOfAnotherKind()
        {
            _port.Ram[0x3000] = 1;
            SetBlock(0x3000, 0x0000, 0, 8);
            _reu.WriteIo(Command, VerifyNow);
            _reu.WriteIo(Command, FetchNow);
            Assert.That(_reu.ReadIo(Status) & 0xE0, Is.EqualTo(0x60));
        }

        // ── Swap with fixed addresses ──

        /// <summary>
        /// REC section 2.3.7: a swap with the unit's address fixed shifts the computer's block by one
        /// byte; the byte in the unit goes in at the front and the last one stays in the unit.
        /// </summary>
        [Test]
        public void SwapWithTheUnitsAddressFixed_ShiftsTheBlock()
        {
            for (int i = 0; i < 4; i++)
            {
                _port.Ram[0x2000 + i] = (byte)(0x11 * (i + 1));
            }
            _reu.Memory[0x500] = 0xEE;
            SetBlock(0x2000, 0x0500, 0, 4);
            _reu.WriteIo(AddressControl, 0x40);
            _reu.WriteIo(Command, SwapNow);

            Assert.That(_port.Ram[0x2000], Is.EqualTo(0xEE));
            Assert.That(_port.Ram[0x2001], Is.EqualTo(0x11));
            Assert.That(_port.Ram[0x2002], Is.EqualTo(0x22));
            Assert.That(_port.Ram[0x2003], Is.EqualTo(0x33));
            Assert.That(_reu.Memory[0x500], Is.EqualTo(0x44));
        }

        // ── Address counter and RAM chips per model ──

        /// <summary>
        /// REC section 2.3.8: in a 1700 the counter goes to 0 after <c>$1FFFF</c> and after
        /// <c>$7FFFF</c>; at the end of every other bank it goes on to the next one. The RAM itself
        /// repeats every two banks.
        /// </summary>
        /// <param name="bank">
        /// The bank the block starts in.
        /// </param>
        /// <param name="next">
        /// The bank register after the transfer.
        /// </param>
        [TestCase(0, 0xF9)]
        [TestCase(1, 0xF8)]
        [TestCase(2, 0xFB)]
        [TestCase(3, 0xFC)]
        [TestCase(6, 0xFF)]
        [TestCase(7, 0xF8)]
        public void Reu1700_TheCounterAtTheEndOfEachBank(int bank, int next)
        {
            Plug(CommodoreReuModel.Reu1700);
            _port.Ram[0x1000] = 0xA1;
            _port.Ram[0x1001] = 0xA2;
            SetBlock(0x1000, 0xFFFF, bank, 2);
            _reu.WriteIo(Command, StashNow);

            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(next));
            Assert.That(_reu.Memory[((bank & 1) << 16) | 0xFFFF], Is.EqualTo(0xA1));
            Assert.That(_reu.Memory[(next & 1) << 16], Is.EqualTo(0xA2));
        }

        /// <summary>
        /// FLOAT, floating.prg: a 0 sent to bank 7 of a 256 KB unit is read back, every time.
        /// </summary>
        [Test]
        public void Reu1764_AMissingBank_GivesTheByteLastWrittenThere()
        {
            Plug(CommodoreReuModel.Reu1764);
            Store(7, 0, 0x5A);
            for (int i = 0; i < 300; i++)
            {
                Assert.That(Load(7, 0x1234), Is.EqualTo(0x5A), "read " + i);
            }
            Assert.That(_reu.Memory[0x30000], Is.Zero, "no bank below took the byte");
        }

        /// <summary>
        /// FLOAT, floating-b.prg: after a write to a bank that is there, bank 7 reads as that byte.
        /// </summary>
        [Test]
        public void Reu1764_AMissingBank_GivesTheByteLastWrittenToAnotherBank()
        {
            Plug(CommodoreReuModel.Reu1764);
            Store(7, 0, 0x00);
            Store(1, 0, 0xAA);
            Assert.That(Load(7, 0), Is.EqualTo(0xAA));
        }

        /// <summary>
        /// FLOAT, floating-a.prg: byte 0 of bank 0 holds $55 and is fetched, then bank 7 reads as 0,
        /// not $55: the unit has read the next byte of bank 0 in the meantime.
        /// </summary>
        [Test]
        public void Reu1764_AfterAFetch_AMissingBankGivesTheByteAfterTheBlock()
        {
            Plug(CommodoreReuModel.Reu1764);
            Store(0, 0, 0x55);
            Store(0, 1, 0x3C);
            Store(7, 0, 0x99);
            Assert.That(Load(0, 0), Is.EqualTo(0x55));
            Assert.That(Load(7, 0), Is.EqualTo(0x3C));
        }

        /// <summary>
        /// FLOAT, floating4d.prg: 1 to 8 reads with both addresses fixed, each from the next bank, and
        /// then bank 7. A real 256 KB unit gives $78 $79 $7A $7B and four times $7B again.
        /// </summary>
        [Test]
        public void Reu1764_ReadsFromEachBankInTurn_ThenAMissingOne()
        {
            byte[] real = { 0x78, 0x79, 0x7A, 0x7B, 0x7B, 0x7B, 0x7B, 0x7B };
            Plug(CommodoreReuModel.Reu1764);
            _reu.WriteIo(AddressControl, 0xC0);
            for (int bank = 0; bank < 8; bank++)
            {
                Store(bank, 0, (byte)(0x78 + bank));
            }
            for (int reads = 1; reads <= 8; reads++)
            {
                Store(7, 0, 0x00);
                for (int bank = 0; bank < reads; bank++)
                {
                    Load(bank, 0);
                }
                Assert.That(Load(7, 0), Is.EqualTo(real[reads - 1]), reads + " reads");
            }
        }

        // ── The unit's own registers during a transfer ──

        /// <summary>
        /// REC section 3.4: the unit does not answer its own transfer. A fetch over <c>$DF00</c>
        /// changes no register and a stash from there does not read or clear the status.
        /// </summary>
        [Test]
        public void ATransferOverItsOwnRegisters_DoesNotReachThem()
        {
            for (int i = 0; i < 16; i++)
            {
                _reu.Memory[i] = 0xB0;                        // $B0 in $DF01 would start a stash
            }
            SetBlock(0xDF00, 0, 0, 16);
            _reu.WriteIo(Command, FetchNow | Autoload);
            Assert.That(Pair(0xDF02), Is.EqualTo(0xDF00));
            Assert.That(Pair(0xDF04), Is.EqualTo(0x0000));
            Assert.That(Pair(0xDF07), Is.EqualTo(16));
            Assert.That(_reu.ReadIo(InterruptMask), Is.EqualTo(0x1F));
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x31));

            // The end-of-block flag of the fetch is still up.
            _reu.WriteIo(Command, StashNow | Autoload);
            Assert.That(_reu.Memory[0], Is.EqualTo(0xFF));
            Assert.That(_reu.Memory[2], Is.EqualTo(0xFF));
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50));
        }

        /// <summary>
        /// A transfer that writes <c>$FF00</c> does not start another one.
        /// </summary>
        [Test]
        public void ATransferOverFF00_DoesNotTriggerItself()
        {
            SetBlock(0xFF00, 0, 0, 2);
            _reu.WriteIo(Command, 0x81);
            _reu.FF00Written(0);
            Assert.That(_port.Writes, Is.EqualTo(2));
            Assert.That(Pair(0xDF02), Is.EqualTo(0xFF02));
        }

        // ── Helpers ──

        private void Plug(CommodoreReuModel model)
        {
            _reu = new CommodoreReu(model);
            _port = new LoopbackPort(_reu);
            _reu.PluggedIn(_port);
        }

        private void SetBlock(int computer, int reu, int bank, int length)
        {
            _reu.WriteIo(0xDF02, (byte)computer);
            _reu.WriteIo(0xDF03, (byte)(computer >> 8));
            _reu.WriteIo(0xDF04, (byte)reu);
            _reu.WriteIo(0xDF05, (byte)(reu >> 8));
            _reu.WriteIo(Bank, (byte)bank);
            _reu.WriteIo(0xDF07, (byte)length);
            _reu.WriteIo(0xDF08, (byte)(length >> 8));
        }

        private int Pair(uint low) => _reu.ReadIo(low) | (_reu.ReadIo(low + 1) << 8);

        private void Store(int bank, int address, byte value)
        {
            _port.Ram[0x0400] = value;
            SetBlock(0x0400, address, bank, 1);
            _reu.WriteIo(Command, StashNow);
        }

        private byte Load(int bank, int address)
        {
            SetBlock(0x0401, address, bank, 1);
            _reu.WriteIo(Command, FetchNow);
            return _port.Ram[0x0401];
        }

        /// <summary>
        /// 64 KB of RAM with the unit's own registers at <c>$DF00-$DFFF</c>, and with the notice of a
        /// write to <c>$FF00</c>, also for the unit's own transfers.
        /// </summary>
        private sealed class LoopbackPort : ICommodoreExpansionPort
        {
            private readonly CommodoreReu _unit;

            public LoopbackPort(CommodoreReu unit)
            {
                _unit = unit;
            }

            public byte[] Ram { get; } = new byte[0x10000];

            public bool Irq { get; private set; }

            public int Reads { get; private set; }

            public int Writes { get; private set; }

            public byte ReadDmaRam(ushort address) => Ram[address];

            public void WriteDmaRam(ushort address, byte value) => Ram[address] = value;

            public byte ReadDmaBanked(ushort address)
            {
                Reads++;
                return address >= 0xDF00 && address <= 0xDFFF ? _unit.ReadIo(address) : Ram[address];
            }

            public void WriteDmaBanked(ushort address, byte value)
            {
                Writes++;
                if (address >= 0xDF00 && address <= 0xDFFF)
                {
                    _unit.WriteIo(address, value);
                    return;
                }
                Ram[address] = value;
                if (address == 0xFF00)
                {
                    _unit.FF00Written(value);
                }
            }

            public void SetIrq(bool asserted) => Irq = asserted;
        }
    }
}
