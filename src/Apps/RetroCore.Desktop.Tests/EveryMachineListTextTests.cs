//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// What the machine list says about a machine, its picture size, processor and maker, is right and
    /// spelled one way. The list groups and filters on these words, so a second spelling makes a
    /// second group.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class EveryMachineListTextTests
    {
        /// <summary>
        /// The size in the list is the size of the picture the machine's display chip makes when the
        /// machine is switched on, with the same pixel shape. No size (0 x 0) stands for a machine
        /// whose picture size a program chooses, such as the Color Computer 3.
        /// </summary>
        /// <remarks>
        /// <c>XFactor</c> and <c>YFactor</c> of <c>[Machine]</c> also hold how much the runner enlarges
        /// the picture (2 x 2 and 3 x 3 for square pixels), so only their ratio is compared.
        /// </remarks>
        [Test]
        public void ThePictureSizeInTheList_IsTheDisplayChipsSize()
        {
            List<Type> machines = EveryMachineStorageSlotGateTests.FindMachineTypes();
            StringBuilder problems = new StringBuilder();
            for (int i = 0; i < machines.Count; i++)
            {
                CheckPicture(machines[i], problems);
                GC.Collect(); // some machines have 1 GiB of RAM
            }
            Assert.That(problems.ToString(), Is.Empty);
        }

        /// <summary>
        /// Machines with the same processor name it the same way, and no maker appears once with and
        /// once without the rest of its name.
        /// </summary>
        [Test]
        public void EachProcessorAndMaker_HasOneSpelling()
        {
            List<Type> machines = EveryMachineStorageSlotGateTests.FindMachineTypes();
            Dictionary<string, string> familyOfDigits = new Dictionary<string, string>();
            List<string> vendors = new List<string>();
            StringBuilder problems = new StringBuilder();
            for (int i = 0; i < machines.Count; i++)
            {
                MachineAttribute text = machines[i].GetCustomAttribute<MachineAttribute>(false)!;

                // "MOS6502" and "6502" are one processor, and so are "MC68000" and "MC68K".
                string digits = PartNumber(text.Family);
                if (digits.Length > 0)
                {
                    if (!familyOfDigits.TryGetValue(digits, out string? spelling)) familyOfDigits.Add(digits, text.Family);
                    else if (spelling != text.Family) problems.AppendLine($"{machines[i].Name}: Family \"{text.Family}\", others say \"{spelling}\"");
                }
                if (!vendors.Contains(text.Vendor)) vendors.Add(text.Vendor);
            }
            for (int i = 0; i < vendors.Count; i++)
            {
                for (int j = 0; j < vendors.Count; j++)
                {
                    if (vendors[j].StartsWith(vendors[i] + " ", StringComparison.OrdinalIgnoreCase)) problems.AppendLine($"Vendor \"{vendors[i]}\" and \"{vendors[j]}\"");
                }
            }
            Assert.That(problems.ToString(), Is.Empty);
        }

        private static void CheckPicture(Type type, StringBuilder problems)
        {
            MachineAttribute text = type.GetCustomAttribute<MachineAttribute>(false)!;
            MachineBase machine = (MachineBase)Activator.CreateInstance(type)!;
            try
            {
                IDisplayChip? display = (machine as IGraphicsMachine)?.Display;
                if (display == null || (text.ScreenWidth == 0 && text.ScreenHeight == 0)) return;

                // The VGA card of a PC/AT has no picture before the BIOS has set a mode. Its size is
                // checked with a BIOS in PcAtVideoCardTests.
                DisplayCapabilities picture = display.Capabilities;
                if (picture.Width == 0)
                {
                    TestContext.Out.WriteLine(type.Name + ": no picture at switch-on");
                    return;
                }
                bool sameShape = Factor(text.XFactor) * Factor(picture.YFactor) == Factor(text.YFactor) * Factor(picture.XFactor);
                if (text.ScreenWidth == picture.Width && text.ScreenHeight == picture.Height && sameShape) return;
                problems.AppendLine($"{type.Name}: the list says {Size(text.ScreenWidth, text.ScreenHeight, text.XFactor, text.YFactor)}, "
                    + $"the display chip makes {Size(picture.Width, picture.Height, picture.XFactor, picture.YFactor)}");
            }
            finally
            {
                (machine as IDisposable)?.Dispose();
            }
        }

        private static string Size(int width, int height, int xFactor, int yFactor)
            => width + "x" + height + ", pixels " + Factor(xFactor) + "x" + Factor(yFactor);

        // A factor of 0 means: not given, 1.
        private static int Factor(int factor) => Math.Max(factor, 1);

        // The digits of a part number, with 68K written out.
        private static string PartNumber(string family)
        {
            StringBuilder digits = new StringBuilder();
            string name = family.Replace("68K", "68000", StringComparison.Ordinal);
            for (int i = 0; i < name.Length; i++)
            {
                if (char.IsDigit(name[i])) digits.Append(name[i]);
            }
            return digits.ToString();
        }
    }
}
