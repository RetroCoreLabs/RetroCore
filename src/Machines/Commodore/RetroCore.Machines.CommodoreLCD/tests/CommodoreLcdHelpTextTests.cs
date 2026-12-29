//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base.Help;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// The machine carries its own About page inside its assembly.
    /// </summary>
    /// <remarks>
    /// <para><b>What these really guard</b></para>
    /// The page is an EmbeddedResource, which is a build-file decision, not a C# one. Delete the
    /// item from the project file and every one of these fails, while the code still compiles
    /// perfectly — which is exactly the sort of silent loss that only shows up as an empty help
    /// window months later.
    ///
    /// <para>They also stand as the evidence for the claim that this survives a single-file
    /// publish: a manifest resource is compiled INTO the assembly, so reading it back through
    /// reflection is the same operation whether the assembly sits loose on disk or inside a
    /// bundled executable.</para>
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdHelpTextTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        /// <summary>
        /// The About page is embedded and readable.
        /// </summary>
        [Test]
        public void TheMachineShipsAnAboutPage()
        {
            string? text = MachineHelpText.TryRead(typeof(CommodoreLcdMachine));

            Assert.That(text, Is.Not.Null,
                "no About page was found in the machine's assembly. Check the EmbeddedResource "
                + "item in RetroCore.Machines.CommodoreLCD.csproj.");
            Assert.That(text!.Length, Is.GreaterThan(200),
                "the About page is suspiciously short.");
        }

        /// <summary>
        /// The page documents the quirks that actually catch people out.
        /// </summary>
        /// <remarks>
        /// Each of these cost real time to work out, so each is pinned. They are the answers to
        /// questions asked on 11 September 2026 while using the machine.
        /// </remarks>
        [Test]
        public void ThePageExplainsTheKeyboardQuirks()
        {
            string text = MachineHelpText.TryRead(typeof(CommodoreLcdMachine)) ?? string.Empty;

            Assert.That(text, Does.Contain("Left Alt"),
                "lower case is C= + Shift, and C= is Left Alt here - that has to be written down.");
            Assert.That(text, Does.Contain("GRAPHICS"),
                "Shift giving a graphics character rather than lower case is the single most "
                + "confusing thing about this keyboard.");
            Assert.That(text, Does.Contain("F1 to F8"),
                "the soft keys are the machine's main control surface.");
            Assert.That(text, Does.Contain("battery-backed").IgnoreCase,
                "resuming instead of cold-booting surprises everyone once.");
        }

        /// <summary>
        /// The composed About page carries both the written and the generated halves.
        /// </summary>
        /// <remarks>
        /// The whole point of the design is that the facts a machine already declares are NOT
        /// written out by hand a second time. So the page has to actually contain them, or the
        /// generation is not earning its place and the prose would have to carry them after all.
        /// </remarks>
        [Test]
        public void TheComposedPage_CarriesBothHalves()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            string page = new MachineHelp(typeof(CommodoreLcdMachine), machine).ToPlainText(null);

            // The written half.
            Assert.That(page, Does.Contain("Left Alt"),
                "the embedded prose should be part of the page.");

            // The generated halves, none of which appear in the markdown.
            Assert.That(page, Does.Contain("Options"),
                "the machine declares [MachineOption]s, so the page should list them.");
            Assert.That(page, Does.Contain("--app").Or.Contain("app"),
                "the app option is the main thing a person sets on this machine.");
            Assert.That(page, Does.Contain("Where this machine keeps its files"),
                "the machine declares [MediaDirectory] folders, so the page should say where they are.");
            Assert.That(page, Does.Contain("Named keys"),
                "this machine has a matrix keyboard, so its named keys should be listed.");
        }

        /// <summary>
        /// The generated key list names the Commodore key, which is the one people need.
        /// </summary>
        [Test]
        public void TheGeneratedKeyList_NamesTheCommodoreKey()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            string page = new MachineHelp(typeof(CommodoreLcdMachine), machine).ToPlainText(null);

            Assert.That(page, Does.Contain("LeftAlt"),
                "C= is on Left Alt, and the generated list is what makes that discoverable "
                + "without reading the prose. Page was:" + System.Environment.NewLine + page);
        }

        /// <summary>
        /// Prints the finished page, so a person can see what the window will show.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — prints the composed About page.")]
        public void PrintTheComposedPage()
        {
            string page = new MachineHelp(typeof(CommodoreLcdMachine), new CommodoreLcdMachine()).ToPlainText(null);
            TestContext.Progress.WriteLine(page);
            Assert.Pass(page);
        }

        /// <summary>
        /// A machine with no page says so quietly rather than failing.
        /// </summary>
        [Test]
        public void AMachineWithNoPage_ReturnsNull()
        {
            Assert.That(MachineHelpText.TryRead(typeof(string)), Is.Null,
                "a type whose assembly ships no About page must simply have none.");
            Assert.That(MachineHelpText.TryRead(null), Is.Null,
                "and a null type must not throw.");
        }
    }
}
