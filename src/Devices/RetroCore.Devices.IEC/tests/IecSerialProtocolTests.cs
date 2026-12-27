//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC;
using System;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// End-to-end validation of the real CLK/DATA serial handshake: an
    /// <see cref="IecSerialController"/> (the computer's role) drives the bus lines
    /// against an <see cref="IECDiskDrive"/> (built on <see cref="IecSerialDevice"/>)
    /// exactly as the C64 KERNAL would — no traps, just the wire protocol.
    /// </summary>
    [TestFixture]
    public class IecSerialProtocolTests
    {
        // Build a minimal CBM image with one PRG entry (same helper shape as the
        // drive tests). Track/sector geometry per the .d64 layout.
        private static int SectorsPerTrack(int track)
        {
            int t = track > 35 ? track - 35 : track;
            if (t <= 17) return 21;
            if (t <= 24) return 19;
            if (t <= 30) return 18;
            return 17;
        }

        private static int Offset(int track, int sector)
        {
            int before = 0;
            for (int t = 1; t < track; t++) before += SectorsPerTrack(t);
            return (before + sector) * 256;
        }

        private static byte[] BuildImage(string diskName, string fileName, byte[] fileData)
        {
            byte[] d = new byte[174848];
            int bam = Offset(18, 0);
            d[bam + 0] = 18;
            d[bam + 1] = 1;
            for (int i = 0; i < 16; i++)
            {
                d[bam + 0x90 + i] = i < diskName.Length ? (byte)diskName[i] : (byte)0xA0;
            }
            d[bam + 0xA5] = (byte)'2';
            d[bam + 0xA6] = (byte)'A';
            for (int t = 1; t <= 35; t++)
            {
                if (t != 18) d[bam + 4 + (t - 1) * 4] = 5;
            }

            int dir = Offset(18, 1);
            d[dir + 2] = 0x82; // closed PRG
            d[dir + 3] = 17;
            d[dir + 4] = 0;
            for (int i = 0; i < 16; i++)
            {
                d[dir + 5 + i] = i < fileName.Length ? (byte)fileName[i] : (byte)0xA0;
            }
            d[dir + 30] = 1;

            int data = Offset(17, 0);
            d[data + 0] = 0;
            d[data + 1] = (byte)(1 + fileData.Length);
            for (int i = 0; i < fileData.Length; i++)
            {
                d[data + 2 + i] = fileData[i];
            }
            return d;
        }

        private static (IECBus bus, IecSerialController master, IECDiskDrive drive) BuildRig(IDiskImage image)
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            IECDiskDrive drive = new IECDiskDrive(8, DriveModel.Vic1541);
            drive.Mount(image);

            bus.AddDevice(controller);
            bus.AddDevice(drive);

            IecSerialController master = new IecSerialController(bus, controller);
            return (bus, master, drive);
        }

        // ── The classic LOAD"$",8 over the real wire ──

        /// <summary>
        /// <c>LOAD"$",8</c> over the genuine handshake returns the directory
        /// program byte-for-byte, with EOI on the final byte.
        /// </summary>
        [Test]
        public void LoadDollar_OverWire_StreamsDirectory()
        {
            CbmDiskImage image = new CbmDiskImage(BuildImage("MY DISK", "HELLO", new byte[] { 1 }));
            (IECBus _, IecSerialController master, IECDiskDrive drive) = BuildRig(image);

            byte[] expected = drive.GetDirectoryProgram();

            // OPEN 1,8,0,"$" : LISTEN 8, OPEN ch0, "$", UNLISTEN.
            master.Open(8, 0, "$");
            // TALK 8, channel 0, turnaround, read to EOI, UNTALK.
            byte[] received = master.TalkAll(8, 0);

            Assert.That(received, Is.EqualTo(expected), "directory streamed over the CLK/DATA handshake");
        }

        /// <summary>A named PRG loads over the wire and matches the stored bytes.</summary>
        [Test]
        public void LoadFile_OverWire_StreamsBytes()
        {
            byte[] payload = { 0x01, 0x08, 0xAA, 0xBB, 0xCC };
            CbmDiskImage image = new CbmDiskImage(BuildImage("DISK", "HELLO", payload));
            (IECBus _, IecSerialController master, IECDiskDrive drive) = BuildRig(image);

            master.Open(8, 0, "HELLO");
            byte[] received = master.TalkAll(8, 0);

            Assert.That(received, Is.EqualTo(payload));
        }

        /// <summary>The drive only answers its own device number on the shared bus.</summary>
        [Test]
        public void WrongDevice_NotAddressed()
        {
            CbmDiskImage image = new CbmDiskImage(BuildImage("DISK", "HELLO", new byte[] { 1 }));
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            IECDiskDrive drive8 = new IECDiskDrive(8);
            drive8.Mount(image);
            bus.AddDevice(controller);
            bus.AddDevice(drive8);
            IecSerialController master = new IecSerialController(bus, controller);

            // Address device 9 (not present). Every device answers the address byte
            // itself, but device 8 is not the one called: it lets go of the bus until ATN
            // ends, as the 1541 ROM does (IecSerialDevice.IsAddressOfAnotherDevice). The
            // next byte under the same ATN therefore gets no answer, which is how a
            // machine finds that device 9 is not there; this test controller reports
            // that as a time-out.
            master.Listen(9);
            Assert.Throws<TimeoutException>(() => master.Unlisten(), "nobody answers after the address of a device that is not there");
            Assert.That(drive8.AtEnd(0), Is.True, "device 8 ignored the device-9 LISTEN");
        }

        /// <summary>
        /// The filename is delivered to the drive over the wire (verified by the
        /// drive having opened that file's directory listing).
        /// </summary>
        [Test]
        public void Filename_DeliveredOverWire()
        {
            CbmDiskImage image = new CbmDiskImage(BuildImage("DISK", "GAME", new byte[] { 9, 9, 9 }));
            (IECBus _, IecSerialController master, IECDiskDrive drive) = BuildRig(image);

            master.Open(8, 0, "GAME");
            // The drive opened "GAME" on channel 0; reading it back yields the file.
            byte[] received = master.TalkAll(8, 0);
            Assert.That(received, Is.EqualTo(new byte[] { 9, 9, 9 }));
        }

        // ── Passive bus sniffer (high-level protocol monitor) ──

        /// <summary>
        /// The passive <see cref="IecBusSniffer"/> attached to the bus decodes the SAME commands and
        /// data bytes the real handshake carries: it sees the LISTEN/OPEN/UNLISTEN/TALK/UNTALK
        /// commands, recovers the filename as controller→device data, and recovers the file payload
        /// as device→controller data byte-for-byte identical to what the controller actually received.
        /// </summary>
        [Test]
        public void Sniffer_DecodesCommandsAndData_OverWire()
        {
            byte[] payload = { 0x01, 0x08, 0xAA, 0xBB };
            CbmDiskImage image = new CbmDiskImage(BuildImage("DISK", "HELLO", payload));
            (IECBus bus, IecSerialController master, IECDiskDrive _) = BuildRig(image);

            IecBusSniffer sniffer = new IecBusSniffer();
            List<IECCommand> commands = new List<IECCommand>();
            List<byte> toDevice = new List<byte>();
            List<byte> toController = new List<byte>();
            List<bool> fromDeviceEoi = new List<bool>();
            sniffer.OnCommand += (info, raw) => commands.Add(info.Command);
            sniffer.OnData += (data, dir, eoi) =>
            {
                if (dir == IecByteDirection.ControllerToDevice) { toDevice.Add(data); }
                else if (dir == IecByteDirection.DeviceToController) { toController.Add(data); fromDeviceEoi.Add(eoi); }
            };
            bus.AttachMonitor(sniffer);

            master.Open(8, 0, "HELLO");
            byte[] received = master.TalkAll(8, 0);

            // The addressing commands were all observed on the wire.
            Assert.That(commands, Contains.Item(IECCommand.Listen), "saw LISTEN");
            Assert.That(commands, Contains.Item(IECCommand.Open), "saw OPEN channel");
            Assert.That(commands, Contains.Item(IECCommand.Unlisten), "saw UNLISTEN");
            Assert.That(commands, Contains.Item(IECCommand.Talk), "saw TALK");
            Assert.That(commands, Contains.Item(IECCommand.Untalk), "saw UNTALK");

            // The filename flowed controller→device; the payload flowed device→controller and
            // matches exactly what the controller's own listener decoded.
            Assert.That(toDevice.ToArray(), Is.EqualTo(new byte[] { (byte)'H', (byte)'E', (byte)'L', (byte)'L', (byte)'O' }), "filename sniffed");
            Assert.That(toController.ToArray(), Is.EqualTo(received), "payload sniffed identically to the real receive");

            // EOI on the drive's last byte only, read from the line order (the listener's DATA
            // pull between ready-for-data and bit 0).
            for (int i = 0; i < fromDeviceEoi.Count; i++)
            {
                Assert.That(fromDeviceEoi[i], Is.EqualTo(i == fromDeviceEoi.Count - 1), "EOI on byte " + i);
            }
        }

        // ── Printer over the real wire ──

        private static (IECBus bus, IecSerialController master, IECPrinter printer) BuildPrinterRig(int device = 4)
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            IECPrinter printer = new IECPrinter(device);
            bus.AddDevice(controller);
            bus.AddDevice(printer);
            IecSerialController master = new IecSerialController(bus, controller);
            return (bus, master, printer);
        }

        // Send bytes to a LISTENing printer the way PRINT#4 does:
        // LISTEN 4 + secondary, [ATN off] data..., [ATN] UNLISTEN.
        private static void PrintOverWire(IecSerialController master, int device, int channel, byte[] data)
        {
            master.Listen(device);
            master.SendCommand((byte)(0x60 | (channel & 0x0F))); // DATA secondary
            master.AtnRelease();
            for (int i = 0; i < data.Length; i++)
            {
                master.SendData(data[i], i == data.Length - 1);
            }
            master.Unlisten();
        }

        /// <summary>
        /// Bytes sent to the printer over the genuine CLK/DATA handshake are
        /// captured as text, with carriage returns finishing lines.
        /// </summary>
        [Test]
        public void Printer_OverWire_CapturesText()
        {
            (IECBus _, IecSerialController master, IECPrinter printer) = BuildPrinterRig(4);

            byte[] data = System.Text.Encoding.ASCII.GetBytes("HELLO\rWORLD\r");
            PrintOverWire(master, 4, 0, data);

            Assert.That(printer.Lines, Is.EqualTo(new[] { "HELLO", "WORLD" }),
                "printer captured both lines sent over the bus");
        }

        /// <summary>The secondary address selects the printer's character set over the wire.</summary>
        [Test]
        public void Printer_OverWire_SecondarySelectsBusinessMode()
        {
            (IECBus _, IecSerialController master, IECPrinter printer) = BuildPrinterRig(4);

            // Channel 7 = lowercase/business: $41-$5A print as a-z.
            master.Listen(4);
            master.SendCommand((byte)(0x60 | 7));
            master.AtnRelease();
            master.SendData(0x41, false);
            master.SendData(0x42, true);
            master.Unlisten();

            Assert.That(printer.Mode, Is.EqualTo(PrinterMode.LowercaseBusiness));
            Assert.That(printer.GetText(), Is.EqualTo("ab"));
        }

        /// <summary>A printer at device 5 ignores traffic addressed to device 4.</summary>
        [Test]
        public void Printer_OverWire_IgnoresOtherDevice()
        {
            (IECBus _, IecSerialController master, IECPrinter printer) = BuildPrinterRig(5);

            // Address device 4 (the printer is 5): the printer answers the address byte,
            // then lets go of the bus until ATN ends, so the next byte gets no answer
            // (see WrongDevice_NotAddressed) and device 5 captures nothing.
            master.Listen(4);
            Assert.Throws<TimeoutException>(() => master.Unlisten(), "nobody answers after the address of a device that is not there");

            Assert.That(printer.GetText(), Is.Empty, "device-5 printer ignored the device-4 LISTEN");
        }
    }
}
