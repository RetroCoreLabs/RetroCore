//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Getting a stopped machine running again.
    /// </summary>
    /// <remarks>
    /// <para><b>The report these come from</b></para>
    /// 11 September 2026: after "Machine stopped: it stopped responding", neither Reset nor Power
    /// cycle would bring the machine back. The only way out was restarting the application.
    ///
    /// <para><b>What was actually wrong</b></para>
    /// Both reset paths went straight to the machine, and the machine side recovers on its own —
    /// every Run loop begins with <c>EnterRunning</c>, which clears its stop request. What nothing
    /// cleared was the ENGINE's own state: auto-run had been parked, the fault latches stayed set,
    /// and the notice stayed on screen. The machine reset correctly and was then never run.
    ///
    /// <para>So these test the engine's half. The reset itself was never the broken part.</para>
    /// </remarks>
    [TestFixture]
    public class EngineFaultRecoveryTests
    {
        /// <summary>
        /// Clearing when nothing is wrong changes nothing.
        /// </summary>
        /// <remarks>
        /// Reset is pressed far more often on a healthy machine than a stopped one, so the
        /// no-fault path has to be inert.
        /// </remarks>
        [Test]
        public void ClearingWithNoFault_DoesNothing()
        {
            EmulationEngine engine = new EmulationEngine();

            Assert.That(engine.ClearFault(), Is.False,
                "there was no fault, so there was nothing to clear.");
            Assert.That(engine.HasNotice, Is.False);
        }

        /// <summary>
        /// A deliberate pause survives a fault clear.
        /// </summary>
        /// <remarks>
        /// Auto-run is also parked on purpose — by a debugger breakpoint, or by whoever paused the
        /// machine. If clearing a fault turned auto-run back on unconditionally, pressing Reset
        /// while paused would silently start the machine running, which is a different bug in the
        /// opposite direction.
        /// </remarks>
        [Test]
        public void ADeliberatePause_IsNotResumedByClearingAFault()
        {
            EmulationEngine engine = new EmulationEngine();

            engine.SetAutoRun(false);   // a pause, with no fault behind it

            Assert.That(engine.ClearFault(), Is.False, "no fault was latched.");
            Assert.That(engine.AutoRun, Is.False,
                "a machine paused on purpose must stay paused.");
        }
    }
}
