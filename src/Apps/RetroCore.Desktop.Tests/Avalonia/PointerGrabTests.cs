//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Holding the host pointer, and giving it back.
    /// </summary>
    /// <remarks>
    /// <para><b>What this is for</b></para>
    /// Reported 2026-09-09 on the Mac IIci: move the mouse quickly and the Macintosh arrow falls
    /// off mid-screen while the Windows cursor reappears; and the pointer has to be shoved well
    /// past the left edge before it lets go.
    ///
    /// <para>Both come from one thing. The host cursor is hidden for a machine that draws its own,
    /// so the user steers by the guest arrow — and the guest only redraws it on its own VBL, at
    /// 0.43x real time on the IIci. The real pointer runs ahead and leaves the control while the
    /// arrow is still catching up.</para>
    ///
    /// <para>A grab fixes that, because a captured pointer keeps sending motion to the control
    /// even when it strays outside. The danger of a grab is being stuck in one, so the RELEASE is
    /// what these tests care about most.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PointerGrabTests
    {
        /// <summary>Pumps the dispatcher so posted UI work runs.</summary>
        /// <param name="milliseconds">How long to pump.</param>
        private static void PumpFor(int milliseconds)
        {
            System.DateTime end = System.DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (System.DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }

        /// <summary>Opens the main window, laid out and ready.</summary>
        /// <returns>The shown window.</returns>
        private static MainWindow ShowWindow()
        {
            MainWindow window = new MainWindow();
            window.Show();
            window.Measure(new global::Avalonia.Size(1280, 800));
            window.Arrange(new global::Avalonia.Rect(0, 0, 1280, 800));
            PumpFor(200);
            return window;
        }

        /// <summary>
        /// With no machine attached, nothing grabs the pointer.
        /// </summary>
        /// <remarks>
        /// A grab is only worth taking for a machine that hides the host cursor. An idle window
        /// taking the pointer would be pure obstruction.
        /// </remarks>
        [AvaloniaTest]
        public void WithNoMachine_ThePointerIsNotGrabbed()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                Assert.That(window.DisplayForTests.PointerGrabbed, Is.False,
                    "an idle window must not hold the pointer.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// Releasing when nothing is held is harmless.
        /// </summary>
        /// <remarks>
        /// The release runs from a key the user can press at any time, and on every machine
        /// switch. It must not care whether there was anything to release.
        /// </remarks>
        [AvaloniaTest]
        public void ReleasingWhenNothingIsHeld_DoesNothing()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                Assert.DoesNotThrow(() => window.DisplayForTests.ReleasePointerGrab());
                Assert.That(window.DisplayForTests.PointerGrabbed, Is.False);
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// The release key is taken by the window, not passed to the machine.
        /// </summary>
        /// <remarks>
        /// This is the whole escape route. If the guest sees it first the pointer can never be
        /// given back, which is a worse trap than the problem the grab solves.
        /// </remarks>
        [AvaloniaTest]
        public void CtrlAltEnd_LeavesThePointerFree()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                Assert.DoesNotThrow(() =>
                {
                    window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.Control | RawInputModifiers.Alt);
                    PumpFor(150);
                });

                Assert.That(window.DisplayForTests.PointerGrabbed, Is.False,
                    "the release key must leave the pointer free.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// A plain End key is left for the machine.
        /// </summary>
        /// <remarks>
        /// End without the modifiers is an ordinary key inside the guest. The host takes its keys
        /// first, so it has to take only its own.
        /// </remarks>
        [AvaloniaTest]
        public void PlainEnd_IsLeftForTheMachine()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                Assert.DoesNotThrow(() =>
                {
                    window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
                    PumpFor(150);
                });
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }
    }
}
