//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Intel.PIC;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    [TestFixture]
    public class I8259Tests
    {
        private const uint Cmd = 0x20;
        private const uint Dat = 0x21;

        /// <summary>Initialise a single (XT-style) master PIC: vector base 0x08, all IRQs unmasked.</summary>
        private static I8259 NewInitialisedMaster()
        {
            I8259 pic = new I8259(0x20, 2, "8259 Master");
            pic.WritePort(Cmd, 0x13); // ICW1: ICW4 needed + single mode, edge triggered
            pic.WritePort(Dat, 0x08); // ICW2: vector base 0x08
            pic.WritePort(Dat, 0x01); // ICW4: 8086 mode, normal EOI
            pic.WritePort(Dat, 0x00); // OCW1: unmask all
            return pic;
        }

        [Test]
        public void Construction_maps_two_ports()
        {
            I8259 pic = new I8259(0x20, 2, "8259 Master");
            Assert.That(pic.StartPort, Is.EqualTo(0x20u));
            Assert.That(pic.EndPort, Is.EqualTo(0x21u));
            Assert.That(pic.IsMaster, Is.True);
            Assert.That(pic.IsMappedPort(0x20), Is.True);
            Assert.That(pic.IsMappedPort(0x21), Is.True);
            Assert.That(pic.IsMappedPort(0x22), Is.False);
        }

        [Test]
        public void Reset_masks_all_interrupts()
        {
            I8259 pic = new I8259(0x20, 2, "8259 Master");
            Assert.That(pic.ReadPort(Dat), Is.EqualTo(0xFF), "IMR powers up all-masked");
        }

        [Test]
        public void Raised_unmasked_irq_asserts_the_line_and_returns_vector()
        {
            I8259 pic = NewInitialisedMaster();
            bool? lastState = null;
            pic.OnIRQ += s => lastState = s;

            pic.SetIRQ(1, true); // keyboard
            Assert.That(lastState, Is.True, "an unmasked IRQ asserts INT");

            byte vector = pic.GetInterruptVector();
            Assert.That(vector, Is.EqualTo(0x09), "IRQ1 → vector base 0x08 + 1");
            Assert.That(lastState, Is.False, "line releases once the request moves to ISR");
        }

        [Test]
        public void Masked_irq_does_not_assert_the_line()
        {
            I8259 pic = NewInitialisedMaster();
            pic.WritePort(Dat, 0x02); // mask IRQ1
            bool asserted = false;
            pic.OnIRQ += s => asserted |= s;

            pic.SetIRQ(1, true);
            Assert.That(asserted, Is.False, "a masked IRQ must not assert INT");
        }

        [Test]
        public void Vector_base_comes_from_icw2()
        {
            I8259 pic = new I8259(0x20, 2, "8259 Master");
            pic.WritePort(Cmd, 0x13);
            pic.WritePort(Dat, 0x70); // vector base 0x70
            pic.WritePort(Dat, 0x01);
            pic.WritePort(Dat, 0x00);

            pic.SetIRQ(3, true);
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0x73));
        }

        [Test]
        public void Higher_priority_irq_is_acknowledged_first()
        {
            I8259 pic = NewInitialisedMaster();
            pic.SetIRQ(3, true);
            pic.SetIRQ(1, true);

            // IRQ1 outranks IRQ3 (lower number = higher priority).
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0x09));
        }

        [Test]
        public void InService_blocks_lower_priority_until_eoi()
        {
            I8259 pic = NewInitialisedMaster();
            pic.SetIRQ(1, true);
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0x09)); // IRQ1 now in service

            // IRQ3 arrives but IRQ1 is in service → blocked.
            pic.SetIRQ(3, true);
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0xFF), "lower priority is blocked while IRQ1 is in service");

            // Non-specific EOI clears IRQ1; now IRQ3 can be serviced.
            pic.WritePort(Cmd, 0x20);
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0x0B), "IRQ3 → 0x08 + 3 after EOI");
        }

        [Test]
        public void No_pending_interrupt_returns_spurious_ff()
        {
            I8259 pic = NewInitialisedMaster();
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0xFF));
        }

        [Test]
        public void Ocw3_selects_irr_or_isr_for_command_port_read()
        {
            I8259 pic = NewInitialisedMaster();
            pic.SetIRQ(2, true); // IRR bit 2

            pic.WritePort(Cmd, 0x0A); // OCW3: read IRR
            Assert.That(pic.ReadPort(Cmd) & 0x04, Is.EqualTo(0x04), "IRR shows the pending request");

            pic.GetInterruptVector(); // moves IRQ2 into ISR
            pic.WritePort(Cmd, 0x0B); // OCW3: read ISR
            Assert.That(pic.ReadPort(Cmd) & 0x04, Is.EqualTo(0x04), "ISR shows the in-service interrupt");
        }

        [Test]
        public void Edge_triggered_request_is_withdrawn_when_the_line_goes_low_before_acknowledge()
        {
            // Intel 8259A data sheet (231468), Figure 9 and page 18: the request latch is a
            // transparent D latch on IR AND the edge-sense latch, so the IRR bit follows the
            // line down. Before 2026-11-04 the IRR bit stayed set (it read 0x02 for good).
            I8259 pic = NewInitialisedMaster();
            bool intOut = false;
            pic.OnIRQ += asserted => intOut = asserted;

            pic.SetIRQ(1, true);
            pic.WritePort(Cmd, 0x0A);             // OCW3: read IRR
            Assert.That(pic.ReadPort(Cmd), Is.EqualTo(0x02), "IRR bit 1 while the line is high");
            Assert.That(intOut, Is.True, "INT asserted");

            pic.SetIRQ(1, false);                 // e.g. the 8042 output buffer was read
            Assert.That(pic.ReadPort(Cmd), Is.EqualTo(0x00), "the request is gone with the line");
            Assert.That(intOut, Is.False, "INT withdrawn");
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0xFF), "nothing left to acknowledge");

            pic.SetIRQ(1, true);                  // a fresh edge requests again
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0x09));
        }

        [Test]
        public void Masked_edge_request_follows_the_line_in_irr()
        {
            // With IRQ1 masked, software that polls the IRR (as QNX 4 does) sees the bit set
            // only while the device holds the line high.
            I8259 pic = NewInitialisedMaster();
            pic.WritePort(Dat, 0x02);             // OCW1: mask IRQ1
            pic.WritePort(Cmd, 0x0A);             // OCW3: read IRR
            pic.SetIRQ(1, true);
            Assert.That(pic.ReadPort(Cmd), Is.EqualTo(0x02));
            pic.SetIRQ(1, false);
            Assert.That(pic.ReadPort(Cmd), Is.EqualTo(0x00));
        }

        [Test]
        public void Cascade_request_is_withdrawn_when_the_slave_int_goes_low()
        {
            // The master's IR2 is the slave's INT output: when the slave's only request goes
            // away before it is acknowledged, the master's cascade request goes with it.
            I8259 master = NewInitialisedMaster();
            master.WritePort(Cmd, 0x11);          // ICW1: ICW4 needed, cascade, edge
            master.WritePort(Dat, 0x08);          // ICW2: vector base 0x08
            master.WritePort(Dat, 0x04);          // ICW3: slave on IR2
            master.WritePort(Dat, 0x01);          // ICW4: 8086 mode
            master.WritePort(Dat, 0x00);          // OCW1: unmask all
            I8259 slave = new I8259(0xA0, 2, "8259 Slave", isMaster: false);
            slave.WritePort(0xA0, 0x11);
            slave.WritePort(0xA1, 0x70);
            slave.WritePort(0xA1, 0x02);
            slave.WritePort(0xA1, 0x01);
            slave.WritePort(0xA1, 0x00);
            master.SetSlave(slave);

            slave.SetIRQ(6, true);
            master.WritePort(Cmd, 0x0A);          // OCW3: read IRR
            Assert.That(master.ReadPort(Cmd) & 0x04, Is.EqualTo(0x04), "cascade request while the slave asks");
            slave.SetIRQ(6, false);
            Assert.That(master.ReadPort(Cmd) & 0x04, Is.EqualTo(0x00), "cascade request withdrawn");
            Assert.That(master.GetInterruptVector(), Is.EqualTo(0xFF));
        }

        [Test]
        public void Edge_triggered_needs_a_new_edge_for_a_second_interrupt()
        {
            I8259 pic = NewInitialisedMaster();

            pic.SetIRQ(1, true);                  // rising edge
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0x09));
            pic.WritePort(Cmd, 0x20);             // EOI

            // Line held high (no new edge) → nothing latched.
            pic.SetIRQ(1, true);
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0xFF), "no new edge, no new interrupt");

            // Drop then raise → a fresh edge latches another interrupt.
            pic.SetIRQ(1, false);
            pic.SetIRQ(1, true);
            Assert.That(pic.GetInterruptVector(), Is.EqualTo(0x09));
        }

        // ── IRQ0 refresh-window regression (PC/AT timer, edge-triggered) ──────────
        //
        // The Award/IBM 286 DRAM-refresh test (F000:03E0) delimits its counting
        // window with TWO consecutive counter-0 INT8 interrupts. Each must come from
        // a genuine low→high transition of the PIT counter-0 OUT line. The PIC must
        // therefore deliver EXACTLY ONE interrupt per rising edge — a counter-0 OUT
        // line that stays HIGH (no intervening falling edge) must NOT manufacture a
        // second IRQ0, even after the handler EOIs. If the PIC re-latched IRQ0 from a
        // still-high level it would close the refresh window far too early (the
        // observed "~955 clocks / one rising edge / zero falling edges" collapse).
        //
        // 8259A datasheet: in edge-triggered mode the IRR bit is set by the rising
        // edge of the IR input and is NOT re-armed until the input first returns low.
        // Cross-checked vs MAME pic8259.cpp set_irq_line() (`state && !(m_irq_lines &
        // mask)`) and dosbox-x pic.cpp raise_irq() (`if (bit&edge&input) return;`).

        [Test]
        public void Irq0_held_high_after_eoi_does_not_refire_without_a_new_edge()
        {
            I8259 pic = NewInitialisedMaster();
            int int8Count = 0;

            // First rising edge of counter-0 OUT → one INT8 (the refresh window's
            // opening delimiter).
            pic.SetIRQ(0, true);
            byte v1 = pic.GetInterruptVector();
            if (v1 == 0x08) int8Count++;
            Assert.That(v1, Is.EqualTo(0x08), "IRQ0 → vector base 0x08 (INT 08h timer)");

            // Handler issues a non-specific EOI (OUT 20h,20h) clearing ISR bit 0.
            pic.WritePort(Cmd, 0x20);

            // Counter-0 OUT is STILL HIGH (the BIOS may re-poll OUT0 / the wiring may
            // re-drive SetIRQ(0,true) every PIT clock). With no falling edge first,
            // the edge latch must stay disarmed → NO second INT8.
            pic.SetIRQ(0, true);
            byte v2 = pic.GetInterruptVector();
            Assert.That(v2, Is.EqualTo(0xFF),
                "held-high counter-0 OUT must NOT manufacture a second IRQ0 (no fresh edge)");

            // Only the genuine next period — OUT0 dips low then rises — closes the
            // window with the second delimiter.
            pic.SetIRQ(0, false);   // falling edge re-arms the latch
            pic.SetIRQ(0, true);    // next rising edge
            byte v3 = pic.GetInterruptVector();
            if (v3 == 0x08) int8Count++;
            Assert.That(v3, Is.EqualTo(0x08), "a fresh rising edge delivers the second delimiter");
            Assert.That(int8Count, Is.EqualTo(2), "exactly two INT8s across two genuine edges");
        }

        [Test]
        public void Irq0_each_rising_edge_delivers_exactly_one_interrupt()
        {
            I8259 pic = NewInitialisedMaster();
            int delivered = 0;

            // Simulate a train of counter-0 periods. Each period = one low→high edge,
            // a serviced INT8, an EOI, then the line falls again. Re-asserting the
            // line WHILE STILL HIGH (the every-clock OnClockOut re-drive) must be
            // ignored by the edge latch and never inflate the count.
            for (int period = 0; period < 16; period++)
            {
                pic.SetIRQ(0, true);            // rising edge
                pic.SetIRQ(0, true);            // redundant re-drive while high (no edge)
                pic.SetIRQ(0, true);            // redundant re-drive while high (no edge)
                if (pic.GetInterruptVector() == 0x08) delivered++;
                pic.WritePort(Cmd, 0x20);       // EOI
                pic.SetIRQ(0, false);           // falling edge — re-arm for next period
            }

            Assert.That(delivered, Is.EqualTo(16),
                "one IRQ0 per rising edge — redundant high re-drives must not add interrupts");
        }

        [Test]
        public void Cascade_routes_slave_vector_through_master()
        {
            I8259 master = new I8259(0x20, 2, "Master");
            I8259 slave = new I8259(0xA0, 2, "Slave", isMaster: false);
            master.SetSlave(slave, 2);

            // Master: cascade ICW1 (not single), slave on IRQ2.
            master.WritePort(0x20, 0x11);
            master.WritePort(0x21, 0x08);
            master.WritePort(0x21, 0x04);
            master.WritePort(0x21, 0x01);
            master.WritePort(0x21, 0x00);

            // Slave: vector base 0x70, slave id 2.
            slave.WritePort(0xA0, 0x11);
            slave.WritePort(0xA1, 0x70);
            slave.WritePort(0xA1, 0x02);
            slave.WritePort(0xA1, 0x01);
            slave.WritePort(0xA1, 0x00);

            slave.SetIRQ(6, true); // IRQ14 (primary HDD)
            // Master sees the cascade line and returns the slave's vector 0x70 + 6.
            Assert.That(master.GetInterruptVector(), Is.EqualTo(0x76));
        }

        // ── Cascade re-trigger regression (PC/AT slave PIC) ───────────────────────
        //
        // Two interrupts pending on the SAME slave at once (e.g. IRQ8 RTC + IRQ14 IDE).
        // The master's IR2 (cascade) is edge-latched; once the first is acknowledged the
        // slave's INT line stays HIGH (the second is still pending), so the master IR2 sees
        // no new rising edge. Without a level-sampling cascade the second slave interrupt is
        // stuck — this is exactly what hung the PC/AT in fixed-disk POST waiting for IRQ14
        // while IRQ8 held the slave INT high. These tests lock in the RefreshCascade fix.

        /// <summary>Build a cascaded master (IR2) + slave (vectors 0x70) pair, all unmasked.</summary>
        private static (I8259 master, I8259 slave) NewCascadedPair()
        {
            I8259 master = new I8259(0x20, 2, "Master");
            I8259 slave = new I8259(0xA0, 2, "Slave", isMaster: false);
            master.SetSlave(slave, 2);

            master.WritePort(0x20, 0x11); // ICW1 cascade
            master.WritePort(0x21, 0x08); // ICW2 vector base 0x08
            master.WritePort(0x21, 0x04); // ICW3 slave on IR2
            master.WritePort(0x21, 0x01); // ICW4 8086
            master.WritePort(0x21, 0x00); // OCW1 unmask all

            slave.WritePort(0xA0, 0x11);
            slave.WritePort(0xA1, 0x70); // vector base 0x70
            slave.WritePort(0xA1, 0x02); // slave id 2
            slave.WritePort(0xA1, 0x01);
            slave.WritePort(0xA1, 0x00);
            return (master, slave);
        }

        [Test]
        public void Cascade_redelivers_second_slave_irq_after_first_is_serviced()
        {
            (I8259 master, I8259 slave) = NewCascadedPair();

            // IRQ8 (slave IR0) and IRQ14 (slave IR6) both pending at once.
            slave.SetIRQ(0, true);
            slave.SetIRQ(6, true);

            // Highest-priority slave request first: IRQ8 → vector 0x70.
            Assert.That(master.GetInterruptVector(), Is.EqualTo(0x70), "IRQ8 (highest slave priority) first");

            // AT handler for a cascaded IRQ sends EOI to the slave AND the master.
            slave.WritePort(0xA0, 0x20);   // non-specific EOI (slave)
            master.WritePort(0x20, 0x20);  // non-specific EOI (master IR2)

            // The slave INT never fell (IRQ14 still pending), so the master IR2 must
            // re-latch from the slave level and deliver IRQ14 → vector 0x76.
            Assert.That(master.GetInterruptVector(), Is.EqualTo(0x76),
                "second slave interrupt (IRQ14) must re-trigger through the cascade");

            slave.WritePort(0xA0, 0x20);
            master.WritePort(0x20, 0x20);
            Assert.That(master.GetInterruptVector(), Is.EqualTo(0xFF), "no spurious third interrupt");
        }

        [Test]
        public void Cascade_reasserts_master_int_line_while_slave_has_pending()
        {
            (I8259 master, I8259 slave) = NewCascadedPair();
            bool masterAsserted = false;
            master.OnIRQ += s => masterAsserted = s;

            slave.SetIRQ(0, true);
            slave.SetIRQ(6, true);
            Assert.That(masterAsserted, Is.True, "master INT asserts when the slave has a request");

            master.GetInterruptVector();   // acknowledge IRQ8
            slave.WritePort(0xA0, 0x20);   // EOI slave
            master.WritePort(0x20, 0x20);  // EOI master → RefreshCascade must re-assert IR2

            Assert.That(masterAsserted, Is.True, "master INT must re-assert for the still-pending IRQ14");
        }

        [Test]
        public void HasPendingRequest_reflects_unmasked_not_in_service_requests()
        {
            (I8259 master, I8259 slave) = NewCascadedPair();
            Assert.That(slave.HasPendingRequest(), Is.False, "idle slave asserts nothing");

            slave.SetIRQ(6, true);
            Assert.That(slave.HasPendingRequest(), Is.True, "unmasked pending request asserts INT");

            // Masking it withdraws the asserted INT level.
            slave.WritePort(0xA1, 0x40); // OCW1: mask IR6
            Assert.That(slave.HasPendingRequest(), Is.False, "masked request does not assert INT");
        }
    }
}
