//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// End-to-end transfer tests over the bit-level IEC serial bus: the
    /// <see cref="IecSerialController"/> (the KERNAL's role) drives a full
    /// LISTEN→OPEN→name→UNLISTEN→TALK→receive transaction against a real
    /// <see cref="IECDiskDrive"/>, and the bytes it receives are compared to the
    /// mounted file / directory. Both sides implement the identical Butterfield
    /// handshake, so passing here means the protocol stack interoperates — the same
    /// thing the C64 KERNAL exercises over CIA2.
    /// </summary>
    [TestFixture]
    public class IecSerialTransferTests
    {
        private static string MakeFolderWithFile(string fileName, byte[] data)
        {
            string dir = Path.Combine(Path.GetTempPath(), "iecxfer_" + Path.GetRandomFileName());
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, fileName), data);
            return dir;
        }

        // Wire a controller + an empty drive onto a fresh bus, ready to mount + talk.
        private static (IECBus bus, IecSerialController host, IECDiskDrive drive) NewBus()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            bus.AddDevice(controller);
            IECDiskDrive drive = new IECDiskDrive(8);
            bus.AddDevice(drive);
            IecSerialController host = new IecSerialController(bus, controller);
            return (bus, host, drive);
        }

        /// <summary>
        /// LOAD"NAME",8 over the wire: OPEN the file, TALK it back, and the bytes the
        /// host receives must equal the file (load address + body).
        /// </summary>
        [Test]
        public void Transfer_NamedFile_RoundTripsBytes()
        {
            byte[] file = { 0x01, 0x08, 0xAA, 0xBB, 0xCC, 0xDD };
            string folder = MakeFolderWithFile("DEMO.PRG", file);
            try
            {
                (IECBus _, IecSerialController host, IECDiskDrive drive) = NewBus();
                drive.Mount(folder);

                host.Open(8, 0, "DEMO");
                byte[] received = host.TalkAll(8, 0);

                Assert.That(received, Is.EqualTo(file), "the file should round-trip over the serial bus");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// LOAD"$",8 over the wire: the directory program is sent back byte-for-byte
        /// (matching what the drive builds).
        /// </summary>
        [Test]
        public void Transfer_Directory_RoundTripsDirectoryProgram()
        {
            string folder = MakeFolderWithFile("DEMO.PRG", new byte[] { 0x01, 0x08, 0x99 });
            try
            {
                (IECBus _, IecSerialController host, IECDiskDrive drive) = NewBus();
                drive.Mount(folder);

                byte[] expected = drive.GetDirectoryProgram();

                host.Open(8, 0, "$");
                byte[] received = host.TalkAll(8, 0);

                Assert.That(received, Is.EqualTo(expected), "the directory program should round-trip over the serial bus");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>A multi-byte file with a full 8-bit value range survives the bit-serial round trip.</summary>
        [Test]
        public void Transfer_AllByteValues_SurviveBitSerial()
        {
            byte[] file = new byte[256];
            for (int i = 0; i < file.Length; i++)
            {
                file[i] = (byte)i;
            }
            string folder = MakeFolderWithFile("BYTES.PRG", file);
            try
            {
                (IECBus _, IecSerialController host, IECDiskDrive drive) = NewBus();
                drive.Mount(folder);

                host.Open(8, 0, "BYTES");
                byte[] received = host.TalkAll(8, 0);

                Assert.That(received, Is.EqualTo(file), "every byte value 0..255 must transfer intact");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
