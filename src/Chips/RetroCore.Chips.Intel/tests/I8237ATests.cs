//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.DMA;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    [TestFixture]
    public class I8237ATests
    {
        [Test]
        public void Construction_maps_sixteen_ports()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            Assert.That(dma.StartPort, Is.EqualTo(0x00u));
            Assert.That(dma.EndPort, Is.EqualTo(0x0Fu));
            Assert.That(dma.IsMappedPort(0x0F), Is.True);
            Assert.That(dma.IsMappedPort(0x10), Is.False);
        }

        [Test]
        public void Channel_address_uses_the_byte_pointer_flipflop()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            dma.WritePort(0x0C, 0);    // clear flip-flop
            dma.WritePort(0x04, 0x34); // ch2 address LSB
            dma.WritePort(0x04, 0x12); // ch2 address MSB → 0x1234

            (ushort address, _, _, _) = dma.GetChannelInfo(2);
            Assert.That(address, Is.EqualTo(0x1234));

            dma.WritePort(0x0C, 0);    // clear flip-flop for reading
            Assert.That(dma.ReadPort(0x04), Is.EqualTo(0x34));
            Assert.That(dma.ReadPort(0x04), Is.EqualTo(0x12));
        }

        [Test]
        public void Mask_registers_set_and_clear_channels()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            dma.WritePort(0x0E, 0x00);          // clear mask → all unmasked
            Assert.That(dma.ReadPort(0x0F) & 0x0F, Is.EqualTo(0x00));

            dma.WritePort(0x0A, 0x06);          // single mask: channel 2, set mask
            Assert.That(dma.ReadPort(0x0F) & 0x04, Is.EqualTo(0x04));

            dma.WritePort(0x0F, 0x0F);          // all-mask: mask everything
            Assert.That(dma.ReadPort(0x0F) & 0x0F, Is.EqualTo(0x0F));
        }

        [Test]
        public void Status_reports_tc0_after_reset_and_clears_on_read()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            Assert.That(dma.ReadPort(0x08) & 0x01, Is.EqualTo(0x01), "TC0 is reported after reset (POST compatibility)");
            dma.ReadPort(0x08); // consume the preserved flag
            Assert.That(dma.ReadPort(0x08) & 0x01, Is.EqualTo(0x00), "TC flags clear once read");
        }

        [Test]
        public void Peek_status_does_not_clear_tc()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            Assert.That(dma.PeekPort(0x08) & 0x01, Is.EqualTo(0x01));
            Assert.That(dma.PeekPort(0x08) & 0x01, Is.EqualTo(0x01), "peek must not clear TC0");
        }

        [Test]
        public void Single_mode_io_to_memory_transfer_runs_to_terminal_count()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            byte[] mem = new byte[0x10000];
            int ioIndex = 0;
            int eopChannel = -1;
            bool hrqAsserted = false;

            dma.OnMemoryWrite = (off, v) => mem[off] = v;
            dma.OnIORead = ch => (byte)(0x40 + ioIndex++);
            dma.OnHRQ = r => { if (r) hrqAsserted = true; };
            dma.OnEOP = ch => eopChannel = ch;

            // Channel 2, single mode (0x40) + write-to-memory (0x04) = 0x46.
            dma.WritePort(0x0B, 0x46);
            dma.WritePort(0x0C, 0);          // clear flip-flop
            dma.WritePort(0x04, 0x00);       // address 0x1000
            dma.WritePort(0x04, 0x10);
            dma.WritePort(0x05, 0x02);       // count 2 → 3 bytes
            dma.WritePort(0x05, 0x00);
            dma.WritePort(0x0A, 0x02);       // unmask channel 2

            dma.SetDREQ(2, true);
            Assert.That(hrqAsserted, Is.True, "an unmasked DREQ raises the hold request");

            // Single mode transfers one byte per bus grant.
            for (int i = 0; i < 3; i++)
                dma.SetHLDA(true);

            Assert.That(mem[0x1000], Is.EqualTo(0x40));
            Assert.That(mem[0x1001], Is.EqualTo(0x41));
            Assert.That(mem[0x1002], Is.EqualTo(0x42));
            Assert.That(eopChannel, Is.EqualTo(2), "terminal count fires EOP on channel 2");

            (_, _, bool masked, bool tc) = dma.GetChannelInfo(2);
            Assert.That(tc, Is.True, "terminal count flag is set");
            Assert.That(masked, Is.True, "non-autoinit channel masks itself at terminal count");
        }

        [Test]
        public void Memory_to_io_transfer_reads_memory_and_writes_device()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            byte[] mem = new byte[0x10000];
            mem[0x2000] = 0xAA;
            mem[0x2001] = 0xBB;
            byte lastDeviceByte = 0;

            dma.OnMemoryRead = off => mem[off];
            dma.OnIOWrite = (ch, v) => lastDeviceByte = v;

            // Channel 1, single mode (0x40) + read-from-memory (0x08) = 0x49.
            dma.WritePort(0x0B, 0x49);
            dma.WritePort(0x0C, 0);
            dma.WritePort(0x02, 0x00);       // address 0x2000
            dma.WritePort(0x02, 0x20);
            dma.WritePort(0x03, 0x01);       // count 1 → 2 bytes
            dma.WritePort(0x03, 0x00);
            dma.WritePort(0x0A, 0x01);       // unmask channel 1

            dma.SetDREQ(1, true);
            dma.SetHLDA(true);
            Assert.That(lastDeviceByte, Is.EqualTo(0xAA));
            dma.SetHLDA(true);
            Assert.That(lastDeviceByte, Is.EqualTo(0xBB));
        }

        [Test]
        public void Masked_channel_does_not_transfer()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            bool transferred = false;
            dma.OnIORead = ch => { transferred = true; return 0; };

            dma.WritePort(0x0B, 0x46);  // ch2 single write
            dma.WritePort(0x0A, 0x06);  // mask channel 2
            dma.SetDREQ(2, true);
            dma.SetHLDA(true);

            Assert.That(transferred, Is.False, "a masked channel performs no transfer");
        }

        [Test]
        public void Idle_chip_sleeps_until_woken()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            Assert.That(dma.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken),
                "after reset every channel is masked and none requests, so a clock has nothing to do");

            dma.WritePort(0x0E, 0x00);  // clear mask: unmasked, but nobody requests yet
            Assert.That(dma.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));

            dma.SetDREQ(2, true);       // masked channel requesting is no work either
            dma.WritePort(0x0F, 0x0F);
            Assert.That(dma.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        [Test]
        public void Unmasked_request_keeps_the_chip_on_every_clock()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            dma.WritePort(0x0B, 0x46);  // ch2 single mode, I/O to memory
            dma.WritePort(0x0A, 0x02);  // unmask channel 2
            dma.SetDREQ(2, true);
            Assert.That(dma.ClocksUntilWork(), Is.EqualTo(0L),
                "an unmasked channel holding its request needs the clock that re-raises the hold request");

            dma.SetDREQ(2, false);
            Assert.That(dma.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        [Test]
        public void Rising_request_and_cleared_masks_wake_the_chip()
        {
            I8237A dma = new I8237A(0x00, 0x10, "8237A");
            int wakes = 0;
            dma.AttachWake(() => wakes++, 4_772_727.0);

            dma.SetDREQ(1, true);
            Assert.That(wakes, Is.EqualTo(1), "a rising request line wakes the chip");
            dma.SetDREQ(1, true);
            Assert.That(wakes, Is.EqualTo(1), "a request line that stays up is no new work");
            dma.SetDREQ(1, false);
            Assert.That(wakes, Is.EqualTo(1), "a falling request line gives no work");

            dma.WritePort(0x0A, 0x06);  // single mask: set channel 2
            Assert.That(wakes, Is.EqualTo(1), "setting a mask gives no work");
            dma.WritePort(0x0A, 0x02);  // single mask: clear channel 2
            Assert.That(wakes, Is.EqualTo(2), "clearing a mask with the single-mask write wakes the chip");

            dma.WritePort(0x0F, 0x0F);  // all-mask: everything masked
            Assert.That(wakes, Is.EqualTo(2), "masking every channel gives no work");
            dma.WritePort(0x0F, 0x0B);  // all-mask: channel 2 cleared
            Assert.That(wakes, Is.EqualTo(3), "clearing a mask with the all-mask write wakes the chip");

            dma.WritePort(0x0E, 0x00);  // clear-mask command
            Assert.That(wakes, Is.EqualTo(4), "the clear-mask command wakes the chip");
        }
    }
}
