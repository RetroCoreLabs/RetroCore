//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Persistence;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Tests for the shared guard that keeps test runs out of the user's battery files
    /// (<see cref="TestBatteryFilesAttribute"/>, one source file compiled into every test project
    /// that can run a machine).
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class TestBatteryFilesTests
    {
        private MachineBase.NvramDirectoryResolver? _oldResolver;

        /// <summary>Keeps the values the guard set for the run.</summary>
        [SetUp]
        public void SetUp()
        {
            _oldResolver = MachineBase.NvramDirectoryForProgram;
        }

        /// <summary>Puts the values of the run back.</summary>
        [TearDown]
        public void TearDown()
        {
            MachineBase.NoBatteryInThisProcess = true;
            MachineBase.NvramDirectoryForProgram = _oldResolver;
        }

        /// <summary>A machine of a test run saves nothing, also when it is told to.</summary>
        [Test]
        public void AMachineInATestRun_SavesNoBatteryFile()
        {
            Assert.That(MachineBase.NoBatteryInThisProcess, Is.True);
            Assert.That(new BatteryMachine().SaveNonVolatileMemory(force: true), Is.EqualTo(0));
        }

        /// <summary>With the battery put back, a machine with no folder of its own throws.</summary>
        [Test]
        public void WithTheBatteryPutBack_TheUsersFolderIsRefused()
        {
            BatteryMachine machine = new BatteryMachine();
            MachineBase.NoBatteryInThisProcess = false;

            InvalidOperationException? refused = Assert.Throws<InvalidOperationException>(() => machine.SaveNonVolatileMemory(force: true));
            Assert.That(refused!.Message, Does.Contain(nameof(BatteryMachine)).And.Contain("NvramDirectoryOverride"));
        }

        /// <summary>A test that leaves the way to the user's folder open is failed, and the way is closed.</summary>
        [Test]
        public void ATestThatLeavesTheWayOpen_IsFailed()
        {
            MachineBase.NoBatteryInThisProcess = false;
            MachineBase.NvramDirectoryForProgram = null;

            AssertionException? failed = Assert.Throws<AssertionException>(
                () => new TestBatteryFilesAttribute().AfterTest(NUnit.Framework.Internal.TestExecutionContext.CurrentContext.CurrentTest));

            Assert.That(failed!.Message, Does.Contain(nameof(ATestThatLeavesTheWayOpen_IsFailed)));
            Assert.That(MachineBase.NoBatteryInThisProcess, Is.True);
            Assert.That(MachineBase.NvramDirectoryForProgram, Is.Not.Null);
        }

        /// <summary>A machine with one battery-backed memory of four bytes.</summary>
        private sealed class BatteryMachine : MachineBaseTests.LoaderMarkerMachine
        {
            public BatteryMachine()
            {
                RegisterNonVolatileMemory(new FourBytes());
            }
        }

        /// <summary>The memory of <see cref="BatteryMachine"/>.</summary>
        private sealed class FourBytes : IBatteryBackedMemory
        {
            public string NvramId => "four";

            public int NvramSize => 4;

            public bool NvramDirty => true;

            public byte[] GetNvramSnapshot() => new byte[4];

            public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
            {
            }

            public void ClearNvramDirty()
            {
            }
        }
    }
}
