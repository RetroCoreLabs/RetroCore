//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Absolute pointer mode places the compact Mac's cursor on the pixel it is given.
    /// </summary>
    /// <remarks>
    /// <para><b>What the mode is for</b></para>
    /// The quadrature path feeds the guest's real mouse hardware, so the System applies its own
    /// acceleration curve and the two pointers drift apart whenever the host pointer is stopped
    /// by a window edge while the guest pointer still has room. Absolute mode writes the System's
    /// cursor globals directly, so the guest pointer lands on exactly the pixel asked for. It is
    /// a MODE, not a replacement: a grabbed or full-screen host, and anything reading the mouse
    /// hardware directly, still wants the relative path.
    ///
    /// <para><b>What is asserted</b></para>
    /// That the System's own RawMouse global holds the requested coordinate, that switching the
    /// mode off genuinely stops delivery, and that the pointer is pinned to the screen rather than
    /// being allowed off it. These read guest memory because that is the only place the answer lives — a mode
    /// flag being set proves nothing about where the cursor went.
    /// </remarks>
    [TestFixture]
    public class MacCompactAbsolutePointerTests
    {
        /// <summary>
        /// Low-memory RawMouse — a Point of vertical word then horizontal word.
        /// </summary>
        private const uint RawMouse = 0x082C;

        /// <summary>
        /// Instructions per Run call while settling the boot.
        /// </summary>
        private const int BootChunkInstructions = 130_560;

        /// <summary>
        /// Run calls needed to reach the Finder desktop.
        /// </summary>
        private const int BootChunks = 400;

        /// <summary>
        /// Reads the System's RawMouse global.
        /// </summary>
        /// <param name="machine">
        /// The machine to read.
        /// </param>
        /// <param name="vertical">
        /// Vertical coordinate.
        /// </param>
        /// <param name="horizontal">
        /// Horizontal coordinate.
        /// </param>
        private static void ReadRawMouse(MacClassicMachine machine, out int vertical, out int horizontal)
        {
            uint packed = 0;
            for (int b = 0; b < 4; b++)
            {
                packed = (packed << 8) | machine.Bus.ReadMemory(RawMouse + (uint)b);
            }
            vertical = (short)((packed >> 16) & 0xFFFF);
            horizontal = (short)(packed & 0xFFFF);
        }

        /// <summary>
        /// Builds a compact Mac with its real ROM and boots it to the desktop.
        /// </summary>
        /// <param name="configId">
        /// Model id, such as "Plus".
        /// </param>
        /// <returns>
        /// The booted machine, or null when its ROM or boot floppy is not installed.
        /// </returns>
        private static MacClassicMachine? Booted(string configId)
        {
            string romsDir = RetroCorePaths.GetMachineRomsRoot("Macintosh");
            uint expected = MacRomLoader.GetExpectedChecksum(configId);
            if (!MacRomLoader.TryLoadRomByChecksum(romsDir, expected, out byte[] rom)) return null;

            // The Plus boots System Tools through the patched ROM path; the 128K and 512K have the
            // chip path only (their 64 KB ROM has no driver the patch knows) and boot System 1.1
            // from a 400K image through the IWM.
            bool chipOnly = configId == "128" || configId == "512";
            MacClassicMachine machine = new MacClassicMachine(configId, chipOnly ? MacFloppyMode.EmulatedChip : MacFloppyMode.PatchedRom);
            if (configId == "SE" && !machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh"))) return null;
            if (!machine.LoadRom(rom)) return null;
            machine.Reset();

            string disks = Path.Combine(RetroCorePaths.GetMachineHome("Macintosh"), "Media", "Disks");
            string image = Path.Combine(disks, chipOnly ? "System 1.1g (400K).img" : "SystemTools.img");
            if (!File.Exists(image)) return null;

            if (chipOnly)
            {
                using FileStream fs = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (!machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(image), readOnly: true)) return null;
            }
            else
            {
                machine.HostFloppyDriver.LoadFloppyImage(0, File.ReadAllBytes(image), readOnly: false);
            }
            for (int i = 0; i < BootChunks; i++) machine.Run(BootChunkInstructions);
            return machine;
        }

        /// <summary>
        /// The machine declares the capability and reports its screen size.
        /// </summary>
        [Test]
        public void TheMachineOffersAbsolutePointing_AndReportsItsScreenSize()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            IAbsolutePointerMachine pointer = machine;

            Assert.That(pointer.AbsolutePointerSupported, Is.True,
                "every 68k Mac ROM keeps its cursor globals at the same low-memory addresses, "
                + "so the compact Mac can always do this.");

            Assert.That(pointer.AbsolutePointerEnabled, Is.True,
                "absolute delivery is ON by default: in a window it is strictly better, and the "
                + "host falls back to relative motion on its own for as long as the System has "
                + "not taken ownership of its cursor globals.");

            Assert.That(pointer.ShowHostCursor, Is.False,
                "the Macintosh draws its own arrow, so the host cursor must be hidden or the user "
                + "sees two arrows on the same pixel.");

            Assert.That(pointer.PointerScreenWidth, Is.EqualTo(512),
                "the compact Macintosh screen is 512 pixels wide.");
            Assert.That(pointer.PointerScreenHeight, Is.EqualTo(342),
                "the compact Macintosh screen is 342 pixels high.");
        }

        /// <summary>
        /// While the mode is off, an absolute position is refused and nothing is written.
        /// </summary>
        [Test]
        public void WhileTheModeIsOff_NoPositionIsDelivered()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            IAbsolutePointerMachine pointer = machine;
            pointer.AbsolutePointerEnabled = false;

            Assert.That(pointer.MovePointerAbsolute(100, 50, false, false), Is.False,
                "a machine with the mode off must refuse the position rather than deliver it.");
        }

        /// <summary>
        /// A position given while the mode is on lands on that pixel in the System's globals.
        /// </summary>
        /// <param name="x">
        /// Horizontal position to ask for.
        /// </param>
        /// <param name="y">
        /// Vertical position to ask for.
        /// </param>
        [TestCase(100, 50)]
        [TestCase(7, 300)]
        [TestCase(400, 12)]
        public void AnAbsolutePosition_LandsOnExactlyThatPixel(int x, int y)
        {
            MacClassicMachine? machine = Booted("Plus");
            if (machine == null)
            {
                Assert.Pass("ROM or boot floppy not installed — nothing to measure.");
                return;
            }

            IAbsolutePointerMachine pointer = machine;
            pointer.AbsolutePointerEnabled = true;

            Assert.That(pointer.MovePointerAbsolute(x, y, false, false), Is.True,
                "the guest has booted to the desktop, so it owns its cursor globals and the "
                + "position must be accepted.");

            ReadRawMouse(machine, out int vertical, out int horizontal);

            // Exact, not approximate. The whole point of the mode is that no acceleration curve
            // and no delta accumulation sits between the request and the result — an "about
            // right" answer here would mean something is still transforming the coordinate.
            Assert.That(horizontal, Is.EqualTo(x),
                "asked for horizontal " + x + " and the System recorded " + horizontal + ".");
            Assert.That(vertical, Is.EqualTo(y),
                "asked for vertical " + y + " and the System recorded " + vertical + ".");
        }


        /// <summary>
        /// Sending the SAME position twice is accepted both times.
        /// </summary>
        /// <remarks>
        /// <para><b>The fault this pins</b></para>
        /// A refusal tells the host "I cannot place the pointer, use relative motion instead". An
        /// unchanged position is not a refusal — the pointer is already there and the machine has
        /// taken responsibility for it.
        ///
        /// <para>Conflating the two made the host apply a relative delta on top of a position that
        /// was already correct. It showed up as a jumpy, drifting pointer that got worse the
        /// bigger the window, because at a render scale of 3 most host movements land on the same
        /// guest pixel and therefore took that path.</para>
        /// </remarks>
        [Test]
        public void RepeatingTheSamePosition_IsStillAccepted()
        {
            MacClassicMachine? machine = Booted("Plus");
            if (machine == null)
            {
                Assert.Pass("ROM or boot floppy not installed — nothing to measure.");
                return;
            }

            IAbsolutePointerMachine pointer = machine;
            pointer.AbsolutePointerEnabled = true;

            Assert.That(pointer.MovePointerAbsolute(200, 100, false, false), Is.True,
                "the first placement must be accepted.");

            for (int repeat = 0; repeat < 5; repeat++)
            {
                Assert.That(pointer.MovePointerAbsolute(200, 100, false, false), Is.True,
                    "repeat " + repeat + " was refused. The host reads a refusal as "
                    + "\"use relative motion instead\" and would move the pointer AGAIN, off the "
                    + "pixel it is already on.");
            }

            ReadRawMouse(machine, out int vertical, out int horizontal);
            Assert.That(horizontal, Is.EqualTo(200), "the pointer drifted off the pixel it was given.");
            Assert.That(vertical, Is.EqualTo(100), "the pointer drifted off the pixel it was given.");
        }

        /// <summary>
        /// A position outside the screen is pinned to it, not written as given.
        /// </summary>
        /// <remarks>
        /// A scaled or letterboxed host window reports coordinates in its black bars. Writing one
        /// of those straight into RawMouse would put the cursor somewhere the user cannot reach.
        /// </remarks>
        [Test]
        public void APositionOffTheScreen_IsPinnedToIt()
        {
            MacClassicMachine? machine = Booted("Plus");
            if (machine == null)
            {
                Assert.Pass("ROM or boot floppy not installed — nothing to measure.");
                return;
            }

            IAbsolutePointerMachine pointer = machine;
            pointer.AbsolutePointerEnabled = true;

            pointer.MovePointerAbsolute(9999, -40, false, false);
            ReadRawMouse(machine, out int vertical, out int horizontal);

            Assert.That(horizontal, Is.EqualTo(511),
                "a horizontal position past the right edge must pin to 511 on a 512-wide screen.");
            Assert.That(vertical, Is.Zero,
                "a negative vertical position must pin to the top of the screen.");
        }

        /// <summary>
        /// The two standard pointer options come through ConfigureFromArgs.
        /// </summary>
        [Test]
        public void TheStandardOptionsAreHonoured()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            IAbsolutePointerMachine pointer = machine;

            machine.ConfigureFromArgs(new[] { "--absolute-mouse=false", "--host-cursor=true" });
            Assert.That(pointer.AbsolutePointerEnabled, Is.False, "--absolute-mouse=false was ignored.");
            Assert.That(pointer.ShowHostCursor, Is.True, "--host-cursor=true was ignored.");

            // An empty list must leave this machine's OWN defaults in place, not a generic pair.
            machine.ConfigureFromArgs(System.Array.Empty<string>());
            Assert.That(pointer.AbsolutePointerEnabled, Is.True, "the Mac default is absolute on.");
            Assert.That(pointer.ShowHostCursor, Is.False, "the Mac default is to hide the host cursor.");
        }

        /// <summary>
        /// Before the guest has warm-started, a position is dropped rather than written.
        /// </summary>
        /// <remarks>
        /// The cursor globals are not the System's until <c>$0CFC</c> holds <c>'WLSC'</c>.
        /// Writing them earlier scribbles on whatever the ROM is using the space for during
        /// early boot, which is a far worse outcome than a lost pointer position from before
        /// the desktop existed.
        /// </remarks>
        [Test]
        public void BeforeTheGuestHasStarted_ThePositionIsDropped()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            machine.Reset();

            IAbsolutePointerMachine pointer = machine;

            Assert.That(pointer.MovePointerAbsolute(100, 50, false, false), Is.False,
                "a machine that has not run its ROM cannot own the cursor globals yet, so the "
                + "position must be dropped rather than written over the ROM's own workspace.");
        }

        /// <summary>
        /// The System takes the position over (Mouse, <c>$830</c>) before the mouse itself has sent
        /// anything, and sees the button of a click there.
        /// </summary>
        /// <param name="configId">
        /// The Macintosh.
        /// </param>
        [TestCase("Plus")]
        [TestCase("SE")]
        public void AClickInTheWindow_ReachesTheSystem(string configId)
        {
            MacClassicMachine? machine = Booted(configId);
            if (machine == null) Assert.Ignore("ROM or boot floppy not installed.");

            // MBState, the button as the System sees it: bit 7 is clear while it is down (measured).
            const uint MBState = 0x172;
            // Far apart, next to each other, and the corners; the same one twice.
            int[,] places = { { 200, 100 }, { 201, 100 }, { 201, 101 }, { 201, 101 }, { 20, 330 }, { 0, 0 }, { 511, 341 }, { 0, 341 } };
            for (int i = 0; i < places.GetLength(0); i++)
            {
                int x = places[i, 0], y = places[i, 1];
                for (int press = 0; press < 3; press++)
                {
                    bool down = press == 1;
                    Assert.That(machine!.MovePointerAbsolute(x, y, down, false), Is.True);
                    machine.Run(100_000);
                    int seenY = (machine.Bus.ReadMemory(0x830) << 8) | machine.Bus.ReadMemory(0x831);
                    int seenX = (machine.Bus.ReadMemory(0x832) << 8) | machine.Bus.ReadMemory(0x833);
                    Assert.That((seenX, seenY), Is.EqualTo((x, y)), "the System's own pointer position");
                    Assert.That((machine.Bus.ReadMemory(MBState) & 0x80) == 0, Is.EqualTo(down), "the button at " + x + ", " + y);
                }
            }
        }
    }
}
