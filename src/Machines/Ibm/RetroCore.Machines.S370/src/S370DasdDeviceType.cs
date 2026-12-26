//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Devices.S370.Dasd;
using RetroIO.Storage.Ckd;

namespace RetroCore.Machines.S370
{
    /// <summary>Makes a new drive profile (each drive gets its own, since a profile has settable timing fields).</summary>
    /// <returns>A new profile.</returns>
    public delegate S370DasdProfile S370DasdProfileFactory();

    /// <summary>
    /// A count-key-data disk drive type of the device list (2311, 2314, 3330, 3330-11, 3340,
    /// 3350, 3350 on a 3830-2, 3375, 3380, 3390): one
    /// <see cref="S370Dasd"/> with a CKD image file mounted, clocked on the machine's scheduler.
    /// </summary>
    /// <remarks>
    /// <para>Entry text <c>TYPE:ADDRESS:IMAGE[:ACCESS]</c>, for example
    /// <c>3350:190:mvsres.350</c> or <c>3390:1A0:tk5res.390:ro</c>. ACCESS is <c>rw</c> (the
    /// default when left out) or <c>ro</c>; a read-only image is a pack with the write inhibit
    /// switch on, which the disk package models for the 3330 and the 3350 only and refuses for
    /// the others.</para>
    /// <para>A relative image path is taken from the machine's media folder
    /// (<see cref="RetroCorePaths.GetMachineMediaRoot(string)"/>, <c>Machines/S370/Media</c>);
    /// <c>%VAR%</c> names such as <c>%MACHINE_MEDIA%</c> are expanded first
    /// (<see cref="RetroCorePaths.BuildVariables(string)"/>), the same names the .ini scripts use.
    /// A file that does not exist is refused when the entry is read; a file that is not a CKD
    /// image of this drive's device type is refused when the device list is applied.</para>
    /// <para>Mounting raises the drive's not-ready-to-ready status (the disk package: device
    /// end on a 3330 and 3350, attention + device end + unit exception on a 3380), so the
    /// program sees that status once from every disk of the list, at its first TEST I/O or
    /// START I/O, or as an interruption.</para>
    /// <para>Besides the four, the older and smaller drives the disk package has profiles for
    /// (its README, "Drive profiles"): <c>3330-11</c> (on a 3880), <c>3340-35</c> and
    /// <c>3340-70</c> (on a 3880), <c>3375</c> (on a 3880), <c>2314</c> (its own storage
    /// control), <c>2311</c> (on a 2841), and <c>3350-3830</c>, a 3350 on a 3830 Model 2, the
    /// control unit TK5 and Hercules configurations name with <c>cu=3830</c>. The image must be
    /// of the same device type (an image made as 3330-11 for the <c>3330-11</c> entry, and so
    /// on); the 3330-11 and the 3350-3830 take <c>ro</c> as the 3330 and 3350 do.</para>
    /// </remarks>
    public sealed class S370DasdDeviceType : IS370DeviceType, IS370DeviceTypeValueCounts
    {
        /// <summary>Type name of the 3330 (on a 3830 Model 1).</summary>
        public const string Name3330 = "3330";

        /// <summary>Type name of the 3350 (on a 3880).</summary>
        public const string Name3350 = "3350";

        /// <summary>Type name of the 3380 (on a 3880).</summary>
        public const string Name3380 = "3380";

        /// <summary>Type name of the 3390 (on a 3990).</summary>
        public const string Name3390 = "3390";

        /// <summary>Type name of the 3330 Model 11 (on a 3880).</summary>
        public const string Name3330Model11 = "3330-11";

        /// <summary>Type name of the 3340 with the 35-megabyte data module (on a 3880).</summary>
        public const string Name3340Model35 = "3340-35";

        /// <summary>Type name of the 3340 with the 70-megabyte data module (on a 3880).</summary>
        public const string Name3340Model70 = "3340-70";

        /// <summary>Type name of the 3375 (on a 3880).</summary>
        public const string Name3375 = "3375";

        /// <summary>Type name of the 2314 (with its own storage control).</summary>
        public const string Name2314 = "2314";

        /// <summary>Type name of the 2311 (on a 2841).</summary>
        public const string Name2311 = "2311";

        /// <summary>Type name of the 3350 on a 3830 Model 2 storage control (TK5's <c>3350 cu=3830</c>).</summary>
        public const string Name3350On3830 = "3350-3830";

        /// <summary>Access value: the image may be written.</summary>
        public const string ReadWrite = "rw";

        /// <summary>Access value: the image is opened read-only (write inhibit switch on).</summary>
        public const string ReadOnly = "ro";

        /// <summary>The values a disk entry takes.</summary>
        public const string Declaration = "address:Device address (3 hex digits, such as 190):text"
            + ";image:Image file (CKD, a relative path is taken from the media folder):text"
            + ";access:Access (rw to read and write, ro for read-only):text";

        /// <summary>Makes the drive's profile.</summary>
        private readonly S370DasdProfileFactory _profile;

        /// <summary>The machine time the drive reads, the same the scheduler ticks carry.</summary>
        private readonly S370DasdClock _clock;

        /// <summary>The machine's media folder, for relative paths.</summary>
        private readonly string _mediaRoot;

        /// <summary>The <c>%VAR%</c> names of the machine, for expanding a path.</summary>
        private readonly IReadOnlyDictionary<string, string> _variables;

