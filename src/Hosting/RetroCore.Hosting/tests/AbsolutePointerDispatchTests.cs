//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A pointer position that was placed absolutely must not ALSO be moved relatively.
    /// </summary>
    /// <remarks>
    /// <para><b>The fault this pins</b></para>
    /// The absolute event carries the relative delta as well, so the dispatcher can fall back when
    /// a machine cannot place its pointer yet — a Macintosh refuses for most of a boot. The
    /// fallback must fire ONLY on a refusal.
    ///
    /// <para>Reported 2026-09-09 as a pointer that jumped, drifted, and ended up somewhere other
    /// than the real host pointer, worse the larger the window. The machine was answering "the
    /// pointer is already on that pixel" with the same false it uses for "I cannot place it", so
    /// the dispatcher moved it AGAIN by the relative delta. At a render scale of 3 most host
    /// movements land on the same guest pixel, so most events took that path.</para>
    ///
    /// <para>These tests are on the dispatcher because that is where the two motions compounded.
    /// The machine-side half is pinned separately by
    /// <c>MacCompactAbsolutePointerTests.RepeatingTheSamePosition_IsStillAccepted</c>.</para>
    /// </remarks>
    [TestFixture]
    public sealed class AbsolutePointerDispatchTests
    {
        /// <summary>
        /// When the machine accepts the position, no relative motion is applied.
        /// </summary>
        [Test]
        public void WhenTheMachineAcceptsThePosition_NoRelativeMotionIsApplied()
        {
            AbsoluteMachine machine = new AbsoluteMachine { Enabled = true, Accept = true };

            HostInputDispatch.Apply(
                HostInputEvent.PointerAbsolute(x: 200, y: 100, deltaX: 5, deltaY: -3, button1: false, button2: false),
                machine, null, machine);

            Assert.That(machine.Placements, Has.Count.EqualTo(1), "the position should have been placed once.");
            Assert.That(machine.Placements[0], Is.EqualTo((200, 100)));
            Assert.That(machine.RelativeMoves, Is.Empty,
                "the pointer was placed at an exact pixel and then ALSO nudged by the relative "
                + "delta. That double motion is what made the cursor drift away from the real "
                + "host pointer and snap back.");
        }

        /// <summary>
        /// Repeating the same position must still count as accepted.
        /// </summary>
        /// <remarks>
        /// This is the common case, not an edge case: at a render scale of 3, two host pixels out
        /// of every three map to a guest pixel the pointer is already on.
        /// </remarks>
        [Test]
        public void RepeatingAPosition_StillCountsAsAccepted()
        {
            AbsoluteMachine machine = new AbsoluteMachine { Enabled = true, Accept = true };

            for (int i = 0; i < 4; i++)
            {
                HostInputDispatch.Apply(
                    HostInputEvent.PointerAbsolute(x: 200, y: 100, deltaX: 1, deltaY: 0, button1: false, button2: false),
                    machine, null, machine);
            }

            Assert.That(machine.RelativeMoves, Is.Empty,
                "a position the pointer already holds must not fall back to relative motion.");
        }

        /// <summary>
        /// When the machine cannot place the pointer, the relative delta is used instead.
        /// </summary>
        /// <remarks>
        /// This is the whole reason the delta travels with the event. A Macintosh refuses until
        /// its System owns the cursor globals, which is most of a boot; without the fallback the
        /// pointer would appear dead for those seconds and then spring to life.
        /// </remarks>
        [Test]
        public void WhenTheMachineRefuses_TheRelativeDeltaIsUsed()
        {
            AbsoluteMachine machine = new AbsoluteMachine { Enabled = true, Accept = false };

            HostInputDispatch.Apply(
                HostInputEvent.PointerAbsolute(x: 200, y: 100, deltaX: 5, deltaY: -3, button1: true, button2: false),
                machine, null, machine);

            Assert.That(machine.RelativeMoves, Has.Count.EqualTo(1),
                "a refusal must fall back to relative motion, or the pointer is dead while the "
                + "guest boots.");
            Assert.That(machine.RelativeMoves[0], Is.EqualTo((5, -3, true)));
        }

        /// <summary>
        /// With the mode switched off, the position is not offered at all.
        /// </summary>
        [Test]
        public void WithAbsoluteModeOff_OnlyRelativeMotionIsApplied()
        {
            AbsoluteMachine machine = new AbsoluteMachine { Enabled = false, Accept = true };

            HostInputDispatch.Apply(
                HostInputEvent.PointerAbsolute(x: 200, y: 100, deltaX: 5, deltaY: -3, button1: false, button2: false),
                machine, null, machine);

            Assert.That(machine.Placements, Is.Empty,
                "a machine with the mode off must not be asked to place its pointer.");
            Assert.That(machine.RelativeMoves, Has.Count.EqualTo(1),
                "it must still get the movement, just relatively.");
        }

        /// <summary>
        /// A machine with no absolute path at all still receives the motion.
        /// </summary>
        /// <remarks>
        /// Most machines in the catalogue are this. An absolute event reaching one of them must
        /// not be silently dropped.
        /// </remarks>
        [Test]
        public void AMachineWithoutAnAbsolutePath_StillGetsTheMotion()
        {
            RelativeOnlyMachine machine = new RelativeOnlyMachine();

            HostInputDispatch.Apply(
                HostInputEvent.PointerAbsolute(x: 200, y: 100, deltaX: 5, deltaY: -3, button1: false, button2: false),
                machine, null, machine);

            Assert.That(machine.RelativeMoves, Has.Count.EqualTo(1),
                "a machine that cannot place its pointer must still be moved.");
        }

        /// <summary>A machine that records what it was asked to do.</summary>
        private sealed class AbsoluteMachine : IPointerInputMachine, IAbsolutePointerMachine
        {
            /// <summary>Absolute positions the machine was given.</summary>
            public readonly List<(int X, int Y)> Placements = new List<(int, int)>();

            /// <summary>Relative motions the machine was given.</summary>
            public readonly List<(int Dx, int Dy, bool Button1)> RelativeMoves = new List<(int, int, bool)>();

            /// <summary>Whether the mode is on.</summary>
            public bool Enabled { get; set; }

            /// <summary>Whether a placement is accepted.</summary>
            public bool Accept { get; set; }

            /// <inheritdoc/>
            public bool AbsolutePointerSupported => true;

            /// <inheritdoc/>
            public bool AbsolutePointerEnabled
            {
                get { return Enabled; }
                set { Enabled = value; }
            }

            /// <inheritdoc/>
            public bool ShowHostCursor => false;

            /// <inheritdoc/>
            public int PointerScreenWidth => 640;

            /// <inheritdoc/>
            public int PointerScreenHeight => 480;

            /// <inheritdoc/>
            public bool MovePointerAbsolute(int x, int y, bool button1, bool button2)
            {
                if (!Accept) return false;
                Placements.Add((x, y));
                return true;
            }

            /// <inheritdoc/>
            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
            {
                RelativeMoves.Add((deltaX, deltaY, button1));
            }
        }

        /// <summary>A machine with only the relative path, like most of the catalogue.</summary>
        private sealed class RelativeOnlyMachine : IPointerInputMachine
        {
            /// <summary>Relative motions the machine was given.</summary>
            public readonly List<(int Dx, int Dy)> RelativeMoves = new List<(int, int)>();

            /// <inheritdoc/>
            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
            {
                RelativeMoves.Add((deltaX, deltaY));
            }
        }
    }
}
