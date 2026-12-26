//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroIO.Network.Ethernet;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The NE2000 network card (<see cref="Ne2000Card"/>) on the PC/AT, driven through the
    /// machine's I/O ports as a driver drives it: the settings, the reset port, the station PROM
    /// read (National AN-887 section 3.2), the buffer RAM and its alias (AN-887 figure 6), and a
    /// frame each way between the guest's ring and a test host network.
    /// </summary>
    [TestFixture]
    public class PcAtNe2000CardTests
    {
        // The factory I/O base, and the ring the tests program (the 16 KB RAM is pages 40h-7Fh).
        private const ushort Io = 0x300;
        private const byte Pstart = 0x46;
        private const byte Pstop = 0x80;
        // A station address the tests set, so a PROM read has a known answer.
        private static readonly byte[] KnownMac = { 0x00, 0x00, 0x1B, 0x12, 0x34, 0x56 };

        // Changed 2026-11-16 by Ronny's decision: a new PC/AT has an NE2000 (until then the card
        // was off by default and this test was Card_is_off_by_default). With no host network
        // chosen it is simply not connected, which is no error.
        [Test]
        public void Card_is_fitted_by_default_in_slot_2_at_300h()
        {
            PcAt286Machine machine = new PcAt286Machine();
            Assert.That(machine.Ne2000.Fitted, Is.True);
            Assert.That(machine.Isa.SlotOf(machine.Ne2000), Is.EqualTo(2));
            Assert.That(machine.Bus.ReadIO(Io), Is.Not.EqualTo((byte)0xFF), "the card answers at 300h");
            Assert.That(machine.Ethernet.Controllers.Count, Is.EqualTo(1));
            machine.Dispose();
        }

        [Test]
        public void Ne2000_option_fits_the_card_in_a_16_bit_slot_at_300h_irq_2()
        {
            PcAt286Machine machine = Fitted();
            int slot = machine.Isa.SlotOf(machine.Ne2000);
            Assert.That(slot, Is.Not.EqualTo(0));
            Assert.That(machine.Isa.SlotWidth(slot), Is.EqualTo(IsaSlotWidth.Bits16));
            IsaJumperSettings settings = machine.Isa.SettingsIn(slot)!;
            Assert.That(settings.Get(Ne2000Card.IoJumper), Is.EqualTo("300"));
            Assert.That(settings.Get(Ne2000Card.IrqJumper), Is.EqualTo("2"));
            Assert.That(machine.Ethernet.Controllers.Count, Is.EqualTo(1));
            Assert.That(machine.Ethernet.Controllers[0].Name, Is.EqualTo("ne2000"));

            machine.ConfigureFromArgs(new[] { "--ne2000=false" });
            Assert.That(machine.Ne2000.Fitted, Is.False);
            Assert.That(machine.Ethernet.Controllers.Count, Is.EqualTo(0));
            Assert.That(machine.Bus.ReadIO(Io), Is.EqualTo((byte)0xFF));
            machine.Dispose();
        }

        [Test]
        public void Io_and_irq_settings_move_the_card()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--ne2000=true", "--ne2000-io=340", "--ne2000-irq=5" });
            IsaJumperSettings settings = machine.Isa.SettingsIn(machine.Isa.SlotOf(machine.Ne2000))!;
            Assert.That(Ne2000Card.BasePort(settings), Is.EqualTo(0x340u));
            Assert.That(Ne2000Card.IrqLine(settings), Is.EqualTo(5));
            Assert.That(machine.Bus.ReadIO(0x340) & 0x3F, Is.EqualTo(0x21), "CR after reset at 340h");
            Assert.That(machine.Bus.ReadIO(Io), Is.EqualTo((byte)0xFF), "nothing left at 300h");

            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ne2000-io=280" }));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ne2000-irq=9" }));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ne2000-mac=custom:01:00:00:00:00:01" }));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ne2000-mac=custom:02:00" }));
            machine.Dispose();
        }

        [Test]
        public void Reset_port_read_starts_and_write_ends_the_reset()
        {
            // AN-887 section 3.1: a read of the reset port starts the reset and a write ends it;
            // the DP8390 then shows RST in ISR (data sheet page 20).
            PcAt286Machine machine = Fitted();
            machine.Bus.WriteIO(Io, 0x22);
            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x80, Is.EqualTo(0), "started: no RST");

            byte value = machine.Bus.ReadIO(Io + 0x1F);
            Assert.That(machine.Ne2000.Chip.Started, Is.False, "the read put the chip in reset");
            machine.Bus.WriteIO(Io + 0x1F, value);
            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x80, Is.EqualTo(0x80), "RST");
            Assert.That(machine.Bus.ReadIO(Io) & 0x3F, Is.EqualTo(0x21), "CR: STP and RD2 (data sheet page 29)");
            machine.Dispose();
        }

        [Test]
        public void Prom_reads_doubled_with_5757h_at_1eh()
        {
            // AN-887 figure 7 and section 3.2: a byte-wide remote read of 32 bytes from 0000h gives
            // each PROM byte twice, the station address first and 57h 57h last; read as a word in
            // word mode, the word at 1Eh is 5757h.
            PcAt286Machine machine = FittedWithKnownMac();
            ResetCard(machine);
            machine.Bus.WriteIO(Io, 0x21);
            machine.Bus.WriteIO(Io + 0x0E, 0x48);
            RemoteRead(machine, 0x0000, 32);
            byte[] prom = new byte[32];
            for (int i = 0; i < 32; i++)
            {
                prom[i] = machine.Bus.ReadIO(Io + 0x10);
            }
            for (int i = 0; i < 6; i++)
            {
                Assert.That(prom[2 * i], Is.EqualTo(KnownMac[i]), "byte " + (2 * i));
                Assert.That(prom[2 * i + 1], Is.EqualTo(KnownMac[i]), "byte " + (2 * i + 1));
            }
            Assert.That(prom[28], Is.EqualTo(0x57));
            Assert.That(prom[29], Is.EqualTo(0x57));
            Assert.That(prom[30], Is.EqualTo(0x57));
            Assert.That(prom[31], Is.EqualTo(0x57));
            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x40, Is.EqualTo(0x40), "RDC");

            machine.Bus.WriteIO(Io + 0x0E, 0x49);
            RemoteRead(machine, 0x001E, 2);
            Assert.That(machine.Bus.ReadIO16(Io + 0x10), Is.EqualTo(0x5757));
            machine.Dispose();
        }

        [Test]
        public void Custom_mac_goes_into_the_prom()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--ne2000=true", "--ne2000-mac=custom:00:00:D8:12:34:56" });
            byte[] want = { 0x00, 0x00, 0xD8, 0x12, 0x34, 0x56 };
            for (int i = 0; i < 6; i++)
            {
                Assert.That(machine.Ne2000.PeekLocal((ushort)(2 * i)), Is.EqualTo(want[i]));
            }
            machine.Dispose();
        }

        [Test]
        public void Buffer_ram_is_at_4000h_with_an_alias_at_c000h()
        {
            // AN-887 figure 6: address bit 14 selects the 16 KB RAM, which repeats at C000h; the
            // PROM below it takes no writes.
            PcAt286Machine machine = FittedWithKnownMac();
            ResetCard(machine);
            machine.Bus.WriteIO(Io + 0x0E, 0x49);
            machine.Bus.WriteIO(Io, 0x22);
            RemoteWrite(machine, 0x4000, 4);
            machine.Bus.WriteIO16(Io + 0x10, 0x1234);
            machine.Bus.WriteIO16(Io + 0x10, 0x5678);
            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x40, Is.EqualTo(0x40), "RDC after the write");
            machine.Bus.WriteIO(Io + 0x07, 0x40);

            RemoteRead(machine, 0xC000, 4);
            Assert.That(machine.Bus.ReadIO16(Io + 0x10), Is.EqualTo(0x1234));
            Assert.That(machine.Bus.ReadIO16(Io + 0x10), Is.EqualTo(0x5678));

            RemoteWrite(machine, 0x0000, 2);
            machine.Bus.WriteIO16(Io + 0x10, 0xFFFF);
            Assert.That(machine.Ne2000.PeekLocal(0x0000), Is.EqualTo(KnownMac[0]), "the PROM takes no write");
            machine.Dispose();
        }

        [Test]
        public void Frame_from_the_host_network_reaches_the_ring_and_raises_irq_9()
        {
            PcAt286Machine machine = Fitted();
            TestBackend backend = new TestBackend();
            machine.Ethernet.SetBackend(backend);
            machine.Ethernet.Start();
            InitPics(machine);
            StartCard(machine);
            machine.Bus.WriteIO(Io + 0x0F, 0x01);

            byte[] frame = Frame(machine.Ne2000.StationAddress, 60);
            backend.Push(frame);
            machine.DeviceScheduler!.ProcessTicks(20000);

            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x01, Is.EqualTo(0x01), "ISR PRX");
            Assert.That(ReadSlaveIrr(machine) & 0x02, Is.EqualTo(0x02), "IRQ 9 (slave line 1) requested");

            // The packet as a driver reads it: header then data, one word per 16-bit IN.
            machine.Bus.WriteIO(Io + 0x0E, 0x49);
            RemoteRead(machine, (Pstart + 1) << 8, 64);
            ushort first = machine.Bus.ReadIO16(Io + 0x10);
            ushort count = machine.Bus.ReadIO16(Io + 0x10);
            Assert.That(first & 0xFF, Is.EqualTo(0x01), "RSR PRX");
            Assert.That(first >> 8, Is.EqualTo(Pstart + 2), "next page");
            Assert.That(count, Is.EqualTo(64), "byte count with the CRC");
            for (int i = 0; i < 60; i += 2)
            {
                ushort w = machine.Bus.ReadIO16(Io + 0x10);
                Assert.That(w & 0xFF, Is.EqualTo(frame[i]), "byte " + i);
                Assert.That(w >> 8, Is.EqualTo(frame[i + 1]), "byte " + (i + 1));
            }

            machine.Bus.WriteIO(Io + 0x07, 0x01);
            Assert.That(ReadSlaveIrr(machine) & 0x02, Is.EqualTo(0), "IRQ 9 drops when PRX is cleared");
            machine.Dispose();
        }

        [Test]
        public void Transmitted_frame_reaches_the_host_network()
        {
            PcAt286Machine machine = Fitted();
            TestBackend backend = new TestBackend();
            machine.Ethernet.SetBackend(backend);
            machine.Ethernet.Start();
            StartCard(machine);

            byte[] frame = Frame(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, 60);
            machine.Bus.WriteIO(Io + 0x0E, 0x49);
            RemoteWrite(machine, 0x4000, 60);
            for (int i = 0; i < 60; i += 2)
            {
                machine.Bus.WriteIO16(Io + 0x10, (ushort)(frame[i] | (frame[i + 1] << 8)));
            }
            machine.Bus.WriteIO(Io + 0x04, 0x40);
            machine.Bus.WriteIO(Io + 0x05, 60);
            machine.Bus.WriteIO(Io + 0x06, 0);
            machine.Bus.WriteIO(Io, 0x26);
            machine.DeviceScheduler!.ProcessTicks(20000);

            Assert.That(backend.Sent.Count, Is.EqualTo(1));
            Assert.That(backend.Sent[0], Is.EqualTo(frame));
            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x02, Is.EqualTo(0x02), "ISR PTX");
            machine.Dispose();
        }

        // ── Helpers ──

        private static PcAt286Machine Fitted()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--ne2000=true" });
            Assert.That(machine.Ne2000.Fitted, Is.True);
            return machine;
        }

        private static PcAt286Machine FittedWithKnownMac()
        {
            PcAt286Machine machine = Fitted();
            machine.ConfigureFromArgs(new[] { "--ne2000-mac=custom:00:00:1B:12:34:56" });
            return machine;
        }

        [Test]
        public void Os2_ne2000_driver_prom_read_in_word_mode_with_byte_reads_ends_with_rdc()
        {
            // The exact port sequence the OS/2 NDIS driver NE2000.OS2 (Eagle Technology, 1993)
            // sends at load, recorded 2026-11-19: stop, start, stop, a write to the reset port
            // with no read before it, DCR 59h (word transfers), TCR 02h, a remote read of 20h
            // bytes from 0000h, then BYTE reads of the even data port until it sees the 57h signature,
            // which is the 15th of the 16 words (code at file offset 7B0Ah of NE2000.OS2 from the
            // Warp Connect CD), then ISR polled for RDC.
            // The driver prints "DMA failed in reading PROM" when RDC does not come.
            PcAt286Machine machine = FittedWithKnownMac();
            machine.Bus.WriteIO(Io, 0x21);
            machine.Bus.WriteIO(Io, 0x22);
            machine.Bus.WriteIO(Io, 0x21);
            machine.Bus.ReadIO(Io);
            machine.Bus.WriteIO(Io + 0x1F, 0x00);
            machine.Bus.WriteIO(Io, 0x21);
            machine.Bus.ReadIO(Io);
            machine.Bus.WriteIO(Io + 0x0E, 0x59);
            machine.Bus.WriteIO(Io + 0x0D, 0x02);
            RemoteRead(machine, 0x0000, 0x20);
            byte[] got = new byte[15];
            for (int i = 0; i < 15; i++)
            {
                got[i] = machine.Bus.ReadIO(Io + 0x10);
            }
            TestContext.Out.WriteLine(BitConverter.ToString(got));
            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x40, Is.EqualTo(0x40), "RDC once the 16th word is fetched, with it still unread");
            machine.Dispose();
        }

        // The board reset as drivers do it: read the reset port, write the value back.
        private static void ResetCard(PcAt286Machine machine)
        {
            byte value = machine.Bus.ReadIO(Io + 0x1F);
            machine.Bus.WriteIO(Io + 0x1F, value);
        }

        // The DP8390 initialisation sequence of its data sheet (page 29) in word mode, then start.
        private static void StartCard(PcAt286Machine machine)
        {
            ResetCard(machine);
            machine.Bus.WriteIO(Io, 0x21);
            machine.Bus.WriteIO(Io + 0x0E, 0x49);
            machine.Bus.WriteIO(Io + 0x0A, 0);
            machine.Bus.WriteIO(Io + 0x0B, 0);
            machine.Bus.WriteIO(Io + 0x0C, 0x04);
            machine.Bus.WriteIO(Io + 0x0D, 0x02);
            machine.Bus.WriteIO(Io + 0x01, Pstart);
            machine.Bus.WriteIO(Io + 0x03, Pstart);
            machine.Bus.WriteIO(Io + 0x02, Pstop);
            machine.Bus.WriteIO(Io + 0x07, 0xFF);
            machine.Bus.WriteIO(Io + 0x0F, 0x00);
            machine.Bus.WriteIO(Io, 0x61);
            for (int i = 0; i < 6; i++)
            {
                machine.Bus.WriteIO((ushort)(Io + 1 + i), machine.Ne2000.StationAddress[i]);
            }
            machine.Bus.WriteIO(Io + 0x07, Pstart + 1);
            machine.Bus.WriteIO(Io, 0x22);
            machine.Bus.WriteIO(Io + 0x0D, 0x00);
        }

        private static void RemoteRead(PcAt286Machine machine, int address, int count)
        {
            SetRemote(machine, address, count);
            machine.Bus.WriteIO(Io, 0x0A);
        }

        private static void RemoteWrite(PcAt286Machine machine, int address, int count)
        {
            SetRemote(machine, address, count);
            machine.Bus.WriteIO(Io, 0x12);
        }

        private static void SetRemote(PcAt286Machine machine, int address, int count)
        {
            machine.Bus.WriteIO(Io + 0x08, (byte)address);
            machine.Bus.WriteIO(Io + 0x09, (byte)(address >> 8));
            machine.Bus.WriteIO(Io + 0x0A, (byte)count);
            machine.Bus.WriteIO(Io + 0x0B, (byte)(count >> 8));
        }

        // Both 8259s as an AT BIOS sets them: vectors 08h and 70h, cascade on line 2, nothing
        // masked.
        private static void InitPics(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
            machine.Bus.WriteIO(0xA0, 0x11);
            machine.Bus.WriteIO(0xA1, 0x70);
            machine.Bus.WriteIO(0xA1, 0x02);
            machine.Bus.WriteIO(0xA1, 0x01);
            machine.Bus.WriteIO(0xA1, 0x00);
        }

        // The slave 8259's interrupt request register (OCW3 "read IRR").
        private static int ReadSlaveIrr(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0xA0, 0x0A);
            return machine.Bus.ReadIO(0xA0);
        }

        private static byte[] Frame(byte[] destination, int length)
        {
            byte[] f = new byte[length];
            Array.Copy(destination, f, 6);
            f[6] = 0x02;
            f[11] = 0x01;
            f[12] = 0x08;
            f[13] = 0x00;
            for (int i = 14; i < length; i++)
            {
                f[i] = (byte)(i * 5 + 1);
            }
            return f;
        }

        // A host network that records what it is sent and hands frames in on request.
        private sealed class TestBackend : IEthernetBackend
        {
            public readonly List<byte[]> Sent = new List<byte[]>();

            public event EthernetFrameHandler? OnFrameReceived;

            public bool IsRunning { get; private set; }

            public void Send(byte[] frame, int offset, int length)
            {
                byte[] copy = new byte[length];
                Array.Copy(frame, offset, copy, 0, length);
                Sent.Add(copy);
            }

            public void Poll()
            {
            }

            public void Start() => IsRunning = true;

            public void Stop() => IsRunning = false;

            public void Push(byte[] frame) => OnFrameReceived?.Invoke(frame, 0, frame.Length);
        }
    }
}
