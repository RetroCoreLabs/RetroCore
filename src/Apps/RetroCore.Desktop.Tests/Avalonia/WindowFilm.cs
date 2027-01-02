//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using RetroCore.Abstractions.Imaging;
using RetroCore.Hosting;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Films a window as it is drawn, with a bar under it that says what is seen, and writes the film as a GIF.
    /// </summary>
    /// <remarks>
    /// The pictures are kept until <see cref="Save"/>, because all of them share one table of at most 256 colours: a
    /// colour that changed from picture to picture would make text that stands still flicker.
    /// </remarks>
    internal sealed class WindowFilm
    {
        /// <summary>The width of a film in pixels, which is also the width of the filmed window.</summary>
        public const int Width = 960;

        private const int BarHeight = 44;
        private const int MostColours = 256;
        private const int InsetEdge = 3;
        private const uint EdgeColour = 0x3FB98C;

        private readonly int _windowHeight;
        private readonly List<uint[]> _pictures = new List<uint[]>();
        private readonly List<int> _hundredths = new List<int>();
        private uint[] _bar = Array.Empty<uint>();

        /// <summary>Starts an empty film.</summary>
        /// <param name="windowHeight">The height of the filmed window in pixels.</param>
        public WindowFilm(int windowHeight) => _windowHeight = windowHeight;

        /// <summary>Gets or sets where the left edge of the machine's own screen is laid over the window.</summary>
        public int InsetLeft { get; set; }

        /// <summary>Gets or sets where the top edge of the machine's own screen is laid over the window.</summary>
        public int InsetTop { get; set; }

        /// <summary>Gets or sets how much of the machine's screen is shown, from its middle; 0 wide for none.</summary>
        public PixelSize InsetSize { get; set; }

        /// <summary>Gets or sets where the machine's own screen is read.</summary>
        public FrameBufferExchange? Screen { get; set; }

        /// <summary>Films a window for a while, in real time.</summary>
        /// <param name="window">The window; it must be <see cref="Width"/> wide.</param>
        /// <param name="title">The words at the left of the bar.</param>
        /// <param name="caption">What is seen, at the right of the bar.</param>
        /// <param name="milliseconds">How long the scene lasts.</param>
        /// <param name="picturesPerSecond">How often a picture is taken; one that shows nothing new costs nothing.</param>
        /// <returns>The running work.</returns>
        public async Task Scene(Window window, string title, string caption, int milliseconds, int picturesPerSecond = 5)
        {
            _bar = DrawBar(title, caption);
            int step = 1000 / picturesPerSecond;
            DateTime next = DateTime.UtcNow;
            for (int at = 0; at < milliseconds; at += step)
            {
                while (DateTime.UtcNow < next)
                {
                    // Waiting this way lets the window's own timer run.
                    await Task.Delay(5);
                }
                _pictures.Add(Take(window));
                _hundredths.Add(Math.Min(step, milliseconds - at) / 10);
                next = next.AddMilliseconds(step);
            }
        }

        /// <summary>Writes the window as it is drawn now to a PNG file, without the bar of the films.</summary>
        /// <param name="window">The window.</param>
        /// <param name="path">The PNG file.</param>
        public static void Still(Window window, string path)
        {
            using WriteableBitmap? frame = window.CaptureRenderedFrame();
            Assert.That(frame, Is.Not.Null, "the headless renderer gave no picture");
            frame!.Save(path);
            TestContext.Out.WriteLine("Saved " + path + ": " + frame.PixelSize.Width + " x " + frame.PixelSize.Height + ", " + new System.IO.FileInfo(path).Length + " bytes");
        }

        /// <summary>Writes the film.</summary>
        /// <param name="path">The GIF file.</param>
        public void Save(string path)
        {
            Dictionary<uint, uint> colours = ChooseColours();
            GifAnimationWriter writer = new GifAnimationWriter(path, Width, _windowHeight + BarHeight);
            int length = 0;
            for (int i = 0; i < _pictures.Count; i++)
            {
                uint[] picture = _pictures[i];
                for (int p = 0; p < picture.Length; p++) picture[p] = colours[picture[p]];
                writer.AddFrame(picture, Width, _windowHeight + BarHeight, _hundredths[i]);
                length += _hundredths[i];
            }
            TestContext.Out.WriteLine("Saved " + path + ": " + writer.FrameCount + " pictures, " + length / 100.0 + " s, "
                + new System.IO.FileInfo(path).Length + " bytes");
        }

        private uint[] Take(Window window)
        {
            uint[] film = new uint[Width * (_windowHeight + BarHeight)];
            uint[] seen = Pixels(window, out int width, out int height);
            Assert.That((width, height), Is.EqualTo((Width, _windowHeight)), "the window has the size of the film");
            seen.CopyTo(film, 0);
            _bar.CopyTo(film, seen.Length);
            LayScreen(film);
            return film;
        }

        // The machine's own screen, pixel for pixel, with an edge round it.
        private void LayScreen(uint[] film)
        {
            if (Screen == null || InsetSize.Width == 0) return;
            if (!Screen.TryConsume(out uint[]? pixels, out int width, out int height) && !Screen.TryGetFront(out pixels, out width, out height)) return;
            int fromX = (width - InsetSize.Width) / 2;
            int fromY = (height - InsetSize.Height) / 2;
            Assert.That(fromX >= 0 && fromY >= 0, Is.True, "the machine's screen is " + width + " x " + height);
            for (int y = -InsetEdge; y < InsetSize.Height + InsetEdge; y++)
            {
                for (int x = -InsetEdge; x < InsetSize.Width + InsetEdge; x++)
                {
                    bool inside = x >= 0 && y >= 0 && x < InsetSize.Width && y < InsetSize.Height;
                    film[(InsetTop + y) * Width + InsetLeft + x] = inside ? pixels![(fromY + y) * width + fromX + x] & 0xFFFFFF : EdgeColour;
                }
            }
        }

        private static uint[] DrawBar(string title, string caption)
        {
            TextBlock left = new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            TextBlock right = new TextBlock { Text = caption, FontSize = 17, Foreground = new SolidColorBrush(Color.FromRgb(0xA0, 0xA8, 0xB4)), HorizontalAlignment = HorizontalAlignment.Right };
            TextBlock[] both = { left, right };
            Grid row = new Grid { Margin = new Thickness(16, 0) };
            for (int i = 0; i < both.Length; i++)
            {
                both[i].FontFamily = new FontFamily("Segoe UI, Noto Sans, sans-serif");
                both[i].VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(both[i]);
            }
            Window bar = new Window
            {
                Width = Width,
                Height = BarHeight,
                Content = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0x16, 0x1A, 0x22)),
                    BorderBrush = new SolidColorBrush(Color.FromUInt32(0xFF000000 | EdgeColour)),
                    BorderThickness = new Thickness(0, 2, 0, 0),
                    Child = row,
                },
            };
            bar.Show();
            try
            {
                uint[] pixels = Pixels(bar, out int width, out int height);
                Assert.That((width, height), Is.EqualTo((Width, BarHeight)));
                Assert.That(left.Bounds.Width + right.Bounds.Width, Is.LessThan(Width - 60), "the words fit: " + caption);
                return pixels;
            }
            finally
            {
                bar.Close();
            }
        }

        private static unsafe uint[] Pixels(Window window, out int width, out int height)
        {
            using WriteableBitmap? frame = window.CaptureRenderedFrame();
            Assert.That(frame, Is.Not.Null, "the headless renderer gave no picture");
            using ILockedFramebuffer buffer = frame!.Lock();
            width = buffer.Size.Width;
            height = buffer.Size.Height;
            bool redFirst = buffer.Format == PixelFormat.Rgba8888;
            uint[] pixels = new uint[width * height];
            for (int y = 0; y < height; y++)
            {
                uint* row = (uint*)(buffer.Address + y * buffer.RowBytes);
                for (int x = 0; x < width; x++)
                {
                    uint c = row[x];
                    pixels[y * width + x] = redFirst ? ((c & 0xFF) << 16) | (c & 0xFF00) | ((c >> 16) & 0xFF) : c & 0xFFFFFF;
                }
            }
            return pixels;
        }

        // For every colour of the film the one that stands for it. The most used one is taken first, then each time the
        // one that is worst served so far: how often it is seen, times how far it is from the nearest one taken.
        private Dictionary<uint, uint> ChooseColours()
        {
            Dictionary<uint, long> uses = new Dictionary<uint, long>();
            for (int i = 0; i < _pictures.Count; i++)
            {
                uint[] picture = _pictures[i];
                for (int p = 0; p < picture.Length; p++)
                {
                    uses.TryGetValue(picture[p], out long seen);
                    uses[picture[p]] = seen + 1;
                }
            }
            uint[] all = new uint[uses.Count];
            uses.Keys.CopyTo(all, 0);
            uint[] best = new uint[all.Length];
            long[] far = new long[all.Length];
            Array.Fill(far, long.MaxValue);
            int next = 0;
            for (int i = 1; i < all.Length; i++)
            {
                if (uses[all[i]] > uses[all[next]]) next = i;
            }
            for (int taken = 0; taken < MostColours && far[next] != 0; taken++)
            {
                uint colour = all[next];
                double worst = -1;
                for (int i = 0; i < all.Length; i++)
                {
                    long distance = Distance(all[i], colour);
                    if (distance < far[i])
                    {
                        far[i] = distance;
                        best[i] = colour;
                    }
                    double cost = far[i] * (double)uses[all[i]];
                    if (cost <= worst) continue;
                    worst = cost;
                    next = i;
                }
            }
            Dictionary<uint, uint> colours = new Dictionary<uint, uint>(all.Length);
            for (int i = 0; i < all.Length; i++) colours.Add(all[i], best[i]);
            TestContext.Out.WriteLine(all.Length + " colours in the film");
            return colours;
        }

        private static long Distance(uint a, uint b)
        {
            int red = (int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF);
            int green = (int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF);
            int blue = (int)(a & 0xFF) - (int)(b & 0xFF);
            return red * red + green * green + blue * blue;
        }
    }
}
