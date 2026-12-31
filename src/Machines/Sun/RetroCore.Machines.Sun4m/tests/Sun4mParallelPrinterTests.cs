//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Sun;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// A Centronics printer on the DMA2 parallel port of the Sun-4m machines that have the part
    /// (LX, SS5, SS10, SS20): what guest code sends reaches the printer model and its outputs, by
    /// DMA and by programmed I/O, and the port is listed as <c>parallel</c>.
    /// </summary>
    /// <remarks>
    /// NCR89C100 DMA2 chapter, SPARCclassic Engine OEM Technical Manual (801-3137-10) part three,
    /// pages 3-37 to 3-60. The LX and SS5 decode the port at PA 0x7C800000 (Sun4mDma2Addresses).
    /// </remarks>
    [TestFixture]
    public sealed class Sun4mParallelPrinterTests
    {
        private const uint Port = 0x7C80_0000u;
        private const uint Text = 0x0000_1000u;

        // SPARC registers.
        private const int G0 = 0;
        private const int G1 = 1;
        private const int G2 = 2;
        private const int G3 = 3;
        private const int G4 = 4;

        // Store op3 codes (SPARC V8 Appendix F) and the MMU-bypass ASI.
        private const int Stwa = 0x14;
        private const int Stba = 0x15;
        private const int Stha = 0x16;
        private const int Bypass = 0x20;

        /// <summary>
        /// The guest's own DMA prints: the LX runs a program from its PROM that puts "HI", CR, LF,
        /// form feed in memory, points P_ADDR and P_BCNT at it, sets ACK_OP and DIR = 0, and turns
        /// DMA on; the printer gets the bytes, the raw file and one PDF follow, and the DMA ends
        /// with P_TC.
        /// </summary>
        [Test]
        public void OnTheLx_AGuestProgramPrintsByDma()
        {
            string folder = TempFolder();
            try
            {
                uint[] program =
                {
                    Sethi(G1, Port),
                    Sethi(G3, Text),
                    Sethi(G2, 0x4849_0D0Au), Or(G2, G2, 0x10A),
                    Store(Stwa, G2, G3),                         // "HI\r\n" at 0x1000
                    Or(G4, G3, 4), Or(G2, G0, 0x0C), Store(Stba, G2, G4),   // form feed at 0x1004
                    Or(G4, G1, 0x12), Or(G2, G0, Dma2ParallelPort.OCR_ACK_OP), Store(Stha, G2, G4),
                    Or(G4, G1, 0x15), Store(Stba, G0, G4),       // P_TCR: DIR = 0
                    Or(G4, G1, 0x04), Store(Stwa, G3, G4),       // P_ADDR
                    Or(G4, G1, 0x08), Or(G2, G0, 5), Store(Stwa, G2, G4),   // P_BCNT
                    Sethi(G2, Dma2ParallelPort.P_EN_CNT | Dma2ParallelPort.P_EN_DMA),
                    Or(G2, G2, (int)((Dma2ParallelPort.P_EN_CNT | Dma2ParallelPort.P_EN_DMA) & 0x3FF)),
                    Store(Stwa, G2, G1),                         // P_CSR
                    0x1080_0000u, 0x0100_0000u,                  // ba . ; nop
                };
                Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(program));
                PortPrinter printer = Parallel(machine.PrinterPorts);
                PrinterPortSettings settings = new PrinterPortSettings { Port = "parallel", Model = "text", Raw = true, Pdf = true };
                Assert.That(settings.ApplyTo(printer, folder, "lx", PrinterModelCatalogue.FromLoadedAssemblies(), out string problem), Is.True, problem);

                // The port's DMA goes over the bus, where a listener hears each byte once.
                string moved = "";
                machine.Bus.MemoryAccessed += (address, space, value, isWrite, _, _) =>
                {
                    if (space == MicroSparcMmu.BusSpaceDma) moved += $"{(isWrite ? "W" : "R")}{address - Text}={value:X2} ";
                };
                machine.Run(5000);

                Assert.That(moved, Is.EqualTo("R0=48 R1=49 R2=0D R3=0A R4=0C "));
                Assert.That(printer.GetText(), Does.Contain("HI"));
                string raw = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(folder, "Printouts", "lx-parallel.prn")));
                Assert.That(raw, Is.EqualTo("HI\r\n\f"));
                string[] pdfs = Directory.GetFiles(Path.Combine(folder, "Printouts"), "*.pdf");
                Assert.That(pdfs.Length, Is.EqualTo(1), "the form feed ended one job: one PDF");
                SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
                uint csr = ((uint)bus.ReadPhysical(Port, 0) << 24) | ((uint)bus.ReadPhysical(Port + 1, 0) << 16)
                    | ((uint)bus.ReadPhysical(Port + 2, 0) << 8) | bus.ReadPhysical(Port + 3, 0);
                Assert.That(csr & Dma2ParallelPort.P_TC, Is.Not.Zero, "the byte count ran out");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// Programmed I/O on the SS5: data in P_DR, then a pulse on DS in P_TCR, prints a byte.
        /// </summary>
        [Test]
        public void OnTheSs5_ProgrammedIoBytesReachThePrinter()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical(Port + 0x15, 0, 0);
            SendPio(bus, (byte)'O');
            SendPio(bus, (byte)'K');
            PortPrinter printer = Parallel(machine.PrinterPorts);
            printer.Flush();
            Assert.That(printer.GetText(), Does.Contain("OK"));
        }

        [TestCase("ss10")]
        [TestCase("ss20")]
        public void OnTheSs10AndSs20_ThePortReachesThePrinter(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId, new byte[0x1000]);
            Dma2ParallelPort chip = machine.ParallelPort!;
            uint b = chip.StartAddress;
            chip.WriteByte(b + 0x15, 0);
            chip.WriteByte(b + 0x14, (byte)'O');
            chip.WriteByte(b + 0x15, Dma2ParallelPort.TCR_DS);
            chip.WriteByte(b + 0x15, 0);
            PortPrinter printer = Parallel(machine.PrinterPorts);
            printer.Flush();
            Assert.That(printer.GetText(), Does.Contain("O"));
        }

        [Test]
        public void TheClassic_HasTheParallelPortOfItsDma2()
        {
            // 801-3137-10 Part One, page 5-8: the parallel port "operations are handled through the DMA2".
            Sun4mClassicMachine machine = new Sun4mClassicMachine(new byte[0x1000]);
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(1));
            Assert.That(Parallel(machine.PrinterPorts), Is.Not.Null);
        }

        /// <summary>
        /// The port is listed first, as <c>parallel</c> on a parallel cable, in both lists; ttyb
        /// set to printer comes after it; its settings read back as an <c>.ini</c> line.
        /// </summary>
        [Test]
        public void ThePort_IsListedAsParallel_BeforeTtyb_AndItsSettingsReadBack()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(1));
            PortPrinter port = machine.PrinterPorts[0];
            Assert.That(port.PortId, Is.EqualTo("parallel"));
            Assert.That(port.Connection, Is.EqualTo(PrinterConnection.Parallel));
            Assert.That(machine.Printers[0], Is.SameAs(port));

            int changes = 0;
            machine.PrintersChanged += () => changes++;
            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(2));
            Assert.That(machine.PrinterPorts[0], Is.SameAs(port));
            Assert.That(machine.PrinterPorts[1].PortId, Is.EqualTo("ttyb"));

            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(PrinterPortSettings.TryParse("model=fx80 raw=on pdf=off", PrinterPortSettings.FromPrinter(port, catalogue),
                out PrinterPortSettings settings, out string error), Is.True, error);
            settings.Port = "parallel";
            List<string> problems = new List<string>();
            PrinterPortSettings.ApplyAll(machine, new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "ss5", catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(PrinterPortSettings.FromPrinter(port, catalogue).ToIniLine(),
                Is.EqualTo("machine.print.setup parallel model=fx80 raw=on pdf=off"));
        }

        private static void SendPio(SystemBus.SystemBus bus, byte value)
        {
            bus.WritePhysical(Port + 0x14, 0, value);
            bus.WritePhysical(Port + 0x15, 0, Dma2ParallelPort.TCR_DS);
            bus.WritePhysical(Port + 0x15, 0, 0);
        }

        private static PortPrinter Parallel(IReadOnlyList<PortPrinter> ports)
        {
            for (int i = 0; i < ports.Count; i++)
            {
                if (ports[i].PortId == "parallel")
                {
                    return ports[i];
                }
            }
            throw new AssertionException("no parallel port listed");
        }

        // sethi %hi(value), rd
        private static uint Sethi(int rd, uint value) => ((uint)rd << 25) | (4u << 22) | (value >> 10);

        // or rs1, simm13, rd
        private static uint Or(int rd, int rs1, int imm) =>
            (2u << 30) | ((uint)rd << 25) | (0x02u << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)imm & 0x1FFF);

        // st{b,h,}a rd, [rs1 + %g0] 0x20
        private static uint Store(int op3, int rd, int rs1) =>
            (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | ((uint)Bypass << 5);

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
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.Sun4m.ParallelPrinterTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
