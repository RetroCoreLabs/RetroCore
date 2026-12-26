//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Readers.MacRom;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests.Readers.MacRom
{
    /// <summary>
    /// Tests for the Mac ROM <c>.symmap</c> reader. Uses synthetic
    /// in-memory blobs built to spec — no dependency on an external
    /// MacTest-generated file.
    /// </summary>
    [TestFixture]
    public class MacRomSymMapReaderTests
    {
        // Build a synthetic .symmap with the three named symbols below.
        // Layout exactly matches the MacTest format documented in
        // MacRomSymMapReader.cs (Magic 'MSYM' LE, v1).
        private static byte[] BuildSymMap(params (uint addr, string name, byte flag)[] records)
        {
            // Build name blob first (NUL-terminated UTF-8).
            byte[][] nameBytes = new byte[records.Length][];
            uint[] nameOffs = new uint[records.Length];
            int blobLen = 0;
            for (int i = 0; i < records.Length; i++)
            {
                nameBytes[i] = Encoding.UTF8.GetBytes(records[i].name);
                nameOffs[i] = (uint)blobLen;
                blobLen += nameBytes[i].Length + 1; // +1 for NUL
            }

            int recordsLen = records.Length * 9;
            byte[] buf = new byte[16 + recordsLen + blobLen];

            // Header
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), 0x4D59534Du); // 'MSYM'
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(4, 2), 1);            // version
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6, 2), 42);           // machineOrd (informational)
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), (uint)records.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(12, 4), (uint)blobLen);

            // Records — must be sorted ascending by address per format contract.
            int recStart = 16;
            for (int i = 0; i < records.Length; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(recStart + i * 9, 4), records[i].addr);
                BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(recStart + i * 9 + 4, 4), nameOffs[i]);
                buf[recStart + i * 9 + 8] = records[i].flag;
            }

            // NameBlob
            int blobStart = recStart + recordsLen;
            for (int i = 0; i < records.Length; i++)
            {
                System.Buffer.BlockCopy(nameBytes[i], 0, buf, blobStart + (int)nameOffs[i], nameBytes[i].Length);
                buf[blobStart + (int)nameOffs[i] + nameBytes[i].Length] = 0; // NUL terminator
            }

            return buf;
        }

        [Test]
        public void EmptyBytes_Returns_EmptyProvider()
        {
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(Array.Empty<byte>(), "x", "y");
            Assert.That(p.HasSymbols, Is.False);
            Assert.That(p.EnumerateSymbols(), Is.Empty);
            Assert.That(p.EnumerateModules(), Is.Empty);
        }

        [Test]
        public void NullBytes_Returns_EmptyProvider()
        {
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(null!, "x", "y");
            Assert.That(p.HasSymbols, Is.False);
        }

        [Test]
        public void BadMagic_Throws()
        {
            byte[] buf = new byte[16];
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), 0xDEADBEEFu);
            Assert.Throws<InvalidDataException>(() => MacRomSymMapReader.FromBytes(buf, "x", "y"));
        }

        [Test]
        public void UnsupportedVersion_Throws()
        {
            byte[] buf = BuildSymMap((0x100, "FOO", 1));
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(4, 2), 99);
            Assert.Throws<InvalidDataException>(() => MacRomSymMapReader.FromBytes(buf, "x", "y"));
        }

        [Test]
        public void Truncated_Throws()
        {
            byte[] full = BuildSymMap((0x100, "FOO", 1));
            byte[] truncated = new byte[full.Length - 5];
            Array.Copy(full, truncated, truncated.Length);
            Assert.Throws<InvalidDataException>(() => MacRomSymMapReader.FromBytes(truncated, "x", "y"));
        }

        [Test]
        public void SingleEntry_RoundTrips()
        {
            byte[] buf = BuildSymMap((0x1240u, "GOOFYDOEJECT", 1));
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(buf, "MacIIciROM.symmap", "MacintoshIIci ROM");

            Assert.That(p.HasSymbols, Is.True);
            Assert.That(p.EnumerateSymbols(), Has.Count.EqualTo(1));

            Assert.That(p.TryResolveExactAddress(0x1240, out SymbolEntry entry), Is.True);
            Assert.That(entry.Name, Is.EqualTo("GOOFYDOEJECT"));
            Assert.That(entry.Address, Is.EqualTo(0x1240u));
            Assert.That(entry.Kind, Is.EqualTo(SymbolKind.Function));
        }

        [Test]
        public void FlagsMap_ToCorrectSymbolKinds()
        {
            // Flag 0=label, 1=entry, 2=data, 3=data+entry, 4=resource
            byte[] buf = BuildSymMap(
                (0x100u, "LBL", 0),
                (0x200u, "FN", 1),
                (0x300u, "VAR", 2),
                (0x400u, "BOTH", 3),
                (0x500u, "RSRC", 4));
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(buf, "x", "y");

            Assert.That(p.TryResolveExactAddress(0x100, out SymbolEntry e0), Is.True);
            Assert.That(e0.Kind, Is.EqualTo(SymbolKind.Label));

            Assert.That(p.TryResolveExactAddress(0x200, out SymbolEntry e1), Is.True);
            Assert.That(e1.Kind, Is.EqualTo(SymbolKind.Function));

            Assert.That(p.TryResolveExactAddress(0x300, out SymbolEntry e2), Is.True);
            Assert.That(e2.Kind, Is.EqualTo(SymbolKind.GlobalVariable));

            Assert.That(p.TryResolveExactAddress(0x400, out SymbolEntry e3), Is.True);
            Assert.That(e3.Kind, Is.EqualTo(SymbolKind.Function), "flag 3 (data+entry) — entry wins");

            Assert.That(p.TryResolveExactAddress(0x500, out SymbolEntry e4), Is.True);
            Assert.That(e4.Kind, Is.EqualTo(SymbolKind.Label));
        }

        [Test]
        public void BaseAddress_AppliedToEveryRecord()
        {
            // Mac IIci ROM lives at CPU view 0x40000000; the .symmap stores
            // ROM-relative offsets; the reader's baseAddress parameter
            // promotes them to absolute addresses.
            byte[] buf = BuildSymMap((0x1240u, "GOOFYDOEJECT", 1));
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(buf, "x", "y", baseAddress: 0x40000000u);

            Assert.That(p.TryResolveExactAddress(0x40001240u, out SymbolEntry entry), Is.True);
            Assert.That(entry.Address, Is.EqualTo(0x40001240u));
            Assert.That(entry.Name, Is.EqualTo("GOOFYDOEJECT"));

            // The ROM-relative address must NOT resolve.
            Assert.That(p.TryResolveExactAddress(0x1240u, out _), Is.False);
        }

        [Test]
        public void NearestPreceding_Lookup_Works()
        {
            byte[] buf = BuildSymMap(
                (0x100u, "ALPHA", 1),
                (0x200u, "BETA", 1),
                (0x300u, "GAMMA", 1));
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(buf, "x", "y");

            // 0x250 has no exact symbol, but BETA precedes.
            Assert.That(p.TryResolveAddress(0x250u, out SymbolEntry entry), Is.True);
            Assert.That(entry.Name, Is.EqualTo("BETA"));
        }

        [Test]
        public void ResolveByName_Works()
        {
            byte[] buf = BuildSymMap(
                (0x100u, "ALPHA", 1),
                (0x200u, "BETA", 1));
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(buf, "x", "y");

            Assert.That(p.TryResolveName("BETA", out SymbolEntry entry), Is.True);
            Assert.That(entry.Address, Is.EqualTo(0x200u));
        }

        [Test]
        public void Modules_ReportsOneEntry()
        {
            byte[] buf = BuildSymMap((0x100u, "FOO", 1));
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(buf, "/roms/MacIIci.symmap", "MacintoshIIci ROM");

            var mods = p.EnumerateModules();
            Assert.That(mods, Has.Count.EqualTo(1));
            Assert.That(mods[0].Name, Is.EqualTo("MacintoshIIci ROM"));
            Assert.That(mods[0].Path, Is.EqualTo("/roms/MacIIci.symmap"));
            Assert.That(mods[0].SymbolStatus, Is.EqualTo("loaded"));
        }

        [Test]
        public void MachineOrdinal_PropagatedFromHeader()
        {
            byte[] buf = BuildSymMap((0x100u, "FOO", 1));
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(buf, "x", "y");
            Assert.That(p.MachineOrdinal, Is.EqualTo((ushort)42), "BuildSymMap writes 42 as machineOrd.");
        }

        [Test]
        public void SourcePath_Always_Null_ForRom()
        {
            // Mac MPW maps don't carry source paths.
            byte[] buf = BuildSymMap((0x100u, "FOO", 1));
            MacRomSymMapProvider p = MacRomSymMapReader.FromBytes(buf, "x", "y");

            Assert.That(p.TryResolveExactAddress(0x100u, out SymbolEntry entry), Is.True);
            Assert.That(entry.SourcePath, Is.Null);
            Assert.That(entry.Line, Is.EqualTo(0));
        }
    }
}
