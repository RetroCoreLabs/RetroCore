//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Text;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The phase5 Blizzard 1230 III (1995). Its memory lies below 1 GB, which Amiga Unix needs; that of the 1230 IV does not.
    // No copy of its ROM was found that can be checked, so the card also works without one: a program written for RetroCore
    // then tells Kickstart of the memory. ASSUMPTION: the addresses have not been seen on a real card.
    internal sealed class Blizzard1230Mk3Card : BlizzardCard
    {
        // One socket, for a module of up to 32 MB (Amiga Hardware Database, Blizzard 1230 III).
        public const int MostMegabytes = 32;

        // Half of the memory lies above this address and half below.
        public const uint Middle = 0x1E000000;
        private const uint HalfBytes = 0x01000000;

        // The maker number of phase5 and the first of the two product numbers of this card (Linux, zorro_ids.h). Which of the
        // two a card without the SCSI kit has is not known.
        private const ushort Phase5 = 8512;
        private const byte Product = 11;

        private const int ProgramAt = 0x80;
        // The two numbers in the program that depend on the module, as bytes from its start.
        private const int SizeAt = 24;
        private const int BaseAt = 30;

        // The start program of the made-up ROM, by the Amiga ROM Kernel Reference Manual: Libraries, chapter 32. Kickstart
        // calls it in a copy in memory (a2) when it sets the cards up. It gives the memory out as the ROM of the
        // 1230 IV does: public and fast, priority 10.
        private static readonly ushort[] s_program =
        {
            0x9000, 0x0044, 0x000E, 0x0036, 0x003A, 0x0000, 0x0000,  // DiagArea: size, set-up, boot, name
            0x48E7, 0x2002,  // movem.l d2/a6,-(sp)
            0x2C78, 0x0004,  // movea.l 4.w,a6
            0x203C, 0x0000, 0x0000,  // move.l #size,d0
            0x207C, 0x0000, 0x0000,  // movea.l #base,a0
            0x43EA, 0x003A,  // lea name(a2),a1
            0x7205,  // moveq #5,d1               MEMF_PUBLIC|MEMF_FAST
            0x740A,  // moveq #10,d2
            0x4EAE, 0xFD96,  // jsr AddMemList(a6)
            0x4CDF, 0x4004,  // movem.l (sp)+,d2/a6
            0x7001,  // moveq #1,d0               keep the copy: the name is in it
            0x4E75,  // rts
            0x7000,  // moveq #0,d0               the boot routine: the card starts no machine
            0x4E75,  // rts
        };

        private readonly byte[] _rom;

        // The ROM file may be empty.
        public Blizzard1230Mk3Card(SystemBus.SystemBus bus, byte[] kickstart, ReadOnlySpan<byte> rom, int megabytes)
            : base(bus, kickstart, megabytes, MostMegabytes, Middle, HalfBytes)
        {
            HasOwnRom = rom.Length != 0;
            _rom = HasOwnRom ? rom.ToArray() : MakeRom(megabytes);
            Identity = _rom.AsSpan(0, AutoconfigIdentity.Bytes).ToArray();
        }

        // False when the program written for RetroCore is in the place of the maker's.
        public bool HasOwnRom { get; }

        public override byte[] Identity { get; }

        // Whether this card has the register of the 1230 IV is not known.
        public override bool CanBeSwitchedOff => false;

        // ASSUMPTION: the bytes of the ROM lie one after the other. The second 64 KB belong to the SCSI kit, which is not there.
        public override byte ReadByte(uint offset) => offset < _rom.Length && offset < WindowBytes / 2 ? _rom[offset] : (byte)0xFF;

        private static byte[] MakeRom(int megabytes)
        {
            const string Name = "Blizzard\0\0";
            byte type = (byte)(AutoconfigIdentity.ZorroII | AutoconfigIdentity.RomVector | AutoconfigIdentity.SizeCode(WindowBytes));
            byte[] rom = new byte[ProgramAt + s_program.Length * 2 + Name.Length];
            AutoconfigIdentity.Build(type, Product, Phase5, ProgramAt).CopyTo(rom, 0);
            Span<byte> program = rom.AsSpan(ProgramAt);
            for (int i = 0; i < s_program.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(program.Slice(i * 2), s_program[i]);
            uint size = (uint)megabytes << 20;
            // This program leaves Kickstart in its ROM, so all of the memory is given out.
            BinaryPrimitives.WriteUInt32BigEndian(program.Slice(SizeAt), size);
            BinaryPrimitives.WriteUInt32BigEndian(program.Slice(BaseAt), Middle - size / 2);
            Encoding.ASCII.GetBytes(Name, program.Slice(s_program.Length * 2));
            return rom;
        }
    }
}
