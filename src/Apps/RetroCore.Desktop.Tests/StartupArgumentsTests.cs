//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// What the app's command line means: the same <c>--machine</c> and <c>--script</c> flags as
    /// the SDL host, so one lab line works for both programs.
    /// </summary>
    [TestFixture]
    public class StartupArgumentsTests
    {
        [Test]
        public void MachineAndScript_AreRead_InEitherOrder()
        {
            StartupArguments a = StartupArguments.Parse(new[] { "--machine", "riscv32-bare", "--script", @"labs\03-mc\run-rv32.txt" });
            StartupArguments b = StartupArguments.Parse(new[] { "--script", @"labs\03-mc\run-rv32.txt", "--machine", "riscv32-bare" });

            Assert.That(a.MachineId, Is.EqualTo("riscv32-bare"));
            Assert.That(a.Script, Is.EqualTo(@"labs\03-mc\run-rv32.txt"));
            Assert.That(b.MachineId, Is.EqualTo(a.MachineId));
            Assert.That(b.Script, Is.EqualTo(a.Script));
            Assert.That(a.FullSpeed, Is.False);
            Assert.That(a.Help, Is.False);
        }

        [Test]
        public void DemozooKey_IsRead_AndIsNullWhenNotGiven()
        {
            StartupArguments given = StartupArguments.Parse(new[] { "--machine", "c64", "--demozoo-key", "abc123" });
            StartupArguments none = StartupArguments.Parse(new[] { "--machine", "c64" });
            StartupArguments dangling = StartupArguments.Parse(new[] { "--demozoo-key" });

            Assert.That(given.DemozooKey, Is.EqualTo("abc123"));
            Assert.That(given.MachineId, Is.EqualTo("c64"));
            Assert.That(none.DemozooKey, Is.Null, "no flag: the preferences file's key is used");
            Assert.That(dangling.DemozooKey, Is.Null, "a flag without its value takes nothing");
        }

        [Test]
        public void LogFlags_AreRead_AndABadDestinationIsReported()
        {
            StartupArguments given = StartupArguments.Parse(new[]
            {
                "--log-to", "console,file,nats", "--log-file", "run.log",
                "--nats-server", "nats://box:4222", "--nats-subject", "EMU",
            });
            StartupArguments bad = StartupArguments.Parse(new[] { "--log-to", "console,printer" });

            Assert.That(given.LogTo, Is.EqualTo("console,file,nats"));
            Assert.That(given.LogFile, Is.EqualTo("run.log"));
            Assert.That(given.NatsServer, Is.EqualTo("nats://box:4222"));
            Assert.That(given.NatsSubject, Is.EqualTo("EMU"));
            Assert.That(given.Problem, Is.Null);
            Assert.That(bad.LogTo, Is.Null, "an unknown destination is not used");
            Assert.That(bad.Problem, Does.Contain("printer"));
        }

        [Test]
        public void Speed_TakesAPercentageAndHoldsItToTheRange()
        {
            StartupArguments plain = StartupArguments.Parse(new[] { "--speed", "150" });
            StartupArguments sign = StartupArguments.Parse(new[] { "--speed", "50%" });
            StartupArguments high = StartupArguments.Parse(new[] { "--speed", "5000" });
            StartupArguments none = StartupArguments.Parse(new string[0]);
            StartupArguments bad = StartupArguments.Parse(new[] { "--speed", "fast" });

            Assert.That(plain.SpeedPercent, Is.EqualTo(150));
            Assert.That(sign.SpeedPercent, Is.EqualTo(50));
            Assert.That(high.SpeedPercent, Is.EqualTo(1000));
            Assert.That(none.SpeedPercent, Is.EqualTo(0), "no flag leaves the saved setting in charge");
            Assert.That(bad.SpeedPercent, Is.EqualTo(0));
            Assert.That(bad.Problem, Does.Contain("fast"));
        }

        [Test]
        public void MemoryLimit_TakesWholeMegabytes()
        {
            StartupArguments given = StartupArguments.Parse(new[] { "--memory-limit", "8192" });
            StartupArguments none = StartupArguments.Parse(new string[0]);
            StartupArguments bad = StartupArguments.Parse(new[] { "--memory-limit", "lots" });

            Assert.That(given.MemoryLimitMegabytes, Is.EqualTo(8192));
            Assert.That(given.Problem, Is.Null);
            Assert.That(none.MemoryLimitMegabytes, Is.EqualTo(0), "no flag leaves the saved setting in charge");
            Assert.That(bad.MemoryLimitMegabytes, Is.EqualTo(0));
            Assert.That(bad.Problem, Does.Contain("lots"));
        }

        [Test]
        public void FullSpeedAndHelp_AreSwitches()
        {
            StartupArguments a = StartupArguments.Parse(new[] { "--full-speed", "-h" });

            Assert.That(a.FullSpeed, Is.True);
            Assert.That(a.Help, Is.True);
            Assert.That(a.MachineId, Is.Null);
            Assert.That(a.Script, Is.Null);
        }

        [Test]
        public void Dap_WithAndWithoutAPort()
        {
            StartupArguments plain = StartupArguments.Parse(new[] { "--machine", "riscv32-bare", "--dap" });
            StartupArguments ported = StartupArguments.Parse(new[] { "--dap=4800" });
            StartupArguments none = StartupArguments.Parse(new[] { "--machine", "riscv32-bare" });

            Assert.That(plain.Dap, Is.True);
            Assert.That(plain.DapPort, Is.Null, "no port given: the Preferences port is used");
            Assert.That(ported.Dap, Is.True);
            Assert.That(ported.DapPort, Is.EqualTo(4800));
            Assert.That(none.Dap, Is.False);
            Assert.That(plain.Problem, Is.Null);
        }

        // --mcp turns the command server (cli_run, cli_commands, cli_output) on for one run, the
        // way --dap does for the debugger; the mcp-enabled line of preferences.txt is the setting
        // that keeps it on.
        [Test]
        public void Mcp_IsASwitch()
        {
            StartupArguments on = StartupArguments.Parse(new[] { "--machine", "pcat486-cs4031", "--mcp" });
            StartupArguments off = StartupArguments.Parse(new[] { "--dap" });

            Assert.That(on.Mcp, Is.True);
            Assert.That(on.MachineId, Is.EqualTo("pcat486-cs4031"));
            Assert.That(on.Problem, Is.Null);
            Assert.That(off.Mcp, Is.False);
        }

        [Test]
        public void ADapPortThatIsNotANumber_IsReported_NotGuessed()
        {
            StartupArguments a = StartupArguments.Parse(new[] { "--dap=47x1" });
            StartupArguments b = StartupArguments.Parse(new[] { "--dap=70000" });

            Assert.That(a.DapPort, Is.Null);
            Assert.That(a.Problem, Does.Contain("--dap=47x1"));
            Assert.That(b.DapPort, Is.Null);
            Assert.That(b.Problem, Does.Contain("--dap=70000"));
        }

        [Test]
        public void AFlagMissingItsValue_IsNotTakenFromNothing()
        {
            StartupArguments a = StartupArguments.Parse(new[] { "--machine" });

            Assert.That(a.MachineId, Is.Null);
        }

        [Test]
        public void OtherArguments_AreLeftAlone()
        {
            // Avalonia gets the same command line; flags the app does not know are not errors.
            StartupArguments a = StartupArguments.Parse(new[] { "--some-avalonia-flag", "--machine", "riscv64-xv6" });

            Assert.That(a.MachineId, Is.EqualTo("riscv64-xv6"));
        }

        // Since 2026-12-04 the window app reads its options with the shared reader retrocore-cli
        // uses, so the options retrocore-cli had first exist here too.
        [Test]
        public void RetrocoreCliOptions_AreReadHereToo()
        {
            StartupArguments a = StartupArguments.Parse(new[]
            {
                "--machine", "macIIci", "--setup", "Finder", "--machine-args", "--absolute-mouse=off",
                "--dap-cpu", "z80=4800", "--mcp=46100", "--mac-model=MacIIfx", "--mac-monitor=Rgb12", "--force-diagnostic",
            });

            Assert.That(a.MustStop, Is.False, a.Problem);
            Assert.That(a.Options.Setup, Is.EqualTo("Finder"));
            Assert.That(a.Options.MachineCreateCommand(), Is.EqualTo("machine.create macIIci --setup=\"Finder\""));
            Assert.That(a.Options.MachineSwitches(), Is.EqualTo(new[] { "--absolute-mouse=off" }));
            Assert.That(a.Options.DapCpuSpecs, Is.EqualTo(new[] { "z80=4800" }));
            Assert.That(a.Mcp, Is.True);
            Assert.That(a.McpPort, Is.EqualTo(46100), "--mcp=<port> is for this run");
            Assert.That(a.Options.Result.Has("--force-diagnostic"), Is.True, "the Mac IIci package's table is read here too");
            Assert.That(a.Options.Result.Value("--mac-model"), Is.EqualTo("MacIIfx"));
        }

        // A wrong value stops the app before its window opens (Program.Main shows the message and
        // returns): nothing starts with a value that was not asked for.
        [TestCase("--speed", "fast")]
        [TestCase("--dap=47x1", null)]
        [TestCase("--machine", null)]
        [TestCase("--mac-model=MacPlusPlus", null)]
        [TestCase("--setup", "x")]
        public void AWrongOrMissingValue_StopsTheApp(string option, string? value)
        {
            string[] args = value == null ? new[] { option } : new[] { option, value };
            if (option.StartsWith("--mac-model")) args = new[] { "--machine", "macIIci", option };

            StartupArguments a = StartupArguments.Parse(args);

            Assert.That(a.MustStop, Is.True);
            Assert.That(a.Problem, Does.Contain(option.Split('=')[0]));
        }

        [Test]
        public void AGoodCommandLine_DoesNotStop()
        {
            Assert.That(StartupArguments.Parse(new[] { "--machine", "c64", "--speed", "200", "--some-avalonia-flag" }).MustStop, Is.False);
        }
    }
}
