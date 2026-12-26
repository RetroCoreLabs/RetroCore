//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Devices.S370.Tape;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The 3420 magnetic tape unit type of the device list: one <see cref="S370TapeDrive"/> on a
    /// 3803 tape control, with an AWS or HET tape image mounted or none, clocked on the machine's
    /// scheduler (motion commands give device end from its clock).
    /// </summary>
    /// <remarks>
    /// <para>Entry text <c>3420:ADDRESS[:IMAGE[:ACCESS[:MODEL[:CONTROL]]]]</c>, for example
    /// <c>3420:480</c> (no tape mounted), <c>3420:480:work.aws</c> or
    /// <c>3420:480:dist.het:ro:6</c>. IMAGE is a file or <c>*</c> for no tape (the unit is then
    /// not ready); ACCESS is <c>rw</c> (default) or <c>ro</c>, a reel without a write enable ring
    /// (file protected); MODEL is 3 to 8 (GA32-0021-1 Figure 1), 8 when left out - a chosen
    /// default.</para>
    /// <para>CONTROL names the 3803 the unit hangs on: <c>-</c> (the default) gives the unit a 3803
    /// of its own; units of the list with the same name share one 3803 (up to eight units,
    /// GA32-0021-1 page 9; the tape package README, "Shared 3803"), so the control's busy and
    /// Control Unit End rules work between them. Units sharing a control must be on the same
    /// channel.</para>
    /// <para>A relative path is taken from the machine's media folder (<see cref="S370HostFiles"/>).
    /// A file that does not exist is refused when the entry is read; a file the image reader
    /// refuses is refused when the list is applied.</para>
    /// </remarks>
    public sealed class S370TapeDeviceType : IS370DeviceType, IS370DeviceTypeValueCounts, IS370DeviceListBuild
    {
        /// <summary>Type name.</summary>
        public const string TypeName = "3420";

        /// <summary>Access value: the tape may be written (write enable ring in).</summary>
        public const string ReadWrite = "rw";

        /// <summary>Access value: file protected (no write enable ring).</summary>
        public const string ReadOnly = "ro";

        /// <summary>The model when the entry leaves it out: 8. A chosen default.</summary>
        public const string DefaultModel = "8";

        /// <summary>The values a tape entry takes.</summary>
        public const string Declaration = "address:Device address (3 hex digits, such as 480):text"
            + ";image:Tape image (AWS or HET file, * for no tape mounted):text"
            + ";access:Access (rw, or ro for a reel without a write enable ring):text"
            + ";model:3420 model (3 to 8):int:3:8"
            + ";control:Shared 3803 control (a name - units with the same name share one 3803 - or - for a control of its own):text";

        /// <summary>The machine time the drive reads.</summary>
        private readonly S370TapeClock _clock;

        /// <summary>How file fields become full paths.</summary>
        private readonly S370HostFiles _files;

        /// <summary>The named tape controls of the device list being built.</summary>
        private readonly S370TapeControlGroups _groups;

        /// <summary>Make the type, with a control table of its own.</summary>
        /// <param name="clock">The machine time in nanoseconds, the same the scheduler ticks carry.</param>
        /// <param name="files">How file fields become full paths.</param>
        public S370TapeDeviceType(S370TapeClock clock, S370HostFiles files)
            : this(clock, files, new S370TapeControlGroups())
        {
        }

        /// <summary>Make the type.</summary>
        /// <param name="clock">The machine time in nanoseconds, the same the scheduler ticks carry.</param>
        /// <param name="files">How file fields become full paths.</param>
        /// <param name="groups">The named tape controls, shared with the 2401 type of the same machine.</param>
        public S370TapeDeviceType(S370TapeClock clock, S370HostFiles files, S370TapeControlGroups groups)
        {
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(groups);
            _clock = clock;
            _files = files;
            _groups = groups;
        }

        /// <inheritdoc/>
        public string Name => TypeName;

        /// <inheritdoc/>
        public string Description => "IBM 3420 magnetic tape unit on a 3803 tape control (AWS or HET tape image)";

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <summary>Register the tape types (3420 and 2401) with one shared table of named controls.</summary>
        /// <param name="registry">The registry.</param>
        /// <param name="clock">The machine time in nanoseconds.</param>
        /// <param name="files">How file fields become full paths.</param>
        public static void RegisterAll(S370DeviceRegistry registry, S370TapeClock clock, S370HostFiles files)
        {
            ArgumentNullException.ThrowIfNull(registry);
            S370TapeControlGroups groups = new S370TapeControlGroups();
            registry.Register(new S370TapeDeviceType(clock, files, groups));
            registry.Register(new S370Tape2401DeviceType(clock, files, groups));
        }

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count >= 1 && count <= 5;

        /// <inheritdoc/>
        public void BeginDeviceList() => _groups.Clear();

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            if (!S370TapeControlGroups.CheckAccess(entry, out error)) return false;
            return _files.CheckInput(entry.ValueOr(1, S370HostFiles.NoFile), out error);
        }

        /// <inheritdoc/>
        /// <exception cref="ArgumentException">The named control is a 2803/2804 or on another channel.</exception>
        /// <exception cref="InvalidOperationException">A ninth unit on one control.</exception>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            string name = entry.ValueOr(4, S370TapeControlGroups.OwnControl);
            S370TapeControl control = _groups.Find(name, entry) ?? new S370TapeControl();
            S370TapeDrive drive = new S370TapeDrive(Profile(int.Parse(entry.ValueOr(3, DefaultModel), NumberStyles.None, CultureInfo.InvariantCulture)), _clock, control);
            _groups.Remember(name, entry, control);
            return S370TapeControlGroups.Mount(entry, drive, _files);
        }

        /// <summary>The drive profile of a 3420 model.</summary>
        /// <param name="model">3 to 8.</param>
        /// <returns>The profile.</returns>
        private static S370TapeProfile Profile(int model) => model switch
        {
            3 => S370TapeProfile.Ibm3420Model3(),
            4 => S370TapeProfile.Ibm3420Model4(),
            5 => S370TapeProfile.Ibm3420Model5(),
            6 => S370TapeProfile.Ibm3420Model6(),
            7 => S370TapeProfile.Ibm3420Model7(),
            _ => S370TapeProfile.Ibm3420Model8(),
        };
    }

    /// <summary>
    /// The IBM 2401 magnetic tape unit type of the device list: one <see cref="S370TapeDrive"/>
    /// with a 2401 profile on a 2803 or 2804 tape control (A22-6866-4; the tape package README,
    /// "IBM 2401 on a 2803 / 2804"), device type X'2401'.
    /// </summary>
    /// <remarks>
    /// <para>Entry text <c>2401:ADDRESS[:IMAGE[:ACCESS[:MODEL[:CONTROL[:CONTROLMODEL[:FEATURES]]]]]]</c>,
    /// for example <c>2401:180</c>, <c>2401:180:old.aws:ro:3</c> or
    /// <c>2401:181:*:rw:4D:A:2803-2</c>.</para>
    /// <para>MODEL: <c>1</c> to <c>6</c> (A22-6866-4 Figure 12 page 9: 1-3 record 800 BPI NRZI,
    /// 4-6 1600 BPI phase encoded); <c>4D</c>, <c>5D</c>, <c>6D</c> a Model 4-6 with the dual
    /// density feature (also 800 BPI, page 20); <c>1S</c>, <c>2S</c>, <c>3S</c> a Model 1-3 with
    /// the seven-track head (Figure 24 page 27). Left out: <c>6</c> - a chosen default, the
    /// fastest nine-track model, as the 3420 defaults to its Model 8.</para>
    /// <para>CONTROL: as for the 3420, <c>-</c> for a control of its own, or a name the units
    /// sharing one control give. CONTROLMODEL: <c>2803-1</c>, <c>2803-2</c> (default),
    /// <c>2804-1</c> or <c>2804-2</c>; a Model 1 control takes 2401 Models 1-3 only (page 10).
    /// FEATURES: <c>none</c> (default), <c>7track</c> (the seven-track feature) or
    /// <c>7track+conv</c> (with the data conversion feature, page 18). The first entry of a
    /// shared control decides its model and features; a later entry that names others is
    /// refused. A seven-track unit needs a control with the seven-track feature (page 21).</para>
    /// <para>A 2804's second channel interface is not offered by the device list.</para>
    /// </remarks>
    public sealed class S370Tape2401DeviceType : IS370DeviceType, IS370DeviceTypeValueCounts, IS370DeviceListBuild
    {
        /// <summary>Type name.</summary>
        public const string TypeName = "2401";

        /// <summary>The model when the entry leaves it out: 6. A chosen default.</summary>
        public const string DefaultModel = "6";

        /// <summary>Control model value: 2803 Model 1 (NRZI only).</summary>
        public const string Control2803Model1 = "2803-1";

        /// <summary>Control model value: 2803 Model 2 (phase encoded), the default.</summary>
        public const string Control2803Model2 = "2803-2";

        /// <summary>Control model value: 2804 Model 1 (NRZI only, simultaneous read-while-write).</summary>
        public const string Control2804Model1 = "2804-1";

        /// <summary>Control model value: 2804 Model 2 (phase encoded, simultaneous read-while-write).</summary>
        public const string Control2804Model2 = "2804-2";

        /// <summary>Features value: none.</summary>
        public const string FeaturesNone = "none";

        /// <summary>Features value: the seven-track feature.</summary>
        public const string FeaturesSevenTrack = "7track";

        /// <summary>Features value: the seven-track feature with the data conversion feature.</summary>
        public const string FeaturesSevenTrackConverter = "7track+conv";

        /// <summary>The values a 2401 entry takes.</summary>
        public const string Declaration = "address:Device address (3 hex digits, such as 180):text"
            + ";image:Tape image (AWS or HET file, * for no tape mounted):text"
            + ";access:Access (rw, or ro for a reel without a write enable ring):text"
            + ";model:2401 model (1 to 6, 4D-6D dual density, 1S-3S seven-track):text"
            + ";control:Shared tape control (a name - units with the same name share one control - or - for a control of its own):text"
            + ";controlmodel:Tape control (2803-1, 2803-2, 2804-1 or 2804-2):text"
            + ";features:Control features (none, 7track, or 7track+conv with the data converter):text";

        /// <summary>The machine time the drive reads.</summary>
        private readonly S370TapeClock _clock;

        /// <summary>How file fields become full paths.</summary>
        private readonly S370HostFiles _files;

        /// <summary>The named tape controls of the device list being built.</summary>
        private readonly S370TapeControlGroups _groups;

        /// <summary>Make the type.</summary>
        /// <param name="clock">The machine time in nanoseconds, the same the scheduler ticks carry.</param>
        /// <param name="files">How file fields become full paths.</param>
        /// <param name="groups">The named tape controls, shared with the 3420 type of the same machine.</param>
        public S370Tape2401DeviceType(S370TapeClock clock, S370HostFiles files, S370TapeControlGroups groups)
        {
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(groups);
            _clock = clock;
            _files = files;
            _groups = groups;
        }

        /// <inheritdoc/>
        public string Name => TypeName;

        /// <inheritdoc/>
        public string Description => "IBM 2401 magnetic tape unit on a 2803 or 2804 tape control (AWS or HET tape image)";

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count >= 1 && count <= 7;

        /// <inheritdoc/>
        public void BeginDeviceList() => _groups.Clear();

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            if (!S370TapeControlGroups.CheckAccess(entry, out error)) return false;
            if (!TryProfile(entry.ValueOr(3, DefaultModel), out _, out error)) return false;
            if (!TryControlModel(entry.ValueOr(5, Control2803Model2), out _, out error)) return false;
            if (!TryFeatures(entry.ValueOr(6, FeaturesNone), out _, out _, out error)) return false;
            return _files.CheckInput(entry.ValueOr(1, S370HostFiles.NoFile), out error);
        }

        /// <inheritdoc/>
        /// <exception cref="ArgumentException">The model does not go on the control (A22-6866-4 page 10), or the named control differs.</exception>
        /// <exception cref="InvalidOperationException">A ninth unit on one control.</exception>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            TryProfile(entry.ValueOr(3, DefaultModel), out S370TapeProfile? profile, out _);
            TryControlModel(entry.ValueOr(5, Control2803Model2), out S370TapeControlModel model, out _);
            TryFeatures(entry.ValueOr(6, FeaturesNone), out bool sevenTrack, out bool converter, out _);
            string name = entry.ValueOr(4, S370TapeControlGroups.OwnControl);
            S370TapeControl? control = _groups.Find(name, entry);
            if (control == null)
            {
                control = new S370TapeControl(model, sevenTrack, converter);
            }
            else if (control.Model != model || control.SevenTrackFeature != sevenTrack || control.DataConverterFeature != converter)
            {
                throw new ArgumentException("Tape control '" + name + "' was made as " + control.Model + (control.SevenTrackFeature ? " with the seven-track feature" : string.Empty)
                    + (control.DataConverterFeature ? " and the data converter" : string.Empty) + "; the entry at " + entry.AddressText + " names another control model or other features.");
            }

            S370TapeDrive drive = new S370TapeDrive(profile!, _clock, control);
            _groups.Remember(name, entry, control);
            return S370TapeControlGroups.Mount(entry, drive, _files);
        }

        /// <summary>Read a model value.</summary>
        /// <param name="text">1-6, 4D-6D or 1S-3S.</param>
        /// <param name="profile">The profile, when the value is good.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when the value is good.</returns>
        private static bool TryProfile(string text, out S370TapeProfile? profile, out string error)
        {
            string t = (text ?? string.Empty).Trim().ToUpperInvariant();
            profile = null;
            error = "the 2401 model must be 1 to 6, 4D to 6D (dual density) or 1S to 3S (seven-track), not '" + text + "'.";
            if (t.Length == 0 || t.Length > 2 || t[0] < '1' || t[0] > '6') return false;
            int model = t[0] - '0';
            if (t.Length == 1)
            {
                profile = S370TapeProfile.Ibm2401(model);
            }
            else if (t[1] == 'D' && model >= 4)
            {
                profile = S370TapeProfile.Ibm2401(model, dualDensity: true);
            }
            else if (t[1] == 'S' && model <= 3)
            {
                profile = S370TapeProfile.Ibm2401SevenTrack(model);
            }
            else
            {
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>Read a control model value.</summary>
        /// <param name="text">2803-1, 2803-2, 2804-1 or 2804-2.</param>
        /// <param name="model">The control model.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when the value is good.</returns>
        private static bool TryControlModel(string text, out S370TapeControlModel model, out string error)
        {
            string t = (text ?? string.Empty).Trim();
            error = string.Empty;
            model = S370TapeControlModel.Ibm2803Model2;
            if (t == Control2803Model1) model = S370TapeControlModel.Ibm2803Model1;
            else if (t == Control2803Model2) model = S370TapeControlModel.Ibm2803Model2;
            else if (t == Control2804Model1) model = S370TapeControlModel.Ibm2804Model1;
            else if (t == Control2804Model2) model = S370TapeControlModel.Ibm2804Model2;
            else
            {
                error = "the tape control must be 2803-1, 2803-2, 2804-1 or 2804-2, not '" + text + "'.";
                return false;
            }

            return true;
        }

        /// <summary>Read a features value.</summary>
        /// <param name="text">none, 7track or 7track+conv.</param>
        /// <param name="sevenTrack">The seven-track feature.</param>
        /// <param name="converter">The data conversion feature.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when the value is good.</returns>
        private static bool TryFeatures(string text, out bool sevenTrack, out bool converter, out string error)
        {
            string t = (text ?? string.Empty).Trim();
            sevenTrack = string.Equals(t, FeaturesSevenTrack, StringComparison.OrdinalIgnoreCase) || string.Equals(t, FeaturesSevenTrackConverter, StringComparison.OrdinalIgnoreCase);
            converter = string.Equals(t, FeaturesSevenTrackConverter, StringComparison.OrdinalIgnoreCase);
            if (sevenTrack || string.Equals(t, FeaturesNone, StringComparison.OrdinalIgnoreCase))
            {
                error = string.Empty;
                return true;
            }

            error = "the control features must be none, 7track or 7track+conv, not '" + text + "'.";
            return false;
        }
    }

    /// <summary>
    /// The named tape controls of one device list: units whose entries give the same control
    /// name share one <see cref="S370TapeControl"/> (the tape package README, "Shared 3803").
    /// Cleared when the machine starts building a device list
    /// (<see cref="IS370DeviceListBuild.BeginDeviceList"/>), so a list built again gets new
    /// controls with only its own units on them.
    /// </summary>
    public sealed class S370TapeControlGroups
    {
        /// <summary>The control value that means a control of the unit's own.</summary>
        public const string OwnControl = "-";

        /// <summary>The controls by name, without regard to case.</summary>
        private readonly Dictionary<string, S370TapeControl> _controls = new Dictionary<string, S370TapeControl>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The channel of each named control.</summary>
        private readonly Dictionary<string, int> _channels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Forget every named control.</summary>
        public void Clear()
        {
            _controls.Clear();
            _channels.Clear();
        }

        /// <summary>The control already made under a name, or null.</summary>
        /// <param name="name">The control name, or <see cref="OwnControl"/>.</param>
        /// <param name="entry">The entry that asks (its channel must be the control's).</param>
        /// <returns>The control, or null when the unit gets a new one.</returns>
        /// <exception cref="ArgumentException">The control is on another channel.</exception>
        public S370TapeControl? Find(string name, S370DeviceEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            if (IsOwn(name) || !_controls.TryGetValue(name, out S370TapeControl? control)) return null;
            if (_channels[name] != entry.Channel)
            {
                throw new ArgumentException("Tape control '" + name + "' is on channel " + _channels[name].ToString("X", CultureInfo.InvariantCulture)
                    + "; the unit at " + entry.AddressText + " is on another channel. Units sharing a control must be on the same channel.");
            }

            return control;
        }

        /// <summary>Remember a control under its name (nothing for <see cref="OwnControl"/>).</summary>
        /// <param name="name">The control name.</param>
        /// <param name="entry">The entry whose unit is on it.</param>
        /// <param name="control">The control.</param>
        public void Remember(string name, S370DeviceEntry entry, S370TapeControl control)
        {
            ArgumentNullException.ThrowIfNull(entry);
            if (IsOwn(name) || _controls.ContainsKey(name)) return;
            _controls.Add(name, control);
            _channels.Add(name, entry.Channel);
        }

        /// <summary>Check the access value (index 2).</summary>
        /// <param name="entry">The entry.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when it is rw or ro.</returns>
        internal static bool CheckAccess(S370DeviceEntry entry, out string error)
        {
            string access = entry.ValueOr(2, S370TapeDeviceType.ReadWrite);
            if (!string.Equals(access, S370TapeDeviceType.ReadWrite, StringComparison.OrdinalIgnoreCase) && !string.Equals(access, S370TapeDeviceType.ReadOnly, StringComparison.OrdinalIgnoreCase))
            {
                error = "the access must be rw or ro, not '" + access + "'.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>Mount the entry's image (index 1) on the drive, or none.</summary>
        /// <param name="entry">The entry.</param>
        /// <param name="drive">The drive.</param>
        /// <param name="files">How file fields become full paths.</param>
        /// <returns>The installed device.</returns>
        internal static S370InstalledDevice Mount(S370DeviceEntry entry, S370TapeDrive drive, S370HostFiles files)
        {
            string image = entry.ValueOr(1, S370HostFiles.NoFile);
            if (S370HostFiles.IsNone(image))
            {
                // No reel: the unit stays not ready (intervention required) until one is mounted.
                return new S370InstalledDevice(entry, drive, null, drive, null, null, null);
            }

            bool writable = !string.Equals(entry.ValueOr(2, S370TapeDeviceType.ReadWrite), S370TapeDeviceType.ReadOnly, StringComparison.OrdinalIgnoreCase);
            AwsTapeImage tape = AwsTapeImage.Open(files.Resolve(image), writable);
            drive.Load(tape);

            // The drive does not close the image; the machine does when the device goes away.
            return new S370InstalledDevice(entry, drive, null, drive, null, null, tape);
        }

        /// <summary>True for the value that means a control of the unit's own.</summary>
        /// <param name="name">The control value.</param>
        /// <returns>True for <see cref="OwnControl"/> or an empty value.</returns>
        private static bool IsOwn(string name) => string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), OwnControl, StringComparison.Ordinal);
    }
}
