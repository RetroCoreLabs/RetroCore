//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Covers the single-file / self-contained attach path: a catalogue entry with NO
    /// <see cref="MachineCatalogueEntry.AssemblyPath"/> (which is what happens in a single-file
    /// publish, where Assembly.Location is empty) must still attach by resolving the machine type
    /// from the already-loaded assemblies, rather than failing with "has no AssemblyPath".
    /// </summary>
    [TestFixture]
    public sealed class SingleFileAttachTests
    {
        /// <summary>
        /// An entry with an empty AssemblyPath attaches by resolving the loaded machine type.
        /// </summary>
        [Test]
        public void Attach_with_empty_assemblyPath_resolves_loaded_type()
        {
            // The type must be loaded already. Loaded here, or the test only passes when another
            // test happened to load the Apple II before it.
            System.Reflection.Assembly.Load("RetroCore.Machines.AppleII");

            MachineSession session = new MachineSession();   // default factory

            MachineCatalogueEntry entry = new MachineCatalogueEntry
            {
                Id = "appleiiplus",
                MachineTypeFullName = "RetroCore.Machines.AppleII.AppleIIPlusMachine",
                AssemblyPath = string.Empty,   // simulate a single-file publish
            };

            session.Attach(entry);

            Assert.That(session.Current, Is.Not.Null, "empty AssemblyPath must resolve via the loaded assembly");
            Assert.That(session.Current!.GetType().FullName, Is.EqualTo(entry.MachineTypeFullName));
        }

        /// <summary>
        /// A type that is neither loaded nor on disk gives a clear error (not a silent failure).
        /// </summary>
        [Test]
        public void Attach_unknown_type_throws_clear_error()
        {
            MachineSession session = new MachineSession();

            MachineCatalogueEntry entry = new MachineCatalogueEntry
            {
                Id = "ghost",
                MachineTypeFullName = "No.Such.Machine.Type",
                AssemblyPath = string.Empty,
            };

            System.InvalidOperationException? ex = Assert.Throws<System.InvalidOperationException>(() => session.Attach(entry));
            Assert.That(ex!.Message, Does.Contain("No.Such.Machine.Type"));
        }
    }
}
