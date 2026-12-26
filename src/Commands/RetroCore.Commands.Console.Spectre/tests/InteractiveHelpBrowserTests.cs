//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Help;
using RetroCore.Commands.Registry;
using NUnit.Framework;
using Spectre.Console.Testing;

namespace RetroCore.Commands.Console.Spectre.Tests
{
    /// <summary>
    /// Regression coverage for the help browser. Previously this class had
    /// zero tests, which let the "Could not find color or style 'text'"
    /// bug slip through: HelpRenderer emits <c>Usage: echo [text]</c> and
    /// <c>[optional]</c> / <c>[required]</c> markers, and the old code
    /// passed that plain text through <c>Spectre.Console.Markup</c>, which
    /// interpreted <c>[text]</c> as a style tag and threw.
    /// </summary>
    [TestFixture]
    public sealed class InteractiveHelpBrowserTests
    {
        private TestConsole _console = null!;

        [SetUp]
        public void SetUp()
        {
            _console = new TestConsole();
            _console.Profile.Capabilities.Ansi = true;
            _console.Profile.Capabilities.Interactive = true;
        }

        [TearDown]
        public void TearDown() => _console.Dispose();

        [Test]
        public void ShowCommand_Does_Not_Throw_On_Usage_With_Square_Brackets()
        {
            // echo has one optional parameter → HelpRenderer emits "Usage: echo [text]".
            ICommandDescriptor descriptor = MakeDescriptorWithOptionalArg();

            CommandRegistry registry = new CommandRegistry();
            HelpIndex index = new HelpIndex(registry);
            HelpRenderer renderer = new HelpRenderer(index);
            InteractiveHelpBrowser browser = new InteractiveHelpBrowser(index, renderer, _console);

            Assert.DoesNotThrow(() => browser.ShowCommand(descriptor));
            Assert.That(_console.Output, Does.Contain("Usage:"));
            Assert.That(_console.Output, Does.Contain("[text]"), "bracketed arg name must survive as literal text");
        }

        [Test]
        public void ShowCommand_Does_Not_Throw_On_Required_Arg_Markers()
        {
            // Required arg → HelpRenderer emits "Usage: cmd <name>" and in the
            // arguments list "[optional]" / "[required]" markers.
            ICommandDescriptor descriptor = MakeDescriptorWithBothArgs();

            CommandRegistry registry = new CommandRegistry();
            HelpIndex index = new HelpIndex(registry);
            HelpRenderer renderer = new HelpRenderer(index);
            InteractiveHelpBrowser browser = new InteractiveHelpBrowser(index, renderer, _console);

            Assert.DoesNotThrow(() => browser.ShowCommand(descriptor));
            Assert.That(_console.Output, Does.Contain("required").Or.Contain("optional"));
        }

        [Test]
        public void ShowCommand_Does_Not_Throw_On_DetailedHelp_Containing_Brackets()
        {
            ICommandDescriptor descriptor = MakeDescriptorWithBrackets(
                "See [README.md] for examples. Options include [foo] and [bar].");

            CommandRegistry registry = new CommandRegistry();
            HelpIndex index = new HelpIndex(registry);
            HelpRenderer renderer = new HelpRenderer(index);
            InteractiveHelpBrowser browser = new InteractiveHelpBrowser(index, renderer, _console);

            Assert.DoesNotThrow(() => browser.ShowCommand(descriptor));
            Assert.That(_console.Output, Does.Contain("[README.md]"));
        }

        [Test]
        public void IsAvailable_False_When_Console_Not_Interactive()
        {
            _console.Profile.Capabilities.Interactive = false;
            CommandRegistry registry = new CommandRegistry();
            HelpIndex index = new HelpIndex(registry);
            HelpRenderer renderer = new HelpRenderer(index);
            InteractiveHelpBrowser browser = new InteractiveHelpBrowser(index, renderer, _console);

            Assert.That(browser.IsAvailable, Is.False);
        }

        private static ICommandDescriptor MakeDescriptorWithOptionalArg()
            => new CommandDescriptor(
                path: "echo",
                description: "Echo text to the output.",
                category: "General",
                detailedHelp: null,
                aliases: Array.Empty<string>(),
                parameters: new List<IParameterDescriptor>
                {
                    new ParameterDescriptor(
                        name: "text",
                        description: "Text to echo",
                        type: ParameterType.String,
                        clrType: typeof(string),
                        position: 0,
                        required: false,
                        defaultValue: null,
                        completions: null,
                        validator: null),
                },
                options: Array.Empty<IOptionDescriptor>(),
                moduleName: "core",
                hidden: false,
                requiresMachineThread: false);

        private static ICommandDescriptor MakeDescriptorWithBothArgs()
            => new CommandDescriptor(
                path: "set",
                description: "Set a value",
                category: "General",
                detailedHelp: null,
                aliases: Array.Empty<string>(),
                parameters: new List<IParameterDescriptor>
                {
                    new ParameterDescriptor("name", "Key", ParameterType.String, typeof(string), 0, true, null, null, null),
                    new ParameterDescriptor("value", "Value", ParameterType.String, typeof(string), 1, false, null, null, null),
                },
                options: Array.Empty<IOptionDescriptor>(),
                moduleName: "core",
                hidden: false,
                requiresMachineThread: false);

        private static ICommandDescriptor MakeDescriptorWithBrackets(string detailedHelp)
            => new CommandDescriptor(
                path: "cmd",
                description: "A command",
                category: "General",
                detailedHelp: detailedHelp,
                aliases: Array.Empty<string>(),
                parameters: Array.Empty<IParameterDescriptor>(),
                options: Array.Empty<IOptionDescriptor>(),
                moduleName: "core",
                hidden: false,
                requiresMachineThread: false);
    }
}
