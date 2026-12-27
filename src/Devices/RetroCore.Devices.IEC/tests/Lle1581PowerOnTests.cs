//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The real-ROM 1581 board by itself: power-on, the device number jumpers, the motor
    /// and its spin-up, the disk change line, with the ROM 318045-02 running.
    /// </summary>
    [TestFixture]
    [Category(Lle1581TestHost.SlowCategory)]
    public class Lle1581PowerOnTests
    {
        [Test]
        public void PowerOn_NoDisk_StatusChannelGivesThePowerOnMessage()
        {
            Lle1581TestHost host = new Lle1581TestHost();
            host.WaitForIdle();

            Assert.That(host.Drive.IsHalted, Is.False, "the drive CPU must still run");
            Assert.That(host.ReadStatus(), Is.EqualTo("73,COPYRIGHT CBM DOS V10 1581,00,00"));
            // Reading the status clears it.
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));
        }

        [TestCase(8)]
        [TestCase(9)]
        [TestCase(10)]
        [TestCase(11)]
        public void DeviceNumber_IsTheOneOfTheJumpers_AndNoOther(int device)
        {
            Lle1581TestHost host = new Lle1581TestHost(device);
            host.WaitForIdle();

            // The other three numbers: device not present.
            for (int other = 8; other <= 11; other++)
            {
                if (other != device)
                {
                    Assert.That(host.AnswersTalk(other, 15), Is.False, "called as device " + other);
                }
            }
            Assert.That(host.AnswersTalk(device, 15), Is.True, "called as device " + device);
            // That read the power-on message away; the next read gives the plain answer.
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));
        }

        [Test]
        public void Motor_ReadyComesSpinUpTimeAfterMotorOn_AndTheRomTurnsTheMotorOffLater()
        {
            Lle1581TestHost host = new Lle1581TestHost();
            host.Drive.MountBytes(SyntheticD81.BuildEmpty("MOTOR", "MO"));
            Assert.That(host.Drive.MotorOn, Is.False, "motor off at reset");

            long motorOnAt = -1;
            long readyAt = -1;
            for (int i = 0; i < 6_000_000 && readyAt < 0; i += 100)
            {
                host.Run(100);
                if (motorOnAt < 0 && host.Drive.MotorOn)
                {
                    motorOnAt = host.Microseconds;
                    Assert.That(host.Drive.DriveReady, Is.False, "not ready the moment the motor starts");
                }
                if (motorOnAt >= 0 && host.Drive.DriveReady)
                {
                    readyAt = host.Microseconds;
                }
            }

            Assert.That(motorOnAt, Is.GreaterThan(0), "the ROM turned the motor on");
            // Looked at every 100 microseconds, so the reading is at most 100 late.
            Assert.That(readyAt - motorOnAt, Is.InRange(Lle1581Drive.SpinUpMilliseconds * 1000L, Lle1581Drive.SpinUpMilliseconds * 1000L + 200));

            // The ROM turns the motor off about 10 s after its last job (msub.src: 1023
            // interrupts of 10 ms); not ready then.
            host.RunUntilMotorOff();
            Assert.That(host.Drive.DriveReady, Is.False);
            Assert.That(host.Microseconds, Is.GreaterThan(10_000_000));
        }

        [Test]
        public void DiskChange_MountSwapAndEject_AreSeenByTheRom()
        {
            Lle1581TestHost host = new Lle1581TestHost();
            host.WaitForIdle();
            host.ReadStatus();

            // No disk: the line says "changed", the ROM says not ready.
            Assert.That(host.Drive.DiskChangeLine, Is.True);
            Assert.That(host.Load("$").Length, Is.EqualTo(0));
            Assert.That(host.ReadStatus(), Is.EqualTo("74,DRIVE NOT READY,00,00"));

            // A disk goes in: the line stays low until the ROM steps the head.
            host.Drive.MountBytes(SyntheticD81.BuildEmpty("FIRST DISK", "D1"));
            Assert.That(host.Drive.DiskChangeLine, Is.True);
            Assert.That(Lle1581DiskTests.DirectoryText(host.Load("$")), Does.Contain("\"FIRST DISK      \" D1"));
            Assert.That(host.Drive.DiskChangeLine, Is.False, "the ROM stepped the head and so cleared the line");

            // Another disk goes in: the ROM must not answer from what it remembers.
            host.Drive.MountBytes(SyntheticD81.BuildEmpty("SECOND DISK", "D2"));
            Assert.That(host.Drive.DiskChangeLine, Is.True);
            Assert.That(Lle1581DiskTests.DirectoryText(host.Load("$")), Does.Contain("\"SECOND DISK     \" D2"));

            // The disk comes out.
            host.Drive.Eject();
            Assert.That(host.Drive.DiskChangeLine, Is.True);
            Assert.That(host.Load("$").Length, Is.EqualTo(0));
            Assert.That(host.ReadStatus(), Is.EqualTo("74,DRIVE NOT READY,00,00"));
        }
    }
}
