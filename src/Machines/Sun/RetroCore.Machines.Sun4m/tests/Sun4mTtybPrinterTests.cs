//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// A serial printer on ttyb of the Sun-4m machines (<c>--ttyb=printer</c>): what the guest sends
    /// through SCC1 channel B reaches the printer model and its outputs instead of the terminal tab,
    /// the port is listed as <c>ttyb</c>, and its settings read back as an <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// SPARCclassic Engine OEM Technical Manual (801-3137-10), Part Three, Appendix M.2: the NCR89C105
    /// (SLAVIO) holds two 85C30s, the second for the tty ports, with TTYB control and data ports in
    /// its address map (Table 6-7). In this machine the serial SCC is at 0x71100000 with channel B
    /// control at +0 and data at +2, as on the SPARCstation 1 (Programmer's Model 4.2.1.2). WR5 bits
    /// 6-5 = 11 select 8 data bits (Zilog ESCC Technical Manual 1991, Figure 18).
    /// </remarks>
    [TestFixture]
    public sealed class Sun4mTtybPrinterTests
    {
        private const uint TtybControl = 0x7110_0000u;
        private const uint TtybData = 0x7110_0002u;

        // The guest program, put at the reset address of an LX PROM: it sets channel B to 8 data
        // bits with the transmitter on (WR5 = 0x68), sends "HI", CR, LF and a form feed through
        // stores in the MMU-bypass space (ASI 0x20), then loops in place.
        //   sethi %hi(0x71100000), %g1        ttyb control
        //   or    %g1, 2, %g3                  ttyb data
        //   mov 5, %g2 ; stba %g2, [%g1] 0x20  point at WR5
        //   mov 0x68, %g2 ; stba %g2, [%g1] 0x20
        //   mov c, %g2 ; stba %g2, [%g3] 0x20  for each character
        //   ba . ; nop
        private static readonly uint[] GuestPrintsHi =
        {
            0x031C_4400u, 0x8610_6002u,
            0x8410_2005u, 0xC4A8_4400u,
            0x8410_2068u, 0xC4A8_4400u,
            0x8410_2048u, 0xC4A8_C400u,
            0x8410_2049u, 0xC4A8_C400u,
            0x8410_200Du, 0xC4A8_C400u,
            0x8410_200Au, 0xC4A8_C400u,
            0x8410_200Cu, 0xC4A8_C400u,
            0x1080_0000u, 0x0100_0000u,
        };

        [Test]
        public void EverySun4mModel_HasTheTtybSetting_TerminalSharedPrinterOrModem()
        {
            Type[] models =
            {
                typeof(Sun4mSS4Machine), typeof(Sun4mSs5Machine), typeof(Sun4mSS10Machine),
                typeof(Sun4mSS20Machine), typeof(Sun4mClassicMachine), typeof(Sun4mLxMachine),
            };
            for (int i = 0; i < models.Length; i++)
            {
                MachineOptionAttribute? ttyb = FindOption(models[i], "ttyb");
                Assert.That(ttyb, Is.Not.Null, models[i].Name);
                // "shared" (the machine's shared serial server) joined the list 2026-11-18, "modem"
                // (the shared Hayes modem, Nuget/TODO.md item 18) and "isp" / "isp-slip" (the modem to the
                // emulated ISP) 2026-11-23.
                Assert.That(ttyb!.Values, Is.EqualTo("terminal|shared|printer|modem|isp|isp-slip"), models[i].Name);
                Assert.That(ttyb.ValueParameters, Does.StartWith("modem=port:"), models[i].Name);
                Assert.That(ttyb.Default, Is.EqualTo("terminal"), models[i].Name);
                Assert.That(ttyb.RequiresReset, Is.False, models[i].Name);
                Assert.That(typeof(IPrinterPortMachine).IsAssignableFrom(models[i]), Is.True, models[i].Name);
            }
        }

        /// <summary>
        /// The guest's own stores print: the LX runs the program above from its PROM and the line
        /// reaches the printer model, a raw file and one PDF, and nothing reaches the terminal tab.
        /// </summary>
        [Test]
        public void OnTheLx_AGuestProgramPrintsThroughTtyb()
        {
            string folder = TempFolder();
            try
            {
                Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(GuestPrintsHi));
                List<byte> toTerminal = new List<byte>();
                ((IConsoleHost)machine).Consoles[1].OnByteOutput += b => toTerminal.Add(b);
                machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
                PortPrinter printer = Ttyb(machine.PrinterPorts)!;
                PrinterPortSettings settings = new PrinterPortSettings { Port = "ttyb", Model = "text", Raw = true, Pdf = true };
                Assert.That(settings.ApplyTo(printer, folder, "lx", PrinterModelCatalogue.FromLoadedAssemblies(), out string problem), Is.True, problem);

                machine.Run(64);

                Assert.That(printer.GetText(), Does.Contain("HI"));
                Assert.That(toTerminal, Is.Empty, "the printer, not the terminal tab, is on the line");
                string raw = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(folder, "Printouts", "lx-ttyb.prn")));
                Assert.That(raw, Is.EqualTo("HI\r\n\f"));
                string[] pdfs = Directory.GetFiles(Path.Combine(folder, "Printouts"), "*.pdf");
                Assert.That(pdfs.Length, Is.EqualTo(1), "the form feed ended one job: one PDF");
                Assert.That(Path.GetFileName(pdfs[0]), Does.StartWith("lx-ttyb-"));
                Assert.That(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdfs[0]), 0, 5), Is.EqualTo("%PDF-"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The same program with ttyb left a terminal sends its line to the terminal tab, as before.
        /// </summary>
        [Test]
        public void OnTheLx_WithTtybATerminal_TheGuestsLineGoesToTheTerminal()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(GuestPrintsHi));
            List<byte> toTerminal = new List<byte>();
            ((IConsoleHost)machine).Consoles[1].OnByteOutput += b => toTerminal.Add(b);

            machine.Run(64);

            Assert.That(toTerminal, Is.EqualTo(new byte[] { 0x48, 0x49, 0x0D, 0x0A, 0x0C }));
            // The parallel port is always listed (Sun4mParallelPrinterTests); ttyb is not.
            Assert.That(Ttyb(machine.PrinterPorts), Is.Null);
        }

        [Test]
        public void OnTheSs5_BytesStoredToTtybReachThePrinter()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);
            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;

            bus.WritePhysical(TtybControl, 0, 5);
            bus.WritePhysical(TtybControl, 0, 0x68);
            bus.WritePhysical(TtybData, 0, (byte)'O');
            bus.WritePhysical(TtybData, 0, (byte)'K');
            Ttyb(machine.PrinterPorts)!.Flush();

            Assert.That(Ttyb(machine.PrinterPorts)!.GetText(), Does.Contain("OK"));
        }

        [TestCase("ss10")]
        [TestCase("ss20")]
        public void OnTheSunsWithASlavioPart_TtybsChannelReachesThePrinter(string configId)
        {
            // Chip level: no guest program runs here (the SS10 and SS20 real-PROM work is parked), so
            // the bytes are written to the serial SCC the machine puts ttyb on, at its own address.
            Sun4mMachine machine = new Sun4mMachine(configId, new byte[0x1000]);
            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
            Z8530SCC scc = machine.SccConsole;

            scc.WriteByte(scc.StartAddress, 5);
            scc.WriteByte(scc.StartAddress, 0x68);
            scc.WriteByte(scc.StartAddress + 2, (byte)'O');
            scc.WriteByte(scc.StartAddress + 2, (byte)'K');
            Ttyb(machine.PrinterPorts)!.Flush();

            Assert.That(Ttyb(machine.PrinterPorts)!.GetText(), Does.Contain("OK"));
        }

        [Test]
        public void OnTheClassic_BytesStoredToTtybReachThePrinter()
        {
            Sun4mClassicMachine machine = new Sun4mClassicMachine(new byte[0x1000]);
            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;

            bus.WritePhysical(TtybControl, 0, 5);
            bus.WritePhysical(TtybControl, 0, 0x68);
            bus.WritePhysical(TtybData, 0, (byte)'O');
            bus.WritePhysical(TtybData, 0, (byte)'K');
            Ttyb(machine.PrinterPorts)!.Flush();

            Assert.That(Ttyb(machine.PrinterPorts)!.GetText(), Does.Contain("OK"));
        }

        /// <summary>
        /// The port is listed while ttyb is a printer, its settings read back as the same
        /// <c>.ini</c> line, and setting it back to a terminal takes it off the list and tells an
        /// open printer window.
        /// </summary>
        [Test]
        public void ThePort_IsListedAsTtyb_ItsSettingsReadBack_AndItLeavesTheList()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);
            int changes = 0;
            machine.PrintersChanged += () => changes++;
            Assert.That(Ttyb(machine.PrinterPorts), Is.Null, "ttyb is a terminal by default");

            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
            Assert.That(changes, Is.EqualTo(1));
            PortPrinter port = Ttyb(machine.PrinterPorts)!;
            int index = 0;
            while (machine.PrinterPorts[index] != port)
            {
                index++;
            }
            Assert.That(port.PortId, Is.EqualTo("ttyb"));
            Assert.That(port.Connection, Is.EqualTo(PrinterConnection.Serial));
            Assert.That(machine.Printers[index], Is.SameAs(port));

            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(PrinterPortSettings.TryParse("model=fx80 raw=on pdf=off", PrinterPortSettings.FromPrinter(port, catalogue),
                out PrinterPortSettings settings, out string error), Is.True, error);
            settings.Port = "ttyb";
            List<string> problems = new List<string>();
            PrinterPortSettings.ApplyAll(machine, new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "ss5", catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(PrinterPortSettings.FromPrinter(port, catalogue).ToIniLine(),
                Is.EqualTo("machine.print.setup ttyb model=fx80 raw=on pdf=off"));

            machine.ConfigureFromArgs(new[] { "--ttyb=terminal" });
            Assert.That(changes, Is.EqualTo(2));
            Assert.That(Ttyb(machine.PrinterPorts), Is.Null);
        }

        // The ttyb printer among the machine's printer ports, or null while ttyb is a terminal (the
        // machines with the DMA2 part list their parallel port too).
        private static PortPrinter? Ttyb(IReadOnlyList<PortPrinter> ports)
        {
            for (int i = 0; i < ports.Count; i++)
            {
                if (ports[i].PortId == "ttyb")
                {
                    return ports[i];
                }
            }
            return null;
        }

        private static MachineOptionAttribute? FindOption(Type machine, string name)
        {
            IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(machine);
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == name) return options[i];
            }
            return null;
        }

        private static byte[] MakeProm(uint[] words)
        {
            byte[] prom = new byte[256 * 1024];
            Array.Fill(prom, (byte)0xFF);
            for (int i = 0; i < words.Length; i++)
            {
                prom[4 * i] = (byte)(words[i] >> 24);
                prom[4 * i + 1] = (byte)(words[i] >> 16);
                prom[4 * i + 2] = (byte)(words[i] >> 8);
                prom[4 * i + 3] = (byte)words[i];
            }
            return prom;
        }

        private static string TempFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.Sun4m.TtybPrinterTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
