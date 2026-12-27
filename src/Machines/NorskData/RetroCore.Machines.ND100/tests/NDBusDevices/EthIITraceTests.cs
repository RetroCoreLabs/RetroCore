//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Linq;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.EthernetII;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// Tests for the Ethernet II differential trace (EthIITrace), used by the nd100x
    /// C port to compare its card with this one (nd100x docs/ethernet-port/TRACE-FORMAT.md).
    /// </summary>
    [TestFixture]
    public class EthIITraceTests
    {
        [SetUp]
        public void Setup()
        {
            Logger.SetLogLevel(Logger.LogLevel.Warning);
            Logger.SetDestination(Logger.LogDestination.Console);
        }

        [Test]
        public void Trace_IoxWriteAndStatusRead_ExactLines()
        {
            var sw = new StringWriter();
            using var eth = new NDBusEthernetII(0);
            eth.Trace = new EthIITrace(sw);

            eth.Write(3, 0x30);           // reset + halt
            ushort status = eth.Read(2);  // status register

            string[] lines = sw.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.That(lines, Has.Length.EqualTo(2), sw.ToString());
            Assert.That(lines[0], Is.EqualTo("ND 0 0 IOX_W reg=3 val=30"));
            Assert.That(lines[1], Is.EqualTo($"ND 1 0 IOX_R reg=2 val={status:x}"));
        }

        [Test]
        public void Trace_Ident_RecordsReturnedCode()
        {
            var sw = new StringWriter();
            using var eth = new NDBusEthernetII(0);
            eth.Trace = new EthIITrace(sw);

            ushort code = eth.IDENT(12);

            string[] lines = sw.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.That(lines.Last(), Is.EqualTo($"ND 0 0 IDENT lvl=c code={code:x}"));
        }

        [Test]
        public void Trace_MemoryMapByteAccess_RecordsR8AndW8()
        {
            var sw = new StringWriter();
            using var eth = new NDBusEthernetII(0);
            eth.Trace = new EthIITrace(sw);

            eth.MemoryMap.WriteMemory(0x0404, 0x54);
            byte v = eth.MemoryMap.ReadMemory(0x0404);

            string[] lines = sw.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.That(v, Is.EqualTo(0x54));
            Assert.That(lines[0], Does.StartWith("M68K 0 0 W8 a=404 v=54 fc="));
            Assert.That(lines[1], Does.StartWith("M68K 1 0 R8 a=404 v=54 fc="));
        }

        /// <summary>
        /// Writes a reference trace of the diagnostic firmware booting, for the nd100x
        /// port to compare against. Output: ethii-boot-trace.txt in the test directory.
        /// </summary>
        [Test]
        [Explicit("Writes a large reference trace file for the nd100x port")]
        [Category("RequiresFirmware")]
        public void Trace_FirmwareBoot_WritesReferenceTrace()
        {
            string fw = Path.Combine(TestContext.CurrentContext.TestDirectory, "NDBusDevices", "pioc-ether-68k-code.srec");
            if (!File.Exists(fw))
            {
                Assert.Ignore("No firmware at " + fw);
            }
            string outPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "ethii-boot-trace.txt");

            using var eth = new NDBusEthernetII(0);
            eth.DeviceRAM.Load(0, LoadSrec(fw));
            using (var trace = new EthIITrace(outPath))
            {
                eth.Trace = trace;
                eth.Write(3, 0x30);
                for (int i = 0; i < 10; i++) eth.Clock();
                eth.Write(3, 0x20);
                for (int i = 0; i < 10; i++) eth.Clock();
                eth.Write(3, 0x01);
                for (int i = 0; i < 200_000; i++) eth.Clock();
                eth.Trace = null;
            }
            TestContext.Out.WriteLine("reference trace: " + outPath);

            string[] lines = File.ReadAllLines(outPath);
            Assert.That(lines.Any(l => l.Contains(" RESET")), "RESET event");
            Assert.That(lines.Any(l => l.Contains(" R8 ")), "68000 reads");
        }

        private static byte[] LoadSrec(string path)
        {
            var lines = File.ReadAllLines(path);
            int maxAddr = 0;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length < 4 || line[0] != 'S' || line[1] != '1') continue;
                int bc = Convert.ToByte(line.Substring(2, 2), 16);
                int addr = Convert.ToInt32(line.Substring(4, 4), 16);
                if (addr + bc - 3 > maxAddr) maxAddr = addr + bc - 3;
            }
            byte[] fw = new byte[maxAddr];
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length < 4 || line[0] != 'S' || line[1] != '1') continue;
                int bc = Convert.ToByte(line.Substring(2, 2), 16);
                int addr = Convert.ToInt32(line.Substring(4, 4), 16);
                for (int b = 0; b < bc - 3; b++)
                    fw[addr + b] = Convert.ToByte(line.Substring(8 + b * 2, 2), 16);
            }
            return fw;
        }
    }
}
