//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.AtariST;
using RetroCore.Machines.Base;
using RetroCore.Machines.Coco;
using RetroCore.Machines.MacClassic;
using RetroCore.Machines.Sun3;
using RetroCore.Desktop.Controls;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Whether the Windows cursor is hidden over the machine's display, on REAL machine objects.
    /// </summary>
    /// <remarks>
    /// <para><b>What this is for</b></para>
    /// Asked for 2026-10-24: the Sun-3 draws its own pointer in SunView, so the user wants the
    /// same "hide the Windows arrow" setting the Macintosh has, for every machine with a mouse.
    /// The rule lives in <see cref="HostCursorPolicy"/>; these tests feed it the real machine
    /// classes configured through their real option path, so a machine that forgets to declare
    /// or parse the option fails here, not in front of the user.
    ///
    /// <para>The machines are constructed but never run. Nothing here needs a ROM to boot: the
    /// option is a property of the object, read before the first instruction.</para>
    /// </remarks>
    [TestFixture]
    public class HostCursorPolicyTests
    {
        /// <summary>A stand-in PROM image: the Sun-3 refuses an empty one but never runs this one.</summary>
        private static readonly byte[] PlaceholderProm = CreatePlaceholderProm();

        /// <summary>Builds a small erased-PROM image.</summary>
        /// <returns>256 bytes of 0xFF.</returns>
        private static byte[] CreatePlaceholderProm()
        {
            byte[] image = new byte[256];
            for (int i = 0; i < image.Length; i++) image[i] = 0xFF;
            return image;
        }

        /// <summary>
        /// Turns a saved option set into the argument list the host hands the machine.
        /// </summary>
        /// <param name="machineType">The machine class whose declarations validate the values.</param>
        /// <param name="hostCursor">The saved <c>host-cursor</c> value.</param>
        /// <returns>The arguments, built by the same parser the host uses.</returns>
        /// <remarks>
        /// Goes through <see cref="MachineOptionParser.BuildArgs"/> on purpose: that is what
        /// rejects an option a machine has not declared, so a typo in a declaration fails here.
        /// </remarks>
        private static string[] SavedArgs(System.Type machineType, string hostCursor)
        {
            Dictionary<string, string> saved = new Dictionary<string, string>
            {
                { AbsolutePointerOptions.HostCursor, hostCursor },
            };

            string[] args = MachineOptionParser.BuildArgs(machineType, saved, out IReadOnlyList<string> errors);
            Assert.That(errors, Is.Empty, "the host-cursor option was refused for " + machineType.Name + ".");
            return args;
        }

        /// <summary>
        /// Every machine that takes a mouse declares the option, so it shows in Machine, Configure.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        [TestCase(typeof(Sun3Machine))]
        [TestCase(typeof(AtariSTMachine))]
        [TestCase(typeof(Coco3Machine))]
        [TestCase(typeof(MacClassicMachine))]
        [TestCase(typeof(RetroCore.Machines.MacIIci.MacIIciMachine))]
        public void EveryMouseMachine_DeclaresTheHostCursorOption(System.Type machineType)
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(machineType);
            bool found = false;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == AbsolutePointerOptions.HostCursor)
                {
                    found = true;
                    Assert.That(options[i].Kind, Is.EqualTo(MachineOptionKind.Bool),
                        "the option must render as a checkbox in the Configure window.");
                }
            }

            Assert.That(found, Is.True, machineType.Name + " takes mouse input but offers no host-cursor option.");
            Assert.That(typeof(IHostCursorMachine).IsAssignableFrom(machineType), Is.True,
                machineType.Name + " must answer IHostCursorMachine, or the host cannot read the choice.");
        }

        /// <summary>
        /// A Sun-3 shows the Windows arrow by default, and hides it once the option is off.
        /// </summary>
        [Test]
        public void Sun3_ShowsTheCursorByDefault_AndHidesItWhenAsked()
        {
            Sun3Machine machine = new Sun3Machine("60", PlaceholderProm);

            Assert.That(HostCursorPolicy.HidesHostCursor(machine), Is.False,
                "a fresh Sun-3 must behave as before the option existed: arrow shown.");
            Assert.That(HostCursorPolicy.WantsPointerGrab(machine), Is.False,
                "and must not hold the pointer.");

            machine.ConfigureFromArgs(SavedArgs(typeof(Sun3Machine), "false"));

            Assert.That(machine.ShowHostCursor, Is.False, "--host-cursor=false was ignored.");
            Assert.That(HostCursorPolicy.HidesHostCursor(machine), Is.True,
                "with the option off the Windows arrow must be hidden over the Sun screen.");
            Assert.That(HostCursorPolicy.WantsPointerGrab(machine), Is.True,
                "a hidden arrow over a relative mouse needs the grab, or the real pointer walks off "
                + "the display while the user is steering by the Sun arrow.");

            machine.ConfigureFromArgs(SavedArgs(typeof(Sun3Machine), "true"));
            Assert.That(HostCursorPolicy.HidesHostCursor(machine), Is.False, "turning it back on must show it again.");
        }

        /// <summary>
        /// An argument list that does not mention the option leaves the Sun-3's choice alone.
        /// </summary>
        /// <remarks>
        /// The host calls ConfigureFromArgs for other reasons too (a storage flag). The Mac
        /// resets to its default on such a call; the relative-mouse machines keep the current
        /// value, so a disk mount cannot quietly bring the second arrow back.
        /// </remarks>
        [Test]
        public void Sun3_KeepsItsChoice_WhenAnotherOptionIsApplied()
        {
            Sun3Machine machine = new Sun3Machine("60", PlaceholderProm);
            machine.ConfigureFromArgs(new[] { "--host-cursor=false" });
            machine.ConfigureFromArgs(new[] { "--net=none" });

            Assert.That(machine.ShowHostCursor, Is.False, "an unrelated option reset the host-cursor choice.");
        }

        /// <summary>
        /// The Atari ST and the CoCo 3 follow the same rule as the Sun-3.
        /// </summary>
        [Test]
        public void AtariSTAndCoco3_HideTheCursorWhenAsked()
        {
            AtariSTMachine st = new AtariSTMachine("1040", null);
            Assert.That(HostCursorPolicy.HidesHostCursor(st), Is.False, "the ST default is to show the arrow.");
            st.ConfigureFromArgs(SavedArgs(typeof(AtariSTMachine), "false"));
            Assert.That(HostCursorPolicy.HidesHostCursor(st), Is.True, "the ST ignored --host-cursor=false.");

            Coco3Machine coco = new Coco3Machine();
            Assert.That(HostCursorPolicy.HidesHostCursor(coco), Is.False, "the CoCo 3 default is to show the arrow.");
            coco.ConfigureFromArgs(SavedArgs(typeof(Coco3Machine), "false"));
            Assert.That(HostCursorPolicy.HidesHostCursor(coco), Is.True, "the CoCo 3 ignored --host-cursor=false.");
        }

        /// <summary>
        /// The Macintosh keeps exactly the rule it had: hidden by default, shown on request.
        /// </summary>
        [Test]
        public void Mac_HidesTheCursorByDefault_AndShowsItWhenAsked()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            machine.ConfigureFromArgs(System.Array.Empty<string>());

            Assert.That(HostCursorPolicy.HidesHostCursor(machine), Is.True,
                "the Mac draws its own arrow; its default is to hide the Windows one.");
            Assert.That(HostCursorPolicy.WantsPointerGrab(machine), Is.True,
                "and to hold the pointer after a click, as it always has.");

            machine.ConfigureFromArgs(SavedArgs(typeof(MacClassicMachine), "true"));
            Assert.That(HostCursorPolicy.HidesHostCursor(machine), Is.False, "--host-cursor=true must show the arrow.");
            Assert.That(HostCursorPolicy.WantsPointerGrab(machine), Is.False, "and must not hold the pointer.");
        }

        /// <summary>
        /// With absolute delivery off, the Mac still shows the cursor — the rule it had before.
        /// </summary>
        /// <remarks>
        /// Pins the unchanged corner of the Mac rule, so generalising the setting cannot quietly
        /// change the machine that already worked.
        /// </remarks>
        [Test]
        public void Mac_WithAbsoluteMouseOff_KeepsTheCursorShown()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            machine.ConfigureFromArgs(new[] { "--absolute-mouse=false", "--host-cursor=false" });

            Assert.That(HostCursorPolicy.HidesHostCursor(machine), Is.False,
                "the Mac rule hides the arrow only while absolute delivery is on.");
        }

        /// <summary>
        /// No machine, or a machine without a mouse, never hides the cursor.
        /// </summary>
        [Test]
        public void NoMachine_NeverHidesTheCursor()
        {
            Assert.That(HostCursorPolicy.HidesHostCursor(null), Is.False);
            Assert.That(HostCursorPolicy.WantsPointerGrab(null), Is.False);
            Assert.That(HostCursorPolicy.HidesHostCursor(new object()), Is.False);
        }
    }
}
