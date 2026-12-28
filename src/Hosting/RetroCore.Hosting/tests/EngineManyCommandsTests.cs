//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using System.Threading;

using NUnit.Framework;

using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// The machine goes on running while other threads give command after command: the run loop lets
    /// those that wait go first, but not everybody who comes after them. The commands that control the
    /// machine work in the middle of it.
    /// </summary>
    /// <remarks>
    /// The Desktop test MachineLoad_OfTapes_WhileTheSpectrumRuns_DoesNotStopIt found the fault: once,
    /// the Spectrum ran no instruction during 3000 loads in 356 ms.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class EngineManyCommandsTests
    {
        private const int CommandsOfEachThread = 500;

        // Commands in a row without a turn for the machine that are allowed. Two wait at a time; the rest is
        // for a busy computer that wakes the machine's thread late.
        private const int MostInARow = 100;

        // Longest wait for something that must happen. Only a failing test waits this long.
        private const int LimitMs = 10_000;

        /// <summary>
        /// Two threads give commands without a pause, so that one of them is always waiting. The machine
        /// must get its turns in between.
        /// </summary>
        /// <param name="commandsBefore">Where the engine's count of finished commands starts; the last
        /// value makes it turn over during the test.</param>
        [TestCase(0)]
        [TestCase(int.MaxValue - 100)]
        [TestCase(-100)]
        public void TheMachineRuns_WhileCommandsComeWithoutAPause(int commandsBefore)
        {
            using EmulationEngine engine = new EmulationEngine();
            FieldInfo done = typeof(EmulationEngine).GetField("_controlDone", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.That(done, Is.Not.Null, "the engine counts the finished commands");
            done.SetValue(engine, commandsBefore);
            CountingMachine machine = StartMachine(engine);

            // Written by the commands only, which run one at a time.
            int seen = -1;
            int inARow = 0;
            int most = 0;
            ThreadStart giveCommands = () =>
            {
                for (int i = 0; i < CommandsOfEachThread; i++)
                {
                    engine.Invoke(() =>
                    {
                        int slices = machine.Slices;
                        inARow = slices == seen ? inARow + 1 : 1;
                        seen = slices;
                        most = Math.Max(most, inARow);
                        Thread.Sleep(1);
                    });
                }
            };
            Thread other = new Thread(giveCommands) { IsBackground = true };
            other.Start();
            giveCommands();
            other.Join();

            TestContext.Out.WriteLine("most commands in a row without a turn for the machine: " + most);
            Assert.That(most, Is.LessThanOrEqualTo(MostInARow));
        }

        /// <summary>
        /// A command that throws, and one that gives up because the lock is taken, are both done: none
        /// is left in the count of those that wait, and each is in the count of those that are done.
        /// Otherwise the machine would wait for it before every frame.
        /// </summary>
        [Test]
        public void ACommandThatThrowsOrGivesUp_IsDone()
        {
            using EmulationEngine engine = new EmulationEngine();
            Assert.Throws<InvalidOperationException>(() => engine.Invoke(() => throw new InvalidOperationException()));
            Assert.Throws<InvalidOperationException>(() => engine.TryInvoke(() => throw new InvalidOperationException(), 1000));
            AssertCounts(engine, waiting: 0, done: 2);

            using ManualResetEventSlim holding = new ManualResetEventSlim();
            using ManualResetEventSlim release = new ManualResetEventSlim();
            Thread holder = new Thread(() => engine.Invoke(() =>
            {
                holding.Set();
                release.Wait(LimitMs);
            }))
            { IsBackground = true };
            holder.Start();
            Assert.That(holding.Wait(LimitMs), Is.True);
            Assert.That(engine.TryInvoke(() => { }, 1), Is.False);
            AssertCounts(engine, waiting: 1, done: 3);
            release.Set();
            holder.Join();
            AssertCounts(engine, waiting: 0, done: 4);
        }

        /// <summary>
        /// Pause parks the machine at once, a step then runs it exactly once, and run lets it go on.
        /// </summary>
        [Test]
        public void PauseAndStep_WhileCommandsComeWithoutAPause()
        {
            using EmulationEngine engine = new EmulationEngine();
            CountingMachine machine = StartMachine(engine);
            using (new Commands(engine))
            {
                engine.SetAutoRun(false);
                int paused = 0;
                engine.Invoke(() => paused = machine.Slices);
                AfterMoreCommands(engine);
                Assert.That(machine.Slices, Is.EqualTo(paused), "the machine ran after the pause");

                // The debugger steps like this: under the lock, on its own thread.
                engine.Invoke(() => machine.Run(1));
                AfterMoreCommands(engine);
                Assert.That(machine.Slices, Is.EqualTo(paused + 1), "one step runs the machine once");

                engine.SetAutoRun(true);
                Assert.That(SpinWait.SpinUntil(() => machine.Slices > paused + 1, LimitMs), Is.True, "run lets it go on");
            }
        }

        /// <summary>
        /// A reset is done when the call comes back, and the machine runs after it.
        /// </summary>
        [Test]
        public void Reset_WhileCommandsComeWithoutAPause()
        {
            using EmulationEngine engine = new EmulationEngine();
            CountingMachine machine = StartMachine(engine);
            using (new Commands(engine))
            {
                int resets = machine.Resets;
                engine.Invoke(machine.Reset);
                Assert.That(machine.Resets, Is.EqualTo(resets + 1));
                int slices = machine.Slices;
                Assert.That(SpinWait.SpinUntil(() => machine.Slices > slices, LimitMs), Is.True, "the machine runs after the reset");
            }
        }

        /// <summary>
        /// The engine stops, and nothing runs the machine afterwards.
        /// </summary>
        [Test]
        public void Stop_WhileCommandsComeWithoutAPause()
        {
            using EmulationEngine engine = new EmulationEngine();
            CountingMachine machine = StartMachine(engine);
            FieldInfo threadField = typeof(EmulationEngine).GetField("_thread", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Thread thread = (Thread)threadField.GetValue(engine)!;
            using (new Commands(engine))
            {
                engine.Stop();
                Assert.That(thread.IsAlive, Is.False, "the machine's thread has ended when Stop comes back");
                int slices = machine.Slices;
                AfterMoreCommands(engine);
                Assert.That(machine.Slices, Is.EqualTo(slices));
            }
        }

        private static CountingMachine StartMachine(EmulationEngine engine)
        {
            CountingMachine machine = new CountingMachine();
            engine.AttachMachine(machine);
            engine.FullSpeed = true;    // no waiting between frames
            engine.Start();
            Assert.That(SpinWait.SpinUntil(() => machine.Slices > 0, LimitMs), Is.True, "the machine never started");
            return machine;
        }

        // Gives the machine as many chances to run as commands: enough for it to show if it still does.
        private static void AfterMoreCommands(EmulationEngine engine)
        {
            for (int i = 0; i < 50; i++) engine.Invoke(() => Thread.Sleep(1));
        }

        private static void AssertCounts(EmulationEngine engine, int waiting, int done)
        {
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            Assert.That(typeof(EmulationEngine).GetField("_controlWaiters", Private)!.GetValue(engine), Is.EqualTo(waiting), "waiting");
            Assert.That(typeof(EmulationEngine).GetField("_controlDone", Private)!.GetValue(engine), Is.EqualTo(done), "done");
        }

        // Two threads that give commands without a pause until this is disposed.
        private sealed class Commands : IDisposable
        {
            private readonly EmulationEngine _engine;
            private readonly Thread[] _threads = new Thread[2];
            private volatile bool _end;

            public Commands(EmulationEngine engine)
            {
                _engine = engine;
                for (int i = 0; i < _threads.Length; i++)
                {
                    _threads[i] = new Thread(Give) { IsBackground = true };
                    _threads[i].Start();
                }
            }

            public void Dispose()
            {
                _end = true;
                for (int i = 0; i < _threads.Length; i++) _threads[i].Join();
            }

            private void Give()
            {
                while (!_end) _engine.Invoke(() => Thread.Sleep(1));
            }
        }

        // Counts how often the engine runs and resets it.
        private sealed class CountingMachine : MachineBase
        {
            private int _slices;
            private int _resets;

            public CountingMachine() : base(new NullBus(), new StubCpu(new NullBus()))
            {
            }

            public int Slices => Volatile.Read(ref _slices);

            public int Resets => Volatile.Read(ref _resets);

            public override void Reset()
            {
                Interlocked.Increment(ref _resets);
            }

            public override long Run(int maxInstructions)
            {
                Interlocked.Increment(ref _slices);
                return maxInstructions;
            }
        }
    }
}
