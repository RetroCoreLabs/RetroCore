//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// <c>device.boot</c>: which drives it takes, when it refuses, and that the machine then
    /// starts the program of the chosen drive.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100BootCommandTests
    {
        private const ushort JumpToSelf = 0xA800;   // 124000 octal: JMP * + 0
        private const int SmdImageBytes = 78643200;
        private const uint MarkWord = 5;            // a word of the boot block that names its disk

        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
        }

        [TestCase("SMD 0", "BD0", 0x1111)]
        [TestCase("SMD 0", "SMD0", 0x2222)]
        [TestCase("HD 0", "HD0", 0x3333)]
        public void Boot_StartsTheProgramOfTheDrive(string card, string drive, int mark)
        {
            Assert.That(_run.RunText("device.add " + card), Is.True);
            Attach(drive, (ushort)mark);

            _run.RunText("device.boot " + drive);

            Assert.That(_run.Errors, Is.Empty);
            RunUntilStarted();
            Assert.That(_machine.mem.ReadMemoryW(MarkWord << 1), Is.EqualTo((ushort)mark));
        }

        [Test]
        public void Boot_WithSeveralDrives_StartsDrive0()
        {
            _run.RunText("device.add SMD 0");
            for (int i = 0; i < 3; i++) Attach("BD" + i, (ushort)(0x1000 + i));

            _run.RunText("device.boot BD0");

            Assert.That(_run.Errors, Is.Empty);
            RunUntilStarted();
            Assert.That(_machine.mem.ReadMemoryW(MarkWord << 1), Is.EqualTo((ushort)0x1000));
        }

        // The ND-100 always starts from drive 0 of a card.
        [TestCase("BD1")]
        [TestCase("BD2")]
        public void Boot_OfAnotherDriveThan0_IsRefused(string drive)
        {
            _run.RunText("device.add SMD 0");
            Attach("BD0", 0x1000);
            Attach(drive, 0x1001);
            Registers.STATE before = _machine.Dbg_Cpu.regs.runState;

            _run.RunText("device.boot " + drive);

            Assert.That(_run.Errors, Has.Some.Contains("always starts from drive 0"));
            Assert.That(_run.HostToldToRun, Is.False);
            Assert.That(_machine.Dbg_Cpu.regs.runState, Is.EqualTo(before));
        }

        [Test]
        public void Boot_WithoutTheCard_SaysSo_AndDoesNotStart()
        {
            Registers.STATE before = _machine.Dbg_Cpu.regs.runState;

            _run.RunText("device.boot BD0");

            Assert.That(_run.Errors, Has.Some.Contains("no card in the machine has a drive 'BD0'"));
            Assert.That(_run.HostToldToRun, Is.False);
            Assert.That(_machine.Dbg_Cpu.regs.runState, Is.EqualTo(before));
        }

        [Test]
        public void Boot_WithoutAFile_SaysSo_AndDoesNotStart()
        {
            _run.RunText("device.add SMD 0");
            _run.Clear();
            Registers.STATE before = _machine.Dbg_Cpu.regs.runState;

            _run.RunText("device.boot BD0");

            Assert.That(_run.Errors, Has.Some.Contains("no file is attached to 'BD0'"));
            Assert.That(_run.HostToldToRun, Is.False);
            Assert.That(_machine.Dbg_Cpu.regs.runState, Is.EqualTo(before));
        }

        [Test]
        public void Boot_OfAStartedMachine_IsRefused_AndTheProgramGoesOn()
        {
            _run.RunText("device.add SMD 0");
            Attach("BD0", 0x1000);
            Attach("BD1", 0x1001);
            _run.RunText("device.boot BD0");
            RunUntilStarted();

            _run.RunText("device.boot BD1");

            Assert.That(_run.Errors, Has.Some.Contains("the ND-100 is already started"));
            Assert.That(_machine.Dbg_Cpu.regs.runState, Is.EqualTo(Registers.STATE.RUN));
            Assert.That(_machine.mem.ReadMemoryW(MarkWord << 1), Is.EqualTo((ushort)0x1000));
        }

        [Test]
        public void Boot_AfterAReset_IsPossibleAgain()
        {
            _run.RunText("device.add SMD 0");
            _run.RunText("device.add HD 0");
            Attach("BD0", 0x1000);
            Attach("HD0", 0x1001);
            _run.RunText("device.boot BD0");
            RunUntilStarted();

            _machine.Reset();
            _run.RunText("device.boot HD0");

            Assert.That(_run.Errors, Is.Empty);
            RunUntilStarted();
            Assert.That(_machine.mem.ReadMemoryW(MarkWord << 1), Is.EqualTo((ushort)0x1001));
        }

        // A boot that failed (an empty floppy) leaves the CPU halted, and a host leaves a halted
        // machine alone. After a boot that succeeds it must be runnable again.
        [Test]
        public void Boot_OfAHaltedMachine_MakesItRunnable()
        {
            _run.RunText("device.add SMD 0");
            Attach("BD0", 0x1000);
            _machine.Dbg_Cpu.StopCpu();
            _machine.Run(100);
            Assert.That(_machine.RunState, Is.EqualTo(MachineRunState.Halted));

            _run.RunText("device.boot BD0");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_machine.RunState, Is.EqualTo(MachineRunState.Stopped));
            Assert.That(_machine.cpu.StopMode, Is.EqualTo(StopMode.NONE));
            RunUntilStarted();
        }

        private void Attach(string drive, ushort mark)
        {
            byte[] image = new byte[SmdImageBytes];
            image[0] = JumpToSelf >> 8;
            image[1] = JumpToSelf & 0xFF;
            image[MarkWord * 2] = (byte)(mark >> 8);
            image[(MarkWord * 2) + 1] = (byte)mark;
            Assert.That(_machine.AttachDeviceFile(drive, drive + ".img", image, loadBootStrap: false), Is.True, _machine.LastAttachError);
        }

        private void RunUntilStarted()
        {
            Registers regs = _machine.Dbg_Cpu.regs;
            for (int i = 0; i < 200 && regs.runState != Registers.STATE.RUN; i++) _machine.Run(100_000);
            Assert.That(regs.runState, Is.EqualTo(Registers.STATE.RUN));
            _machine.Run(10);
            Assert.That(regs.PC, Is.EqualTo(0), "the boot block's jump to itself");
        }
    }
}
