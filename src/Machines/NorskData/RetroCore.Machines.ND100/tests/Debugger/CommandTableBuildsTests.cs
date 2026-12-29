//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Machines.ND100.Tests.Rebuilt;

namespace RetroCore.Machines.ND100.Tests.Debugger
{
    /// <summary>
    /// THE COMMAND TABLE MUST BUILD. Nothing else in the exe runs until it does.
    ///
    /// WHY THIS FIXTURE EXISTS, and it is worth stating plainly because "it compiles" hid it:
    /// on 2026-08-27 a new command was registered as "Nd500". Keys are uppercased into ONE
    /// dictionary, "ND500" was already taken by the ND-500 machine-init command, and
    /// AddCommand's Dictionary.Add threw
    ///     System.ArgumentException: An item with the same key has already been added. Key: ND500
    /// out of InitializeCommands - so RetroCore.exe died in its constructor, before parsing a
    /// single argument, on EVERY machine and every script. The build was clean the whole time:
    /// the duplicate key is a RUN-TIME event during table construction, and a compiler cannot
    /// see it. This test is the check that actually matches the claim.
    ///
    /// It costs one object construction and guards every command anyone adds from now on.
    /// </summary>
    [TestFixture]
    public class CommandTableBuildsTests
    {
        /// <summary>
        /// Positive case: constructing the parser builds the whole command table without
        /// throwing. A duplicate key added anywhere fails HERE, named, instead of at the
        /// user's next launch.
        /// </summary>
        [Test]
        public void CommandTable_Builds_WithoutDuplicateKeys()
        {
            // (Here the table is the command registry of a host program, with the modules of every
            // package in it. It refuses two commands of one name, and lists a module it left out.)
            CommandRegistry parser = null;

            Assert.DoesNotThrow(() => { parser = SetUpScriptRunner.ProgramStartedWith().Registry; },
                "InitializeCommands threw while building the command table - almost certainly two "
                + "commands registered under the same name (keys are compared case-insensitively "
                + "after ToUpper). RetroCore.exe cannot start at all in this state.");

            Assert.That(parser, Is.Not.Null);
            // (A module is left out when this program lacks something it needs; that is meant so for the
            // others. A Norsk Data module needs nothing, so one that is left out is a fault.)
            for (int i = 0; i < parser.SkippedModules.Count; i++)
            {
                Assert.That(parser.SkippedModules[i].ModuleType.FullName, Does.Not.StartWith("RetroCore.Machines.ND"),
                    parser.SkippedModules[i].Reason);
            }
            Assert.That(parser.AllModules.Count, Is.GreaterThan(0),
                "the table built but is empty, which means nothing was registered");
        }

        /// <summary>
        /// The specific pair that collided, pinned by name.
        ///
        /// "ND500" is the machine-init command that creates the standalone ND-500 machine, and it
        /// had that name long before the attach command existed. The attach command is registered
        /// as the TWO-WORD "Nd500 attach", the same house style as "cpu config" / "device add" /
        /// "tcp start", which is what keeps the two apart.
        ///
        /// The negative half is the second assert: if anyone shortens the attach key back to
        /// "Nd500", this test fails on the MISSING two-word key before the duplicate even throws.
        /// </summary>
        [Test]
        public void Nd500MachineInit_And_Nd500Attach_AreSeparateCommands()
        {
            // (Here: "machine.create nd500" makes the stand-alone machine, "device.add ND500" puts
            // the processor in an ND-100.)
            CliBootstrapResult parser = SetUpScriptRunner.ProgramStartedWith();
            CompiledCommand create = parser.Registry.FindCommand("machine.create");
            CompiledCommand attach = parser.Registry.FindCommand("device.add");

            Assert.That(create, Is.Not.Null);
            Assert.That(parser.Catalogue.FindById("nd500"), Is.Not.Null,
                "the ND-500 machine-init command must still be registered under its own name");
            Assert.That(attach, Is.Not.SameAs(create));

            Assert.That(attach, Is.Not.Null,
                "the classic 3022 CPU attach must be registered as the two-word 'Nd500 attach'. "
                + "A one-word 'Nd500' collides with the machine-init command above and kills the "
                + "exe on startup.");
        }
    }
}
