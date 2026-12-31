//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines.OperatorPanel;
using NUnit.Framework;

namespace RetroCore.UI.Sdl3.Tests
{
    /// <summary>
    /// Which operator panel lamps the retrocore-cli window shows, and when the row takes room from
    /// the window. No SDL renderer is needed: the drawing itself is not tested here.
    /// </summary>
    [TestFixture]
    public sealed class Sdl3LampStripTests
    {
        /// <summary>
        /// The lamps of a panel are shown in panel order; its keys are not.
        /// </summary>
        [Test]
        public void Lamps_AreShownInOrder_KeysAreNot()
        {
            List<OperatorLamp> lamps = new List<OperatorLamp>();
            Sdl3LampStrip.CollectLamps(new PanelMachine(), ToolbarPanelOption.Auto, lamps);
            Assert.That(lamps.Count, Is.EqualTo(2));
            Assert.That(lamps[0].Name, Is.EqualTo("line"));
            Assert.That(lamps[1].Name, Is.EqualTo("wait"));
        }

        /// <summary>
        /// The machine's toolbar-panel choice none shows no lamps; usual shows them.
        /// </summary>
        [Test]
        public void ChoiceNone_ShowsNothing_ChoiceUsual_ShowsTheLamps()
        {
            List<OperatorLamp> lamps = new List<OperatorLamp>();
            Sdl3LampStrip.CollectLamps(new PanelMachine(), ToolbarPanelOption.None, lamps);
            Assert.That(lamps.Count, Is.EqualTo(0));
            Sdl3LampStrip.CollectLamps(new PanelMachine(), ToolbarPanelOption.Usual, lamps);
            Assert.That(lamps.Count, Is.EqualTo(2));
        }

        /// <summary>
        /// A machine with no panel, or no machine, shows no row and takes no room.
        /// </summary>
        [Test]
        public void NoPanel_NoRow_NoHeight()
        {
            Sdl3LampStrip strip = new Sdl3LampStrip();
            Assert.That(strip.Update(new object(), ToolbarPanelOption.Auto), Is.False);
            Assert.That(strip.Height, Is.EqualTo(0));
            Assert.That(strip.Update(null, ToolbarPanelOption.Auto), Is.False);
            Assert.That(strip.Height, Is.EqualTo(0));
        }

        /// <summary>
        /// Attaching a machine with lamps makes room for the row (so the window is sized again), the
        /// same machine again changes nothing, and detaching gives the room back.
        /// </summary>
        [Test]
        public void Update_ReportsWhenTheRowAppearsAndGoes()
        {
            Sdl3LampStrip strip = new Sdl3LampStrip();
            PanelMachine machine = new PanelMachine();
            Assert.That(strip.Update(machine, ToolbarPanelOption.Auto), Is.True);
            Assert.That(strip.Height, Is.EqualTo(Sdl3LampStrip.StripHeight));
            Assert.That(strip.Update(machine, ToolbarPanelOption.Auto), Is.False);
            Assert.That(strip.Update(null, ToolbarPanelOption.Auto), Is.True);
            Assert.That(strip.Height, Is.EqualTo(0));
        }

        /// <summary>
        /// A lamp is drawn in its own colour when lit and in the same dark grey when not, whatever
        /// its colour.
        /// </summary>
        [Test]
        public void LampColour_LitIsTheLampsColour_DarkIsGrey()
        {
            Sdl3LampStrip.LampColour(OperatorLampColour.Green, true, out byte r, out byte g, out byte b);
            Assert.That(g, Is.GreaterThan(r));
            Assert.That(g, Is.GreaterThan(b));
            Sdl3LampStrip.LampColour(OperatorLampColour.Green, false, out byte dr, out byte dg, out byte db);
            Sdl3LampStrip.LampColour(OperatorLampColour.Red, false, out byte rr, out byte rg, out byte rb);
            Assert.That(new[] { dr, dg, db }, Is.EqualTo(new[] { rr, rg, rb }));
        }

        /// <summary>
        /// A machine with a key and two lamps.
        /// </summary>
        private sealed class PanelMachine : IOperatorPanelMachine
        {
            private readonly IReadOnlyList<OperatorPanelElement> _panel = new OperatorPanelElement[]
            {
                new OperatorLamp("line", "LINE", "Lit while the line is up.", LampOn) { Colour = OperatorLampColour.Green },
                new OperatorKey("lokal", "LOKAL", "Local mode.", PressKey),
                new OperatorLamp("wait", "WAIT", "Lit while waiting.", LampOff),
            };

            public IReadOnlyList<OperatorPanelElement> OperatorPanel => _panel;

            private static bool LampOn() => true;

            private static bool LampOff() => false;

            private static string PressKey(string? argument) => "pressed";
        }
    }
}
