//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Chips.NationalSemi.Tests
{
    /// <summary>
    /// The DP8390 at register level, against National's DP8390D data sheet (July 1995). Page
    /// numbers are that document's. The chip's local bus reaches a 64 KB array; the receive
    /// ring and the transmit buffer sit where an NE2000's 16 KB of RAM is (pages 40h-7Fh).
    /// </summary>
    [TestFixture]
    public class Dp8390Tests
    {
        // The ring used by most tests, the transmit page and the station address.
        private const byte Pstart = 0x46;
        private const byte Pstop = 0x60;
        private const byte TxPage = 0x40;
        private static readonly byte[] Mac = { 0x02, 0x00, 0x00, 0x4E, 0x20, 0x00 };

        [Test]
        public void Power_on_reset_applies_the_reset_table()
        {
            // Page 29: CR has STP and RD2 set; ISR has RST; IMR is 0; DCR has LAS.
            Bench b = new Bench();

            Assert.That(b.R(0x00), Is.EqualTo(0x21));
            Assert.That(b.R(0x07), Is.EqualTo(0x80));
            b.W(0x00, 0xA1);
            Assert.That(b.R(0x0F), Is.EqualTo(0x00), "IMR");
            Assert.That(b.R(0x0E) & 0x04, Is.EqualTo(0x04), "DCR LAS");
            Assert.That(b.Chip.Started, Is.False);
        }

        [Test]
        public void Start_clears_rst_and_stop_sets_it_again()
        {
            // Page 20: RST is set when the chip enters the reset state and cleared by a start
            // command.
            Bench b = new Bench();
            b.W(0x00, 0x22);
            Assert.That(b.R(0x07) & 0x80, Is.EqualTo(0));
            Assert.That(b.Chip.Started, Is.True);

            b.W(0x00, 0x21);
            Assert.That(b.R(0x07) & 0x80, Is.EqualTo(0x80));
            Assert.That(b.Chip.Started, Is.False);
        }

        [Test]
        public void Page_select_chooses_the_register_page()
        {
            // Pages 17-18: offset 01h is PSTART when written on page 0, PAR0 on page 1, and
            // reads back as PSTART only on page 2 (page 0 reads CLDA0 there).
            Bench b = new Bench();
            b.W(0x01, 0x46);
            b.W(0x00, 0x61);
            b.W(0x01, 0xAB);
            Assert.That(b.R(0x01), Is.EqualTo(0xAB), "PAR0 on page 1");
            b.W(0x00, 0xA1);
            Assert.That(b.R(0x01), Is.EqualTo(0x46), "PSTART on page 2");
            Assert.That(b.R(0x00) >> 6, Is.EqualTo(2), "PS1 PS0 read back");
        }

        [Test]
        public void The_controller_reports_the_par_address_none_before_and_a_new_one_after_a_rewrite()
        {
            // The machine's Ethernet manager reads this to tell a pcap backend which unicast
            // frames are the card's before the card has sent anything. PAR0-PAR5 are offsets
            // 01h-06h on page 1 (pages 17-18).
            Bench b = new Bench();
            Dp8390EthernetController nic = new Dp8390EthernetController("ne2000", b.Chip);
            Span<byte> mac = stackalloc byte[6];
            Assert.That(nic.TryGetStationAddress(mac), Is.False, "no address before the driver writes PAR");

            byte[] first = { 0x00, 0x00, 0xE8, 0x11, 0x22, 0x33 };
            b.W(0x00, 0x61);
            for (int i = 0; i < 6; i++)
            {
                b.W(1 + i, first[i]);
            }
            Assert.That(nic.TryGetStationAddress(mac), Is.True);
            Assert.That(mac.ToArray(), Is.EqualTo(first));

            b.W(0x06, 0x99);
            Assert.That(nic.TryGetStationAddress(mac), Is.True);
            Assert.That(mac[5], Is.EqualTo(0x99), "a driver that rewrites PAR is followed");
        }

        [Test]
        public void Page_2_writes_reach_page_2_registers_only()
        {
            // Page 18: on page 2, write address 03h is the remote next packet pointer; page 0's
            // BNRY at the same address is left alone.
            Bench b = new Bench();
            b.W(0x03, 0x46);
            b.W(0x00, 0xA1);
            b.W(0x03, 0x55);
            Assert.That(b.R(0x03), Is.EqualTo(0x55), "remote next packet pointer");
            b.W(0x00, 0x21);
            Assert.That(b.R(0x03), Is.EqualTo(0x46), "BNRY unchanged");
        }

        [Test]
        public void Remote_write_stores_bytes_and_counts_down_to_rdc()
        {
            // Page 13: the remote DMA moves RBCR bytes from RSAR; RDC is set at the end, and the
            // CRDA registers show the address the DMA reached (page 28).
            Bench b = Bench.Started();
            b.W(0x08, 0x00);
            b.W(0x09, 0x50);
            b.W(0x0A, 0x03);
            b.W(0x0B, 0x00);
            b.W(0x00, 0x12);

            b.Chip.WriteRemoteDma(0x11);
            b.Chip.WriteRemoteDma(0x22);
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0), "no RDC before the last byte");
            b.Chip.WriteRemoteDma(0x33);

            Assert.That(b.Mem[0x5000], Is.EqualTo(0x11));
            Assert.That(b.Mem[0x5001], Is.EqualTo(0x22));
            Assert.That(b.Mem[0x5002], Is.EqualTo(0x33));
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0x40), "RDC");
            Assert.That(b.R(0x08) | (b.R(0x09) << 8), Is.EqualTo(0x5003), "CRDA");

            // The DMA has ended: a fourth write does not reach memory.
            b.Chip.WriteRemoteDma(0x44);
            Assert.That(b.Mem[0x5003], Is.EqualTo(0x00));
        }

        [Test]
        public void Remote_read_returns_bytes_in_order_and_sets_rdc()
        {
            Bench b = Bench.Started();
            b.Mem[0x5000] = 0xA1;
            b.Mem[0x5001] = 0xB2;
            b.SetRemote(0x5000, 2);
            b.W(0x00, 0x0A);

            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0xA1));
            // Taking A1 makes the chip fetch B2, the last transfer: the byte count reaches zero
            // and the DMA is terminated (page 13, "Remote Read"), so RDC is set while B2 still
            // waits at the port. (This line asserted no RDC until 2026-11-19; that was the old
            // model, which waited for the host to take the last byte, against the page 13 text.)
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0x40));
            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0xB2));
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0x40));
        }

        [Test]
        public void Remote_read_in_word_mode_moves_a_word_per_transfer()
        {
            // Page 22, WTS: word-wide transfers; page 28: the address goes up by two.
            Bench b = Bench.Started(dcr: 0x49);
            b.Mem[0x5000] = 0x34;
            b.Mem[0x5001] = 0x12;
            b.Mem[0x5002] = 0x78;
            b.Mem[0x5003] = 0x56;
            b.SetRemote(0x5000, 4);
            b.W(0x00, 0x0A);

            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0x1234));
            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0x5678));
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0x40));
            Assert.That(b.R(0x08) | (b.R(0x09) << 8), Is.EqualTo(0x5004));
        }

        [Test]
        public void Remote_dma_with_a_zero_count_completes_at_once()
        {
            // Page 21 note: the DMA completes immediately if the byte count was not loaded.
            Bench b = Bench.Started();
            b.SetRemote(0x5000, 0);
            b.W(0x00, 0x12);
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0x40));
        }

        [Test]
        public void Remote_command_given_while_stopped_waits_for_start()
        {
            // Page 10, step 7: START is necessary to activate the remote DMA channel.
            Bench b = new Bench();
            b.Mem[0x5000] = 0x5A;
            b.SetRemote(0x5000, 1);
            b.W(0x00, 0x09);
            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0x00), "nothing fetched while stopped");
            b.W(0x00, 0x0A);
            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0x5A));
        }

        [Test]
        public void Received_packet_gets_its_header_and_moves_curr()
        {
            // Pages 10-11: status, next page, byte count; the count is the bytes after the SFD,
            // so a 60-byte frame counts 64 with its CRC.
            Bench b = Bench.Started();
            byte[] frame = Frame(Mac, 60);

            b.Deliver(frame);

            int header = (Pstart + 1) << 8;
            Assert.That(b.Mem[header], Is.EqualTo(0x01), "RSR PRX");
            Assert.That(b.Mem[header + 1], Is.EqualTo(Pstart + 2), "next page");
            Assert.That(b.Mem[header + 2] | (b.Mem[header + 3] << 8), Is.EqualTo(64), "byte count");
            for (int i = 0; i < frame.Length; i++)
            {
                Assert.That(b.Mem[header + 4 + i], Is.EqualTo(frame[i]), "byte " + i);
            }
            Assert.That(b.Curr(), Is.EqualTo(Pstart + 2));
            Assert.That(b.R(0x07) & 0x01, Is.EqualTo(0x01), "ISR PRX");
            Assert.That(b.R(0x0C), Is.EqualTo(0x01), "RSR");
        }

        [Test]
        public void Received_crc_is_the_ieee_frame_check_sequence()
        {
            // Page 3: the AUTODIN II polynomial. The expected value is CRC-32 of bytes 0-59,
            // worked out separately with zlib's crc32: B0EC7FEEh.
            byte[] data = new byte[60];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)i;
            }
            Assert.That(Dp8390Crc.FrameCheck(data), Is.EqualTo(0xB0EC7FEEu));

            // The 4 bytes stored after a received frame are that sequence, low byte first.
            Bench b = Bench.Started(rcr: 0x10);
            b.Deliver(data);
            int at = ((Pstart + 1) << 8) + 4 + 60;
            uint stored = (uint)(b.Mem[at] | (b.Mem[at + 1] << 8) | (b.Mem[at + 2] << 16) | (b.Mem[at + 3] << 24));
            Assert.That(stored, Is.EqualTo(0xB0EC7FEEu));
        }

        [Test]
        public void Ring_wraps_from_pstop_to_pstart()
        {
            // Page 8: on reaching PSTOP the DMA goes on at PSTART.
            Bench b = Bench.Started();
            b.SetCurr(Pstop - 1);
            b.W(0x03, 0x50);
            byte[] frame = Frame(Mac, 300);

            b.Deliver(frame);

            int header = (Pstop - 1) << 8;
            Assert.That(b.Mem[header], Is.EqualTo(0x01));
            Assert.That(b.Mem[header + 1], Is.EqualTo(Pstart + 1), "next page after the wrap");
            Assert.That(b.Mem[header + 2] | (b.Mem[header + 3] << 8), Is.EqualTo(304));
            // The first page holds 252 data bytes after the header; byte 252 is at PSTART.
            Assert.That(b.Mem[header + 255], Is.EqualTo(frame[251]));
            Assert.That(b.Mem[Pstart << 8], Is.EqualTo(frame[252]));
            Assert.That(b.Mem[Pstop << 8], Is.EqualTo(0x00), "nothing written at PSTOP");
            Assert.That(b.Curr(), Is.EqualTo(Pstart + 1));
        }

        [Test]
        public void Ring_overflow_at_bnry_drops_the_packet_and_sets_ovw()
        {
            // Page 9: the DMA aborts on reaching BNRY; OVW and RST are set (page 20), the packet
            // is missed (RSR MPA, CNTR2) and CURR stays.
            Bench b = Bench.Started();
            b.W(0x03, Pstart + 2);
            b.Deliver(Frame(Mac, 300));

            Assert.That(b.R(0x07) & 0x90, Is.EqualTo(0x90), "OVW and RST");
            Assert.That(b.R(0x07) & 0x01, Is.EqualTo(0), "no PRX");
            Assert.That(b.Curr(), Is.EqualTo(Pstart + 1));
            Assert.That(b.R(0x0C) & 0x10, Is.EqualTo(0x10), "RSR MPA");
            Assert.That(b.R(0x0F), Is.EqualTo(1), "CNTR2");
            Assert.That(b.Mem[(Pstart + 1) << 8], Is.EqualTo(0x00), "no header written");

            // Page 20: RST clears once packets have been removed (BNRY moved).
            b.W(0x03, Pstart + 3);
            Assert.That(b.R(0x07) & 0x80, Is.EqualTo(0));
        }

        [Test]
        public void Packet_for_another_station_is_rejected()
        {
            Bench b = Bench.Started();
            b.Deliver(Frame(new byte[] { 0x02, 0x00, 0x00, 0x4E, 0x20, 0x01 }, 60));
            Assert.That(b.R(0x07) & 0x01, Is.EqualTo(0));
            Assert.That(b.Curr(), Is.EqualTo(Pstart + 1));
        }

        [Test]
        public void Promiscuous_mode_takes_every_physical_address()
        {
            // Page 25, RCR PRO.
            Bench b = Bench.Started(rcr: 0x10);
            b.Deliver(Frame(new byte[] { 0x02, 0x00, 0x00, 0x4E, 0x20, 0x01 }, 60));
            Assert.That(b.R(0x07) & 0x01, Is.EqualTo(0x01));
        }

        [Test]
        public void Broadcast_needs_ab_and_reports_phy()
        {
            // Page 25, RCR AB; page 26, RSR PHY set for a multicast or broadcast address.
            byte[] all = { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
            Bench off = Bench.Started();
            off.Deliver(Frame(all, 60));
            Assert.That(off.R(0x07) & 0x01, Is.EqualTo(0), "AB = 0 rejects");

            Bench on = Bench.Started(rcr: 0x04);
            on.Deliver(Frame(all, 60));
            Assert.That(on.R(0x07) & 0x01, Is.EqualTo(0x01), "AB = 1 accepts");
            Assert.That(on.Mem[(Pstart + 1) << 8], Is.EqualTo(0x21), "header RSR PRX and PHY");
        }

        [Test]
        public void Multicast_passes_only_through_its_hash_bit()
        {
            // Page 28: the top 6 bits of the CRC of the destination pick a MAR bit. For
            // 01:00:5E:00:00:01 that is bit 31 (worked out separately with zlib's crc32: the
            // low 6 bits of the complemented CRC, bit-reversed), so MAR3 bit 7.
            byte[] group = { 0x01, 0x00, 0x5E, 0x00, 0x00, 0x01 };
            Assert.That(Dp8390Crc.MulticastHash(group), Is.EqualTo(31));

            Bench clear = Bench.Started(rcr: 0x08);
            clear.Deliver(Frame(group, 60));
            Assert.That(clear.R(0x07) & 0x01, Is.EqualTo(0), "hash bit clear");

            Bench set = Bench.Started(rcr: 0x08);
            set.W(0x00, 0x62);
            set.W(0x0B, 0x80);
            set.W(0x00, 0x22);
            set.Deliver(Frame(group, 60));
            Assert.That(set.R(0x07) & 0x01, Is.EqualTo(0x01), "hash bit set");

            Bench noAm = Bench.Started(rcr: 0x00);
            noAm.W(0x00, 0x62);
            noAm.W(0x0B, 0x80);
            noAm.W(0x00, 0x22);
            noAm.Deliver(Frame(group, 60));
            Assert.That(noAm.R(0x07) & 0x01, Is.EqualTo(0), "AM = 0 rejects");
        }

        [Test]
        public void Runt_is_dropped_unless_ar_is_set()
        {
            // Page 25, RCR AR: packets under 64 bytes are rejected unless AR is set.
            Bench drop = Bench.Started();
            drop.Deliver(Frame(Mac, 20));
            Assert.That(drop.R(0x07) & 0x01, Is.EqualTo(0));
            Assert.That(drop.Curr(), Is.EqualTo(Pstart + 1));

            Bench keep = Bench.Started(rcr: 0x02);
            keep.Deliver(Frame(Mac, 20));
            Assert.That(keep.R(0x07) & 0x01, Is.EqualTo(0x01));
            int header = (Pstart + 1) << 8;
            Assert.That(keep.Mem[header + 2], Is.EqualTo(24));
        }

        [Test]
        public void Monitor_mode_counts_but_stores_nothing()
        {
            // Page 25, RCR MON: checked and counted in CNTR2, not buffered.
            Bench b = Bench.Started(rcr: 0x20);
            b.Deliver(Frame(Mac, 60));
            Assert.That(b.R(0x0F), Is.EqualTo(1));
            Assert.That(b.Curr(), Is.EqualTo(Pstart + 1));
            Assert.That(b.Mem[(Pstart + 1) << 8], Is.EqualTo(0));
            Assert.That(b.R(0x0C) & 0x40, Is.EqualTo(0x40), "RSR DIS");
        }

        [Test]
        public void Counters_stop_at_192_set_cnt_and_clear_on_read()
        {
            // Page 29: the counters stop at 192 and CNT is set when the top bit is set.
            Bench b = Bench.Started(rcr: 0x20);
            for (int i = 0; i < 127; i++)
            {
                b.Deliver(Frame(Mac, 60));
            }
            Assert.That(b.R(0x07) & 0x20, Is.EqualTo(0), "no CNT at 127");
            b.Deliver(Frame(Mac, 60));
            Assert.That(b.R(0x07) & 0x20, Is.EqualTo(0x20), "CNT at 128");
            for (int i = 0; i < 70; i++)
            {
                b.Deliver(Frame(Mac, 60));
            }
            Assert.That(b.Chip.PeekRegister(0x0F), Is.EqualTo(0xC0), "peek");
            Assert.That(b.Chip.PeekRegister(0x0F), Is.EqualTo(0xC0), "peek does not clear");
            Assert.That(b.R(0x0F), Is.EqualTo(0xC0), "read");
            Assert.That(b.R(0x0F), Is.EqualTo(0x00), "a read clears");
        }

        [Test]
        public void Transmit_sends_the_buffer_and_sets_ptx()
        {
            // Page 12: TBCR bytes from page TPSR; the CRC is added (TCR CRC = 0) and stripped for
            // the host network. TSR 03h is the normal result (page 32, the coax row).
            Bench b = Bench.Started();
            byte[] frame = Frame(new byte[] { 0x02, 0x11, 0x22, 0x33, 0x44, 0x55 }, 60);
            Array.Copy(frame, 0, b.Mem, TxPage << 8, frame.Length);
            b.W(0x04, TxPage);
            b.W(0x05, 60);
            b.W(0x06, 0);
            b.W(0x00, 0x26);
            Assert.That(b.R(0x00) & 0x04, Is.EqualTo(0x04), "TXP while sending");

            b.Run(60 + 4 + 8 + 12);

            Assert.That(b.Sent.Count, Is.EqualTo(1));
            Assert.That(b.Sent[0], Is.EqualTo(frame));
            Assert.That(b.R(0x04), Is.EqualTo(0x03), "TSR");
            Assert.That(b.R(0x07) & 0x02, Is.EqualTo(0x02), "ISR PTX");
            Assert.That(b.R(0x00) & 0x04, Is.EqualTo(0), "TXP cleared");
        }

        [Test]
        public void Transmit_with_crc_inhibited_strips_the_software_crc()
        {
            Bench b = Bench.Started();
            byte[] frame = Frame(new byte[] { 0x02, 0x11, 0x22, 0x33, 0x44, 0x55 }, 64);
            Array.Copy(frame, 0, b.Mem, TxPage << 8, frame.Length);
            b.W(0x0D, 0x01);
            b.W(0x04, TxPage);
            b.W(0x05, 64);
            b.W(0x06, 0);
            b.W(0x00, 0x26);
            b.Run(64 + 8 + 12);

            Assert.That(b.Sent.Count, Is.EqualTo(1));
            Assert.That(b.Sent[0].Length, Is.EqualTo(60));
        }

        [Test]
        public void Internal_loopback_gives_the_data_sheet_results()
        {
            // Pages 30-32: internal loopback (TCR 02h) with the CRC appended gives TSR 53h, RSR 02h
            // and ISR 02h; nothing goes out on the wire; the FIFO ends with the byte count low,
            // high, high.
            Bench b = Bench.Started(dcr: 0x40);
            byte[] frame = Frame(Mac, 20);
            Array.Copy(frame, 0, b.Mem, TxPage << 8, frame.Length);
            b.W(0x0D, 0x02);
            b.W(0x07, 0xFF);
            b.W(0x04, TxPage);
            b.W(0x05, 20);
            b.W(0x06, 0);
            b.W(0x00, 0x26);
            b.Run(20 + 4 + 8 + 12);

            Assert.That(b.Sent.Count, Is.EqualTo(0));
            Assert.That(b.R(0x04), Is.EqualTo(0x53), "TSR");
            Assert.That(b.R(0x0C), Is.EqualTo(0x02), "RSR");
            Assert.That(b.R(0x07), Is.EqualTo(0x02), "ISR");
            // 24 bytes went through the 8-location FIFO; the count follows the last byte, so it
            // sits at locations 0, 1 and 2.
            Assert.That(b.R(0x06), Is.EqualTo(24));
            Assert.That(b.R(0x06), Is.EqualTo(0));
            Assert.That(b.R(0x06), Is.EqualTo(0));
        }

        [Test]
        public void Loopback_with_a_good_software_crc_reports_prx()
        {
            // Page 32, address recognition test A: TCR 03h, a good CRC, a matching address:
            // RSR 01h.
            Bench b = Bench.Started(dcr: 0x40);
            byte[] data = Frame(Mac, 20);
            uint fcs = Dp8390Crc.FrameCheck(data);
            Array.Copy(data, 0, b.Mem, TxPage << 8, 20);
            b.Mem[(TxPage << 8) + 20] = (byte)fcs;
            b.Mem[(TxPage << 8) + 21] = (byte)(fcs >> 8);
            b.Mem[(TxPage << 8) + 22] = (byte)(fcs >> 16);
            b.Mem[(TxPage << 8) + 23] = (byte)(fcs >> 24);
            b.W(0x0D, 0x03);
            b.W(0x04, TxPage);
            b.W(0x05, 24);
            b.W(0x06, 0);
            b.W(0x00, 0x26);
            b.Run(24 + 8 + 12);
            Assert.That(b.R(0x0C), Is.EqualTo(0x01));
        }

        [Test]
        public void Interrupt_pin_follows_isr_and_imr()
        {
            // Page 20-21: INT is active while an ISR bit with its IMR bit set is set; writing a 1
            // to the ISR bit clears it.
            Bench b = Bench.Started();
            b.Deliver(Frame(Mac, 60));
            Assert.That(b.Chip.InterruptAsserted, Is.False, "masked");

            b.W(0x0F, 0x01);
            Assert.That(b.Chip.InterruptAsserted, Is.True);
            Assert.That(b.Irq, Is.True);

            b.W(0x07, 0x01);
            Assert.That(b.Chip.InterruptAsserted, Is.False);
            Assert.That(b.Irq, Is.False);
        }

        [Test]
        public void Rst_never_interrupts()
        {
            Bench b = new Bench();
            b.W(0x0F, 0x7F);
            Assert.That(b.R(0x07) & 0x80, Is.EqualTo(0x80));
            Assert.That(b.Chip.InterruptAsserted, Is.False);
        }

        [Test]
        public void Send_packet_reads_the_packet_at_bnry_and_moves_bnry()
        {
            // Page 15: the DMA starts at BNRY with the count from the header, and BNRY moves to
            // the next packet when it is done. DCR AR enables it; RBCR1 must hold 0Fh (note 1).
            Bench b = Bench.Started(dcr: 0x58);
            b.W(0x03, Pstart + 1);
            byte[] first = Frame(Mac, 60);
            b.Deliver(first);
            b.Deliver(Frame(Mac, 70));
            Assert.That(b.Curr(), Is.EqualTo(Pstart + 3));

            b.W(0x0B, 0x0F);
            b.W(0x00, 0x1A);
            byte[] got = new byte[64];
            for (int i = 0; i < got.Length; i++)
            {
                got[i] = (byte)b.Chip.ReadRemoteDma();
            }
            Assert.That(got[0], Is.EqualTo(0x01), "header RSR");
            Assert.That(got[1], Is.EqualTo(Pstart + 2), "header next page");
            for (int i = 0; i < 60; i++)
            {
                Assert.That(got[4 + i], Is.EqualTo(first[i]), "byte " + i);
            }
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0x40), "RDC");
            Assert.That(b.R(0x03), Is.EqualTo(Pstart + 2), "BNRY");
        }

        [Test]
        public void Stop_during_transmit_waits_for_the_packet()
        {
            // Page 19, STP: a transmission in progress continues to completion before the reset
            // state is entered.
            Bench b = Bench.Started();
            Array.Copy(Frame(Mac, 60), 0, b.Mem, TxPage << 8, 60);
            b.W(0x04, TxPage);
            b.W(0x05, 60);
            b.W(0x06, 0);
            b.W(0x00, 0x26);
            b.Run(20);
            b.W(0x00, 0x21);
            Assert.That(b.R(0x07) & 0x80, Is.EqualTo(0), "not yet stopped");
            Assert.That(b.R(0x00) & 0x03, Is.EqualTo(0x03), "STP and STA both set");

            b.Run(100);
            Assert.That(b.Sent.Count, Is.EqualTo(1));
            Assert.That(b.R(0x07) & 0x82, Is.EqualTo(0x82), "RST and PTX");
            Assert.That(b.Chip.Started, Is.False);
        }

        [Test]
        public void Peek_has_no_side_effects()
        {
            Bench b = Bench.Started(rcr: 0x20);
            b.Deliver(Frame(Mac, 60));
            Assert.That(b.Chip.PeekIndirectRegister(0, (int)Dp8390Register.Cntr2), Is.EqualTo(1));
            Assert.That(b.Chip.PeekIndirectRegister(0, (int)Dp8390Register.Cntr2), Is.EqualTo(1));
            Assert.That(b.Chip.PeekIndirectRegister(0, (int)Dp8390Register.Pstart), Is.EqualTo(Pstart));
            Assert.That(b.Chip.PeekIndirectRegister(0, (int)Dp8390Register.Par0), Is.EqualTo(Mac[0]));
            Assert.That(b.R(0x0F), Is.EqualTo(1));
        }

        [Test]
        public void Cr_with_remote_bits_000_is_stored_as_written_and_leaves_a_running_remote_read_alone()
        {
            // RD = 000 is "Not Allowed" (page 19) and no National document defines it. The MINIX
            // 2.0.4 and ELKS 0.9.2 drivers treat it as "no operation" (MINIX dp8390.h CR_DM_NOP;
            // ELKS ne2k-asm.S line 827); chosen by Ronny 2026-11-16, not measured on a real chip:
            // the value is stored as written, the other bits act as normal, and a running remote
            // DMA is not started, aborted or completed.
            Bench b = Bench.Started();
            b.Mem[0x5000] = 0xA1;
            b.Mem[0x5001] = 0xB2;
            b.Mem[0x5002] = 0xC3;
            b.SetRemote(0x5000, 3);
            b.W(0x00, 0x0A);
            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0xA1));

            // MINIX's "page 0, nothing else" while the read runs.
            b.W(0x00, 0x00);
            Assert.That(b.R(0x00), Is.EqualTo(0x02), "CR: RD reads back 000, STA stays as before");
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0), "no RDC: the read was not completed or aborted");
            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0xB2), "the read goes on where it was");

            // ELKS's 42h: page 1 and STA take effect, the read still goes on.
            b.W(0x00, 0x42);
            Assert.That(b.R(0x00), Is.EqualTo(0x42), "CR reads back as written");
            Assert.That(b.R(0x07), Is.EqualTo(Pstart + 1), "page 1 is selected: address 07h is CURR");
            b.W(0x00, 0x02);
            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0xC3));
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0x40), "RDC after the last byte, as the read itself ends");
        }

        [Test]
        public void Cr_with_remote_bits_000_starts_nothing_and_stops_the_chip_on_stp()
        {
            // The same decision: no remote DMA starts from RD = 000, and STP in the same write
            // stops the chip as in any other write.
            Bench b = Bench.Started();
            b.Mem[0x5000] = 0x5A;
            b.SetRemote(0x5000, 1);
            b.W(0x00, 0x02);
            Assert.That(b.Chip.ReadRemoteDma(), Is.EqualTo(0x00), "no remote read was started");
            Assert.That(b.R(0x07) & 0x40, Is.EqualTo(0), "no RDC");
            Assert.That(b.R(0x08) | (b.R(0x09) << 8), Is.EqualTo(0x5000), "CRDA did not move");

            b.W(0x00, 0x01);
            Assert.That(b.Chip.Started, Is.False, "STP stopped the chip");
            Assert.That(b.R(0x00) & 0x38, Is.EqualTo(0), "RD reads back 000");
        }

        [Test]
        public void Transmit_with_remote_bits_000_sends_the_packet()
        {
            // MINIX starts every transmit with CR = 04h (CR_TXP alone, RD = 000).
            Bench b = Bench.Started();
            byte[] frame = Frame(new byte[] { 0x02, 0x11, 0x22, 0x33, 0x44, 0x55 }, 60);
            Array.Copy(frame, 0, b.Mem, TxPage << 8, frame.Length);
            b.W(0x04, TxPage);
            b.W(0x05, 60);
            b.W(0x06, 0);
            b.W(0x00, 0x04);
            Assert.That(b.R(0x00), Is.EqualTo(0x06), "TXP while sending, STA kept, RD 000");

            b.Run(60 + 4 + 8 + 12);

            Assert.That(b.Sent.Count, Is.EqualTo(1));
            Assert.That(b.Sent[0], Is.EqualTo(frame));
            Assert.That(b.R(0x07) & 0x02, Is.EqualTo(0x02), "ISR PTX");
        }

        [Test]
        public void Page_0_read_of_0Ah_returns_00h()
        {
            // Reserved for reads (page 17). No National document gives a value; 00h chosen by
            // Ronny 2026-11-16, not measured on a real chip. Load RBCR0 (the write register at
            // the same address) so a value that leaks through would show.
            Bench b = Bench.Started();
            b.W(0x0A, 0x5A);
            Assert.That(b.R(0x0A), Is.EqualTo(0x00));
        }

        [Test]
        public void Page_0_read_of_0Bh_returns_00h()
        {
            // Reserved for reads (page 17). No National document gives a value; 00h chosen by
            // Ronny 2026-11-16, not measured on a real chip. Linux 2.0.30's WD80x3 probe
            // (drivers/net/wd.c lines 119-120) reads it with CR = 21h (page 0, stopped). Load
            // RBCR1 (the write register at the same address) so a value that leaks through
            // would show.
            Bench b = new Bench();
            b.W(0x00, 0x21);
            b.W(0x0B, 0xA5);
            Assert.That(b.R(0x0B), Is.EqualTo(0x00), "stopped");

            Bench started = Bench.Started();
            started.W(0x0B, 0x5A);
            Assert.That(started.R(0x0B), Is.EqualTo(0x00), "started");
        }

        [Test]
        public void Things_not_built_throw()
        {
            Bench b = new Bench();
            b.W(0x00, 0xE1);
            Assert.Throws<NotSupportedException>(() => b.R(0x01), "page 3");
            b.W(0x00, 0x21);
            Assert.Throws<NotSupportedException>(() => b.R(0x06), "FIFO outside loopback");
            Assert.Throws<NotSupportedException>(() => b.W(0x00, 0x24), "TXP while stopped");
        }

        // ── Helpers ──

        // A frame to a destination: source 02:AA:BB:CC:DD:EE, type 0800h, then a count.
        private static byte[] Frame(byte[] destination, int length)
        {
            byte[] f = new byte[length];
            Array.Copy(destination, f, 6);
            byte[] source = { 0x02, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE };
            Array.Copy(source, 0, f, 6, Math.Min(6, length - 6));
            for (int i = 12; i < length; i++)
            {
                f[i] = (byte)(i * 7 + 3);
            }
            if (length > 13)
            {
                f[12] = 0x08;
                f[13] = 0x00;
            }
            return f;
        }

        // The chip on a 64 KB local bus, with what it sent and its INT pin.
        private sealed class Bench
        {
            public readonly byte[] Mem = new byte[65536];
            public readonly Dp8390 Chip;
            public readonly List<byte[]> Sent = new List<byte[]>();
            public bool Irq;

            public Bench()
            {
                Chip = new Dp8390("nic");
                Chip.LocalRead = ReadMem;
                Chip.LocalWrite = WriteMem;
                Chip.FrameTransmitted += OnSent;
                Chip.InterruptChanged += OnInterrupt;
            }

            // The initialisation sequence of page 29, then start with TCR back to normal.
            public static Bench Started(byte rcr = 0x00, byte dcr = 0x48)
            {
                Bench b = new Bench();
                b.W(0x00, 0x21);
                b.W(0x0E, dcr);
                b.W(0x0A, 0);
                b.W(0x0B, 0);
                b.W(0x0C, rcr);
                b.W(0x0D, 0x02);
                b.W(0x01, Pstart);
                b.W(0x03, Pstart);
                b.W(0x02, Pstop);
                b.W(0x07, 0xFF);
                b.W(0x0F, 0x00);
                b.W(0x00, 0x61);
                for (int i = 0; i < 6; i++)
                {
                    b.W(1 + i, Mac[i]);
                }
                b.W(0x07, Pstart + 1);
                for (int i = 0; i < 8; i++)
                {
                    b.W(0x08 + i, 0);
                }
                b.W(0x00, 0x22);
                b.W(0x0D, 0x00);
                return b;
            }

            public byte R(int offset) => Chip.ReadRegister(offset);

            public void W(int offset, int value) => Chip.WriteRegister(offset, (byte)value);

            public void Run(long byteTimes) => Chip.Clock(new SchedulerTick(0, 0, byteTimes));

            public void Deliver(byte[] frame)
            {
                Chip.ReceiveFrame(frame, 0, frame.Length);
                Run(PreambleAndGap + frame.Length + 4);
            }

            public void SetRemote(int address, int count)
            {
                W(0x08, address & 0xFF);
                W(0x09, address >> 8);
                W(0x0A, count & 0xFF);
                W(0x0B, count >> 8);
            }

            public int Curr()
            {
                return Chip.PeekIndirectRegister(0, (int)Dp8390Register.Curr);
            }

            public void SetCurr(int page)
            {
                byte cr = R(0x00);
                W(0x00, (cr & 0x3F) | 0x40);
                W(0x07, page);
                W(0x00, cr & 0x3F);
            }

            private const int PreambleAndGap = 8 + 12;

            private byte ReadMem(ushort address) => Mem[address];

            private void WriteMem(ushort address, byte value) => Mem[address] = value;

            private void OnSent(byte[] frame, int length)
            {
                byte[] copy = new byte[length];
                Array.Copy(frame, copy, length);
                Sent.Add(copy);
            }

            private void OnInterrupt(bool asserted) => Irq = asserted;
        }
    }
}
