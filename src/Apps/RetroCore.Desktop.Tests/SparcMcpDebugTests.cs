//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading;
using NUnit.Framework;
using RetroCore.Desktop.Hosting;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The SPARCstation 4 debugged through the program's MCP server: stop at an address, step, and
    /// read the registers, the memory map and the fault registers.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class SparcMcpDebugTests
    {
        private const int StopMs = 60_000;

        // The fifth instruction ss4.bin runs after a reset is on the way of every start.
        private const int StepsToTheBreakpoint = 5;

        [Test]
        [Explicit("Needs the SPARCstation 4 PROM (ss4.bin) in the data folder. Run by name.")]
        public void Mcp_StopsStepsAndReadsTheSparcStation4()
        {
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                Run(host, "machine.start sun4m-ss4");
                Run(host, "cpu.pause");
                Run(host, "cpu.reset");
                Run(host, "cpu.pause");
                for (int i = 0; i < StepsToTheBreakpoint; i++) Run(host, "cpu.step");
                string address = Pc(host);
                TestContext.Out.WriteLine("breakpoint at " + address);

                Run(host, "cpu.reset");
                Run(host, "cpu.pause");
                Run(host, "break.set " + address);
                Assert.That(Pc(host), Is.Not.EqualTo(address), "the reset moved the PC back");
                Run(host, "cpu.continue");
                Stopwatch clock = Stopwatch.StartNew();
                while (Pc(host) != address && clock.ElapsedMilliseconds < StopMs) Thread.Sleep(20);
                Assert.That(Pc(host), Is.EqualTo(address), "stopped at the breakpoint");
                Thread.Sleep(200);
                Assert.That(Pc(host), Is.EqualTo(address), "and stays there");

                Run(host, "cpu.step");
                Assert.That(Pc(host), Is.Not.EqualTo(address), "a step leaves the breakpoint");

                string registers = Run(host, "cpu.regs");
                Assert.That(registers, Does.Contain("PSR").And.Contain("WIM").And.Contain("TBR"));
                string status = Run(host, "mmu.status");
                TestContext.Out.WriteLine(status);
                Assert.That(status, Does.Contain("microSPARC-II MMU").And.Contain("SFSR").And.Contain("SFAR"));
                Assert.That(status, Does.Contain("MFSR").And.Contain("MFAR").And.Contain("AFSR"));
                string map = Run(host, "mmu.map");
                TestContext.Out.WriteLine(map);
                Assert.That(map, Does.Contain("Logical").And.Contain("Physical"));
                Assert.That(Run(host, "mmu.translate 0x0"), Does.Contain("Mapped"));
            }
            finally
            {
                host.Shutdown();
            }
        }

        // The answer is "PC = 0x..."; the address is what follows the equals sign.
        private static string Pc(RetroCoreHost host)
        {
            string answer = Run(host, "cpu.pc");
            return answer.Substring(answer.IndexOf('=') + 1).Trim();
        }

        // Runs one command line through MCP's cli_run, as an MCP client does, and returns its text.
        private static string Run(RetroCoreHost host, string commandLine)
        {
            string request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"cli_run\",\"arguments\":{\"command\":"
                + JsonSerializer.Serialize(commandLine) + "}}}";
            string? response = host.Mcp.HandleMessage(request);
            Assert.That(response, Is.Not.Null, commandLine);
            using JsonDocument doc = JsonDocument.Parse(response!);
            JsonElement content = doc.RootElement.GetProperty("result").GetProperty("content");
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < content.GetArrayLength(); i++) text.Append(content[i].GetProperty("text").GetString());
            return text.ToString();
        }
    }
}
