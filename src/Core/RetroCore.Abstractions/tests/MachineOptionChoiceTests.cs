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
    /// A machine option whose choices need values of their own (a telnet server needs a port
    /// number): the metadata a configuration window draws from, and the text built from the fields
    /// and read back into them.
    /// </summary>
    [TestFixture]
    public class MachineOptionChoiceTests
    {
        /// <summary>A machine with one such option, declared the way a serial port's is.</summary>
        [MachineOption(Name = "line", Default = "terminal",
            Values = "terminal|tcp-server|tcp-client|none",
            ValueLabels = "terminal=Terminal|tcp-server=Telnet server|tcp-client=Telnet client|none=Nothing",
            ValueDescriptions = "terminal=A terminal tab.|none=Nothing connected.",
            ValueParameters = "tcp-server=port:Port number:int:1:65535|tcp-client=host:Host name:text;port:Port number:int:1:65535",
            Description = "What the line is connected to.")]
        private sealed class LineMachine
        {
        }

        private static MachineOptionDescriptor Line()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(LineMachine));
            Assert.That(options.Count, Is.EqualTo(1));
            return options[0];
        }

        /// <summary>
        /// Declaring the parameters makes the option a choice with fields; each choice carries its
        /// plain label and the fields it needs, in order.
        /// </summary>
        [Test]
        public void Metadata_IsAChoice_WithLabelsAndOneFieldPerValue()
        {
            MachineOptionDescriptor line = Line();

            Assert.That(line.Kind, Is.EqualTo(MachineOptionKind.Choice));
            Assert.That(line.Values, Is.EqualTo(new[] { "terminal", "tcp-server", "tcp-client", "none" }));
            Assert.That(line.ValueLabels, Is.EqualTo(new[] { "Terminal", "Telnet server", "Telnet client", "Nothing" }));
            Assert.That(line.ValueParameters[0].Count, Is.Zero, "a terminal needs no values");
            Assert.That(line.ValueParameters[1].Count, Is.EqualTo(1));
            Assert.That(line.ValueParameters[1][0].Label, Is.EqualTo("Port number"));
            Assert.That(line.ValueParameters[1][0].IsNumber, Is.True);
            Assert.That(line.ValueParameters[1][0].Min, Is.EqualTo(1));
            Assert.That(line.ValueParameters[1][0].Max, Is.EqualTo(65535));
            Assert.That(line.ValueParameters[2].Count, Is.EqualTo(2));
            Assert.That(line.ValueParameters[2][0].Name, Is.EqualTo("host"));
            Assert.That(line.ValueParameters[2][0].IsNumber, Is.False);
            Assert.That(line.ValueParameters[2][1].Name, Is.EqualTo("port"));
        }

        /// <summary>A network option, whose links have values that can be left out.</summary>
        [MachineOption(Name = "net", Default = "none", Values = "none|tap|tcp|listen|udp",
            ValueParameters = "tap=card:Card:text|tcp=host:Computer:text;port:Port:int:1:65535:3094|listen=port:Port:int:1:65535:3094|udp=group:Group:text:239.3.9.4;port:Port:int:1:65535:3094",
            Description = "The network.")]
        [MachineOption(Name = "forward", Default = "", Repeatable = true, Description = "Rules.")]
        private sealed class NetMachine
        {
        }

        /// <summary>
        /// A value the text leaves out takes its default, so the short forms of the command line
        /// (<c>listen</c>, <c>tcp:gateway</c>, <c>udp:4000</c>) fill the right fields.
        /// </summary>
        [TestCase("listen", 3, new[] { "3094" })]
        [TestCase("listen:4000", 3, new[] { "4000" })]
        [TestCase("tcp:gateway", 2, new[] { "gateway", "3094" })]
        [TestCase("tcp:gateway:4000", 2, new[] { "gateway", "4000" })]
        [TestCase("udp", 4, new[] { "239.3.9.4", "3094" })]
        [TestCase("udp:4000", 4, new[] { "239.3.9.4", "4000" })]
        [TestCase("udp:239.1.2.3", 4, new[] { "239.1.2.3", "3094" })]
        [TestCase("tap:Rc0", 1, new[] { "Rc0" })]
        public void AValueLeftOut_TakesItsDefault(string text, int choice, string[] fields)
        {
            MachineOptionDescriptor net = MachineOptionParser.GetOptions(typeof(NetMachine))[0];

            Assert.That(MachineOptionChoiceText.TryDecompose(net, text, out int read, out string[] values, out string error), Is.True, error);
            Assert.That(read, Is.EqualTo(choice));
            Assert.That(values, Is.EqualTo(fields));
        }

        /// <summary>
        /// A value with no default is still asked for.
        /// </summary>
        [TestCase("tap", "Card")]
        [TestCase("tcp", "Computer")]
        [TestCase("tcp:", "Computer")]
        public void AValueWithNoDefault_MustBeGiven(string text, string named)
        {
            MachineOptionDescriptor net = MachineOptionParser.GetOptions(typeof(NetMachine))[0];

            Assert.That(MachineOptionChoiceText.TryDecompose(net, text, out _, out _, out string error), Is.False);
            Assert.That(error, Does.Contain(named));
        }

        /// <summary>
        /// The switches of a command line read back as option values: the last one wins, the values
        /// of a repeatable option are kept together, and what is no option of the machine is left out.
        /// </summary>
        [Test]
        public void ReadArgs_GivesTheValuesByName()
        {
            string[] args = { "--net=nat", "--NET=tap:Rc0", "--forward=a", "--forward=b", "--other=1", "file.img" };

            Dictionary<string, string> values = MachineOptionParser.ReadArgs(typeof(NetMachine), args);

            Assert.That(values.Count, Is.EqualTo(2));
            Assert.That(values["net"], Is.EqualTo("tap:Rc0"));
            Assert.That(values["forward"], Is.EqualTo("a" + MachineOptionParser.RepeatableSeparator + "b"));
        }

        /// <summary>
        /// Fields to text to fields: every choice, with its fields filled in, comes back the same.
        /// </summary>
        [TestCase(0, new string[0], "terminal")]
        [TestCase(1, new[] { "2323" }, "tcp-server:2323")]
        [TestCase(2, new[] { "example.org", "23" }, "tcp-client:example.org:23")]
        [TestCase(2, new[] { "fe80::1", "2323" }, "tcp-client:fe80::1:2323")]
        [TestCase(3, new string[0], "none")]
        public void Fields_ToText_AndBack(int choice, string[] fields, string text)
        {
            MachineOptionDescriptor line = Line();

            string built = MachineOptionChoiceText.Compose(line, choice, fields);
            Assert.That(built, Is.EqualTo(text));

            Assert.That(MachineOptionChoiceText.TryDecompose(line, built, out int back, out string[] values, out string error), Is.True, error);
            Assert.That(back, Is.EqualTo(choice));
            Assert.That(values, Is.EqualTo(fields));
        }

        /// <summary>
        /// Text that does not fit the fields is refused, saying which field is wrong.
        /// </summary>
        [TestCase("tcp-server:0", "Port number must be a whole number from 1 to 65535.")]
        [TestCase("tcp-server:65536", "Port number must be a whole number from 1 to 65535.")]
        [TestCase("tcp-server:abc", "Port number must be a whole number from 1 to 65535.")]
        [TestCase("tcp-server", "needs Port number")]
        [TestCase("tcp-client::23", "Host name must not be empty.")]
        [TestCase("tcp-client:example.org", "needs Host name and Port number")]
        [TestCase("terminal:5", "takes no values")]
        [TestCase("printer", "is not one of terminal|tcp-server|tcp-client|none")]
        public void BadText_IsRefused_NamingTheField(string text, string expected)
        {
            Assert.That(MachineOptionChoiceText.TryDecompose(Line(), text, out _, out _, out string error), Is.False);
            Assert.That(error, Does.Contain(expected));
        }

        /// <summary>
        /// The same check guards the saved settings and the flags built from them.
        /// </summary>
        [Test]
        public void BuildArgs_ChecksTheFields()
        {
            Dictionary<string, string> good = new Dictionary<string, string> { { "line", "tcp-server:2323" } };
            Assert.That(MachineOptionParser.BuildArgs(typeof(LineMachine), good, out IReadOnlyList<string> none), Is.EqualTo(new[] { "--line=tcp-server:2323" }));
            Assert.That(none, Is.Empty);

            Dictionary<string, string> bad = new Dictionary<string, string> { { "line", "tcp-server:99999" } };
            Assert.That(MachineOptionParser.BuildArgs(typeof(LineMachine), bad, out IReadOnlyList<string> errors), Is.Empty);
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(errors[0], Does.Contain("Port number"));
        }

        /// <summary>
        /// A field is checked as it is typed: a port from 1 to 65535, a host name that is not empty.
        /// </summary>
        [Test]
        public void Field_IsCheckedAsTyped()
        {
            MachineOptionParameter port = Line().ValueParameters[2][1];
            MachineOptionParameter host = Line().ValueParameters[2][0];

            Assert.That(port.Validate("1", out _), Is.True);
            Assert.That(port.Validate("65535", out _), Is.True);
            Assert.That(port.Validate("", out _), Is.False);
            Assert.That(port.Validate("-1", out _), Is.False);
            Assert.That(host.Validate("localhost", out _), Is.True);
            Assert.That(host.Validate("   ", out string why), Is.False);
            Assert.That(why, Is.EqualTo("Host name must not be empty."));
        }
    }
}
