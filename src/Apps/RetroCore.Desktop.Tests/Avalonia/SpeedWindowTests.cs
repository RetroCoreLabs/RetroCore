//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using RetroCore.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Covers the machine speed window: the slider scale, and that dragging the slider and the
    /// full-speed tick box change the engine's setting.
    /// </summary>
    /// <remarks>
    /// The window takes an engine in its constructor, so the parameterless-window smoke sweep skips
    /// it. These tests check what the window DOES to the engine and what it SAYS, not only that it
    /// opens.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class SpeedWindowTests
    {
        /// <summary>
        /// The slider's middle is 100 % and its ends are 10 % and 1000 %.
        /// </summary>
        [Test]
        public void SliderScale_HasRealSpeedInTheMiddle()
        {
            Assert.That(SpeedWindow.PercentFromPosition(0), Is.EqualTo(10));
            Assert.That(SpeedWindow.PercentFromPosition(500), Is.EqualTo(100));
            Assert.That(SpeedWindow.PercentFromPosition(1000), Is.EqualTo(1000));
        }

        /// <summary>
        /// Every preset survives the trip to a slider position and back.
        /// </summary>
        [Test]
        public void SliderScale_RoundTripsThePresets()
        {
            int[] presets = { 10, 25, 50, 100, 150, 200, 400, 1000 };
            for (int i = 0; i < presets.Length; i++)
            {
                double position = SpeedWindow.PositionFromPercent(presets[i]);
                Assert.That(SpeedWindow.PercentFromPosition(position), Is.EqualTo(presets[i]), presets[i] + " %");
            }
        }

        /// <summary>
        /// Moving the slider sets the engine's speed at once, and the window says what clock that
        /// gives.
        /// </summary>
        [AvaloniaTest]
        public void MovingTheSlider_SetsTheEngineSpeed()
        {
            using EmulationEngine engine = new EmulationEngine();
            SpeedWindow window = new SpeedWindow(engine);
            window.Show();
            try
            {
                Slider? slider = Find<Slider>(window);
                Assert.That(slider, Is.Not.Null);

                slider!.Value = SpeedWindow.PositionFromPercent(200);

                Assert.That(engine.SpeedPercent, Is.EqualTo(200));
                Assert.That(AllText(window), Does.Contain("200 %"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The full-speed tick box switches the engine to full speed and locks the slider.
        /// </summary>
        [AvaloniaTest]
        public void TickingFullSpeed_SwitchesTheEngine()
        {
            using EmulationEngine engine = new EmulationEngine();
            SpeedWindow window = new SpeedWindow(engine);
            window.Show();
            try
            {
                CheckBox? box = Find<CheckBox>(window);
                Assert.That(box, Is.Not.Null);

                box!.IsChecked = true;

                Assert.That(engine.FullSpeed, Is.True);
                Assert.That(Find<Slider>(window)!.IsEnabled, Is.False, "the slider does nothing at full speed");
                Assert.That(AllText(window), Does.Contain("Full speed"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>Find the first control of a type in a window's logical tree.</summary>
        /// <typeparam name="T">The control type.</typeparam>
        /// <param name="root">Where to start.</param>
        /// <returns>The control, or null.</returns>
        private static T? Find<T>(global::Avalonia.LogicalTree.ILogical root) where T : class
        {
            if (root is T found) return found;

            IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = root.LogicalChildren;
            for (int i = 0; i < children.Count; i++)
            {
                T? hit = Find<T>(children[i]);
                if (hit != null) return hit;
            }

            return null;
        }

        /// <summary>Collect the text of every text block in a window.</summary>
        /// <param name="root">Where to start.</param>
        /// <returns>All the text, one block per line.</returns>
        private static string AllText(global::Avalonia.LogicalTree.ILogical root)
        {
            StringBuilder text = new StringBuilder();
            Collect(root, text);
            return text.ToString();
        }

        /// <summary>Append the text of every text block under a node.</summary>
        /// <param name="node">The node.</param>
        /// <param name="text">Where the text goes.</param>
        private static void Collect(global::Avalonia.LogicalTree.ILogical node, StringBuilder text)
        {
            if (node is TextBlock block && block.Text != null)
            {
                text.AppendLine(block.Text);
            }

            IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = node.LogicalChildren;
            for (int i = 0; i < children.Count; i++)
            {
                Collect(children[i], text);
            }
        }
    }
}
