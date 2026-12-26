//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

using RetroCore.Abstractions.Machines;
using RetroCore.Media.Catalogue;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The shipped online sources name machines by id, so a mistyped or renamed id leaves a
    /// machine with no sites and nothing else fails; this checks the ids against the machines the
    /// app ships.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: the site links "move into shipped JSON". While they were attributes on
    /// the machine classes the compiler tied each one to its class; in the JSON only this test
    /// does. It lives here because this project's output folder holds every machine package the
    /// app ships.
    /// </para>
    /// Two rules:
    ///  - every id the JSON names is the <c>Id</c> of a concrete <c>[Machine]</c> class.
    ///  - in a machine package where any class has sources, every concrete <c>[Machine]</c> class
    ///    has them, so a new variant is not added without its sites; a package where that is not
    ///    so on purpose is listed in <see cref="s_partOfThePackage"/> with the reason.
    /// </remarks>
    [TestFixture]
    public sealed class ShippedOnlineSourcesCoverageTests
    {
        private const string MachinePackagePrefix = "RetroCore.Machines.";

        // The current name root of machine packages (the PC/XT since 2026-11-19).
        private const string NewMachinePackagePrefix = "RetroCore.Machines.";

        /// <summary>
        /// Packages where only some machines have sources on purpose, each with the reason.
        /// </summary>
        private static readonly Dictionary<string, string> s_partOfThePackage = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // The one source is four BlueSCSI disk images made for the SPARCstation LX (Solaris 2.6
            // and 7, OpenBSD 5.2, Debian Etch; measured 2026-10-31). Whether they boot on the SS5,
            // SS4, SS10, SS20 or Classic has not been measured, so those machines are not given them.
            { "Sun4m", "the disk images found are the SPARCstation LX's own" },

            // The one source is a NetBSD SCSI disk image. The Sun-2/50 has no SCSI slot (its SCSI
            // board is on the Multibus model only), so it has nothing to mount it on; measured
            // 2026-11-01 by Sun2OnlineMediaSourceTests.
            { "Sun2", "the Sun-2/50 has no SCSI slot for the NetBSD disk image" },
        };

        [Test]
        public void EveryMachineIdInTheShippedSources_IsAMachineTheAppShips()
        {
            Dictionary<string, string> packageOf = ShippedMachineIds();
            Assert.That(packageOf.Count, Is.GreaterThan(20), "the machine packages were found next to the tests");
            ShippedOnlineSources shipped = ShippedOnlineSources.LoadShipped();
            List<string> unknown = new List<string>();
            for (int i = 0; i < shipped.MachineIds.Count; i++)
            {
                if (!packageOf.ContainsKey(shipped.MachineIds[i]))
                {
                    unknown.Add(shipped.MachineIds[i]);
                }
            }

            Assert.That(unknown, Is.Empty, "ids in Sources/online-sources.json that no [Machine] class has");
        }

        [Test]
        public void InAPackageWithSources_EveryMachineClassHasThem()
        {
            Dictionary<string, string> packageOf = ShippedMachineIds();
            ShippedOnlineSources shipped = ShippedOnlineSources.LoadShipped();
            HashSet<string> packagesWithSources = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < shipped.MachineIds.Count; i++)
            {
                if (packageOf.TryGetValue(shipped.MachineIds[i], out string? package))
                {
                    packagesWithSources.Add(package);
                }
            }
            List<string> missing = new List<string>();
            Dictionary<string, string>.Enumerator e = packageOf.GetEnumerator();
            while (e.MoveNext())
            {
                if (packagesWithSources.Contains(e.Current.Value) && !s_partOfThePackage.ContainsKey(e.Current.Value) && !shipped.Names(e.Current.Key))
                {
                    missing.Add(e.Current.Value + ": " + e.Current.Key);
                }
            }

            // 13 when the list moved into online-sources.json; 14 later on 2026-11-01, when the
            // PC/XT package got the IRATA and VTDA PC floppy folders; 15 when the Sun2 package
            // got the NetBSD disk.
            Assert.That(packagesWithSources.Count, Is.EqualTo(15), "the machine packages with sources on 2026-11-01");
            Assert.That(missing, Is.Empty, "machine classes without sources in a package whose other classes have them");
        }

        /// <summary>
        /// Every concrete <c>[Machine]</c> id in the machine packages beside this test assembly.
        /// </summary>
        /// <returns>
        /// The package name for each id.
        /// </returns>
        private static Dictionary<string, string> ShippedMachineIds()
        {
            Dictionary<string, string> packageOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] oldRoot = Directory.GetFiles(TestContext.CurrentContext.TestDirectory, MachinePackagePrefix + "*.dll");
            string[] newRoot = Directory.GetFiles(TestContext.CurrentContext.TestDirectory, NewMachinePackagePrefix + "*.dll");
            string[] files = new string[oldRoot.Length + newRoot.Length];
            Array.Copy(oldRoot, files, oldRoot.Length);
            Array.Copy(newRoot, 0, files, oldRoot.Length, newRoot.Length);
            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.GetFileNameWithoutExtension(files[i]);
                if (name.EndsWith(".Tests", StringComparison.Ordinal))
                {
                    continue;
                }
                Assembly assembly = Assembly.Load(new AssemblyName(name));
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    // A type that cannot load is a broken package; say which, rather than skip it.
                    throw new AssertionException(name + " has types that do not load: " + ex.Message);
                }
                for (int j = 0; j < types.Length; j++)
                {
                    Type t = types[j];
                    if (t.IsAbstract || t.GetCustomAttribute<MachineAttribute>(inherit: false) is not MachineAttribute machine || string.IsNullOrEmpty(machine.Id))
                    {
                        continue;
                    }
                    packageOf[machine.Id] = name.StartsWith(NewMachinePackagePrefix, StringComparison.Ordinal)
                        ? name.Substring(NewMachinePackagePrefix.Length)
                        : name.Substring(MachinePackagePrefix.Length);
                }
            }
            return packageOf;
        }
    }
}
