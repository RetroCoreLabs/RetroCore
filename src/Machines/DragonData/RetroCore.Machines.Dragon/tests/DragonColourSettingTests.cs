//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Motorola.Video.MC6847;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The machine setting "Colour" of the Dragon 32 and the Dragon 64: the colour knob of the television.
    /// </summary>
    /// <remarks>
    /// The colours named here are the ones MC6847ColourTests, with the chip, works out from the voltages of
    /// Motorola's MC6847 data sheet (1984, page 3 and figure 10): as the chip gives them, with half the colour
    /// signal, and with none.
    /// </remarks>
    [TestFixture]
    [Category("VDG")]
    public class DragonColourSettingTests
    {
        private const uint Rgb = 0x00FFFFFF;
        private const int CyclesInTwoFields = 2 * 262 * 57;

        // Green, yellow, blue, red, buff, cyan, magenta, orange.
        private static readonly uint[] s_full = { 0x1BFF00, 0xFFFF1F, 0x3C12FF, 0xB9003C, 0xFFFFFF, 0x1BD999, 0xFF2FFF, 0xFF8300 };
        private static readonly uint[] s_soft = { 0x5ACE29, 0xFFFF8F, 0x3C27AB, 0x7A1C3C, 0xFFFFFF, 0x5AB999, 0xD864FF, 0xD88E29 };
        private static readonly uint[] s_none = { 0x999999, 0xFFFFFF, 0x3C3C3C, 0x3C3C3C, 0xFFFFFF, 0x999999, 0x999999, 0x999999 };

        /// <summary>
        /// The tests build the machines, which hold no ROM bytes of their own: fail them with the standard text
        /// when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        private static readonly string[] Models = { "dragon32", "dragon64" };

        private static MachineBase Make(string model) => model == "dragon32" ? new Dragon32Machine() : new Dragon64Machine();

        private static MC6847VDG Chip(MachineBase machine) =>
            machine is Dragon32Machine dragon32 ? dragon32.Vdg : ((Dragon64Machine)machine).Vdg;

        private static void Configure(MachineBase machine, string[] args) => ((IConfigurableMachine)machine).ConfigureFromArgs(args);

        // The text screen at $0400 with a full block of each colour in the first eight cells of every row. The
        // processor is not run: it would clear the screen.
        private static void ShowEightColours(MachineBase machine)
        {
            for (uint row = 0; row < 16; row++)
            {
                for (uint colour = 0; colour < 8; colour++)
                {
                    machine.Bus.WriteMemory(0x0400 + (row * 32) + colour, (byte)(0x8F | (colour << 4)));
                }
            }
        }

        private static void CheckPicture(MC6847VDG chip, uint[] expected, string what)
        {
            chip.Tick(CyclesInTwoFields);
            uint[] picture = chip.DisplayMemory;
            for (int colour = 0; colour < 8; colour++)
            {
                uint top = picture[colour * 8] & Rgb;
                uint bottom = picture[(191 * 256) + (colour * 8)] & Rgb;
                Assert.That(top, Is.EqualTo(expected[colour]), $"{what}: colour {colour} in the first line is {top:X6}, should be {expected[colour]:X6}");
                Assert.That(bottom, Is.EqualTo(expected[colour]), $"{what}: colour {colour} in the last line is {bottom:X6}, should be {expected[colour]:X6}");
            }
        }

        private static MachineOptionDescriptor ColourOption(Type machine)
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(machine);
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "colour") return options[i];
            }
            Assert.Fail($"{machine.Name} has no option named colour");
            return null!;
        }

        /// <summary>
        /// The setting is listed with its three named steps, "As the chip gives it" first and as the default, and
        /// it is marked as one that needs no restart.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [Test]
        public void TheSetting_IsListedWithItsSteps([ValueSource(nameof(Models))] string model)
        {
            MachineOptionDescriptor option = ColourOption(Make(model).GetType());

            Assert.That(option.Kind, Is.EqualTo(MachineOptionKind.Enum));
            Assert.That(option.Default, Is.EqualTo("full"));
            Assert.That(option.RequiresReset, Is.False);
            Assert.That(option.Values, Is.EqualTo(new[] { "full", "soft", "none" }));
            Assert.That(option.ValueLabels, Is.EqualTo(new[] { "As the chip gives it", "Soft", "Black and white" }));
            for (int i = 0; i < option.ValueDescriptions.Count; i++)
            {
                Assert.That(option.ValueDescriptions[i], Is.Not.Empty, option.Values[i]);
            }
            Assert.That(option.Description, Is.Not.Empty);
        }

        /// <summary>
        /// A new machine shows the colours as the chip gives them.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [Test]
        public void ANewMachine_ShowsTheCalculatedColours([ValueSource(nameof(Models))] string model)
        {
            MachineBase machine = Make(model);
            ShowEightColours(machine);

            Assert.That(Chip(machine).ColourStrength, Is.EqualTo(1.0));
            CheckPicture(Chip(machine), s_full, model);
        }

        /// <summary>
        /// A stored setting, the name and the value as the settings of a machine are kept, reaches the chip the
        /// way every stored setting does: checked against the machine's options, made into arguments and handed
        /// to the machine. Read back from the arguments it is the same.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        /// <param name="choice">
        /// The stored value.
        /// </param>
        [Test]
        public void AStoredSetting_ReachesTheChip_AndIsReadBack(
            [ValueSource(nameof(Models))] string model,
            [Values("full", "soft", "none")] string choice)
        {
            MachineBase machine = Make(model);
            Dictionary<string, string> stored = new Dictionary<string, string> { ["colour"] = choice };

            string[] args = MachineOptionParser.BuildArgs(machine.GetType(), stored, out IReadOnlyList<string> errors);
            Assert.That(errors, Is.Empty);
            Assert.That(args, Is.EqualTo(new[] { "--colour=" + choice }));

            Configure(machine, args);
            double strength = choice == "full" ? 1.0 : choice == "soft" ? 0.5 : 0.0;
            Assert.That(Chip(machine).ColourStrength, Is.EqualTo(strength));

            Dictionary<string, string> read = MachineOptionParser.ReadArgs(machine.GetType(), args);
            Assert.That(read["colour"], Is.EqualTo(choice));

            ShowEightColours(machine);
            CheckPicture(Chip(machine), choice == "full" ? s_full : choice == "soft" ? s_soft : s_none, model + " " + choice);
        }

        /// <summary>
        /// The setting is changed while the machine shows a picture: the next whole picture has the new colours,
        /// and the machine is not reset (the screen memory is as it was).
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [Test]
        public void AChangeWhileRunning_ShowsInTheNextPicture([ValueSource(nameof(Models))] string model)
        {
            MachineBase machine = Make(model);
            ShowEightColours(machine);
            CheckPicture(Chip(machine), s_full, model + " at the start");

            Configure(machine, new[] { "--colour=soft" });
            CheckPicture(Chip(machine), s_soft, model + " soft");

            Configure(machine, new[] { "--colour=none" });
            CheckPicture(Chip(machine), s_none, model + " black and white");

            Configure(machine, new[] { "--colour=full" });
            CheckPicture(Chip(machine), s_full, model + " full again");
        }

        /// <summary>
        /// Arguments without the colour leave the colour as it is.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [Test]
        public void OtherSettings_LeaveTheColourAlone([ValueSource(nameof(Models))] string model)
        {
            MachineBase machine = Make(model);
            Configure(machine, new[] { "--colour=soft" });

            Configure(machine, new[] { "--quick-load=true" });
            Configure(machine, Array.Empty<string>());

            Assert.That(Chip(machine).ColourStrength, Is.EqualTo(0.5));
        }

        /// <summary>
        /// A value that is not one of the steps is turned away where stored settings are checked, and the machine
        /// refuses it too and keeps the colour it had.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [Test]
        public void AnUnknownStep_IsRefused([ValueSource(nameof(Models))] string model)
        {
            MachineBase machine = Make(model);
            Configure(machine, new[] { "--colour=soft" });

            Dictionary<string, string> stored = new Dictionary<string, string> { ["colour"] = "pale" };
            string[] args = MachineOptionParser.BuildArgs(machine.GetType(), stored, out IReadOnlyList<string> errors);
            Assert.That(args, Is.Empty);
            Assert.That(errors, Has.Count.EqualTo(1));

            Assert.That(() => Configure(machine, new[] { "--colour=pale" }), Throws.ArgumentException);
            Assert.That(Chip(machine).ColourStrength, Is.EqualTo(0.5));
        }
    }
}
