//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Dragon.Cassette;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Tests for <see cref="DragonCassette"/> — tape-image load, motor
    /// on/off, bit-stream generation, and the Dragon 32 <c>tape</c> storage
    /// slot round-trip.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Cassette")]
    public class Dragon32CassetteTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }

        [Test]
        public void LoadFromBytes_MarksMounted_AndKeepsData()
        {
            DragonCassette tape = new DragonCassette();
            byte[] data = { 0x55, 0x3C, 0x00, 0x01, 0x02, 0x55 }; // leader + sync + nameblock header
            tape.LoadFromBytes(data);

            Assert.That(tape.IsMounted, Is.True);
            Assert.That(tape.Length, Is.EqualTo(data.Length));
            Assert.That(tape.DataOffset, Is.EqualTo(0));
        }

        [Test]
        public void Motor_StartStop_TogglesMotorFlag()
        {
            DragonCassette tape = new DragonCassette();
            tape.LoadFromBytes(new byte[] { 0x55 });

            Assert.That(tape.MotorRunning, Is.False);
            tape.StartCasetteMotor();
            Assert.That(tape.MotorRunning, Is.True);
            tape.StopCasetteMotor();
            Assert.That(tape.MotorRunning, Is.False);
        }

        [Test]
        public void ReadBitFromTape_WithoutMount_ReturnsFalse()
        {
            DragonCassette tape = new DragonCassette();
            Assert.That(tape.ReadBitFromTape(), Is.False);
        }

        [Test]
        public void ReadBitFromTape_WithMountedData_AdvancesThroughStream()
        {
            // The DragonCassette re-synthesises a bit stream with timing — we
            // don't assert specific bit values (that's hardware-level detail),
            // but we DO assert that consecutive reads eventually advance the
            // byte offset.
            DragonCassette tape = new DragonCassette();
            tape.LoadFromBytes(new byte[] { 0x55, 0xAA, 0x00, 0xFF });
            tape.StartCasetteMotor();

            for (int i = 0; i < 1000; i++) tape.ReadBitFromTape();

            Assert.That(tape.DataOffset, Is.GreaterThan(0),
                "After 1000 reads, the cassette's byte offset must have advanced past the first byte.");
        }

        [Test]
        public void Rewind_ResetsOffset()
        {
            DragonCassette tape = new DragonCassette();
            tape.LoadFromBytes(new byte[] { 0x55, 0xAA, 0x00, 0xFF });
            tape.StartCasetteMotor();
            for (int i = 0; i < 500; i++) tape.ReadBitFromTape();
            Assert.That(tape.DataOffset, Is.GreaterThan(0));

            Assert.That(tape.RewindCasette(), Is.True);
            Assert.That(tape.DataOffset, Is.EqualTo(0));
        }

        [Test]
        public void Unload_ClearsTape()
        {
            DragonCassette tape = new DragonCassette();
            tape.LoadFromBytes(new byte[] { 0x55 });
            Assert.That(tape.IsMounted, Is.True);

            tape.UnloadCasette();

            Assert.That(tape.IsMounted, Is.False);
            Assert.That(tape.ReadBitFromTape(), Is.False);
        }

        [Test]
        public void Reset_StopsMotorAndEjectsTape()
        {
            DragonCassette tape = new DragonCassette();
            tape.LoadFromBytes(new byte[] { 0x55 });
            tape.StartCasetteMotor();

            tape.Reset();

            Assert.That(tape.MotorRunning, Is.False);
            Assert.That(tape.IsMounted, Is.False);
        }

        [Test]
        public void MachineTapeSlot_MountsBytes_MachineCassetteReflectsIt()
        {
            Dragon32Machine machine = new Dragon32Machine();
            byte[] casBytes = { 0x55, 0x3C, 0x00, 0x09, 0x54, 0x45, 0x53, 0x54, 0x20, 0x20, 0x20, 0x20, 0x00 };
            MemoryStream ms = new MemoryStream(casBytes);

            bool mounted = machine.Storage.Mount("tape", unit: 0, image: ms, name: "Test.cas", readOnly: true);

            Assert.That(mounted, Is.True);
            Assert.That(machine.Cassette.IsMounted, Is.True);
            Assert.That(machine.Cassette.Length, Is.EqualTo(casBytes.Length));
            Assert.That(machine.Storage.IsMounted("tape", 0), Is.True);
        }

        [Test]
        public void MachineTapeSlot_Unmount_EjectsTape()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Storage.Mount("tape", 0, new MemoryStream(new byte[] { 0x55, 0xAA }), "T.cas", true);
            Assert.That(machine.Cassette.IsMounted, Is.True);

            bool unmounted = machine.Storage.Unmount("tape", 0);

            Assert.That(unmounted, Is.True);
            Assert.That(machine.Cassette.IsMounted, Is.False);
        }

        [Test]
        public void MachineReset_ClearsMountedTape()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Storage.Mount("tape", 0, new MemoryStream(new byte[] { 0x55, 0xAA }), "T.cas", true);
            Assert.That(machine.Cassette.IsMounted, Is.True);

            machine.Reset();

            Assert.That(machine.Cassette.IsMounted, Is.False,
                "Soft-reset must eject the tape — mirrors legacy behaviour so the next tape operation starts clean.");
        }
    }
}
