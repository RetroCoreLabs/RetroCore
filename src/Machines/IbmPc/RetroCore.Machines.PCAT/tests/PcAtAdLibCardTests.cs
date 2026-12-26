//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Machines.Base;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The AdLib Music Synthesizer Card on the PC/AT boards: the ISA card adlib with the Yamaha
    /// YM3812 at ports 388h and 389h, fitted by the card list or the older <c>adlib</c> machine
    /// option, and the chip clocked at 3.579545 MHz / 72.
    /// </summary>
    /// <remarks>
    /// Page numbers p.N are those of "The Ad Lib Music Synthesizer Card - Programming Guide" (Tero
    /// Töttö), which gives the same detection sequence on p.6.
    /// The detection test is the sequence of the AdLib programming guide (Jeffrey S. Lee,
    /// "Programming the AdLib/Sound Blaster FM Music Chips", 1992), which DOS programs and the
    /// Windows driver use to find the card: reset both timers, read the status, start timer 1
    /// at FFh, wait at least 80 microseconds, read the status again. A card is there when the
    /// first status ANDed with E0h is 00h and the second is C0h.
    /// </remarks>
    [TestFixture]
    public class PcAtAdLibCardTests
    {
        [Test]
        public void ByDefault_NoAdLibCardIsFitted()
        {
            PcAt486Machine machine = new PcAt486Machine();

            Assert.That(machine.AdLibFitted, Is.False);
            Assert.That(machine.Bus.ReadIO(0x388), Is.EqualTo((byte)0xFF), "nothing answers at 388h");
            Assert.That(Detect(machine), Is.False, "the guide's detection finds no card");
            Assert.That(MixerHas(machine, machine.AdLibChip), Is.False, "the chip is not in the mixer");
        }

        [Test]
        public void AdLibOption_FitsTheCard_AndTheGuidesDetectionFindsIt()
        {
            PcAt486Machine machine = new PcAt486Machine();

            machine.ConfigureFromArgs(new[] { "--adlib=true" });

            Assert.That(machine.AdLibFitted, Is.True);
            Assert.That(Detect(machine), Is.True);
            Assert.That(MixerHas(machine, machine.AdLibChip), Is.True, "the chip is in the mixer");
        }

        [Test]
        public void TheCardRaisesNoInterrupt()
        {
            // "Timer interrupts are not wired" (the guide): an overflowing timer sets the status
            // byte and the chip's IRQ pin, and nothing on the board follows it.
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--adlib=true" });
            // The two 8259s set up the way the AT BIOS does (ICW1 11h, vectors 08h and 70h,
            // the cascade on IRQ 2, 8086 mode), all lines unmasked.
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

            WriteRegister(machine, 0x04, 0x60);
            WriteRegister(machine, 0x04, 0x80);
            WriteRegister(machine, 0x02, 0xFF);
            WriteRegister(machine, 0x04, 0x21);
            RunMicroseconds(machine, 100);
            Assert.That(machine.Bus.ReadIO(0x388) & 0xE0, Is.EqualTo(0xC0), "timer 1 overflowed and the chip's IRQ is set");

            // OCW3 0Ah selects the interrupt request register for the next read (8259A data sheet).
            machine.Bus.WriteIO(0x20, 0x0A);
            machine.Bus.WriteIO(0xA0, 0x0A);
            Assert.That(machine.Bus.ReadIO(0x20), Is.EqualTo((byte)0x00), "no request on the first 8259");
            Assert.That(machine.Bus.ReadIO(0xA0), Is.EqualTo((byte)0x00), "no request on the second 8259");
        }

        [Test]
        public void TheChipIsClockedAtTheBusOscillatorDividedBy4And72()
        {
            // Timer 1 preset 00h counts 256 steps of 4 sample periods: 1024 samples. At
            // 3.579545 MHz / 72 = 49716 Hz that is 20.597 ms; at the manual's 3.6 MHz it would
            // be 20.48 ms.
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--adlib=true" });
            WriteRegister(machine, 0x04, 0x60);
            WriteRegister(machine, 0x04, 0x80);
            WriteRegister(machine, 0x02, 0x00);
            WriteRegister(machine, 0x04, 0x21);

            RunMicroseconds(machine, 20_540);
            Assert.That(machine.Bus.ReadIO(0x388) & 0x40, Is.EqualTo(0), "not yet at 20.54 ms");

            RunMicroseconds(machine, 110);
            Assert.That(machine.Bus.ReadIO(0x388) & 0x40, Is.EqualTo(0x40), "overflowed by 20.65 ms");
        }

        [Test]
        public void AKeyedNoteSoundsThroughTheCard()
        {
            // Channel 1, 440 Hz in block 4 (F-number 241h by the guide's formula), the modulator
            // silent, the carrier at full level with attack rate 15.
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--adlib=true" });
            WriteRegister(machine, 0x20, 0x01);
            WriteRegister(machine, 0x40, 0x3F);
            WriteRegister(machine, 0x23, 0x01);
            WriteRegister(machine, 0x43, 0x00);
            WriteRegister(machine, 0x63, 0xF0);
            WriteRegister(machine, 0x83, 0x00);
            WriteRegister(machine, 0xA0, 0x41);
            WriteRegister(machine, 0xB0, 0x20 | 0x10 | 0x02);

            int peak = 0;
            for (int i = 0; i < 100; i++)
            {
                RunMicroseconds(machine, 100);
                peak = Math.Max(peak, Math.Abs(machine.AdLibChip.LastOutput));
            }

            Assert.That(peak, Is.GreaterThan(2000), "a full-level sine reaches the chip's output");
        }

        [Test]
        public void AdLibOption_False_TakesTheCardOut()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--adlib=true" });

            machine.ConfigureFromArgs(new[] { "--adlib=false" });

            Assert.That(machine.AdLibFitted, Is.False);
            Assert.That(machine.Bus.ReadIO(0x388), Is.EqualTo((byte)0xFF));
            Assert.That(Detect(machine), Is.False);
            Assert.That(MixerHas(machine, machine.AdLibChip), Is.False);
        }

        [Test]
        public void AdLibOption_RejectsAValueThatIsNotTrueOrFalse()
        {
            PcAt486Machine machine = new PcAt486Machine();

            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--adlib=maybe" }));
        }

        /// <summary>
        /// The card is in the PC/AT's card catalogue as card adlib: 8-bit, no jumpers (the guide,
        /// p.3: "hard-wired to 388h"), and it claims ports 388h-389h and nothing else (no
        /// interrupt: "Timer interrupts are not wired", p.6; no DMA).
        /// </summary>
        [Test]
        public void TheCatalogueHasTheCard_8Bit_NoJumpers_AndOnlyPorts388To389()
        {
            PcAt486Machine machine = new PcAt486Machine();
            IsaCardInfo? info = machine.CardCatalogue.Find("adlib");
            IIsaCard? planned = machine.GetCardForPlanning("adlib");
            machine.Dispose();

            Assert.That(info, Is.Not.Null);
            Assert.That(info!.CardType, Is.EqualTo(typeof(AdLibCard)));
            Assert.That(info.Identity.Name, Is.EqualTo("AdLib Music Synthesizer Card"));
            Assert.That(info.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits8));
            Assert.That(info.Jumpers.Length, Is.EqualTo(0), "no jumpers");
            Assert.That(info.Roms.Length, Is.EqualTo(0), "no ROM");
            Assert.That(planned, Is.Not.Null);
            IsaResources resources = planned!.GetResources(IsaJumperSettings.Defaults(typeof(AdLibCard)));
            Assert.That(resources.Count, Is.EqualTo(1));
            Assert.That(resources[0].Kind, Is.EqualTo(IsaResourceKind.IoPorts));
            Assert.That(resources[0].First, Is.EqualTo(0x388u));
            Assert.That(resources[0].Last, Is.EqualTo(0x389u));
        }

        /// <summary>
        /// The card list puts the card in the slot it names; the guide's detection finds it there,
        /// the chip is in the mixer, and the list reads the card back in that slot.
        /// </summary>
        [Test]
        public void CardList_PutsTheCardInTheSlotItNames_AndTheGuidesDetectionFindsIt()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=adlib" });
            bool inSlot4 = machine.Isa.CardIn(4) is AdLibCard;
            bool fitted = machine.AdLibFitted;
            bool detected = Detect(machine);
            bool inMixer = MixerHas(machine, machine.AdLibChip);
            IsaCardSetup current = machine.CurrentCardSetup();
            string[] args = current.ToArgs(machine.CardCatalogue);
            int problems = machine.CardSetupProblems().Count;
            machine.Dispose();

            Assert.That(inSlot4, Is.True);
            Assert.That(fitted, Is.True);
            Assert.That(detected, Is.True);
            Assert.That(inMixer, Is.True);
            Assert.That(current.CardIn(4), Is.EqualTo("adlib"));
            Assert.That(args, Does.Contain("--isa4=adlib"));
            Assert.That(problems, Is.EqualTo(0));
        }

        /// <summary>
        /// The older adlib setting puts the card in the highest free slot. A new machine has cards
        /// in slots 1, 2, 3, 6, 7 and 8 (the disk cards in 6 and 8 since 2026-11-17), so that is
        /// slot 5.
        /// </summary>
        [Test]
        public void AdLibSetting_PutsTheCardInTheHighestFreeSlot()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--adlib=true" });
            int slot = machine.Isa.SlotOf(machine.AdLib);
            machine.Dispose();

            // Slot 4: since 2026-11-18 the video card is in slot 5 of the default card set.
            Assert.That(slot, Is.EqualTo(4));
        }

        /// <summary>
        /// adlib=false takes the card out of whichever slot it is in, also one the card list chose.
        /// </summary>
        [Test]
        public void AdLibSetting_False_TakesTheCardOutOfTheSlotTheCardListChose()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=adlib" });

            machine.ConfigureFromArgs(new[] { "--adlib=false" });
            bool empty = machine.Isa.CardIn(4) == null;
            bool fitted = machine.AdLibFitted;
            byte status = machine.Bus.ReadIO(0x388);
            machine.Dispose();

            Assert.That(empty, Is.True);
            Assert.That(fitted, Is.False);
            Assert.That(status, Is.EqualTo((byte)0xFF), "nothing answers at 388h");
        }

        /// <summary>
        /// An AdLib card and a Sound Blaster both have a YM3812 at 388h-389h. Two chips on the same
        /// ports are not emulated, so the card in the higher slot is left out with a problem that
        /// names the other card and its slot.
        /// </summary>
        [Test]
        public void AdLibAndSoundBlaster_TheCardInTheHigherSlotIsLeftOut()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=adlib", "--isa5=sb20" });
            bool adlibIn3 = machine.Isa.CardIn(3) is AdLibCard;
            bool slot5Empty = machine.Isa.CardIn(5) == null;
            IReadOnlyList<string> problems = machine.CardSetupProblems();
            machine.Dispose();

            Assert.That(adlibIn3, Is.True);
            Assert.That(slot5Empty, Is.True);
            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0], Does.StartWith("Slot 5 (Sound Blaster 2.0"));
            Assert.That(problems[0], Does.Contain("AdLib Music Synthesizer Card in slot 3"));
            Assert.That(problems[0], Does.Contain("388h-389h"));
            Assert.That(problems[0], Does.EndWith("The slot is left empty."));
        }

        /// <summary>
        /// In a planned list (the configuration window), the details of a Sound Blaster placed
        /// after an AdLib card say the machine will leave its slot empty and why; the AdLib card's
        /// own details say nothing, as it has no ROM and nothing before it.
        /// </summary>
        [Test]
        public void CardDetails_OfTheSecondFmCard_SayItsSlotWillBeLeftEmpty()
        {
            PcAt486Machine machine = new PcAt486Machine();
            IsaCardSetup setup = machine.DefaultCardSetup();
            setup.SetCard(3, "adlib");
            setup.SetCard(5, "sb20");
            string adlib = machine.CardDetails(setup, 3);
            string soundBlaster = machine.CardDetails(setup, 5);
            machine.Dispose();

            Assert.That(adlib, Is.EqualTo(string.Empty));
            Assert.That(soundBlaster, Does.StartWith("The AdLib Music Synthesizer Card in slot 3 already has an FM chip answering at ports 388h-389h,"
                + " and two chips on the same ports are not emulated, so the machine leaves this slot empty."));
        }

        /// <summary>
        /// A machine reset reaches the chip through the bus RESET DRV line: the registers clear and
        /// a running timer stops, so the restarted machine is silent (YM3812 Application Manual
        /// p.5, the IC pin).
        /// </summary>
        [Test]
        public void AMachineReset_ClearsTheChip()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=adlib" });
            WriteRegister(machine, 0x20, 0x21);
            WriteRegister(machine, 0x02, 0xFF);
            WriteRegister(machine, 0x04, 0x01);

            machine.Reset();
            byte register20 = machine.AdLibChip.PeekRegister(0x20);
            byte register02 = machine.AdLibChip.PeekRegister(0x02);
            RunMicroseconds(machine, 200);
            byte status = machine.Bus.ReadIO(0x388);
            machine.Dispose();

            Assert.That(register20, Is.EqualTo((byte)0x00));
            Assert.That(register02, Is.EqualTo((byte)0x00));
            Assert.That(status & 0xE0, Is.EqualTo(0x00), "timer 1 was stopped by the reset");
        }

        /// <summary>
        /// A read of the data port, 389h, gives FFh: the guide calls the port "write only" (p.3)
        /// and neither guide says what a read gives (BUGS row "AdLib card").
        /// </summary>
        [Test]
        public void TheDataPortReadsFF()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=adlib" });
            WriteRegister(machine, 0x04, 0x60);
            WriteRegister(machine, 0x04, 0x80);
            byte data = machine.Bus.ReadIO(0x389);
            machine.Dispose();

            Assert.That(data, Is.EqualTo((byte)0xFF));
        }

        // The AdLib programming guide's detection sequence.
        private static bool Detect(PcAt486Machine machine)
        {
            WriteRegister(machine, 0x04, 0x60);
            WriteRegister(machine, 0x04, 0x80);
            byte first = machine.Bus.ReadIO(0x388);
            WriteRegister(machine, 0x02, 0xFF);
            WriteRegister(machine, 0x04, 0x21);
            RunMicroseconds(machine, 100);
            byte second = machine.Bus.ReadIO(0x388);
            WriteRegister(machine, 0x04, 0x60);
            WriteRegister(machine, 0x04, 0x80);
            return (first & 0xE0) == 0x00 && (second & 0xE0) == 0xC0;
        }

        private static void WriteRegister(PcAt486Machine machine, int register, int value)
        {
            machine.Bus.WriteIO(0x388, (byte)register);
            machine.Bus.WriteIO(0x389, (byte)value);
        }

        // Machine time without running the CPU: the scheduler clocks the devices.
        private static void RunMicroseconds(PcAt486Machine machine, int microseconds)
        {
            int cycles = (int)(machine.CpuClockHz * microseconds / 1_000_000.0);
            machine.DeviceScheduler!.ProcessTicks(cycles);
        }

        private static bool MixerHas(PcAt486Machine machine, ISoundChip chip)
        {
            System.Collections.Generic.IReadOnlyList<ISoundChip> chips = ((SoundMixer)((IAudioMachine)machine).Mixer).GetChips();
            for (int i = 0; i < chips.Count; i++)
            {
                if (ReferenceEquals(chips[i], chip))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
