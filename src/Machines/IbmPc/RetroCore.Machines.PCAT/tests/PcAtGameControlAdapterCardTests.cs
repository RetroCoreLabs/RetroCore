//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Buses.Isa.GamePort;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The IBM Game Control Adapter as the ISA card <c>gameport</c>: port 201h, four one-shots
    /// timed by the resistance on each input, four buttons, and the host's game controllers.
    /// </summary>
    /// <remarks>
    /// Page numbers are those of the IBM Personal Computer Technical Reference, 6025008, August
    /// 1981: the adapter p.2-117 to 2-122, its logic p.D-49, and the BIOS listing p.A-17.
    /// </remarks>
    [TestFixture]
    public class PcAtGameControlAdapterCardTests
    {
        private const ushort GamePort = 0x201;

        /// <summary>
        /// A new machine has no game port: nothing answers at 201h.
        /// </summary>
        [Test]
        public void ByDefault_NoGamePortIsFitted()
        {
            PcAt486Machine machine = new PcAt486Machine();

            Assert.That(machine.Bus.ReadIO(GamePort), Is.EqualTo((byte)0xFF));
        }

        /// <summary>
        /// A card just put in reads the buttons up (bits 7-4 at 1) and the one-shots at 0, which
        /// is what IBM's BIOS looks for to find the card without firing it (p.A-17).
        /// </summary>
        [Test]
        public void JustFitted_ReadsF0h_AsTheBiosExpects()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=gameport" });

            byte value = machine.Bus.ReadIO(GamePort);
            Assert.That(value, Is.EqualTo((byte)0xF0));
            Assert.That(value & 0x0F, Is.EqualTo(0), "the BIOS's TEST AL,0FH finds the card");
        }

        /// <summary>
        /// A write fires all four one-shots; each falls on its own when its time from the
        /// equation has passed, measured in microseconds of machine time on a 6 MHz and a 25 MHz
        /// machine alike.
        /// </summary>
        /// <param name="model">
        /// The machine: 286 at 6 MHz or 486 at 25 MHz.
        /// </param>
        [TestCase("286")]
        [TestCase("486")]
        public void AWrite_FiresTheFourOneShots_AndEachFallsAtItsOwnTime(string model)
        {
            PcAtMachineBase machine = model == "286" ? new PcAt286Machine() : new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=gameport" });
            GameControlAdapterCard card = GamePortIn(machine, 4);
            card.GamePort.SetResistance(PcGamePort.JoystickAX, 0);         // 24.2 us
            card.GamePort.SetResistance(PcGamePort.JoystickAY, 10_000);    // 134.2 us
            card.GamePort.SetResistance(PcGamePort.JoystickBX, 50_000);    // 574.2 us
            card.GamePort.SetResistance(PcGamePort.JoystickBY, 100_000);   // 1124.2 us

            machine.Bus.WriteIO(GamePort, 0x00);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x0F), "all four high after the fire");

            RunMicroseconds(machine, 23);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x0F), "A X still high at 23 us");
            RunMicroseconds(machine, 2);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x0E), "A X fell by 25 us");
            RunMicroseconds(machine, 108);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x0E), "A Y still high at 133 us");
            RunMicroseconds(machine, 2);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x0C), "A Y fell by 135 us");
            RunMicroseconds(machine, 438);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x0C), "B X still high at 573 us");
            RunMicroseconds(machine, 2);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x08), "B X fell by 575 us");
            RunMicroseconds(machine, 548);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x08), "B Y still high at 1123 us");
            RunMicroseconds(machine, 2);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x00), "B Y fell by 1125 us");
            Assert.That(machine.Bus.ReadIO(GamePort) & 0xF0, Is.EqualTo(0xF0), "no button down");
            machine.Dispose();
        }

        /// <summary>
        /// An input with nothing connected never charges: its bit stays 1 once fired.
        /// </summary>
        [Test]
        public void AnOpenInput_StaysHighAfterTheFire()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=gameport" });
            GameControlAdapterCard card = GamePortIn(machine, 4);
            card.GamePort.SetResistance(PcGamePort.JoystickBX, PcGamePort.OpenInput);
            card.GamePort.SetResistance(PcGamePort.JoystickBY, PcGamePort.OpenInput);

            machine.Bus.WriteIO(GamePort, 0xFF);
            RunMicroseconds(machine, 10_000);

            Assert.That(machine.Bus.ReadIO(GamePort) & 0x0F, Is.EqualTo(0x0C), "joystick B is not there");
            machine.Dispose();
        }

        /// <summary>
        /// A second write while a one-shot runs does not start it again (the NE558's output is
        /// independent of the trigger); a write after it fell starts a full new pulse.
        /// </summary>
        [Test]
        public void AWriteWhileRunning_DoesNotRestartTheOneShot()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=gameport" });
            GameControlAdapterCard card = GamePortIn(machine, 4);
            card.GamePort.SetResistance(PcGamePort.JoystickAX, 100_000);   // 1124.2 us

            machine.Bus.WriteIO(GamePort, 0x00);
            RunMicroseconds(machine, 1_000);
            machine.Bus.WriteIO(GamePort, 0x00);
            RunMicroseconds(machine, 126);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x01, Is.EqualTo(0), "fell at 1124.2 us after the first write");

            machine.Bus.WriteIO(GamePort, 0x00);
            RunMicroseconds(machine, 1_123);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x01, Is.EqualTo(1), "a new full pulse");
            machine.Dispose();
        }

        /// <summary>
        /// A machine reset does not reach the card (RESET DRV is unused, p.2-119): a one-shot
        /// running over the reset falls at the same machine time as without it.
        /// </summary>
        [Test]
        public void AMachineReset_LeavesARunningOneShotRunning()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=gameport" });
            GameControlAdapterCard card = GamePortIn(machine, 4);
            card.GamePort.SetResistance(PcGamePort.JoystickAX, 100_000);   // 1124.2 us

            RunMicroseconds(machine, 5_000);
            machine.Bus.WriteIO(GamePort, 0x00);
            RunMicroseconds(machine, 600);
            machine.Reset();
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x01, Is.EqualTo(1), "still high after the reset");
            RunMicroseconds(machine, 523);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x01, Is.EqualTo(1), "still high at 1123 us");
            RunMicroseconds(machine, 2);
            Assert.That(machine.Bus.ReadIO(GamePort) & 0x01, Is.EqualTo(0), "fell by 1125 us");
            machine.Dispose();
        }

        /// <summary>
        /// The buttons read 0 while pressed, on bits 4 (A #1), 5 (A #2), 6 (B #1) and 7 (B #2).
        /// </summary>
        [Test]
        public void Buttons_ReadZeroWhilePressed()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=gameport" });
            GameControlAdapterCard card = GamePortIn(machine, 4);

            card.GamePort.SetButton(0, true);
            Assert.That(machine.Bus.ReadIO(GamePort), Is.EqualTo((byte)0xE0));
            card.GamePort.SetButton(3, true);
            Assert.That(machine.Bus.ReadIO(GamePort), Is.EqualTo((byte)0x60));
            card.GamePort.SetButton(0, false);
            Assert.That(machine.Bus.ReadIO(GamePort), Is.EqualTo((byte)0x70));
            machine.Dispose();
        }

        /// <summary>
        /// The host's game controllers reach the card through the shared controller code: pad 1 is
        /// joystick A, pad 2 joystick B; the left stick's X and Y, -32768 is 0 ohm and 32767 is
        /// 100 K; a face button is button #1 and the right shoulder button #2.
        /// </summary>
        [Test]
        public void HostControllers_DriveJoysticksAAndB()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa4=gameport" });
            GameControlAdapterCard card = GamePortIn(machine, 4);

            GamepadInbox pads = new GamepadInbox();
            ControllerRouter router = new ControllerRouter(pads);
            router.Attach(machine);
            pads.Connect(10, "pad 1");
            pads.Connect(11, "pad 2");
            pads.Publish(10, new GamepadState(GamepadButtons.None, short.MinValue, short.MaxValue, 0, 0, 0, 0));
            pads.Publish(11, new GamepadState(GamepadButtons.None, 0, short.MinValue, 0, 0, 0, 0));
            router.Update();
            Assert.That(card.GamePort.Resistance(PcGamePort.JoystickAX), Is.EqualTo(0));
            Assert.That(card.GamePort.Resistance(PcGamePort.JoystickAY), Is.EqualTo(100_000));
            Assert.That(card.GamePort.Resistance(PcGamePort.JoystickBX), Is.EqualTo(50_000));
            Assert.That(card.GamePort.Resistance(PcGamePort.JoystickBY), Is.EqualTo(0));

            pads.Publish(10, new GamepadState(GamepadButtons.RightShoulder, short.MinValue, short.MaxValue, 0, 0, 0, 0));
            pads.Publish(11, new GamepadState(GamepadButtons.South, 0, short.MinValue, 0, 0, 0, 0));
            router.Update();
            Assert.That(machine.Bus.ReadIO(GamePort) & 0xF0, Is.EqualTo(0x90), "A #2 and B #1 down");
            pads.Publish(10, new GamepadState(GamepadButtons.None, short.MinValue, short.MaxValue, 0, 0, 0, 0));
            router.Update();
            Assert.That(machine.Bus.ReadIO(GamePort) & 0xF0, Is.EqualTo(0xB0), "B #1 down");
            machine.Dispose();
        }

        private static GameControlAdapterCard GamePortIn(PcAtMachineBase machine, int slot)
        {
            IIsaCard? card = machine.Isa.CardIn(slot);
            Assert.That(card, Is.InstanceOf<GameControlAdapterCard>(), "the game port is in slot " + slot);
            return (GameControlAdapterCard)card!;
        }

        // Machine time without running the CPU: the scheduler's clock moves on.
        private static void RunMicroseconds(PcAtMachineBase machine, int microseconds)
        {
            int cycles = (int)(machine.CpuClockHz * microseconds / 1_000_000.0);
            machine.DeviceScheduler!.ProcessTicks(cycles);
        }
    }
}
