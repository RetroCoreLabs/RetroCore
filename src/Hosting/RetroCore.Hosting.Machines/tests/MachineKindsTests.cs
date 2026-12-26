//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Shell;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// A machine's family comes from its own tags and maker, in a fixed order. The tag lists are those
    /// of real machines (their machine attributes, 2026-12-03).
    /// </summary>
    [TestFixture]
    public sealed class MachineKindsTests
    {
        /// <summary>Each family from the tags a real machine carries.</summary>
        /// <param name="vendor">The maker.</param>
        /// <param name="tags">The tags, comma separated.</param>
        /// <param name="expected">The family.</param>
        [TestCase("Tandberg", "terminal,8085,tandberg,norsk-data,nd-320,1982", MachineKind.Terminal)]
        [TestCase("IBM", "ibm,mainframe,system370,s370,cpu-validation", MachineKind.Mainframe)]
        [TestCase("Sun Microsystems", "sun,sun-4c,sparc,v7,v8,workstation,sparcstation", MachineKind.Workstation)]
        [TestCase("Apple", "apple,macintosh,macplus,mc68000,compact-mac", MachineKind.Mac)]
        [TestCase("Apple", "apple,mac,macii,macIIci,mc68030,68882", MachineKind.Mac)]
        [TestCase("IBM-compatible", "pc,at,80286,286,x86,1984", MachineKind.PersonalComputer)]
        [TestCase("Norsk Data", "nd,norsk-data,nd5000,samson,accp,octobus,mc68000", MachineKind.Minicomputer)]
        [TestCase("Norsk Data", "", MachineKind.Minicomputer)]
        [TestCase("Acorn Computers", "acorn,bbc,mos6502,8-bit,british,mode7,model-b", MachineKind.HomeComputer)]
        [TestCase("Commodore", "micro,6502,6510,c64,commodore,home-computer,1982", MachineKind.HomeComputer)]
        [TestCase("Commodore", "commodore,lcd,clcd,65c02,6502,laptop,prototype,1985", MachineKind.HomeComputer)]
        [TestCase("Atari", "atari,atari-st,1040st,520st,mc68000,tos,home-computer", MachineKind.HomeComputer)]
        [TestCase("Some", "console,8-bit", MachineKind.GamesConsole)]
        [TestCase("Digital Research", "8080,cp/m,operating-system", MachineKind.OtherMachine)]
        [TestCase("RISC-V International", "risc-v,riscv,rv64,qemu-virt,xv6,unix,virtio", MachineKind.OtherMachine)]
        [TestCase("Motorola", "mc6809,6809,harness,cpu-validation,minimal", MachineKind.OtherMachine)]
        [TestCase("", "", MachineKind.OtherMachine)]
        public void Family_FromTagsAndMaker(string vendor, string tags, MachineKind expected)
        {
            MachineCatalogueEntry entry = new MachineCatalogueEntry
            {
                Id = "x",
                Vendor = vendor,
                Tags = tags.Length == 0 ? System.Array.Empty<string>() : tags.Split(','),
            };
            Assert.That(MachineKinds.Of(entry), Is.EqualTo(expected));
        }

        /// <summary>Tags are compared without regard to case.</summary>
        [Test]
        public void Tags_CaseNotCounted()
        {
            MachineCatalogueEntry entry = new MachineCatalogueEntry { Id = "x", Tags = new[] { "WorkStation" } };
            Assert.That(MachineKinds.Of(entry), Is.EqualTo(MachineKind.Workstation));
        }
    }
}
