//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The monitor option. A monochrome monitor shows the dots of the video signal as they are: lit or
    /// dark, no colour. The dots come from the Apple IIe Technical Reference Manual, chapter 2 (Tables
    /// 2-7 and 2-8) and chapter 7: a low-resolution block is its four bits sent out over and over at
    /// 14 MHz, one bit for each of the 560 positions.
    /// </summary>
    [TestFixture]
    public class AppleIIMonitorTests
    {
        private const uint Black = 0xFF000000;
        private const uint White = 0xFFFFFFFF;

        private static uint Dot(AppleIIMachine machine, int x, int y) =>
            machine.Video.GetDisplayBuffer()![(y * machine.Video.Capabilities.Width) + x];

        // The first positions of a line: '#' lit, '.' black, '?' anything else.
        private static string Dots(AppleIIMachine machine, int y, int count, uint lit)
        {
            char[] line = new char[count];
            for (int x = 0; x < count; x++)
            {
                uint dot = Dot(machine, x, y);
                line[x] = dot == lit ? '#' : dot == Black ? '.' : '?';
            }
            return new string(line);
        }

        private static AppleIIMachine Create(Type model, string monitor)
        {
            AppleIIMachine machine = (AppleIIMachine)Activator.CreateInstance(model)!;
            machine.ConfigureFromArgs(new[] { "--monitor=" + monitor });
            return machine;
        }

        private static void Show(AppleIIMachine machine, params uint[] switches)
        {
            for (int i = 0; i < switches.Length; i++) machine.Bus.ReadMemory(switches[i]);
            machine.Video.RenderFrame();
        }

        [TestCase(typeof(AppleIIMachine))]
        [TestCase(typeof(AppleIIOriginalMachine))]
        [TestCase(typeof(AppleIIPlusMachine))]
        [TestCase(typeof(AppleIIJPlusMachine))]
        [TestCase(typeof(AppleIIeMachine))]
        [TestCase(typeof(AppleIIeEnhancedMachine))]
        [TestCase(typeof(AppleIICloneMachine))]
        public void EveryModel_HasTheMonitorOption_AndStartsInColor(Type model)
        {
            MachineOptionDescriptor? option = null;
            var options = MachineOptionParser.GetOptions(model);
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "monitor") option = options[i];
            }

            Assert.That(option, Is.Not.Null);
            Assert.That(option!.Default, Is.EqualTo("color"));
            Assert.That(option.RequiresReset, Is.False);
        }

        [TestCase("white", 0xFFFFFFFFu)]
        [TestCase("green", 0xFF33FF33u)]
        [TestCase("amber", 0xFFFFB000u)]
        public void Text_IsLitInTheColorOfTheMonitor_AlsoInverse(string monitor, uint lit)
        {
            AppleIIMachine machine = Create(typeof(AppleIIPlusMachine), monitor);
            machine.Memory.MainRam[0x0400] = 0xA0;      // a space
            machine.Memory.MainRam[0x0401] = 0x20;      // an inverse space

            Show(machine, 0xC051, 0xC054);

            Assert.That(Dots(machine, 0, 28, lit), Is.EqualTo("..............##############"));
        }

        [Test]
        public void HighRes_LoneDots_AreWhite_AndTheGapBetweenThemIsBlack()
        {
            AppleIIMachine machine = Create(typeof(AppleIIPlusMachine), "white");
            machine.Memory.MainRam[0x2000] = 0x05;
            machine.Memory.MainRam[0x2400] = 0x85;      // half a dot later

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057);

            Assert.That(Dots(machine, 0, 14, White), Is.EqualTo("##..##........"));
            Assert.That(Dots(machine, 1, 14, White), Is.EqualTo(".##..##......."));
        }

        [Test]
        public void LowRes_ABlock_IsItsFourBitsOverAndOver()
        {
            AppleIIMachine machine = Create(typeof(AppleIIPlusMachine), "white");
            machine.Memory.MainRam[0x0400] = 0x51;      // magenta over gray 1
            machine.Memory.MainRam[0x0401] = 0x5F;      // white over gray 1

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC056);

            Assert.That(Dots(machine, 0, 28, White), Is.EqualTo("#...#...#...#.##############"));
            Assert.That(Dots(machine, 4, 28, White), Is.EqualTo("#.#.#.#.#.#.#.#.#.#.#.#.#.#."));
        }

        [Test]
        public void DoubleHighRes_ShowsEachOfThe560Dots()
        {
            AppleIIMachine machine = Create(typeof(AppleIIeMachine), "white");
            machine.Memory.AuxRam[0x2000] = 0x09;
            machine.Memory.MainRam[0x2000] = 0x81;      // bit 7 is not a dot
            machine.Bus.WriteMemory(0xC00D, 0);         // 80 columns

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057, 0xC05E);

            Assert.That(Dots(machine, 0, 14, White), Is.EqualTo("#..#...#......"));
        }

        /// <summary>The option can be changed while the machine runs, back to colour too.</summary>
        [Test]
        public void TheMonitor_CanBeChangedWhileTheMachineRuns()
        {
            AppleIIMachine machine = Create(typeof(AppleIIPlusMachine), "green");
            machine.Memory.MainRam[0x2000] = 0x01;
            machine.ConfigureFromArgs(new[] { "--monitor=color" });

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057);

            Assert.That(Dot(machine, 0, 0), Is.EqualTo(0xFFDD22DDu), "purple");
        }

        [Test]
        public void AnUnknownMonitor_IsRefused()
        {
            Assert.That(() => Create(typeof(AppleIIPlusMachine), "blue"),
                Throws.ArgumentException.With.Message.Contains("amber"));
        }
    }
}
