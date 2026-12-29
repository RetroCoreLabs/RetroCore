//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Hosting.Machines.Config;
using RetroCore.Abstractions.CommandLine;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The start options both programs read with one piece of code (<see cref="StartOptions"/>):
    /// every option, the values each takes, the messages for wrong values, and the help text of
    /// each program.
    /// </summary>
    [TestFixture]
    public sealed class StartOptionsTests
    {
        /// <summary>A temporary folder for files the options must find.</summary>
        private string _temp = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _temp = Path.Combine(Path.GetTempPath(), "StartOptionsTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_temp);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
        }

        [Test]
        public void EveryOptionWithAValue_IsRead_InBothForms()
        {
            string script = Path.Combine(_temp, "run.cli");
            string font = Path.Combine(_temp, "f.ttf");
            File.WriteAllText(script, "help");
            File.WriteAllText(font, "x");

            StartOptions o = StartOptions.Parse(new[]
            {
                "--machine", "c128", "--setup", "My setup", "--machine-args", "--column=80 --x=1",
                "--script", script, "--speed", "150", "--memory-limit", "8192", "--dap-cpu", "z80=4800",
                "--dap-cpu=drive8", "--font", font, "--demozoo-key", "k1", "--log-to", "console,file",
                "--log-file", "a.log", "--nats-server", "nats://h:1", "--nats-subject", "EMU",
            });

            Assert.That(o.Problems, Is.Empty, o.Problem);
            Assert.That(o.MachineId, Is.EqualTo("c128"));
            Assert.That(o.Setup, Is.EqualTo("My setup"));
            Assert.That(o.MachineArgs, Is.EqualTo("--column=80 --x=1"));
            Assert.That(o.Script, Is.EqualTo(script));
            Assert.That(o.SpeedPercent, Is.EqualTo(150));
            Assert.That(o.MemoryLimitMegabytes, Is.EqualTo(8192));
            Assert.That(o.DapCpuSpecs, Is.EqualTo(new[] { "z80=4800", "drive8" }));
            Assert.That(o.Font, Is.EqualTo(font));
            Assert.That(o.DemozooKey, Is.EqualTo("k1"));
            Assert.That(o.LogTo, Is.EqualTo("console,file"));
            Assert.That(o.LogFile, Is.EqualTo("a.log"));
            Assert.That(o.NatsServer, Is.EqualTo("nats://h:1"));
            Assert.That(o.NatsSubject, Is.EqualTo("EMU"));
        }

        [Test]
        public void Switches_AndPorts_AreRead()
        {
            StartOptions o = StartOptions.Parse(new[] { "--machine", "macIIci", "--full-speed", "--dap=4800", "--mcp=46100", "/?" });
            StartOptions plain = StartOptions.Parse(new[] { "--dap", "--mcp", "-h" });
            StartOptions none = StartOptions.Parse(new string[0]);

            Assert.That(o.Problems, Is.Empty, o.Problem);
            Assert.That(o.FullSpeed && o.Dap && o.Mcp && o.Help, Is.True);
            Assert.That(o.DapPort, Is.EqualTo(4800));
            Assert.That(o.McpPort, Is.EqualTo(46100));
            Assert.That(plain.Dap && plain.Mcp && plain.Help, Is.True);
            Assert.That(plain.DapPort, Is.Null, "no port: the program's own default");
            Assert.That(plain.McpPort, Is.Null);
            Assert.That(none.SpeedPercent, Is.EqualTo(0), "no flag: the saved choice is used");
            Assert.That(none.FullSpeed || none.Dap || none.Mcp || none.Help, Is.False);
        }

        /// <summary>
        /// --console (start with no window) is read, and is off without it.
        /// </summary>
        [Test]
        public void Console_StartsWithNoWindow_OnlyWhenGiven()
        {
            StartOptions with = StartOptions.Parse(new[] { "--console", "--machine", "sun3" });
            Assert.That(with.Problems, Is.Empty, with.Problem);
            Assert.That(with.NoWindow, Is.True);
            Assert.That(StartOptions.Parse(new[] { "--machine", "sun3" }).NoWindow, Is.False);
            Assert.That(StartOptions.Parse(new[] { "--window", "--machine", "s370-generic" }).ForceWindow, Is.True);
            Assert.That(with.ForceWindow, Is.False);
        }

        /// <summary>
        /// -f is the short form of --script: the same file, and the file must exist.
        /// </summary>
        [Test]
        public void F_IsTheShortFormOfScript()
        {
            string script = Path.Combine(_temp, "short.cli");
            File.WriteAllText(script, "help");

            StartOptions o = StartOptions.Parse(new[] { "-f", script });
            Assert.That(o.Problems, Is.Empty, o.Problem);
            Assert.That(o.Script, Is.EqualTo(script));
            Assert.That(StartOptions.Parse(new[] { "-f", Path.Combine(_temp, "missing.cli") }).Problems, Is.Not.Empty);
        }

        [Test]
        public void Home_MustBeAFullPathToAFolderThatIsThere()
        {
            StartOptions o = StartOptions.Parse(new[] { "--home", _temp });
            Assert.That(o.Problems, Is.Empty, o.Problem);
            Assert.That(o.Home, Is.EqualTo(_temp));
            Assert.That(StartOptions.Parse(new[] { "--home", "relative" }).Problems, Is.Not.Empty);
            Assert.That(StartOptions.Parse(new[] { "--home", Path.Combine(_temp, "not-mounted") }).Problems, Is.Not.Empty, "a missing folder is refused, never made");
        }

        [Test]
        public void McpAllAddresses_IsAFlag_AndNeedsMcp()
        {
            StartOptions o = StartOptions.Parse(new[] { "--mcp=46000", "--mcp-all-addresses" });
            Assert.That(o.Problems, Is.Empty, o.Problem);
            Assert.That(o.McpAllAddresses, Is.True);
            Assert.That(o.McpPort, Is.EqualTo(46000));
            Assert.That(StartOptions.Parse(new[] { "--mcp" }).McpAllAddresses, Is.False);
            Assert.That(StartOptions.Parse(new[] { "--mcp-all-addresses" }).Problems, Is.Not.Empty, "says where --mcp listens, so needs --mcp");
        }

        [Test]
        public void ConsoleTcp_TakesAPort_AndNeedsAMachine()
        {
            StartOptions o = StartOptions.Parse(new[] { "--machine", "sun3", "--console-tcp", "2323" });
            Assert.That(o.Problems, Is.Empty, o.Problem);
            Assert.That(o.ConsoleTcpPort, Is.EqualTo(2323));
            Assert.That(StartOptions.Parse(new[] { "--machine", "sun3" }).ConsoleTcpPort, Is.Null);
            Assert.That(StartOptions.Parse(new[] { "--console-tcp", "2323" }).Problems, Is.Not.Empty, "a console needs a machine");
            Assert.That(StartOptions.Parse(new[] { "--machine", "sun3", "--console-tcp", "70000" }).Problems, Is.Not.Empty, "not a port");
        }

        [Test]
        public void Speed_IsHeldToTheRange_AndTakesAPercentSign()
        {
            Assert.That(StartOptions.Parse(new[] { "--speed", "50%" }).SpeedPercent, Is.EqualTo(50));
            Assert.That(StartOptions.Parse(new[] { "--speed", "5000" }).SpeedPercent, Is.EqualTo(1000));
            Assert.That(StartOptions.Parse(new[] { "--speed", "1" }).SpeedPercent, Is.EqualTo(10));
        }

        [TestCase("--speed", "fast", "--speed fast")]
        [TestCase("--speed", "0", "--speed 0")]
        [TestCase("--memory-limit", "lots", "--memory-limit lots")]
        [TestCase("--log-to", "console,printer", "--log-to console,printer")]
        [TestCase("--dap-cpu", "z80=99999", "--dap-cpu z80=99999")]
        [TestCase("--dap-cpu", "=4712", "no CPU name")]
        [TestCase("--script", "no-such-script.cli", "--script no-such-script.cli")]
        [TestCase("--font", "no-such-font.ttf", "--font no-such-font.ttf")]
        public void AWrongValue_IsAProblem_NamingTheOptionAndTheValue(string option, string value, string expected)
        {
            StartOptions o = StartOptions.Parse(new[] { "--machine", "c64", option, value });

            Assert.That(o.Problems.Count, Is.EqualTo(1), o.Problem);
            Assert.That(o.Problem, Does.Contain(expected));
        }

        [TestCase("--dap=47x1")]
        [TestCase("--dap=0")]
        [TestCase("--mcp=70000")]
        [TestCase("--mcp=")]
        public void APortThatIsNotOne_IsAProblem(string arg)
        {
            StartOptions o = StartOptions.Parse(new[] { arg });

            Assert.That(o.Problem, Does.Contain(arg).And.Contain("1-65535"));
        }

        [TestCase("--machine")]
        [TestCase("--setup")]
        [TestCase("--script")]
        [TestCase("--speed")]
        [TestCase("--memory-limit")]
        [TestCase("--log-to")]
        [TestCase("--log-file")]
        [TestCase("--nats-server")]
        [TestCase("--nats-subject")]
        [TestCase("--dap-cpu")]
        [TestCase("--font")]
        [TestCase("--demozoo-key")]
        [TestCase("--machine-args")]
        public void AMissingValue_IsAProblem_AndTakesNothing(string option)
        {
            // At the end of the line, and followed by another option.
            StartOptions atEnd = StartOptions.Parse(new[] { option });
            StartOptions beforeOption = StartOptions.Parse(new[] { option, "--full-speed" });

            Assert.That(atEnd.Problem, Does.Contain(option + " needs a value"));
            if (option != "--machine-args")
            {
                Assert.That(beforeOption.Problem, Does.Contain(option + " needs a value"));
                Assert.That(beforeOption.FullSpeed, Is.True, "the next option is still read");
            }
        }

        [TestCase("--setup", "s")]
        [TestCase("--machine-args", "--a=1")]
        [TestCase("--dap-cpu", "z80")]
        public void MachineOptions_WithoutMachine_AreAProblem(string option, string value)
        {
            StartOptions o = StartOptions.Parse(new[] { option, value });

            Assert.That(o.Problem, Does.Contain(option + " needs --machine"));
        }

        [Test]
        public void AMachinePackagesOptions_AreReadAndListed_WithRetroCoresOwn()
        {
            OptionSpec extra = new OptionSpec
            {
                Name = "--toy-mode", Kind = OptionKind.Choice, Choices = new[] { "a", "b" },
                Requires = StartOptions.MachineOption, RequiresText = "--machine toy", Help = "Toy only.",
            };

            StartOptions good = StartOptions.Parse(new[] { "--machine", "toy", "--toy-mode=B", "--speed", "200" }, extra);
            StartOptions bad = StartOptions.Parse(new[] { "--toy-mode", "c" }, extra);
            StartOptions without = StartOptions.Parse(new[] { "--machine", "toy", "--toy-mode=b" });

            Assert.That(good.Problems, Is.Empty, good.Problem);
            Assert.That(good.Result.Value("--toy-mode"), Is.EqualTo("b"));
            Assert.That(good.MachineSwitches(), Is.Empty, "a package's option is not handed to the machine as a switch");
            Assert.That(bad.Problems, Is.EqualTo(new[] { "--toy-mode c: 'c' is not one of a, b." }), "a wrong value is the one problem");
            Assert.That(StartOptions.Parse(new[] { "--toy-mode", "a" }, extra).Problem, Is.EqualTo("--toy-mode needs --machine toy."));
            Assert.That(without.MachineSwitches(), Is.EqualTo(new[] { "--toy-mode=b" }), "without the package's table it is the machine's switch");
            Assert.That(StartOptions.HelpText(StartHost.CommandLine, extra), Does.Contain("--toy-mode <value>"));
            Assert.That(StartOptions.HelpText(StartHost.CommandLine), Does.Not.Contain("--toy-mode"));
        }

        [Test]
        public void OtherArguments_AreNotProblems_AndGoToTheMachine_WithMachineArgsLast()
        {
            StartOptions o = StartOptions.Parse(new[] { "--machine", "c128", "--column=40", "--machine-args", "--column=80 --x=1", "--some-avalonia-flag" });

            Assert.That(o.Problems, Is.Empty, o.Problem);
            Assert.That(o.MachineSwitches(), Is.EqualTo(new[] { "--column=40", "--some-avalonia-flag", "--column=80", "--x=1" }));
        }

        [Test]
        public void NoMachineSwitches_GiveAnEmptyList_SoTheSavedOptionsStay()
        {
            StartOptions o = StartOptions.Parse(new[] { "--machine", "c64", "--speed", "200", "--dap" });

            Assert.That(o.MachineSwitches(), Is.Empty);
        }

        [Test]
        public void MachineCreateCommand_CarriesTheSetup()
        {
            Assert.That(StartOptions.Parse(new[] { "--machine", "pcat486", "--setup=\"DOS 6\"" }).MachineCreateCommand(),
                Is.EqualTo("machine.create pcat486 --setup=\"DOS 6\""));
            Assert.That(StartOptions.Parse(new[] { "--machine", "c64" }).MachineCreateCommand(), Is.EqualTo("machine.create c64"));
            Assert.That(StartOptions.Parse(new string[0]).MachineCreateCommand(), Is.Null);
        }

        [Test]
        public void SplitDapCpu_GivesNameAndPort()
        {
            StartOptions.SplitDapCpu("z80=4712", out string name, out int port);
            StartOptions.SplitDapCpu("drive8", out string name2, out int port2);

            Assert.That(name, Is.EqualTo("z80"));
            Assert.That(port, Is.EqualTo(4712));
            Assert.That(name2, Is.EqualTo("drive8"));
            Assert.That(port2, Is.EqualTo(0), "no port: the system picks one");
        }

        [Test]
        public void AddProblem_StopsLikeTheOthers()
        {
            StartOptions o = StartOptions.Parse(new[] { "--machine", "macIIci" });
            o.AddProblem("--mac-model=zz is wrong.");

            Assert.That(o.Problems, Has.Count.EqualTo(1));
        }

        [Test]
        public void HelpText_OfBothPrograms_ListsEveryOption_WithThatProgramsNotes()
        {
            string window = StartOptions.HelpText(StartHost.WindowApp);
            string cli = StartOptions.HelpText(StartHost.CommandLine);

            Assert.That(window, Does.StartWith("retrocore [options]"));
            Assert.That(cli, Does.StartWith("retrocore-cli [options]"));
            for (int i = 0; i < StartOptions.Specs.Count; i++)
            {
                string name = StartOptions.Specs[i].Name;
                Assert.That(window, Does.Contain(name), "window app help names " + name);
                Assert.That(cli, Does.Contain(name), "retrocore-cli help names " + name);
            }
            // An option that does nothing in one program says so there (read with the wrapping
            // taken out, as one line of words).
            string windowWords = System.Text.RegularExpressions.Regex.Replace(window, @"\s+", " ");
            string cliWords = System.Text.RegularExpressions.Regex.Replace(cli, @"\s+", " ");
            Assert.That(windowWords, Does.Contain("retrocore: accepted and has no effect in the window app"), "--console-tcp in the window app");
            Assert.That(cliWords, Does.Contain("retrocore-cli: accepted; retrocore-cli has no online media catalogue"), "--demozoo-key in retrocore-cli");
            Assert.That(cliWords, Does.Contain("Has no effect in either program"), "--font: the letters are inside the programs");
            // The help names the pointer file that names the data folder (settled 2026-12-04).
            Assert.That(window, Does.Contain("%USERPROFILE%\\RetroCore\\data-root.json"));
            Assert.That(window, Does.Not.Contain("RetroCore Labs\\"));
            // The .ini line of an option, from the same table.
            Assert.That(cliWords, Does.Contain("'machine.speed 150'"));
        }

        [Test]
        public void HelpText_Lines_FitTheWidth()
        {
            string[] lines = StartOptions.HelpText(StartHost.CommandLine).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                Assert.That(lines[i].Length, Is.LessThanOrEqualTo(110), lines[i]);
            }
        }
    }
}
