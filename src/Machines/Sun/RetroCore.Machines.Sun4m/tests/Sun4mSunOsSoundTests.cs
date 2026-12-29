//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// SunOS 4.1.4 plays and records with its own driver: every sample is compared,
    /// on the line between the DBRI and the codec.
    /// </summary>
    /// <remarks>
    /// The disk has a C compiler and no sound files, so the test types a small program: <c>s m N</c> makes
    /// N bytes that go up and down without a pattern, <c>s p</c> plays its input and <c>s r</c> records.
    /// </remarks>
    [TestFixture]
    public class Sun4mSunOsSoundTests
    {
        private static readonly string[] s_program =
        {
            "#include <stdio.h>",
            "#include <sys/ioctl.h>",
            "#include <sun/audioio.h>",
            "char b[8192];",
            "main(c, v) char **v; { audio_info_t i; audio_prinfo_t *p; int a, n, k; unsigned x = 1;",
            "if (v[1][0] == 'm') { for (n = atoi(v[2]); n > 0; n--) { x = (x * 25173 + 13849) & 65535; putchar(x >> 8); } exit(0); }",
            "a = open(\"/dev/audio\", v[1][0] == 'p' ? 1 : 0); if (a < 0) { perror(\"open\"); exit(1); }",
            "AUDIO_INITINFO(&i); p = v[1][0] == 'p' ? &i.play : &i.record;",
            "p->sample_rate = atoi(v[2]); p->channels = atoi(v[3]); p->precision = atoi(v[4]); p->encoding = atoi(v[5]);",
            "if (ioctl(a, AUDIO_SETINFO, &i) < 0) { perror(\"set\"); exit(1); }",
            "if (v[1][0] == 'p') { while ((k = read(0, b, 8192)) > 0) write(a, b, k); ioctl(a, AUDIO_DRAIN, 0); }",
            "else for (n = atoi(v[6]); n > 0; n -= k) { k = read(a, b, n > 8192 ? 8192 : n); if (k <= 0) exit(1); write(1, b, k); }",
            "ioctl(a, AUDIO_GETINFO, &i); fprintf(stderr, \"samples %d %d gaps %d %d\\n\", i.play.samples, i.record.samples, i.play.error, i.record.error); exit(0); }",
        };

        private string _nvramFolder = null!;
        private string? _disk;

        [SetUp]
        public void SetUp()
        {
            _nvramFolder = Path.Combine(Path.GetTempPath(), "Sun4mSunOsSoundTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_nvramFolder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_nvramFolder, recursive: true);
            if (_disk != null)
            {
                File.Delete(_disk);
                _disk = null;
            }
        }

        /// <summary>
        /// Plays with cat, plays every kind of sample the driver takes, plays from two programs at once,
        /// stops one in the middle, records, starts again with reboot, and plays again.
        /// </summary>
        [TestCase("lx")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        [Explicit("Starts SunOS from a 2 GB disk; many minutes")]
        public void SunOs_PlaysAndRecords_EverySample(string model)
        {
            _disk = SunDiskImages.CopyOf(Sun4mDiskImages.Require(Sun4mDiskImages.LxClean));
            LineListener line = null!;
            SunOsDiskStart sun = new SunOsDiskStart(model, () => Make(model, out line), _disk, _nvramFolder);
            sun.LogIn(45, 180);
            sun.Command("cat > s.c", 0, wait: false);
            for (int i = 0; i < s_program.Length; i++)
            {
                sun.Command(s_program[i], 0, wait: false);
            }
            sun.EndOfInput();
            sun.Command("cc -o s s.c && ./s m 40000 > f.au && ./s m 9000 > g.au && ls -l f.au g.au", 120);
            byte[] f = Made(40000);
            byte[] g = Made(9000);

            sun.Command("cat f.au > /dev/audio", 60);
            line.AssertPlayed("cat of a .au file", f, bytes: 1, channels: 1, rate: 8000);
            CheckRecording(sun, line, "8000 1 8 1", 24000, 1, 1, 8000);
            CheckRecording(sun, line, "44100 2 16 3", 176400, 2, 2, 44100);

            sun.Reboot(300);
            line.Clear();
            sun.Command("cat g.au > /dev/audio", 60);
            line.AssertPlayed("after a reboot", g, 1, 1, 8000);

            // Rate, channels, bits, encoding: 1 u-law, 2 A-law, 3 linear (sun/audioio.h).
            (int Rate, int Channels, int Bits, int Encoding)[] kinds =
            {
                (44100, 2, 16, 3), (48000, 2, 16, 3), (8000, 1, 8, 2), (8000, 1, 16, 3), (9600, 1, 16, 3), (11025, 2, 16, 3),
                (16000, 1, 16, 3), (18900, 2, 16, 3), (22050, 1, 16, 3), (32000, 2, 16, 3), (37800, 2, 16, 3), (48000, 1, 16, 3),
            };
            for (int i = 0; i < kinds.Length; i++)
            {
                (int rate, int channels, int bits, int encoding) = kinds[i];
                line.Clear();
                string play = $"./s p {rate} {channels} {bits} {encoding}";
                string all = sun.Command(play + " < f.au", 60);
                string said = all.Substring(all.LastIndexOf(play, StringComparison.Ordinal));
                Assert.That(said, Does.Not.Contain("set:").And.Not.Contain("open:"), $"{kinds[i]}");
                line.AssertPlayed(kinds[i].ToString(), f, bits / 8, channels, rate);
            }

            // The driver takes u-law and A-law at 8000 Hz mono only (_mmcodec_check_audio_config).
            string answer = sun.Command("./s p 9600 1 8 1 < f.au", 60);
            Assert.That(answer.Substring(answer.LastIndexOf("9600 1 8 1", StringComparison.Ordinal)), Does.Contain("set: Invalid argument"));

            line.Clear();
            sun.Command("sh -c 'cat f.au > /dev/audio & sleep 1; cat g.au > /dev/audio; wait'", 60);
            int end = line.AssertPlayed("the first program", f, 1, 1, 8000);
            line.AssertPlayed("the program started second", g, 1, 1, 8000, from: end);

            line.Clear();
            // In a file: the login shell takes a "!" for its history, also between quotes.
            sun.Command("cat > stop.sh", 0, wait: false);
            sun.Command("cat f.au > /dev/audio &", 0, wait: false);
            sun.Command("sleep 3; kill $!; wait", 0, wait: false);
            sun.EndOfInput();
            sun.Command("sh stop.sh", 60);
            line.AssertPlayed("a play stopped in the middle", f.AsSpan(0, 8000).ToArray(), 1, 1, 8000);
            Assert.That(line.Find(f.AsSpan(39000, 100).ToArray(), 1, 1, 0), Is.LessThan(0), "it stopped");
            line.Clear();
            sun.Command("cat g.au > /dev/audio", 60);
            line.AssertPlayed("a play after it", g, 1, 1, 8000);

            // The driver's text when the codec does not answer.
            Assert.That(sun.Command("dmesg", 60), Does.Not.Contain("speakerbox").IgnoreCase);
            sun.Halt();
        }

        // Records, and plays the recording back: it is what the codec sent, sample for sample, and that is
        // the tone that went in.
        private static void CheckRecording(SunOsDiskStart sun, LineListener line, string kind, int size, int bytes, int channels, int rate)
        {
            line.Clear();
            line.Codec.LineInput.AudioInput = new Tone(rate);
            line.Codec.MicrophoneInput.AudioInput = new Tone(rate);
            string record = sun.Command($"./s r {kind} {size} > r.au", 60);
            List<uint> recorded = line.TakeRecorded();
            List<int> changes = line.TakeChanges();
            line.Codec.LineInput.AudioInput = null;
            line.Codec.MicrophoneInput.AudioInput = null;
            line.Clear();
            string play = sun.Command($"./s p {kind} < r.au", 60);

            int frames = size / (bytes * channels);
            int at = line.PlaceOfPlayedIn(recorded, frames - 200, bytes);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), $"{kind}: the {frames} samples played back are {frames} samples the codec sent, in one piece; they are {line.Pieces(recorded, bytes)}\n{record}\n{play}");

            // The tone: 400 periods in a second, so the sample one period on is the same one.
            double difference = 0;
            double level = 0;
            int period = rate / 100;
            // The codec sends zero bits while it calibrates after its change to data mode (CS4215 data sheet,
            // page 11), and a recording can begin with the end of that: zero is a loud u-law sample.
            int begin = Math.Max(at, changes[^1] + Cs4215Codec.CalibrationFrames);
            Assert.That(begin - at, Is.LessThan(Cs4215Codec.CalibrationFrames), $"{kind}: one change of mode, before the recording");
            for (int i = begin; i < at + frames - 200 - period; i++)
            {
                double now = Value(recorded[i], bytes);
                difference = Math.Max(difference, Math.Abs(now - Value(recorded[i + period], bytes)));
                level = Math.Max(level, Math.Abs(now));
            }
            TestContext.Out.WriteLine($"{kind}: {frames} samples recorded, from frame {at} ({begin - at} of the calibration), level {level}, difference {difference}");
            Assert.That(level, Is.GreaterThan(500), $"{kind}: something was recorded");
            Assert.That(difference, Is.LessThan(level * 0.05), $"{kind}: the tone is whole");
        }

        private static double Value(uint sample, int bytes) => bytes == 1 ? G711.FromMuLaw((byte)(sample >> 24)) : (short)(sample >> 16);

        private static byte[] Made(int count)
        {
            byte[] made = new byte[count];
            uint x = 1;
            for (int i = 0; i < count; i++)
            {
                x = ((x * 25173) + 13849) & 65535;
                made[i] = (byte)(x >> 8);
            }
            return made;
        }

        private static MachineBase Make(string model, out LineListener line)
        {
            MachineBase machine;
            SunDbri dbri;
            if (model == "lx")
            {
                Sun4mLxMachine lx = new Sun4mLxMachine();
                Assert.That(lx.TryLoadRomFromDirectory(MediaFolder(typeof(Sun4mLxMachine), "lx.bin")), Is.True);
                machine = lx;
                dbri = lx.Dbri;
            }
            else
            {
                Sun4mMachine sun = model == "ss10"
                    ? new Sun4mSS10Machine(MediaFolder(typeof(Sun4mSS10Machine), "ss10_v2.25_rom"))
                    : new Sun4mSS20Machine(MediaFolder(typeof(Sun4mSS20Machine), "ss20_v2.25_rom"));
                machine = sun;
                dbri = sun.Dbri!;
            }
            line = new LineListener((Cs4215Codec)dbri.ChiDevice!);
            dbri.ChiDevice = line;
            return machine;
        }

        private static string MediaFolder(Type machineType, string prom)
        {
            return Path.GetDirectoryName(TestRoms.MachineRomFolder(machineType, prom))!;
        }

        // A tone of 400 Hz, a tenth of full scale.
        private sealed class Tone : IAudioInputSource
        {
            private int _next;

            public Tone(int rate)
            {
                SampleRate = rate;
            }

            public int SampleRate { get; }

            public bool TryRead(out float sample)
            {
                sample = (float)(0.1 * Math.Sin(2 * Math.PI * 400 * (_next++ % SampleRate) / SampleRate));
                return true;
            }
        }

        // Sits between the DBRI and the codec, and keeps time slots 1 to 4 of every frame in data mode.
        private sealed class LineListener : ISunChiDevice
        {
            private readonly List<uint> _played = new List<uint>();
            private readonly List<uint> _recorded = new List<uint>();
            private readonly List<double> _rates = new List<double>();
            private readonly List<int> _changes = new List<int>();
            private bool _wasControl;
            private double _rate;
            private int _tries;

            public LineListener(Cs4215Codec codec)
            {
                Codec = codec;
            }

            public Cs4215Codec Codec { get; }

            public void Clear()
            {
                _played.Clear();
                _recorded.Clear();
                _changes.Clear();
                _rates.Clear();
            }

            // Where in the recorded frames the codec came back from control mode.
            public List<int> TakeChanges() => new List<int>(_changes);

            public List<uint> TakeRecorded() => new List<uint>(_recorded);

            public bool TryGetClock(out int bitsPerFrame, out double frameRateHz)
            {
                bool runs = Codec.TryGetClock(out bitsPerFrame, out frameRateHz);
                _rate = runs ? frameRateHz : 0;
                return runs;
            }

            public void ExchangeFrame(int bitsPerFrame, ReadOnlySpan<byte> chidx, Span<byte> chidr)
            {
                Codec.ExchangeFrame(bitsPerFrame, chidx, chidr);
                if (!Codec.DataMode)
                {
                    _wasControl = true;
                    return;
                }
                if (_wasControl) _changes.Add(_recorded.Count);
                _wasControl = false;
                _played.Add(Word(chidx));
                _recorded.Add(Word(chidr));
                _rates.Add(_rate);
            }

            // Every byte of the file, one sample in every frame, at the right rate. Gives the frame after it.
            public int AssertPlayed(string what, byte[] file, int bytes, int channels, double rate, int from = 0)
            {
                int size = bytes * channels;
                int at = Find(file.AsSpan(0, Math.Min(file.Length, 40 * size)).ToArray(), bytes, channels, from);
                Assert.That(at, Is.GreaterThanOrEqualTo(0), $"{what}: the beginning of the file was not played ({_played.Count} frames)");
                int frames = file.Length / size;
                Assert.That(_played.Count - at, Is.GreaterThanOrEqualTo(frames), $"{what}: too few frames");
                for (int i = 0; i < frames; i++)
                {
                    if (!Same(at + i, file, i * size, bytes, channels))
                    {
                        Assert.Fail($"{what}: sample {i} of {frames} is {_played[at + i]:X8} on the line");
                    }
                    if (_rates[at + i] != rate)
                    {
                        Assert.Fail($"{what}: sample {i} went out at {_rates[at + i]} Hz, not {rate}");
                    }
                }
                TestContext.Out.WriteLine($"{what}: {frames} samples right, from frame {at}");
                return at + frames;
            }

            public int Find(byte[] start, int bytes, int channels, int from)
            {
                int size = bytes * channels;
                int frames = start.Length / size;
                for (int at = from; at + frames <= _played.Count; at++)
                {
                    int i = 0;
                    while (i < frames && Same(at + i, start, i * size, bytes, channels)) i++;
                    if (i == frames) return at;
                }
                return -1;
            }

            // Where in the recording the piece is that was played: both start at the first loud sample, and
            // the recording may go on longer than what the program read of it.
            public int PlaceOfPlayedIn(List<uint> recorded, int frames, int bytes)
            {
                uint mask = bytes == 1 ? 0xFF00_0000u : 0xFFFF_FFFFu;
                for (int start = 0; start + frames <= _played.Count; start++)
                {
                    // Silence proves nothing: begin where the line is moving.
                    if (((_played[start] ^ _played[start + 1]) & mask) == 0) continue;
                    for (int at = 0; at + frames <= recorded.Count; at++)
                    {
                        int i = 0;
                        while (i < frames && ((_played[start + i] ^ recorded[at + i]) & mask) == 0) i++;
                        if (i == frames) return at;
                    }
                    // The first moving sample may be the end of the silence before the recording.
                    if (++_tries > 2000) return -1;
                }
                return -1;
            }

            // The pieces of the recording that were played, for the text of a failed test.
            public string Pieces(List<uint> recorded, int bytes)
            {
                const int Sure = 64;
                uint mask = bytes == 1 ? 0xFF00_0000u : 0xFFFF_FFFFu;
                List<string> pieces = new List<string>();
                int from = 0;
                for (int start = 0; start + Sure <= _played.Count && pieces.Count < 40; start++)
                {
                    for (int at = from; at + Sure <= recorded.Count; at++)
                    {
                        int i = 0;
                        bool moves = false;
                        while (start + i < _played.Count && at + i < recorded.Count && ((_played[start + i] ^ recorded[at + i]) & mask) == 0)
                        {
                            moves |= i > 0 && ((_played[start + i] ^ _played[start]) & mask) != 0;
                            i++;
                        }
                        if (i < Sure || !moves) continue;
                        pieces.Add($"{i} from {at} played at {start}");
                        start += i - 1;
                        from = at + i;
                        break;
                    }
                }
                return string.Join(", ", pieces);
            }

            private bool Same(int frame, byte[] file, int place, int bytes, int channels)
            {
                uint word = _played[frame];
                for (int c = 0; c < channels; c++)
                {
                    int shift = c == 0 ? 24 : 8;
                    if ((byte)(word >> shift) != file[place]) return false;
                    if (bytes == 2 && (byte)(word >> (shift - 8)) != file[place + 1]) return false;
                    place += bytes;
                }
                return true;
            }

            private static uint Word(ReadOnlySpan<byte> line)
            {
                uint word = 0;
                for (int i = 0; i < 32; i++) word = (word << 1) | (line[i] & 1u);
                return word;
            }
        }
    }
}
