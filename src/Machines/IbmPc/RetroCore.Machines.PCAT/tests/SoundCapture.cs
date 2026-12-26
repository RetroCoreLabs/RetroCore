//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A sound mixer for tests: keeps every sample one sound chip pushes, so a run can find where
    /// sound came out, how long it lasted, and save it as a WAV file to listen to.
    /// </summary>
    public sealed class SoundCapture : ISoundMixer
    {
        // ── Fields ──

        // Every sample pushed, in order.
        private readonly List<float> _samples = new List<float>();

        // ── Constants ──

        /// <summary>
        /// The sample rate the chips are asked to push at.
        /// </summary>
        public const int Rate = 44_100;

        // ── Properties ──

        /// <inheritdoc/>
        public int SampleRate => Rate;

        /// <summary>
        /// Gets how many samples have been pushed.
        /// </summary>
        public int Count => _samples.Count;

        // ── Indexers ──

        /// <summary>
        /// Gets one pushed sample.
        /// </summary>
        /// <param name="index">
        /// Its place, from 0.
        /// </param>
        /// <returns>
        /// The sample, about -1 to +1.
        /// </returns>
        public float this[int index] => _samples[index];

        // ── Public methods ──

        /// <inheritdoc/>
        public void PushSample(ISoundChip chip, float sample)
        {
            _samples.Add(sample);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing is rendered: the test reads the samples themselves.
        /// </remarks>
        public void Render(float[] outputBuffer, int offset, int frameCount)
        {
        }

        /// <summary>
        /// Finds the first and last sample from <paramref name="from"/> on whose distance from 0
        /// is above <paramref name="threshold"/>.
        /// </summary>
        /// <param name="from">
        /// The first sample to look at.
        /// </param>
        /// <param name="threshold">
        /// The level, as a fraction of full scale.
        /// </param>
        /// <param name="first">
        /// The first loud sample, or -1 when there is none.
        /// </param>
        /// <param name="last">
        /// The last loud sample, or -1 when there is none.
        /// </param>
        /// <param name="peak">
        /// The largest distance from 0 seen.
        /// </param>
        public void FindSound(int from, float threshold, out int first, out int last, out float peak)
        {
            first = -1;
            last = -1;
            peak = 0;
            for (int i = from; i < _samples.Count; i++)
            {
                float v = _samples[i];
                float size = v < 0 ? -v : v;
                if (size > peak)
                {
                    peak = size;
                }
                if (size > threshold)
                {
                    if (first < 0)
                    {
                        first = i;
                    }
                    last = i;
                }
            }
        }

        /// <summary>
        /// Finds the longest stretch from <paramref name="from"/> on in which loud samples follow
        /// each other with gaps no longer than <paramref name="maxGap"/> samples: one sound, with
        /// a lone click before or after it left out.
        /// </summary>
        /// <param name="from">
        /// The first sample to look at.
        /// </param>
        /// <param name="threshold">
        /// The level, as a fraction of full scale.
        /// </param>
        /// <param name="maxGap">
        /// The longest run of quiet samples inside one sound.
        /// </param>
        /// <param name="first">
        /// The first loud sample of the stretch, or -1 when there is none.
        /// </param>
        /// <param name="last">
        /// The last loud sample of the stretch, or -1 when there is none.
        /// </param>
        public void FindLongestSound(int from, float threshold, int maxGap, out int first, out int last)
        {
            first = -1;
            last = -1;
            int runFirst = -1;
            int runLast = -1;
            for (int i = from; i < _samples.Count; i++)
            {
                float v = _samples[i];
                if ((v < 0 ? -v : v) <= threshold)
                {
                    continue;
                }
                if (runFirst < 0 || i - runLast > maxGap)
                {
                    runFirst = i;
                }
                runLast = i;
                if (runLast - runFirst > last - first)
                {
                    first = runFirst;
                    last = runLast;
                }
            }
        }

        /// <summary>
        /// Writes samples <paramref name="start"/> to <paramref name="end"/> (not included) as a
        /// 16-bit mono PCM WAV file at <see cref="Rate"/>.
        /// </summary>
        /// <param name="path">
        /// The file to write.
        /// </param>
        /// <param name="start">
        /// The first sample.
        /// </param>
        /// <param name="end">
        /// One past the last sample.
        /// </param>
        public void WriteWav(string path, int start, int end)
        {
            int count = end - start;
            using FileStream stream = new FileStream(path, FileMode.Create);
            using BinaryWriter w = new BinaryWriter(stream);
            int dataBytes = count * 2;
            w.Write(new[] { 'R', 'I', 'F', 'F' });
            w.Write(36 + dataBytes);
            w.Write(new[] { 'W', 'A', 'V', 'E' });
            w.Write(new[] { 'f', 'm', 't', ' ' });
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(Rate);
            w.Write(Rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write(new[] { 'd', 'a', 't', 'a' });
            w.Write(dataBytes);
            for (int i = start; i < end; i++)
            {
                float v = _samples[i];
                if (v > 1f)
                {
                    v = 1f;
                }
                if (v < -1f)
                {
                    v = -1f;
                }
                w.Write((short)(v * 32767));
            }
        }
    }
}
