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
using RetroCore.Machines.Base.Network;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The NE1000 (card <c>ne1000</c>, the 8-bit Novell board) in the AT's 8-bit slot 7 at 320h
    /// on IRQ 3, driven as the Crynwr packet driver <c>NE1000.ASM</c> drives it: byte transfers
    /// only, the PROM at local address 0, the buffer RAM at pages 20h-3Fh.
    /// </summary>
    [TestFixture]
    public class PcAtNe1000CardTests
    {
        private const ushort Io = 0x320;

        // The receive ring of NE1000.ASM: SM_RSTART_PG 26h to SM_RSTOP_PG 40h.
        private const byte Pstart = 0x26;
        private const byte Pstop = 0x40;

        private static readonly byte[] KnownMac = { 0x00, 0x00, 0x1B, 0x12, 0x34, 0x56 };

        [Test]
        public void Card_is_8_bit_with_the_ne2000_jumpers()
        {
            IsaJumperSettings factory = IsaJumperSettings.Defaults(typeof(Ne1000Card));
            Assert.That(factory.Get(Ne1000Card.IoJumper), Is.EqualTo("300"));
            Assert.That(factory.Get(Ne1000Card.IrqJumper), Is.EqualTo("3"));
            PcAt286Machine machine = Fitted();
            Assert.That(machine.CardSetupProblems(), Is.Empty);
            Assert.That(machine.Isa.SlotWidth(7), Is.EqualTo(IsaSlotWidth.Bits8));
            Assert.That(machine.Isa.CardIn(7), Is.InstanceOf<Ne1000Card>(), "the NE1000 fits the 8-bit slot");
            machine.Dispose();
        }

        [Test]
        public void Prom_reads_once_per_address_in_byte_mode()
        {
            // NE1000.ASM init_card: 16 bytes from remote address 0, byte mode (DCR 48h); the
            // station address is the first six.
            PcAt286Machine machine = Fitted();
            Card(machine).SetStationAddress(KnownMac);
            ResetCard(machine);
            machine.Bus.WriteIO(Io, 0x21);
            machine.Bus.WriteIO(Io + 0x0E, 0x48);
            RemoteRead(machine, 0x0000, 16);
            byte[] prom = new byte[16];
            for (int i = 0; i < 16; i++)
            {
                prom[i] = machine.Bus.ReadIO(Io + 0x10);
            }
            for (int i = 0; i < 6; i++)
            {
                Assert.That(prom[i], Is.EqualTo(KnownMac[i]), "byte " + i);
            }
            Assert.That(prom[14], Is.EqualTo(0x57));
            Assert.That(prom[15], Is.EqualTo(0x57));
            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x40, Is.EqualTo(0x40), "RDC");
            machine.Dispose();
        }

        [Test]
        public void Buffer_ram_is_at_2000h_and_the_prom_takes_no_write()
        {
            PcAt286Machine machine = Fitted();
            Card(machine).SetStationAddress(KnownMac);
            ResetCard(machine);
            machine.Bus.WriteIO(Io + 0x0E, 0x48);
            machine.Bus.WriteIO(Io, 0x22);
            RemoteWrite(machine, 0x2000, 4);
            machine.Bus.WriteIO(Io + 0x10, 0x12);
            machine.Bus.WriteIO(Io + 0x10, 0x34);
            machine.Bus.WriteIO(Io + 0x10, 0x56);
            machine.Bus.WriteIO(Io + 0x10, 0x78);
            Assert.That(Card(machine).PeekLocal(0x2000), Is.EqualTo(0x12));
            Assert.That(Card(machine).PeekLocal(0x3FFF), Is.EqualTo(0x00), "the last RAM byte, not written");
            RemoteWrite(machine, 0x0000, 1);
            machine.Bus.WriteIO(Io + 0x10, 0xFF);
            Assert.That(Card(machine).PeekLocal(0x0000), Is.EqualTo(KnownMac[0]), "the PROM takes no write");
            RemoteRead(machine, 0x2000, 4);
            Assert.That(machine.Bus.ReadIO(Io + 0x10), Is.EqualTo(0x12));
            Assert.That(machine.Bus.ReadIO(Io + 0x10), Is.EqualTo(0x34));
            machine.Dispose();
        }

        [Test]
        public void Frame_round_trip_in_bytes_raises_irq_3()
        {
            PcAt286Machine machine = Fitted();
            TestBackend backend = new TestBackend();
            // The machine's own NE2000 is card 1; each card has its own network (2026-12-29).
            Assert.That(machine.Ethernet.TryFind("ne1000", out EthernetConnection wire, out string problem), Is.True, problem);
            wire.SetBackend(backend);
            wire.Start();
            InitMasterPic(machine);
            StartCard(machine);
            machine.Bus.WriteIO(Io + 0x0F, 0x01);

            byte[] frame = Frame(Card(machine).StationAddress, 60);
            backend.Push(frame);
            machine.DeviceScheduler!.ProcessTicks(20000);
            Assert.That(machine.Bus.ReadIO(Io + 0x07) & 0x01, Is.EqualTo(0x01), "ISR PRX");
            machine.Bus.WriteIO(0x20, 0x0A);
            Assert.That(machine.Bus.ReadIO(0x20) & 0x08, Is.EqualTo(0x08), "IRQ 3 requested");

            RemoteRead(machine, (Pstart + 1) << 8, 64);
            Assert.That(machine.Bus.ReadIO(Io + 0x10), Is.EqualTo(0x01), "RSR PRX");
            Assert.That(machine.Bus.ReadIO(Io + 0x10), Is.EqualTo(Pstart + 2), "next page");
            int count = machine.Bus.ReadIO(Io + 0x10) | (machine.Bus.ReadIO(Io + 0x10) << 8);
            Assert.That(count, Is.EqualTo(64), "byte count with the CRC");
            for (int i = 0; i < 60; i++)
            {
                Assert.That(machine.Bus.ReadIO(Io + 0x10), Is.EqualTo(frame[i]), "byte " + i);
            }

            // Transmit from page 20h, as NE1000.ASM does.
            byte[] sent = Frame(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, 60);
            RemoteWrite(machine, 0x2000, 60);
            for (int i = 0; i < 60; i++)
            {
                machine.Bus.WriteIO(Io + 0x10, sent[i]);
            }
            machine.Bus.WriteIO(Io + 0x04, 0x20);
            machine.Bus.WriteIO(Io + 0x05, 60);
            machine.Bus.WriteIO(Io + 0x06, 0);
            machine.Bus.WriteIO(Io, 0x26);
            machine.DeviceScheduler!.ProcessTicks(20000);
            Assert.That(backend.Sent.Count, Is.EqualTo(1));
            Assert.That(backend.Sent[0], Is.EqualTo(sent));
            machine.Dispose();
        }

        // A PC/AT with an NE1000 beside its own NE2000: the network options must not go to a card
        // the guest does not use without a word.
        [Test]
        public void With_two_cards_the_network_options_go_to_the_named_card()
        {
            RetroIO.Network.Nat.NatEthernetBackend.RegisterFactory();
            RetroIO.Network.Ethernet.EthernetLinks.RegisterFactories();
            string[] cards = { "--isa7=ne1000,io=320,irq=3" };
            PcAt286Machine each = new PcAt286Machine();
            each.ConfigureFromArgs(new[] { cards[0], "--net=nat" });
            Assert.That(each.Ethernet.Cards.Count, Is.EqualTo(2));
            Assert.That(each.Ethernet.Cards[0].Backend, Is.Not.Null);
            Assert.That(each.Ethernet.Cards[1].Backend, Is.Not.Null.And.Not.SameAs(each.Ethernet.Cards[0].Backend));
            Assert.That(() => each.ConfigureFromArgs(new[] { "--net-forward=udp:127.0.0.1:2353:53" }),
                Throws.ArgumentException.With.Message.Contains("net-card="));
            each.Ethernet.CloseAll();
            each.Dispose();

            PcAt286Machine named = new PcAt286Machine();
            named.ConfigureFromArgs(new[] { "--net=nat", "--net-card=ne1000", cards[0] });
            Assert.That(named.Ethernet.Cards[0].Backend, Is.Null);
            Assert.That(named.Ethernet.Cards[1].Backend!.IsRunning, Is.True);
            named.Ethernet.CloseAll();

            Assert.That(() => named.ConfigureFromArgs(new[] { "--net=nat", "--net-card=le" }),
                Throws.ArgumentException.With.Message.Contains("1 ne2000, 2 ne1000"));
            Assert.That(() => named.ConfigureFromArgs(new[] { "--net=listen", "--net-card=" }),
                Throws.ArgumentException.With.Message.Contains("net-card="));
            named.Dispose();
        }

        // Each network card has the network its own slot gives it; the machine's net setting is
        // for the cards that have none of their own.
        [Test]
        public void EachNetworkCard_HasItsOwnNetwork()
        {
            RetroIO.Network.Nat.NatEthernetBackend.RegisterFactory();
            RetroIO.Network.Ethernet.EthernetLinks.RegisterFactories();
            using PcAt286Machine machine = new PcAt286Machine();
            int ne2000 = 0;
            for (int slot = 1; slot <= machine.Isa.SlotCount; slot++)
            {
                if (machine.Isa.CardIn(slot) is Ne2000Card) ne2000 = slot;
            }
            Assert.That(ne2000, Is.GreaterThan(0), "the machine's own card");
            string own = "--isa" + ne2000;
            machine.ConfigureFromArgs(new[] { "--isa7=ne1000,io=320,irq=3", own + ".net=nat", "--net=udp" });
            Assert.That(machine.Ethernet.Cards[0].Spec, Is.EqualTo("nat"), "the slot's setting wins");
            Assert.That(machine.Ethernet.Cards[1].Spec, Is.EqualTo("udp"), "the other card follows the machine");
            Assert.That(machine.CurrentCardSetup().NetworkSetting(ne2000, "net"), Is.EqualTo("nat"));
            Assert.That(machine.CurrentCardSetup().HasNetworkSettings(7), Is.False);

            // The same list again leaves the card's connection open; a change of another slot too.
            IEthernetBackend before = machine.Ethernet.Cards[0].Backend!;
            machine.ConfigureFromArgs(new[] { "--isa7.net=none" });
            Assert.That(machine.Ethernet.Cards[0].Backend, Is.SameAs(before));
            Assert.That(machine.Ethernet.Cards[1].Backend, Is.Null, "none is a setting too: this card has no network");

            // The network was closed since: the same settings open it again.
            machine.Ethernet.CloseAll();
            machine.ConfigureFromArgs(new[] { own + ".net=nat" });
            Assert.That(machine.Ethernet.Cards[0].Backend?.IsRunning, Is.True);

            // A card line with nothing after it takes the card's own settings away.
            machine.ConfigureFromArgs(new[] { "--isa7=ne1000,io=320,irq=3" });
            Assert.That(machine.Ethernet.Cards[1].Spec, Is.EqualTo("udp"), "back to the machine's setting");

            Assert.That(() => machine.ConfigureFromArgs(new[] { "--isa7.net=cable" }), Throws.ArgumentException.With.Message.Contains("isa7.net"));
            Assert.That(() => machine.ConfigureFromArgs(new[] { "--isa7.net=udp", "--isa7.net-forward=tcp:2323:23" }), Throws.ArgumentException.With.Message.Contains("net=nat"));
            Assert.That(machine.Ethernet.Cards[1].Spec, Is.EqualTo("udp"), "a wrong setting changes nothing");
            machine.Ethernet.CloseAll();
        }

        // The card list knows which cards are network cards and what their settings are called;
        // it must agree with the cards and with the machines' options.
        [Test]
        public void TheCardList_AgreesWithTheCardsAndTheOptions()
        {
            using PcAt286Machine machine = new PcAt286Machine();
            for (int i = 0; i < machine.CardCatalogue.Count; i++)
            {
                RetroCore.Buses.Isa.IsaCardInfo info = machine.CardCatalogue[i];
                Assert.That(info.Identity.IsNetworkCard, Is.EqualTo(typeof(NovellEthernetCard).IsAssignableFrom(info.CardType)), info.Identity.Id);
            }
            Assert.That(RetroCore.Buses.Isa.IsaCardSetup.NetworkSettingNames, Is.EqualTo(new[]
            {
                RetroCore.Machines.Base.Network.HostNetworkOptions.Net,
                RetroCore.Machines.Base.Network.HostNetworkOptions.NetDevice,
                RetroCore.Machines.Base.Network.HostNetworkOptions.NetForward,
            }));
        }

        // ── Helpers ──

        private static PcAt286Machine Fitted()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa7=ne1000,io=320,irq=3" });
            return machine;
        }

        private static Ne1000Card Card(PcAt286Machine machine) => (Ne1000Card)machine.Isa.CardIn(7)!;

        private static void ResetCard(PcAt286Machine machine)
        {
            byte value = machine.Bus.ReadIO(Io + 0x1F);
            machine.Bus.WriteIO(Io + 0x1F, value);
        }

        // The DP8390 data sheet's initialisation (page 29) in byte mode, then start.
        private static void StartCard(PcAt286Machine machine)
        {
            ResetCard(machine);
            machine.Bus.WriteIO(Io, 0x21);
            machine.Bus.WriteIO(Io + 0x0E, 0x48);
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
            byte[] mac = Card(machine).StationAddress;
            for (int i = 0; i < 6; i++)
            {
                machine.Bus.WriteIO((ushort)(Io + 1 + i), mac[i]);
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

        // The master 8259 as a BIOS sets it: vector 08h, nothing masked.
        private static void InitMasterPic(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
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
