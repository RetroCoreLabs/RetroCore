//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SPI;
using NUnit.Framework;

namespace RetroCore.Devices.SD.Tests
{
    /// <summary>
    /// The SPI-mode command set of <see cref="SdCard"/>, byte by byte, against the SD Physical Layer Simplified
    /// Specification chapter 7.
    /// </summary>
    [TestFixture]
    [Category("SD")]
    public class SdCardTests
    {
        private const int Blocks = 4096; // 2 MB image: C_SIZE = 4096 / 1024 - 1 = 3

        private byte[] _image = null!;
        private bool _readOnly;
        private SdCard _card = null!;
        private List<string> _log = null!;

        [SetUp]
        public void SetUp()
        {
            _image = new byte[Blocks * SdCard.BlockSize];
            for (int i = 0; i < _image.Length; i++)
            {
                _image[i] = (byte)(i * 7 + (i >> 9));
            }

            _readOnly = false;
            _card = new SdCard();
            _card.WireStorageCallbacks(
                "sd",
                (id, unit, pos, count) =>
                {
                    byte[] b = new byte[count];
                    Array.Copy(_image, pos, b, 0, count);
                    return b;
                },
                (id, unit, pos, data) => Array.Copy(data, 0, _image, pos, data.Length),
                (id, unit) => true,
                (id, unit) => new DeviceInfo { FilePath = "mem", Size = _image.Length, IsReadOnly = _readOnly });
            _log = new List<string>();
            _card.CommandReceived += (index, app, arg, r1) =>
                _log.Add((app ? "ACMD" : "CMD") + index.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _card.SetSelected(true);
        }

        private byte X(byte mosi) => _card.Exchange(mosi, SpiMode.Mode0);

        private static byte[] Frame(int index, uint arg)
        {
            byte[] f = new byte[6];
            f[0] = (byte)(0x40 | index);
            f[1] = (byte)(arg >> 24);
            f[2] = (byte)(arg >> 16);
            f[3] = (byte)(arg >> 8);
            f[4] = (byte)arg;
            f[5] = (byte)((SdCrc.Crc7(f.AsSpan(0, 5)) << 1) | 1);
            return f;
        }

        // Sends a frame; returns the first non-$FF byte within 9 byte times (NCR max 8), or $FF.
        private byte Command(int index, uint arg, bool badCrc = false)
        {
            byte[] f = Frame(index, arg);
            if (badCrc)
            {
                f[5] ^= 0x02;
            }

            for (int i = 0; i < f.Length; i++)
            {
                Assert.That(X(f[i]), Is.EqualTo(0xFF), "the card must not drive MISO while a frame comes in");
            }

            for (int i = 0; i < 9; i++)
            {
                byte b = X(0xFF);
                if (b != 0xFF)
                {
                    return b;
                }
            }

            return 0xFF;
        }

        private void InitCard()
        {
            Assert.That(Command(0, 0), Is.EqualTo(0x01));
            Assert.That(Command(8, 0x1AA), Is.EqualTo(0x01));
            X(0xFF); X(0xFF); X(0xFF); X(0xFF);
            Assert.That(Command(55, 0), Is.EqualTo(0x01));
            Assert.That(Command(41, 0x40000000), Is.EqualTo(0x00));
        }

        [Test]
        public void Crc7_MatchesTheFixedCrcBytesOfCmd0AndCmd8()
        {
            // The CRC bytes every SPI driver hard-codes: $95 for CMD0(0), $87 for CMD8($1AA).
            Assert.That(Frame(0, 0)[5], Is.EqualTo(0x95));
            Assert.That(Frame(8, 0x1AA)[5], Is.EqualTo(0x87));
        }

        [Test]
        public void Crc16_OfABlockOfOnes_Is7FA1()
        {
            // SD spec "CRC16" example: 512 bytes of $FF give $7FA1.
            byte[] block = new byte[512];
            Array.Fill(block, (byte)0xFF);
            Assert.That(SdCrc.Crc16(block), Is.EqualTo(0x7FA1));
        }

        [Test]
        public void BeforeCmd0_CardIsSilent_AndBadCrcCmd0IsIgnored()
        {
            Assert.That(_card.InSpiMode, Is.False);
            Assert.That(Command(8, 0x1AA), Is.EqualTo(0xFF), "SD mode answers on the CMD line, not MISO");
            Assert.That(Command(0, 0, badCrc: true), Is.EqualTo(0xFF), "CMD0 is CRC-checked in SD mode");
            Assert.That(_card.InSpiMode, Is.False);
            Assert.That(Command(0, 0), Is.EqualTo(0x01));
            Assert.That(_card.InSpiMode, Is.True);
        }

        [Test]
        public void Response_ComesAfterNcrFillerBytes()
        {
            byte[] f = Frame(0, 0);
            for (int i = 0; i < 6; i++)
            {
                X(f[i]);
            }

            Assert.That(X(0xFF), Is.EqualTo(0xFF), "NCR filler byte");
            Assert.That(X(0xFF), Is.EqualTo(0x01), "R1 after one filler byte");
        }

        [Test]
        public void Cmd8_EchoesVoltageAndCheckPattern_AndIsAlwaysCrcChecked()
        {
            Command(0, 0);
            Assert.That(Command(8, 0x1AA), Is.EqualTo(0x01));
            Assert.That(new[] { X(0xFF), X(0xFF), X(0xFF), X(0xFF) }, Is.EqualTo(new byte[] { 0x00, 0x00, 0x01, 0xAA }));
            Assert.That(Command(8, 0x1AA, badCrc: true), Is.EqualTo(0x09), "CRC error plus idle");
        }

        [Test]
        public void Acmd41_WithoutHcs_NeverLeavesIdle()
        {
            Command(0, 0);
            for (int i = 0; i < 5; i++)
            {
                Assert.That(Command(55, 0), Is.EqualTo(0x01));
                Assert.That(Command(41, 0), Is.EqualTo(0x01));
            }

            Assert.That(_card.IsIdle, Is.True);
        }

        [Test]
        public void Acmd41_InitBusyPolls_AreAnsweredIdleFirst()
        {
            _card.InitBusyPolls = 2;
            Command(0, 0);
            Command(55, 0);
            Assert.That(Command(41, 0x40000000), Is.EqualTo(0x01));
            Command(55, 0);
            Assert.That(Command(41, 0x40000000), Is.EqualTo(0x01));
            Command(55, 0);
            Assert.That(Command(41, 0x40000000), Is.EqualTo(0x00));
        }

        [Test]
        public void Cmd58_OcrHasPowerUpAndCcsOnlyAfterInit()
        {
            Command(0, 0);
            Assert.That(Command(58, 0), Is.EqualTo(0x01));
            Assert.That(new[] { X(0xFF), X(0xFF), X(0xFF), X(0xFF) }, Is.EqualTo(new byte[] { 0x00, 0xFF, 0x80, 0x00 }));
            Command(55, 0);
            Command(41, 0x40000000);
            Assert.That(Command(58, 0), Is.EqualTo(0x00));
            Assert.That(new[] { X(0xFF), X(0xFF), X(0xFF), X(0xFF) }, Is.EqualTo(new byte[] { 0xC0, 0xFF, 0x80, 0x00 }));
        }

        [Test]
        public void OperatingConditions_ALookGivesWhatCmd58Answers()
        {
            Command(0, 0);
            Assert.That(_card.PeekIndirectRegister32(0, (int)SdCardRegister.OperatingConditions), Is.EqualTo(0x00FF8000u));
            Command(55, 0);
            Command(41, 0x40000000);
            Assert.That(_card.PeekIndirectRegister32(0, (int)SdCardRegister.OperatingConditions), Is.EqualTo(0xC0FF8000u));
        }

        [Test]
        public void ReadCommand_WhileIdle_IsIllegal()
        {
            Command(0, 0);
            Assert.That(Command(17, 0), Is.EqualTo(0x05));
        }

        [Test]
        public void Cmd17_SendsTokenBlockAndCrc16()
        {
            InitCard();
            Assert.That(Command(17, 3), Is.EqualTo(0x00));
            byte b = X(0xFF);
            int n = 0;
            while (b == 0xFF && n < 10)
            {
                b = X(0xFF);
                n++;
            }

            Assert.That(b, Is.EqualTo(0xFE), "start block token");
            byte[] data = new byte[512];
            for (int i = 0; i < 512; i++)
            {
                data[i] = X(0xFF);
            }

            Assert.That(data, Is.EqualTo(_image.AsSpan(3 * 512, 512).ToArray()));
            ushort crc = (ushort)((X(0xFF) << 8) | X(0xFF));
            Assert.That(crc, Is.EqualTo(SdCrc.Crc16(data)));
            Assert.That(X(0xFF), Is.EqualTo(0xFF), "nothing after the CRC");
        }

        [Test]
        public void Cmd17_OutOfRange_SendsDataErrorToken()
        {
            InitCard();
            Assert.That(Command(17, Blocks), Is.EqualTo(0x00));
            Assert.That(X(0xFF), Is.EqualTo(0xFF));
            Assert.That(X(0xFF), Is.EqualTo(0x08), "data error token, out of range");
        }

        [Test]
        public void Cmd18_StreamsBlocksUntilCmd12()
        {
            InitCard();
            Assert.That(Command(18, 10), Is.EqualTo(0x00));
            for (int blk = 10; blk < 13; blk++)
            {
                byte b = X(0xFF);
                while (b == 0xFF)
                {
                    b = X(0xFF);
                }

                Assert.That(b, Is.EqualTo(0xFE));
                for (int i = 0; i < 512; i++)
                {
                    Assert.That(X(0xFF), Is.EqualTo(_image[blk * 512 + i]));
                }

                X(0xFF);
                X(0xFF);
            }

            byte[] stop = Frame(12, 0);
            for (int i = 0; i < 6; i++)
            {
                X(stop[i]);
            }

            // Stuff byte, then NCR, then R1.
            Assert.That(X(0xFF), Is.EqualTo(0xFF));
            Assert.That(X(0xFF), Is.EqualTo(0xFF));
            Assert.That(X(0xFF), Is.EqualTo(0x00));
            for (int i = 0; i < 600; i++)
            {
                Assert.That(X(0xFF), Is.EqualTo(0xFF), "no more data after CMD12");
            }
        }

        private byte WriteBlock(uint block, byte fill, bool goodCrc = true)
        {
            Assert.That(Command(24, block), Is.EqualTo(0x00));
            X(0xFF);
            X(0xFE);
            byte[] data = new byte[512];
            Array.Fill(data, fill);
            for (int i = 0; i < 512; i++)
            {
                X(data[i]);
            }

            ushort crc = SdCrc.Crc16(data);
            if (!goodCrc)
            {
                crc ^= 1;
            }

            X((byte)(crc >> 8));
            X((byte)crc);
            return X(0xFF);
        }

        [Test]
        public void Cmd24_AcceptsBlock_ThenIsBusy_ThenWritesImage()
        {
            InitCard();
            Assert.That(WriteBlock(5, 0x5A), Is.EqualTo(0xE5), "data accepted");
            int busy = 0;
            while (X(0xFF) == 0x00)
            {
                busy++;
            }

            Assert.That(busy, Is.EqualTo(_card.WriteBusyBytes), "MISO held low while programming");
            for (int i = 0; i < 512; i++)
            {
                Assert.That(_image[5 * 512 + i], Is.EqualTo(0x5A));
            }
        }

        [Test]
        public void Cmd24_OnReadOnlyImage_AnswersWriteError()
        {
            InitCard();
            _readOnly = true;
            byte before = _image[6 * 512];
            Assert.That(WriteBlock(6, 0x11), Is.EqualTo(0xED));
            Assert.That(_image[6 * 512], Is.EqualTo(before));
        }

        [Test]
        public void Cmd24_WithCrcOnAndBadCrc_AnswersCrcError()
        {
            InitCard();
            Assert.That(Command(59, 1), Is.EqualTo(0x00));
            Assert.That(WriteBlock(7, 0x22, goodCrc: false), Is.EqualTo(0xEB));
        }

        [Test]
        public void Cmd9_CsdIsVersion2_WithCapacityAndValidCrc7()
        {
            InitCard();
            Assert.That(Command(9, 0), Is.EqualTo(0x00));
            byte b = X(0xFF);
            while (b == 0xFF)
            {
                b = X(0xFF);
            }

            Assert.That(b, Is.EqualTo(0xFE));
            byte[] csd = new byte[16];
            for (int i = 0; i < 16; i++)
            {
                csd[i] = X(0xFF);
            }

            Assert.That(csd[0] >> 6, Is.EqualTo(1), "CSD_STRUCTURE version 2.0");
            int cSize = ((csd[7] & 0x3F) << 16) | (csd[8] << 8) | csd[9];
            Assert.That(cSize, Is.EqualTo(Blocks / 1024 - 1));
            Assert.That(csd[15], Is.EqualTo((byte)((SdCrc.Crc7(csd.AsSpan(0, 15)) << 1) | 1)));
            ushort crc = (ushort)((X(0xFF) << 8) | X(0xFF));
            Assert.That(crc, Is.EqualTo(SdCrc.Crc16(csd)));
        }

        [Test]
        public void UnsupportedAppCommand_IsIllegal_AndListed()
        {
            InitCard();
            Command(55, 0);
            Assert.That(Command(51, 0), Is.EqualTo(0x04));
            Assert.That(_card.UnsupportedCommands, Is.EqualTo(new[] { "ACMD51" }));
        }

        [Test]
        public void Deselect_AbortsResponse()
        {
            InitCard();
            byte[] f = Frame(17, 0);
            for (int i = 0; i < 6; i++)
            {
                X(f[i]);
            }

            _card.SetSelected(false);
            _card.SetSelected(true);
            for (int i = 0; i < 600; i++)
            {
                Assert.That(X(0xFF), Is.EqualTo(0xFF));
            }
        }

        [Test]
        public void ClockMode1_IsRefused()
        {
            Assert.Throws<NotSupportedException>(() => _card.Exchange(0xFF, SpiMode.Mode1));
        }

        [Test]
        public void CommandLog_RecordsInitSequence()
        {
            InitCard();
            Assert.That(_log, Is.EqualTo(new[] { "CMD0", "CMD8", "CMD55", "ACMD41" }));
        }

        [Test]
        public void NoImage_CardIsAbsent()
        {
            SdCard empty = new SdCard();
            empty.SetSelected(true);
            byte[] f = Frame(0, 0);
            for (int i = 0; i < 6; i++)
            {
                empty.Exchange(f[i], SpiMode.Mode0);
            }

            for (int i = 0; i < 9; i++)
            {
                Assert.That(empty.Exchange(0xFF, SpiMode.Mode0), Is.EqualTo(0xFF));
            }
        }
    }
}