        /// <summary>Make the type.</summary>
        /// <param name="name">Its name, such as <c>3350</c>.</param>
        /// <param name="profile">Makes the drive's profile.</param>
        /// <param name="description">Plain-words description.</param>
        /// <param name="clock">The machine time in nanoseconds.</param>
        /// <param name="mediaRoot">The folder a relative image path is taken from.</param>
        /// <param name="variables">The <c>%VAR%</c> names a path may use.</param>
        public S370DasdDeviceType(string name, S370DasdProfileFactory profile, string description, S370DasdClock clock,
            string mediaRoot, IReadOnlyDictionary<string, string> variables)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(mediaRoot);
            ArgumentNullException.ThrowIfNull(variables);
            Name = name;
            Description = description;
            _profile = profile;
            _clock = clock;
            _mediaRoot = mediaRoot;
            _variables = variables;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string Description { get; }

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <summary>Register every disk type the disk package has a profile for.</summary>
        /// <param name="registry">The registry.</param>
        /// <param name="clock">The machine time in nanoseconds.</param>
        /// <param name="mediaRoot">The folder a relative image path is taken from.</param>
        /// <param name="variables">The <c>%VAR%</c> names a path may use.</param>
        public static void RegisterAll(S370DeviceRegistry registry, S370DasdClock clock, string mediaRoot, IReadOnlyDictionary<string, string> variables)
        {
            ArgumentNullException.ThrowIfNull(registry);
            registry.Register(new S370DasdDeviceType(Name3330, S370DasdProfile.Ibm3330,
                "IBM 3330 disk drive on a 3830 Model 1 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name3350, S370DasdProfile.Ibm3350,
                "IBM 3350 disk drive on a 3880 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name3380, S370DasdProfile.Ibm3380,
                "IBM 3380 disk drive on a 3880 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name3390, S370DasdProfile.Ibm3390,
                "IBM 3390 disk drive on a 3990 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name3330Model11, S370DasdProfile.Ibm3330Model11,
                "IBM 3330 Model 11 disk drive on a 3880 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name3340Model35, () => S370DasdProfile.Ibm3340(false),
                "IBM 3340 disk drive, 35 MB data module, on a 3880 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name3340Model70, () => S370DasdProfile.Ibm3340(true),
                "IBM 3340 disk drive, 70 MB data module, on a 3880 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name3375, S370DasdProfile.Ibm3375,
                "IBM 3375 disk drive on a 3880 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name2314, S370DasdProfile.Ibm2314,
                "IBM 2314 disk storage facility with its own storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name2311, S370DasdProfile.Ibm2311,
                "IBM 2311 disk drive on a 2841 storage control (CKD image)", clock, mediaRoot, variables));
            registry.Register(new S370DasdDeviceType(Name3350On3830, S370DasdProfile.Ibm3350On3830Model2,
                "IBM 3350 disk drive on a 3830 Model 2 storage control (CKD image)", clock, mediaRoot, variables));
        }

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count == 2 || count == 3;

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            if (entry.Parameters.Length < 2 || entry.Parameters[1].Length == 0)
            {
                error = "a disk needs an image file after the address, such as " + Name + ":190:volume." + Name + ".";
                return false;
            }

            string access = Access(entry);
            if (!string.Equals(access, ReadWrite, StringComparison.OrdinalIgnoreCase) && !string.Equals(access, ReadOnly, StringComparison.OrdinalIgnoreCase))
            {
                error = "the access must be rw or ro, not '" + access + "'.";
                return false;
            }

            string path = ResolvePath(entry.Parameters[1]);
            if (!File.Exists(path))
            {
                error = "the image file " + path + " does not exist.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <inheritdoc/>
        /// <exception cref="ArgumentException">The image is for another device type.</exception>
        /// <exception cref="NotSupportedException">A read-only image on a 3380 or 3390, or an image form the CKD reader does not read.</exception>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            bool writable = !string.Equals(Access(entry), ReadOnly, StringComparison.OrdinalIgnoreCase);
            string path = ResolvePath(entry.Parameters[1]);
            CkdImage image;
            try
            {
                image = CkdImage.Open(path, writable);
            }
            catch (EndOfStreamException ex)
            {
                // The stream's own message does not say which of a list of disks it is.
                throw new InvalidDataException("The disk image " + path + " (device " + entry.AddressText + ") ends too early: " + ex.Message, ex);
            }

            try
            {
                S370Dasd disk = new S370Dasd(_profile(), _clock);
                disk.Mount(image);
                return new S370InstalledDevice(entry, disk, null, disk, null, null, image);
            }
            catch
            {
                // The drive refused the image (wrong device type, read-only not modeled): close
                // the file again so nothing is left open.
                image.Dispose();
                throw;
            }
        }

        /// <summary>The full path of an image: <c>%VAR%</c> names expanded, a relative path taken from the media folder.</summary>
        /// <param name="text">The path as written in the entry.</param>
        /// <returns>The full path.</returns>
        public string ResolvePath(string text) => new S370HostFiles(_mediaRoot, _variables).Resolve(text);

        /// <summary>The access value, <see cref="ReadWrite"/> when the entry leaves it out.</summary>
        /// <param name="entry">The entry.</param>
        /// <returns>The access value.</returns>
        private static string Access(S370DeviceEntry entry) => entry.Parameters.Length > 2 ? entry.Parameters[2] : ReadWrite;
    }
}
