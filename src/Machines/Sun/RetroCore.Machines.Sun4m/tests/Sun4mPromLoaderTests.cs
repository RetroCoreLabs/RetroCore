//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// PROM-loader tests for Sun-4m. Validates the byte[] ctor overload, the
    /// FromRomDirectory factory, and the TryLoadPromImage probe. Mirrors the
    /// Sun-4c <c>Sun4cSS1PlusBootTests</c> shape so the convention stays
    /// consistent across the Sun family.
    /// </summary>
    [TestFixture]
    public class Sun4mPromLoaderTests
    {
        [Test]
        public void Construct_WithBytePromImage_LandsAtPromBase()
        {
            byte[] image = new byte[256];
            image[0] = 0xCA;
            image[1] = 0xFE;
            image[2] = 0xBA;
            image[3] = 0xBE;

            Sun4mMachine machine = new Sun4mMachine("ss5", image);

            byte b0 = machine.Bus.ReadMemory(0xFFD0_0000u);
            byte b1 = machine.Bus.ReadMemory(0xFFD0_0001u);
            byte b2 = machine.Bus.ReadMemory(0xFFD0_0002u);
            byte b3 = machine.Bus.ReadMemory(0xFFD0_0003u);

            Assert.That(b0, Is.EqualTo((byte)0xCA), "PROM byte 0 lands at 0xFFD00000");
            Assert.That(b1, Is.EqualTo((byte)0xFE));
            Assert.That(b2, Is.EqualTo((byte)0xBA));
            Assert.That(b3, Is.EqualTo((byte)0xBE));
        }

        [Test]
        public void Construct_WithShortImage_TailStaysAtPlaceholder()
        {
            byte[] image = new byte[4] { 0x11, 0x22, 0x33, 0x44 };
            Sun4mMachine machine = new Sun4mMachine("ss5", image);

            byte tailByte = machine.Bus.ReadMemory(0xFFD0_0100u);
            Assert.That(tailByte, Is.EqualTo((byte)0xFF),
                "Bytes past the supplied image keep the 0xFF placeholder");
        }

        [Test]
        public void TryLoadPromImage_DirectoryMissing_ReturnsFalse()
        {
            Sun4mMachineConfig cfg = Sun4mMachineConfig.ForVariant(Sun4mMachineVariant.SS5);
            bool ok = Sun4mMachine.TryLoadPromImage(
                romsRoot: @"C:\definitely\not\a\real\path\at\all",
                config: cfg,
                out byte[] image,
                out string resolvedPath);

            Assert.That(ok, Is.False);
            Assert.That(image, Is.Empty);
            Assert.That(resolvedPath, Is.Empty);
        }

        [Test]
        public void FromRomDirectory_NoFilesPresent_ConstructsWithPlaceholder()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "sun4m-loader-test-" + Path.GetRandomFileName());
            Directory.CreateDirectory(Path.Combine(tempDir, "ROMs"));
            try
            {
                Sun4mMachine machine = Sun4mMachine.FromRomDirectory("ss5", tempDir, out string loadedPath);

                Assert.That(loadedPath, Is.Empty,
                    "Empty ROMs dir => no path loaded");
                Assert.That(machine.Bus.ReadMemory(0xFFD0_0000u), Is.EqualTo((byte)0xFF),
                    "Placeholder PROM is still in place when no file found");
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public void FromRomDirectory_WithBundledImage_LoadsAndLandsAtPromBase()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "sun4m-loader-test-" + Path.GetRandomFileName());
            string romsSubdir = Path.Combine(tempDir, "ROMs");
            Directory.CreateDirectory(romsSubdir);

            byte[] fakePromBytes = new byte[64];
            for (int i = 0; i < fakePromBytes.Length; i++) fakePromBytes[i] = (byte)(0xA0 + i);
            // Use the first PROM filename SS5 looks for.
            string promFile = Path.Combine(romsSubdir, "ss5.bin");
            File.WriteAllBytes(promFile, fakePromBytes);

            try
            {
                Sun4mMachine machine = Sun4mMachine.FromRomDirectory("ss5", tempDir, out string loadedPath);

                Assert.That(loadedPath, Is.EqualTo(promFile),
                    "FromRomDirectory must return the resolved path");
                Assert.That(machine.Bus.ReadMemory(0xFFD0_0000u), Is.EqualTo((byte)0xA0),
                    "First byte of the loaded PROM must land at 0xFFD00000");
                Assert.That(machine.Bus.ReadMemory(0xFFD0_003Fu), Is.EqualTo((byte)(0xA0 + 63)),
                    "Last byte of the loaded PROM must land at offset 0x3F");
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
