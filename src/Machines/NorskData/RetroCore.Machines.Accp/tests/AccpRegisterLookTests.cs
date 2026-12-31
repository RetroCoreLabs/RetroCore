//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.NorskData.OBCON;
using RetroCore.Machines.Accp;
using RetroCore.Machines.Accp.Devices;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The registers of the ACCP's own parts as the chip tools show them.
    /// </summary>
    [TestFixture]
    public sealed class AccpRegisterLookTests
    {
        // Takes every microword and keeps none.
        private sealed class EmptySink : IControlStoreSink
        {
            public int WordCount => 16384;

            public void WriteWord(int address, ulong hi, ulong lo)
            {
            }

            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                hi = 0;
                lo = 0;
                return false;
            }

            public bool StartMicroprogram(int address) => false;
        }

        /// <summary>
        /// The status word is one register of sixteen bits.
        /// </summary>
        [Test]
        public void StatusWord_IsOneRegisterOfTwoBytes()
        {
            AccpStatusPort port = new AccpStatusPort(new NDOBCON(), 0x660000, (AccpTransactionStatus)0x12, (AccpHandshakeStatus)0x34);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(port);

            Assert.That(registers.Length, Is.EqualTo(1));
            Assert.That(registers[0].Name, Is.EqualTo(nameof(AccpStatusRegister.AccessModuleStatus)));
            Assert.That(ChipRegisterInspection.ReadRegister(port, registers[0], 0, false), Is.EqualTo(0x1234));
        }

        /// <summary>
        /// Two looks at the signature port give the same word and do not move the sequence on.
        /// </summary>
        [Test]
        public void LookAtTheSignature_DoesNotTakeTheWord()
        {
            ushort[] words = new ushort[AccpSignatureMatrix.WordCount];
            for (int i = 0; i < words.Length; i++) words[i] = (ushort)(0x1100 + i);
            AccpLoggingStub log = new AccpLoggingStub("22", 0x220000, 0x22FFFF);
            AccpSignatureReadPort port = new AccpSignatureReadPort(0x220000, 0x22FFFF, words, log);
            port.WriteByte(0x220000, (byte)(AccpSignatureReadPort.ArmCommand >> 8));
            port.WriteByte(0x220001, (byte)(AccpSignatureReadPort.ArmCommand & 0xFF));
            Assert.That(port.IsArmed, Is.True);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(port);

            Assert.That(registers.Length, Is.EqualTo(1));
            Assert.That(ChipRegisterInspection.ReadRegister(port, registers[0], 0, false), Is.EqualTo(0x1100));
            Assert.That(ChipRegisterInspection.ReadRegister(port, registers[0], 0, false), Is.EqualTo(0x1100));
            Assert.That(port.ReadIndex, Is.Zero);
        }

        /// <summary>
        /// The link shows the last command, both latch bytes and the data pair, and a look changes none of its counts.
        /// </summary>
        [Test]
        public void Link_ShowsWhatTheCardHasSet()
        {
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(new EmptySink());
            link.WriteLatch(0, 0x44);
            link.WriteLatch(1, 0x02);
            link.DataPairLow = 0x5678;
            link.WriteData(0x1234);
            link.WriteCommand(Nd5000ControlStoreLink.ClockA);

            Assert.That(link.PeekIndirectRegister16(0, (int)Nd5000LinkRegister.ControlDecoder), Is.EqualTo(Nd5000ControlStoreLink.ClockA));
            Assert.That(link.PeekIndirectRegister16(0, (int)Nd5000LinkRegister.ModeRegister), Is.EqualTo(0x4402));
            Assert.That(link.PeekIndirectRegister16(0, (int)Nd5000LinkRegister.DataLow), Is.EqualTo(0x5678));
            Assert.That(link.PeekIndirectRegister16(0, (int)Nd5000LinkRegister.DataHigh), Is.EqualTo(0x1234));
            Assert.That(link.PeekIndirectRegister16(0, (int)Nd5000LinkRegister.DataHigh), Is.EqualTo(link.ReadData()));
        }

        /// <summary>
        /// The link is in the chip list through its windows, once.
        /// </summary>
        [Test]
        public void Link_IsInTheChipListOnce()
        {
            RetroCore.Testing.TestRoms.Require(typeof(AccpMachine));
            AccpMachine machine = new AccpMachine();
            List<DiscoveredChip> chips = ChipDiscovery.Collect(machine.Bus);
            int windows = 0;
            int links = 0;
            for (int i = 0; i < chips.Count; i++)
            {
                if (chips[i].Chip is Nd5000LinkWindow) windows++;
                if (chips[i].Chip is Nd5000ControlStoreLink) links++;
            }

            TestContext.Out.WriteLine($"{windows} windows, {links} link");
            Assert.That(links, Is.EqualTo(windows > 0 ? 1 : 0));
        }
    }
}
