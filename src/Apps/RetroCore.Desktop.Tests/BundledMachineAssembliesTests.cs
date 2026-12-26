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
using RetroCore.Hosting.Machines.Bootstrap;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The published retrocore.exe is single-file: the machine DLLs live inside the exe, so there
    /// are no DLL files beside it for the gallery to find. The exe therefore carries the name of
    /// every project it references (RecordBundledAssemblies target in the project file), and the
    /// start-up code loads each by name. On 2026-11-01 the gallery came up empty because that list
    /// did not exist. These tests fail if a machine project is referenced but not listed, or if a
    /// listed name does not load.
    /// </summary>
    [TestFixture]
    public sealed class BundledMachineAssembliesTests
    {
        /// <summary>Every Machines.* DLL the UI build copies must also be named in the exe's bundled list.</summary>
        [Test]
        public void EveryReferencedMachineProject_IsNamedInTheExe()
        {
            HashSet<string> listed = ReadBundledNames(typeof(App).Assembly);

            // The test bin folder holds a copy of every machine DLL the UI project references.
            // Machine packages under both name roots: the older RetroCore.Machines.*
            // and the current RetroCore.Machines.* (the PC/XT since 2026-11-19).
            string[] machineDlls = Concat(
                Directory.GetFiles(AppContext.BaseDirectory, "RetroCore.Machines.*.dll", SearchOption.TopDirectoryOnly),
                Directory.GetFiles(AppContext.BaseDirectory, "RetroCore.Machines.*.dll", SearchOption.TopDirectoryOnly));
            Assert.That(machineDlls.Length, Is.GreaterThan(20), "machine DLLs beside the test");

            List<string> missing = new List<string>();
            for (int i = 0; i < machineDlls.Length; i++)
            {
                string name = Path.GetFileNameWithoutExtension(machineDlls[i]);
                // Machines.Base is a library every machine uses, not a machine package itself;
                // it is pulled in by the machines and does not need its own entry.
                if (string.Equals(name, "RetroCore.Machines.Base", StringComparison.Ordinal)) continue;
                // The same for the PC family board code the PC/AT and PC/XT share.
                if (string.Equals(name, "RetroCore.Machines.PcFamily", StringComparison.Ordinal)) continue;
                if (!listed.Contains(name)) missing.Add(name);
            }

            Assert.That(missing, Is.Empty, "machine DLLs not named in the exe's bundled list");
        }

        /// <summary>Every name in the bundled list loads by name; none fails.</summary>
        [Test]
        public void EveryBundledName_Loads()
        {
            int failures = CliIntegrationBootstrap.LoadBundledAssemblies(typeof(App).Assembly);
            Assert.That(failures, Is.EqualTo(0));
        }

        // The two lists one after the other.
        private static string[] Concat(string[] a, string[] b)
        {
            string[] all = new string[a.Length + b.Length];
            Array.Copy(a, all, a.Length);
            Array.Copy(b, 0, all, a.Length, b.Length);
            return all;
        }

        private static HashSet<string> ReadBundledNames(Assembly asm)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            object[] attributes = asm.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false);
            for (int i = 0; i < attributes.Length; i++)
            {
                AssemblyMetadataAttribute meta = (AssemblyMetadataAttribute)attributes[i];
                if (string.Equals(meta.Key, CliIntegrationBootstrap.BundledAssemblyMetadataKey, StringComparison.Ordinal)
                    && meta.Value != null)
                {
                    names.Add(meta.Value);
                }
            }
            return names;
        }
    }
}
