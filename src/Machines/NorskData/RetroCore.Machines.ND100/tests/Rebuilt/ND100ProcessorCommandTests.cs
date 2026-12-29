//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.Microcode.ND500UC;
using RetroCore.CPU.ND500;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>The ND-500 and ND-5000 processors, put in with their card from a set-up file.</summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100ProcessorCommandTests
    {
        private ND100Machine _machine = null!;
        private SetUpScriptRunner _script = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _script = new SetUpScriptRunner(_machine);
        }

        [TearDown]
        public void TearDown()
        {
            _machine.ReleaseHostResources();
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        public void Nd5000Card_GetsTheAskedNumberOfProcessors_AtStationsFrom70Octal(int count)
        {
            _script.RunText("device.add ND5000 0 --cpus=" + count);

            Assert.That(_script.Errors, Is.Empty);
            Assert.That(_machine.FindOctobusCard(), Is.Not.Null);
            Assert.That(_machine.Nd5000Cpus.Count, Is.EqualTo(count));
            for (int i = 1; i <= count; i++)
            {
                // SINTRAN's convention: the first processor is station 70 octal.
                Assert.That(_machine.Nd5000Cpus[i].StationNumber, Is.EqualTo(56 + i - 1));
            }
        }

        // The nd500.* commands work on the processors behind the ND-100.
        [Test]
        public void ProcessorCommands_ReachTheProcessorThatIsNamed()
        {
            _script.RunText("device.add ND5000 0 --cpus=2\nnd500.mmu.show --cpu 2");
            Assert.That(_script.Errors, Is.Empty);

            _script.RunText("nd500.mmu.show --cpu 3");
            Assert.That(_script.Errors, Is.Not.Empty, "there are two processors");
        }

        // SINTRAN decides what runs on them, so a command that loads a program is refused.
        [Test]
        public void ProcessorCommands_ThatLoad_AreRefusedBehindAnNd100()
        {
            _script.RunText("device.add ND5000 0 --cpus=1");
            Assert.That(_script.Errors, Is.Empty);

            _script.RunText("nd500.domain.unload 1");
            Assert.That(_script.Errors, Is.Not.Empty);
        }

        [Test]
        public void Nd5000Card_WithoutTheChoice_IsTheCardAlone()
        {
            _script.RunText("device.add ND5000 0");

            Assert.That(_script.Errors, Is.Empty);
            Assert.That(_machine.FindOctobusCard(), Is.Not.Null);
            Assert.That(_machine.Nd5000Cpus.Count, Is.Zero);
        }

        [Test]
        public void EachNd5000_HasMemoryOfItsOwn_AndSharesTheCardsMemory()
        {
            _script.RunText("device.add ND5000 0 --cpus=2");
            CpuND500 first = _machine.Nd5000Cpus[1].Cpu;
            CpuND500 second = _machine.Nd5000Cpus[2].Cpu;

            Assert.That(first.Bus, Is.Not.SameAs(second.Bus));
            first.Bus.WriteMemory(15 * 1024 * 1024, 0x5A);
            Assert.That(first.Bus.ReadMemory(15 * 1024 * 1024), Is.EqualTo(0x5A));
            Assert.That(second.Bus.ReadMemory(15 * 1024 * 1024), Is.Zero);
            Assert.That(_machine.Nd5000Cpus[1].Station, Is.Not.SameAs(_machine.Nd5000Cpus[2].Station));
        }

        [Test]
        public void Nd500Card_GetsItsProcessor()
        {
            _script.RunText("device.add ND500 0 --cpus=1");

            Assert.That(_script.Errors, Is.Empty);
            Assert.That(_machine.Nd500Cpu, Is.Not.Null);
        }

        [TestCase("device.add ND5000 0 --cpus=5", "0 to 4")]
        [TestCase("device.add ND500 0 --cpus=2", "one processor")]
        [TestCase("device.add ND500 0 --cpus=1 --accp", "ND5000")]
        [TestCase("device.add ND5000 0 --cpus=1 --accp", "--microcode")]
        [TestCase("device.add TERM 5 --cpus=1", "ND5000 and ND500")]
        [TestCase("device.add ND5000 0 --cpus=1 --microcode=not-there.data", "not found")]
        public void AWrongChoice_IsRefused_AndNoCardIsPutIn(string line, string reason)
        {
            int cards = _machine.GetHardwareDevices().Length;

            _script.RunText(line);

            Assert.That(_script.Errors, Has.Count.EqualTo(1));
            Assert.That(_script.Errors[0], Does.Contain(reason));
            Assert.That(_machine.GetHardwareDevices(), Has.Length.EqualTo(cards));
        }

        [Test]
        public void AMicrocodeFileOfTheWrongSize_IsRefused_AndNoCardIsPutIn()
        {
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "short-microcode.data");
            File.WriteAllBytes(file, new byte[100]);
            try
            {
                _script.RunText("device.add ND5000 0 --cpus=1 --microcode=" + file);
                Assert.That(_script.Errors[0], Does.Contain("262144"));
                Assert.That(_machine.FindOctobusCard(), Is.Null);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Test]
        public void ThePutAwayMachine_EndsTheProcessorsThreads()
        {
            _script.RunText("device.add ND5000 0 --cpus=4");
            CpuND500 last = _machine.Nd5000Cpus[4].Cpu;
            Assert.That(last.RunThreadActive, Is.True);

            _machine.ReleaseHostResources();

            Assert.That(last.RunThreadActive, Is.False);
            Assert.That(_machine.Nd5000Cpus.Count, Is.Zero);
        }

        [Test]
        public void Status_NamesEachProcessor_OrTellsHowToPutOneIn()
        {
            _script.RunText("nd100.nd500.status");
            Assert.That(_script.Errors[0], Does.Contain("device.add ND5000 0 --cpus=1"));
            _script.Errors.Clear();

            _script.RunText("device.add ND5000 0 --cpus=2\nnd100.nd500.status");

            Assert.That(_script.Errors, Is.Empty);
            Assert.That(_script.Lines, Has.Some.StartsWith("ND-5000 processor 1 (station 70B): not moving"));
            Assert.That(_script.Lines, Has.Some.StartsWith("ND-5000 processor 2 (station 71B): not moving"));
        }

        [Test]
        public void Status_AlsoNamesTheMicrocodeProcessor_InTheNd500Card()
        {
            _script.RunText("device.add ND500 0");
            _machine.FindNd500IfCard().AttachMicrowordCpu(new CpuND500UC(new ControlStore()));

            _script.RunText("nd100.nd500.status");

            Assert.That(_script.Errors, Is.Empty);
            Assert.That(_script.Lines, Has.Some.StartsWith("ND-500 processor, running its microcode: no microcode in it"));
        }
    }
}
