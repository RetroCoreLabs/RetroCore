//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// The engine tells the attached keyboard machine the front end's input mode before it
    /// delivers keys.
    /// </summary>
    /// <remarks>
    /// Found 2026-11-02: the desktop app never told the machine, so the PC/AT kept the physical
    /// Shift key in text mode. On a Norwegian keyboard Shift+0 reached it as the character = with
    /// Shift still held, and MINIX read +.
    /// </remarks>
    [TestFixture]
    public class TextInputModePushTests
    {
        private volatile bool _textMode = true;

        [Test]
        public void TheModeIsPushedBeforeTheFirstKey_AndAgainWhenItChanges()
        {
            EmulationEngine engine = new EmulationEngine();
            RecordingKeyboardMachine machine = new RecordingKeyboardMachine();
            engine.TextInputModeSource = QueryMode;
            engine.AttachMachine(machine);
            engine.Start();
            try
            {
                Assert.That(engine.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.Return)), Is.True);
                WaitFor(machine, "KeyDown Return");

                _textMode = false;
                Assert.That(engine.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.Escape)), Is.True);
                WaitFor(machine, "KeyDown Escape");

                string[] calls = machine.Snapshot();
                Assert.That(calls, Is.EqualTo(new[]
                {
                    "Mode True", "KeyDown Return", "Mode False", "KeyDown Escape",
                }));
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        [Test]
        public void WithNoModeSource_TheMachineIsNeverTold()
        {
            EmulationEngine engine = new EmulationEngine();
            RecordingKeyboardMachine machine = new RecordingKeyboardMachine();
            engine.AttachMachine(machine);
            engine.Start();
            try
            {
                Assert.That(engine.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.Return)), Is.True);
                WaitFor(machine, "KeyDown Return");

                Assert.That(machine.Snapshot(), Is.EqualTo(new[] { "KeyDown Return" }));
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        private bool QueryMode()
        {
            return _textMode;
        }

        // Poll with a deadline for the call to arrive on the emulation thread.
        private static void WaitFor(RecordingKeyboardMachine machine, string call)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 10000)
            {
                string[] calls = machine.Snapshot();
                for (int i = 0; i < calls.Length; i++)
                {
                    if (calls[i] == call) return;
                }
                Thread.Sleep(5);
            }
            Assert.Fail("the engine never delivered " + call);
        }

        /// <summary>
        /// A keyboard machine that records every keyboard call in order.
        /// </summary>
        private sealed class RecordingKeyboardMachine : MachineBase, IInputMachine
        {
            private readonly object _lock = new object();
            private readonly List<string> _calls = new List<string>();

            /// <summary>
            /// Creates the fake over the shared null bus and stub CPU.
            /// </summary>
            public RecordingKeyboardMachine() : base(new Fakes.NullBus(), new Fakes.StubCpu(new Fakes.NullBus()))
            {
            }

            /// <summary>
            /// The calls so far.
            /// </summary>
            /// <returns>
            /// A copy of the call list.
            /// </returns>
            public string[] Snapshot()
            {
                lock (_lock) return _calls.ToArray();
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions)
            {
                return 0;
            }

            /// <inheritdoc/>
            public override void Reset()
            {
            }

            /// <inheritdoc/>
            public void KeyDown(HostKey key)
            {
                lock (_lock) _calls.Add("KeyDown " + key);
            }

            /// <inheritdoc/>
            public void KeyUp(HostKey key)
            {
                lock (_lock) _calls.Add("KeyUp " + key);
            }

            /// <inheritdoc/>
            public void SetTextInputMode(bool textInputActive)
            {
                lock (_lock) _calls.Add("Mode " + textInputActive);
            }
        }
    }
}
