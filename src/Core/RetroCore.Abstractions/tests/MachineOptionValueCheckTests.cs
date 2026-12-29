//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines;

using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The check an option names (<see cref="MachineOptionAttribute.ValueCheck"/>), used by the
    /// port forward option whose reader lives in the NAT package: each value is checked by it, a
    /// repeatable value gives one argument per line, and a port forward option that names no check
    /// is refused instead of let through. Also the listen addresses a forward table offers.
    /// </summary>
    [TestFixture]
    public class MachineOptionValueCheckTests
    {
        /// <summary>
        /// Each line becomes one argument, and a line the check refuses is refused by name.
        /// </summary>
        [Test]
        public void BuildArgs_GivesOneArgumentPerLine_AndUsesTheNamedCheck()
        {
            Dictionary<string, string> values = new Dictionary<string, string> { ["net-forward"] = "tcp:0.0.0.0:2323:23\nudp:127.0.0.1:5353:53" };
            string[] args = MachineOptionParser.BuildArgs(typeof(CheckedMachine), values, out IReadOnlyList<string> errors);
            Assert.That(errors, Is.Empty);
            Assert.That(args, Is.EqualTo(new[] { "--net-forward=tcp:0.0.0.0:2323:23", "--net-forward=udp:127.0.0.1:5353:53" }));

            values["net-forward"] = "tcp:2323:23\nbad rule";
            args = MachineOptionParser.BuildArgs(typeof(CheckedMachine), values, out errors);
            Assert.That(args, Is.EqualTo(new[] { "--net-forward=tcp:2323:23" }));
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(errors[0], Does.Contain("net-forward").And.Contain("'bad rule' refused"));
        }

        /// <summary>
        /// A port forward option with no check is refused, never passed on unchecked.
        /// </summary>
        [Test]
        public void BuildArgs_APortForwardOptionWithNoCheck_IsRefused()
        {
            Dictionary<string, string> values = new Dictionary<string, string> { ["net-forward"] = "tcp:2323:23" };
            string[] args = MachineOptionParser.BuildArgs(typeof(UncheckedMachine), values, out IReadOnlyList<string> errors);
            Assert.That(args, Is.Empty);
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(errors[0], Does.Contain("ValueCheck"));
        }

        /// <summary>
        /// A plain text option that names a check is held to it too.
        /// </summary>
        [Test]
        public void BuildArgs_ATextOptionWithACheck_UsesIt()
        {
            Dictionary<string, string> values = new Dictionary<string, string> { ["line"] = "good\nnot good" };
            string[] args = MachineOptionParser.BuildArgs(typeof(CheckedTextMachine), values, out IReadOnlyList<string> errors);
            Assert.That(args, Is.EqualTo(new[] { "--line=good" }));
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(errors[0], Does.Contain("line").And.Contain("'not good' refused"));
        }

        /// <summary>
        /// The listen addresses start with every address (the default), then this computer only,
        /// each once.
        /// </summary>
        [Test]
        public void ListenAddresses_StartWithAllAddresses_ThenThisComputer()
        {
            List<string> choices = PortForwardChoices.ListenAddresses();
            Assert.That(choices[0], Is.EqualTo(PortForwardChoices.AllAddresses));
            Assert.That(choices[1], Is.EqualTo(PortForwardChoices.ThisComputerOnly));
            Assert.That(choices.IndexOf(PortForwardChoices.ThisComputerOnly, 2), Is.EqualTo(-1));
        }

        [MachineOption(Name = "line", Repeatable = true, ValueCheck = typeof(NoSpaces))]
        private sealed class CheckedTextMachine
        {
        }

        /// <summary>A check that refuses any value holding a space.</summary>
        public sealed class NoSpaces : IMachineOptionValueCheck
        {
            /// <inheritdoc/>
            public bool Check(string value, out string error)
            {
                error = value.IndexOf(' ') >= 0 ? "'" + value + "' refused" : string.Empty;
                return error.Length == 0;
            }
        }

        [MachineOption(Name = "net-forward", Repeatable = true, Kind = MachineOptionKind.PortForwards, ValueCheck = typeof(NoSpaces), Description = "forwards")]
        private sealed class CheckedMachine
        {
        }

        [MachineOption(Name = "net-forward", Repeatable = true, Kind = MachineOptionKind.PortForwards, Description = "forwards")]
        private sealed class UncheckedMachine
        {
        }
    }
}
