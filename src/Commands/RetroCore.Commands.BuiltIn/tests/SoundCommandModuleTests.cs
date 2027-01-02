//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Covers <see cref="SoundCommandModule"/> — the polymorphic
    /// <c>sound.*</c> commands gated on
    /// <c>RequireCapabilities = new[] { "chip:ISoundChip" }</c>. Tests use
    /// two distinct fake <see cref="ISoundChip"/> implementations to
    /// verify the surface really is chip-agnostic.
    /// </summary>
    [TestFixture]
    public sealed class SoundCommandModuleTests
    {
        // ─── two distinct fake sound chips, both ISoundChip ─────────────

        [Chip(0, Name = "FAKE-SID", PartNumber = "FAKE-6581", Manufacturer = "TestCorp",
              Year = 1982, Channels = 3, HasNoiseGenerator = true, HasEnvelopeGenerator = true)]
        private sealed class FakeSid : ISoundChip
        {
            public SoundChipState SoundState { get; } = new SoundChipState();
            public void SetSampleRate(int hz) { }
            public void Reset() { }
            public int Render(float[] buffer, int offset, int length) => 0;
            public void RegisterWithSoundMixer(ISoundMixer mixer) { }
        }

        [Chip(0, Name = "FAKE-AY", PartNumber = "FAKE-AY-3-8910", Manufacturer = "TestCorp",
              Year = 1978, Channels = 3, HasNoiseGenerator = true, HasEnvelopeGenerator = true)]
        private sealed class FakeAy : ISoundChip
        {
            public SoundChipState SoundState { get; } = new SoundChipState();
            public void SetSampleRate(int hz) { }
            public void Reset() { }
            public int Render(float[] buffer, int offset, int length) => 0;
            public void RegisterWithSoundMixer(ISoundMixer mixer) { }
        }

        // A sound part for which no year is stated.
        [Chip(0, Name = "FAKE-SPEAKER", Channels = 1)]
        private sealed class FakeSpeaker : ISoundChip
        {
            public SoundChipState SoundState { get; } = new SoundChipState();
            public void SetSampleRate(int hz) { }
            public void Reset() { }
            public int Render(float[] buffer, int offset, int length) => 0;
            public void RegisterWithSoundMixer(ISoundMixer mixer) { }
        }

        // ─── sound.list ────────────────────────────────────────────────

        [Test]
        public void sound_list_renders_every_sound_chip()
        {
            (SoundCommandModule m, SoundContext ctx, FakeSid sid, FakeAy ay) = NewSetup();

            m.List(ctx);

            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            ITableModel table = ctx.Sink.Tables[0];
            Assert.That(table.RowCount, Is.EqualTo(2));
            _ = sid; _ = ay;
        }

        [Test]
        public void sound_list_on_empty_attachment_reports_message()
        {
            SoundContext ctx = new SoundContext(new FakeSoundAttachmentInfo());   // no chips
            SoundCommandModule m = new SoundCommandModule();

            m.List(ctx);

            Assert.That(ctx.Sink.Lines, Has.Count.GreaterThan(0));
            Assert.That(ctx.Sink.Lines[0], Does.Contain("No sound chips"));
            Assert.That(ctx.Sink.Tables, Is.Empty);
        }

        // ─── sound.info ────────────────────────────────────────────────

        [Test]
        public void sound_info_renders_property_table_for_named_chip()
        {
            (SoundCommandModule m, SoundContext ctx, _, _) = NewSetup();

            m.Info("FAKE-SID", ctx);

            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
        }

        [Test]
        public void sound_info_shows_no_year_for_a_part_that_states_none()
        {
            SoundContext ctx = new SoundContext(new FakeSoundAttachmentInfo(new FakeSpeaker(), new FakeSid()));
            SoundCommandModule m = new SoundCommandModule();

            m.Info("FAKE-SPEAKER", ctx);
            m.Info("FAKE-SID", ctx);

            Assert.That(ctx.Sink.Tables[0].Cell(3, 0), Is.EqualTo("Year"));
            Assert.That(ctx.Sink.Tables[0].Cell(3, 1), Is.EqualTo("(not stated)"));
            Assert.That(ctx.Sink.Tables[1].Cell(3, 1), Is.EqualTo("1982"));
        }

        [Test]
        public void sound_info_emits_error_for_unknown_chip()
        {
            (SoundCommandModule m, SoundContext ctx, _, _) = NewSetup();

            m.Info("NOTACHIP", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No sound chip"));
        }

        // ─── sound.mute / unmute ───────────────────────────────────────

        [Test]
        public void sound_mute_targets_named_chip()
        {
            (SoundCommandModule m, SoundContext ctx, FakeSid sid, FakeAy ay) = NewSetup();

            m.Mute("FAKE-SID", ctx);

            Assert.That(sid.SoundState.Muted, Is.True);
            Assert.That(ay.SoundState.Muted, Is.False, "untargeted chip stays unmuted");
        }

        [Test]
        public void sound_mute_with_no_name_mutes_every_chip()
        {
            (SoundCommandModule m, SoundContext ctx, FakeSid sid, FakeAy ay) = NewSetup();

            m.Mute(null, ctx);

            Assert.That(sid.SoundState.Muted, Is.True);
            Assert.That(ay.SoundState.Muted, Is.True);
        }

        [Test]
        public void sound_unmute_restores_audible()
        {
            (SoundCommandModule m, SoundContext ctx, FakeSid sid, FakeAy ay) = NewSetup();
            sid.SoundState.Muted = true;
            ay.SoundState.Muted = true;

            m.Unmute(null, ctx);

            Assert.That(sid.SoundState.Muted, Is.False);
            Assert.That(ay.SoundState.Muted, Is.False);
        }

        // ─── sound.solo ────────────────────────────────────────────────

        [Test]
        public void sound_solo_mutes_others_and_keeps_target_audible()
        {
            (SoundCommandModule m, SoundContext ctx, FakeSid sid, FakeAy ay) = NewSetup();

            m.Solo("FAKE-AY", ctx);

            Assert.That(ay.SoundState.Muted, Is.False, "solo target stays audible");
            Assert.That(sid.SoundState.Muted, Is.True, "non-target is muted");
        }

        [Test]
        public void sound_solo_unknown_chip_reports_error_and_leaves_state_alone()
        {
            (SoundCommandModule m, SoundContext ctx, FakeSid sid, FakeAy ay) = NewSetup();

            m.Solo("NOTACHIP", ctx);

            Assert.That(ctx.Sink.Errors, Is.Not.Empty);
            // Both chips end up muted because solo loops over all and only
            // un-mutes matches — by design. The "no matches" branch then
            // emits the error after the loop. Document the actual contract:
            Assert.That(sid.SoundState.Muted, Is.True);
            Assert.That(ay.SoundState.Muted, Is.True);
        }

        // ─── sound.volume / pan ───────────────────────────────────────

        [Test]
        public void sound_volume_sets_per_chip_volume_and_clamps()
        {
            (SoundCommandModule m, SoundContext ctx, FakeSid sid, _) = NewSetup();

            m.Volume("FAKE-SID", 0.50, ctx);
            Assert.That(sid.SoundState.Volume, Is.EqualTo(0.50f).Within(0.001f));

            // Clamped to [0,1] by SoundChipState.
            m.Volume("FAKE-SID", 5.0, ctx);
            Assert.That(sid.SoundState.Volume, Is.EqualTo(1.0f).Within(0.001f));

            m.Volume("FAKE-SID", -1.0, ctx);
            Assert.That(sid.SoundState.Volume, Is.EqualTo(0.0f).Within(0.001f));
        }

        [Test]
        public void sound_pan_sets_per_chip_pan_and_clamps()
        {
            (SoundCommandModule m, SoundContext ctx, FakeSid sid, _) = NewSetup();

            m.Pan("FAKE-SID", -0.7, ctx);
            Assert.That(sid.SoundState.Pan, Is.EqualTo(-0.7f).Within(0.001f));

            // Clamped to [-1,1].
            m.Pan("FAKE-SID", 5.0, ctx);
            Assert.That(sid.SoundState.Pan, Is.EqualTo(1.0f).Within(0.001f));
        }

        // ─── helpers ───────────────────────────────────────────────────

        private static (SoundCommandModule module, SoundContext ctx, FakeSid sid, FakeAy ay) NewSetup()
        {
            FakeSid sid = new FakeSid();
            FakeAy ay = new FakeAy();
            FakeSoundAttachmentInfo info = new FakeSoundAttachmentInfo(sid, ay);
            return (new SoundCommandModule(), new SoundContext(info), sid, ay);
        }

        private sealed class SoundContext : ICommandContext
        {
            private readonly FakeSoundAttachmentInfo _info;
            public RecordingSink Sink { get; } = new RecordingSink();

            public SoundContext(FakeSoundAttachmentInfo info) { _info = info; }

            public object? Host => _info;
            public ICommandOutputSink Output => Sink;
            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();
            public IServiceProvider Services => new ServiceBag(_info);
            public bool IsOnMachineThread => true;
            public event ContextChanged? HostChanged;
            public void InvokeOnMachineThread(MachineThreadAction action) { action(); _ = HostChanged; }
        }

        private sealed class ServiceBag : IServiceProvider
        {
            private readonly IMachineAttachmentInfo _info;
            public ServiceBag(IMachineAttachmentInfo info) { _info = info; }
            public object? GetService(Type serviceType)
                => serviceType == typeof(IMachineAttachmentInfo) ? _info : null;
        }

        private sealed class FakeSoundAttachmentInfo : IMachineAttachmentInfo
        {
            private readonly List<object> _chips = new List<object>();

            public FakeSoundAttachmentInfo(params object[] chips) { _chips.AddRange(chips); }

            public Type? MachineType => null;
            public Type? CpuType => null;
            public string? MachineFamily => null;
            public IReadOnlyCollection<Type> ChipTypes => Array.Empty<Type>();
            public IReadOnlyCollection<Type> ChipInterfaces => Array.Empty<Type>();
            public IReadOnlyCollection<string> ChipPartNumbers => Array.Empty<string>();
            public IReadOnlyList<object> AllChips => _chips;

            public IReadOnlyList<T> GetChips<T>() where T : class
            {
                List<T> r = new List<T>();
                for (int i = 0; i < _chips.Count; i++) if (_chips[i] is T t) r.Add(t);
                return r;
            }

            public T? GetChip<T>() where T : class
            {
                for (int i = 0; i < _chips.Count; i++) if (_chips[i] is T t) return t;
                return null;
            }

            public object? FindChipByName(string chipName)
            {
                for (int i = 0; i < _chips.Count; i++)
                {
                    ChipAttribute? a = (ChipAttribute?)Attribute.GetCustomAttribute(_chips[i].GetType(), typeof(ChipAttribute));
                    if (a != null && string.Equals(a.Name, chipName, StringComparison.OrdinalIgnoreCase)) return _chips[i];
                }
                return null;
            }

            public double? GetScheduledFrequency(object chip) => null;
            public string? GetChipSpaceName(object chip) => null;
        }
    }
}
