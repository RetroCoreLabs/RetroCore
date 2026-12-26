//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Imaging;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.Base.Recording
{
    /// <summary>
    /// Films a machine's screen into an animated GIF at a fixed rate of the machine's own time,
    /// for any machine with a device scheduler and a display chip.
    /// </summary>
    /// <remarks>
    /// <para>The recorder is a device on the machine's scheduler, called
    /// <see cref="FramesPerSecond"/> times per second of machine time; each call copies the
    /// display buffer into the film. The film's delays are machine time too, so it plays at the
    /// machine's own speed whatever the host's speed was. It only reads the display buffer; it
    /// changes nothing in the machine.</para>
    /// <para>The GIF file is whole after every frame (see <see cref="GifAnimationWriter"/>), so
    /// <see cref="Stop"/> is needed only to stop filming, not to finish the file.</para>
    /// </remarks>
    public sealed class ScreenGifRecorder : ISchedulableDevice
    {
        // ── Fields ──

        private readonly MachineBase _machine;
        private readonly IDisplayChip _display;
        private readonly string _path;
        private readonly int _delayHundredths;
        private GifAnimationWriter? _gif;
        private bool _running;

        // The size of the file being written, and its number (1 for the first).
        private int _gifWidth;
        private int _gifHeight;
        private int _part;

        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="ScreenGifRecorder"/> class.
        /// </summary>
        /// <param name="machine">
        /// The machine whose scheduler calls the recorder.
        /// </param>
        /// <param name="display">
        /// The display chip whose buffer is filmed.
        /// </param>
        /// <param name="path">
        /// The GIF file to write (replaced if it exists).
        /// </param>
        /// <param name="framesPerSecond">
        /// Frames per second of machine time, 1 to 50.
        /// </param>
        public ScreenGifRecorder(MachineBase machine, IDisplayChip display, string path, int framesPerSecond)
        {
            if (framesPerSecond < 1 || framesPerSecond > 50)
            {
                throw new ArgumentOutOfRangeException(nameof(framesPerSecond), "1 to 50 frames per second");
            }
            _machine = machine;
            _display = display;
            _path = path;
            FramesPerSecond = framesPerSecond;
            _delayHundredths = 100 / framesPerSecond;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the frames per second of machine time.
        /// </summary>
        public int FramesPerSecond { get; }

        /// <summary>
        /// Gets the number of different frames stored so far in the file being written.
        /// </summary>
        public int FrameCount => _gif?.FrameCount ?? 0;

        /// <summary>
        /// Gets how many files the film has: one more for each change of screen size.
        /// </summary>
        public int Parts => _part;

        /// <summary>
        /// Gets how many times the screen was looked at (once per frame period of machine time),
        /// whether or not it had changed.
        /// </summary>
        public long Looks { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// Starts filming: registers the recorder on the machine's scheduler.
        /// </summary>
        /// <returns>
        /// <c>false</c> when the machine has no device scheduler, so nothing can be filmed.
        /// </returns>
        public bool Start()
        {
            if (_running)
            {
                return true;
            }
            if (_machine.DeviceScheduler == null)
            {
                return false;
            }
            _machine.RegisterDeviceByFrequency(this, FramesPerSecond, "Screen GIF recorder");
            _running = true;
            return true;
        }

        /// <summary>
        /// Stops filming: takes the recorder off the machine's scheduler. The file stays as it is.
        /// </summary>
        public void Stop()
        {
            if (!_running)
            {
                return;
            }
            _machine.DeviceScheduler?.UnregisterDevice(this);
            _running = false;
        }

        /// <summary>
        /// Called by the scheduler: adds the screen now to the film.
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick (not used).
        /// </param>
        public void Clock(in SchedulerTick tick)
        {
            Looks++;
            uint[]? frame = _display.GetDisplayBuffer();
            int width = _display.Capabilities.Width;
            int height = _display.Capabilities.Height;
            if (frame == null || width <= 0 || height <= 0 || frame.Length < width * height)
            {
                return;
            }
            // A change of screen size (a mode change on the machine) starts a new file,
            // name-02.gif, name-03.gif and so on, so no frame is stretched.
            if (_gif == null || width != _gifWidth || height != _gifHeight)
            {
                _part++;
                string file = _part == 1 ? _path : System.IO.Path.ChangeExtension(_path, null) + "-" + _part.ToString("D2") + ".gif";
                _gif = new GifAnimationWriter(file, width, height);
                _gifWidth = width;
                _gifHeight = height;
            }
            _gif.AddFrame(frame, width, height, _delayHundredths);
        }
    }
}
