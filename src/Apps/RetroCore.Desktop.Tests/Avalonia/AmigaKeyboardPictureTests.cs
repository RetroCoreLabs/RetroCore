//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Desktop.Controls;
using RetroCore.Hosting;
using RetroCore.Hosting.VirtualKeyboard;
using RetroCore.Machines.Amiga;
using RetroCore.Machines.Amiga.Keyboard;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Amiga keyboards as the app draws them, and mouse clicks on one. Leaves a picture of each
    /// model and country in the test's output folder.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class AmigaKeyboardPictureTests
    {
        private static readonly AmigaKeyboardModel[] s_models =
        {
            AmigaKeyboardModel.A500, AmigaKeyboardModel.A1000, AmigaKeyboardModel.A2000, AmigaKeyboardModel.A3000, AmigaKeyboardModel.A4000,
        };

        [AvaloniaTest]
        public void EveryModelAndCountry_IsDrawnWithTheModelsColours()
        {
            int drawn = 0;
            for (int m = 0; m < s_models.Length; m++)
            {
                for (KeyboardCountry country = KeyboardCountry.American; country <= KeyboardCountry.Swedish; country++)
                {
                    if (s_models[m].PlacesFor(country) == null) continue;
                    KeyboardLayout layout = AmigaKeyboardLayout.Build(s_models[m], country);
                    using Rig rig = new Rig(layout);
                    rig.Control.SetIndicatorState("capslock", true);
                    WriteableBitmap picture = rig.Capture();
                    string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "keyboard-" + layout.Id + ".png");
                    // Written whole: two runs of the tests at once write the same picture here.
                    using (MemoryStream png = new MemoryStream())
                    {
                        picture.Save(png, PngBitmapEncoderOptions.Default);
                        RetroCore.Common.WholeFile.Write(path, png.ToArray());
                    }
                    TestContext.Out.WriteLine(path);
                    // Space has no print, so its middle is bare cap; F1 is bare beside its print.
                    Assert.That(Colour(picture, rig.PointOn("$40", 0.5, 0.5)), Is.EqualTo(s_models[m].LightCap), layout.Id);
                    Assert.That(Colour(picture, rig.PointOn("$50", 0.7, 0.5)), Is.EqualTo(s_models[m].DarkCap), layout.Id);
                    KeyboardDrawingTests.AssertNoKeyLiesOverAnother(layout);
                    drawn++;
                }
            }
            Assert.That(drawn, Is.EqualTo(21), "four models with five countries, the Amiga 1000 with one");
        }

        [AvaloniaTest]
        public void Clicks_SendTheKeyUnderThePointer_AndAmigaStaysDownUntilClickedAgain()
        {
            using Rig rig = new Rig(new Amiga500Machine().GetKeyboardLayout());
            // Return's drawn rectangle reaches in under ] ; the click there must be ].
            rig.Click("$1B", 0.8, 0.5);
            rig.Click("$44", 0.5, 0.75);
            rig.Click("$44", 0.8, 0.2);
            rig.Click("$66", 0.5, 0.5);
            rig.Click("$37", 0.5, 0.5);
            rig.Click("$66", 0.5, 0.5);
            Assert.That(rig.Sent(), Is.EqualTo(new[]
            {
                "KeyCode 1B", "KeyCode 44", "KeyCode 44", "KeyDown LWin", "KeyCode 37", "KeyUp LWin",
            }));
        }

        [AvaloniaTest]
        public void Keys_AreAsWideAsTheLayoutSays()
        {
            // The app's style sheet makes every button at least 80 wide, more than most keys are.
            using Rig rig = new Rig(new Amiga500Machine().GetKeyboardLayout());
            double letter = rig.PointOn("$10", 1, 0).X - rig.PointOn("$10", 0, 0).X;
            double pitch = rig.PointOn("$11", 0, 0).X - rig.PointOn("$10", 0, 0).X;
            Assert.That(letter, Is.LessThan(pitch));
            Assert.That(rig.PointOn("$40", 1, 0).X - rig.PointOn("$40", 0, 0).X, Is.EqualTo((9 * pitch) - (pitch - letter)).Within(0.01));
        }

        // As #RRGGBB.
        private static string Colour(WriteableBitmap picture, Point at)
        {
            using ILockedFramebuffer pixels = picture.Lock();
            unsafe
            {
                byte* p = (byte*)pixels.Address + ((int)at.Y * pixels.RowBytes) + ((int)at.X * 4);
                bool blueFirst = pixels.Format == PixelFormat.Bgra8888;
                return "#" + p[blueFirst ? 2 : 0].ToString("X2") + p[1].ToString("X2") + p[blueFirst ? 0 : 2].ToString("X2");
            }
        }

        // The keyboard in a window that is never on a screen.
        private sealed class Rig : System.IDisposable
        {
            private readonly InputEventQueue _queue = new InputEventQueue();
            private readonly Window _window;

            public Rig(KeyboardLayout layout)
            {
                Control = new VirtualKeyboardControl();
                Control.SetController(new VirtualKeyboardController(_queue));
                Control.SetLayout(layout);
                _window = new Window { Content = Control, Width = Control.NaturalWidth, Height = Control.NaturalHeight };
                _window.Show();
                Dispatcher.UIThread.RunJobs();
            }

            public VirtualKeyboardControl Control { get; }

            public WriteableBitmap Capture()
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                WriteableBitmap? picture = _window.CaptureRenderedFrame();
                Assert.That(picture, Is.Not.Null);
                return picture!;
            }

            // A place on a key, as parts of its width and height from the top left corner.
            public Point PointOn(string id, double across, double down)
            {
                List<Visual> pending = new List<Visual> { Control };
                for (int i = 0; i < pending.Count; i++)
                {
                    if (pending[i] is Button button && button.Tag is KeyDefinition key && key.Id == id)
                    {
                        return button.TranslatePoint(new Point(button.Bounds.Width * across, button.Bounds.Height * down), _window)!.Value;
                    }
                    pending.AddRange(pending[i].GetVisualChildren());
                }
                Assert.Fail("key " + id + " is not drawn");
                return default;
            }

            public void Click(string id, double across, double down)
            {
                Point at = PointOn(id, across, down);
                _window.MouseMove(at);
                _window.MouseDown(at, MouseButton.Left);
                _window.MouseUp(at, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }

            public string[] Sent()
            {
                List<string> sent = new List<string>();
                while (_queue.TryDequeue(out HostInputEvent sentEvent))
                {
                    sent.Add(sentEvent.Kind == HostInputEventKind.KeyCode
                        ? "KeyCode " + sentEvent.Code.ToString("X2")
                        : sentEvent.Kind + " " + sentEvent.Key);
                }
                return sent.ToArray();
            }

            public void Dispose() => _window.Close();
        }
    }
}
