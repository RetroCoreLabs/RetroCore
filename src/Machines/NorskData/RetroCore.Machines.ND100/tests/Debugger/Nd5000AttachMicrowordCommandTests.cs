//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Debugger
{
    /// <summary>
    /// "Nd5000 attach --microword [path] [--accp]" typed as a console / .ini line really attaches
    /// the microword CPU (and the real 68000 ACCP) behind the octobus card.
    /// </summary>
    /// <remarks>
    /// Until 2026-09-19 the microword attach was reachable only from the boot harness, and the
    /// .ini of the ND-5000 setup said so in a comment. These tests drive the same command lines
    /// a boot menu uses, through the real command parser.
    /// </remarks>
    [TestFixture]
    [Category("ND5000")]
    public class Nd5000AttachMicrowordCommandTests
    {
        private static string ControlStorePath =>
            Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA");

        private static ND100Machine NewNd100WithOctobus(CommandParser parser)
        {
            parser.ParseCommand("nd");
            parser.ParseCommand("device add ND5000 0");
            Assert.That(parser.machine, Is.InstanceOf<ND100Machine>(), "'nd' must create the ND-100 machine");
            return (ND100Machine)parser.machine;
        }

        /// <summary>Plain attach still gives the macro CPU and no microword CPU.</summary>
        [Test]
        public void PlainAttach_GivesTheMacroCpu()
        {
            CommandParser parser = new CommandParser();
            ND100Machine nd100 = NewNd100WithOctobus(parser);

            parser.ParseCommand("Nd5000 attach --norunthread");

            Assert.That(nd100.Nd5000Cpus.Count, Is.EqualTo(1));
            Assert.That(nd100.Nd5000MicrocodeCpus.Count, Is.EqualTo(0));
        }

        /// <summary>--microword with a path attaches the microword CPU and NOT the macro one.</summary>
        [Test]
        public void Microword_AttachesTheMicrowordCpu()
        {
            Assume.That(File.Exists(ControlStorePath), "needs MC/MICRO-5800-B30.DATA beside the tests");
            CommandParser parser = new CommandParser();
            ND100Machine nd100 = NewNd100WithOctobus(parser);

            parser.ParseCommand("Nd5000 attach --microword " + ControlStorePath);

            Assert.That(nd100.Nd5000MicrocodeCpus.Count, Is.EqualTo(1));
            Assert.That(nd100.Nd5000Cpus.Count, Is.EqualTo(0));
        }

        /// <summary>A missing control store attaches NOTHING - no silent fall-back to the macro CPU.</summary>
        [Test]
        public void Microword_WithMissingStore_AttachesNothing()
        {
            CommandParser parser = new CommandParser();
            ND100Machine nd100 = NewNd100WithOctobus(parser);

            parser.ParseCommand("Nd5000 attach --microword " + ControlStorePath + ".does-not-exist");

            Assert.That(nd100.Nd5000MicrocodeCpus.Count, Is.EqualTo(0));
            Assert.That(nd100.Nd5000Cpus.Count, Is.EqualTo(0));
        }

        /// <summary>--accp on top of --microword attaches without throwing.</summary>
        [Test]
        public void MicrowordWithAccp_Attaches()
        {
            Assume.That(File.Exists(ControlStorePath), "needs MC/MICRO-5800-B30.DATA beside the tests");
            CommandParser parser = new CommandParser();
            ND100Machine nd100 = NewNd100WithOctobus(parser);

            parser.ParseCommand("Nd5000 attach --microword " + ControlStorePath + " --accp");

            Assert.That(nd100.Nd5000MicrocodeCpus.Count, Is.EqualTo(1));
        }
    }
}
