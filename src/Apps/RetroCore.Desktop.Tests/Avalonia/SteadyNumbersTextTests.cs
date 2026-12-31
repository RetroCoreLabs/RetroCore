//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Threading;

using NUnit.Framework;

using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>The speed readout of the bottom row stands still while its numbers change.</summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class SteadyNumbersTextTests
    {
        /// <summary>Every piece of the line keeps its place, also in a font whose spaces are narrower than its digits.</summary>
        /// <param name="ratedHz">The rated clock.</param>
        [AvaloniaTest]
        [TestCase(985_248.0)]
        [TestCase(25_000_000.0)]
        public void NothingMoves_WhileTheNumbersChange(double ratedHz)
        {
            SteadyNumbersText line = new SteadyNumbersText { FontFamily = new FontFamily("Inter") };
            Window window = new Window { Width = 900, Height = 60, Content = new StackPanel { Orientation = global::Avalonia.Layout.Orientation.Horizontal, Children = { line } } };
            window.Show();
            try
            {
                double[] places = Places(line, 0.0, 0.0, ratedHz);
                Assert.That(places, Has.Length.GreaterThan(6));
                double[] shares = { 0.05, 0.3, 0.994, 1.0, 1.11, 2.4, 10.3, 77.0 };
                for (int i = 0; i < shares.Length; i++)
                {
                    Assert.That(Places(line, ratedHz * shares[i], 1.3 * i * i * i, ratedHz), Is.EqualTo(places), line.Text);
                }
            }
            finally
            {
                window.Close();
            }
        }

        private static double[] Places(SteadyNumbersText line, double measuredHz, double fps, double ratedHz)
        {
            line.Text = SpeedReadout.Clock(measuredHz, ratedHz) + " full speed  |  " + SpeedReadout.Fps(fps);
            Dispatcher.UIThread.RunJobs();
            double[] places = new double[line.Children.Count + 1];
            for (int i = 0; i < line.Children.Count; i++) places[i] = line.Children[i].Bounds.X;
            places[line.Children.Count] = line.Bounds.Width;
            return places;
        }
    }
}
