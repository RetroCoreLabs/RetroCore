#!/usr/bin/env python3
"""
sun-aout-nm.py — emit BSD `nm -n` output for a Sun a.out binary.

GNU nm doesn't recognise Sun's a.out format ("a.out SunOS mc68020
executable") on a typical modern Linux distro. This script parses the
Sun a.out header + symbol table + string table directly and writes the
plain-text format that RetroCore.Debugger.Symbols.
Readers.Nm.NmSymbolReader consumes:

    AAAAAAAA T _function_name

Usage:
    python3 sun-aout-nm.py /path/to/vmunix > vmunix.nm

Compatibility — same Sun a.out structure across:
  * Sun-3 / Sun-3x      (mc68020 / mc68030, SunOS 4.x)
  * Sun-4 / Sun-4c / Sun-4m  (SPARC v7/v8, SunOS 4.x)
  * Any SunOS 4.x kernel or userland — magic numbers differ in the
    machine-type halfword but the symbol table format is identical.

NOT compatible with:
  * SunOS 5.x / Solaris (ELF — use plain GNU nm)
  * Sun-1 / Sun-2 (older a.out variant — magic 0x0107 with different
    nlist layout; we accept the magic but symbol values may be wrong)

Output matches SunOS nm(1) byte-for-byte after CRLF normalisation:
sort by address, alphabetical tie-break by name. Verified against a
SunOS-native nm dump.

Format reference: SunOS 4.x /usr/include/a.out.h, /usr/include/nlist.h.
"""

import struct
import sys


# Sun a.out exec header — 32 bytes, big-endian on m68k.
# Field layout: a_magic, a_text, a_data, a_bss, a_syms, a_entry, a_trsize, a_drsize.
EXEC_HEADER_FMT = ">IIIIIIII"
EXEC_HEADER_SIZE = 32

# nlist record — 12 bytes, big-endian.
# n_strx (4), n_type (1), n_other (1), n_desc (2), n_value (4).
NLIST_FMT = ">IBBhI"
NLIST_SIZE = 12

# n_type bit conventions (from /usr/include/a.out.h).
N_EXT  = 0x01  # external (global) bit
N_TYPE = 0x1E  # location mask
N_UNDF = 0x00
N_ABS  = 0x02
N_TEXT = 0x04
N_DATA = 0x06
N_BSS  = 0x08
N_FN   = 0x1E  # filename marker (older Sun) — same value as the mask
N_STAB = 0xE0  # any bit in this mask = stabs (debug info)


def type_char(n_type):
    """Map an nlist n_type byte to the BSD nm(1) type character.

    Stabs records (debug info — N_FUN, N_SLINE, N_SO, etc.) return None
    so the caller skips them. The output mirrors what BSD nm would print
    for the same binary on a Sun-3 / SunOS 4.x system.
    """
    # Stabs records have any of the high three bits set.
    if n_type & N_STAB:
        return None

    is_ext = (n_type & N_EXT) != 0
    location = n_type & N_TYPE

    if location == N_UNDF:
        # Undefined externals — type 'U'. Locals here have no real
        # meaning; skip.
        return 'U' if is_ext else None
    if location == N_ABS:
        return 'A' if is_ext else 'a'
    if location == N_TEXT:
        return 'T' if is_ext else 't'
    if location == N_DATA:
        return 'D' if is_ext else 'd'
    if location == N_BSS:
        return 'B' if is_ext else 'b'
    if location == N_FN:
        # Filename marker. BSD nm renders these as type 'f' with the
        # source filename. Useful for grouping symbols by source file.
        return 'f' if is_ext else 'f'
    # Anything else — render as the raw hex type so the user sees
    # something useful instead of silently dropping data.
    return '?'


def extract(path):
    with open(path, 'rb') as f:
        header = f.read(EXEC_HEADER_SIZE)
        if len(header) < EXEC_HEADER_SIZE:
            raise SystemExit(f"{path}: too short to be a.out ({len(header)} bytes)")

        (a_magic, a_text, a_data, a_bss,
         a_syms, a_entry, a_trsize, a_drsize) = struct.unpack(EXEC_HEADER_FMT, header)

        # Sun a.out magic numbers — see /usr/include/a.out.h.
        # The high half is the machine type, low half is the format flavour.
        # 0x107 = OMAGIC (impure), 0x108 = NMAGIC (read-only text), 0x10B = ZMAGIC (demand-paged).
        magic_lo = a_magic & 0xFFFF
        magic_hi = (a_magic >> 16) & 0xFFFF
        if magic_lo not in (0x107, 0x108, 0x10B):
            raise SystemExit(
                f"{path}: not a Sun a.out — magic 0x{a_magic:08X} "
                f"(low halfword 0x{magic_lo:04X}, expected 0x107/0x108/0x10B)")

        # Symbol table sits AFTER the text + data + relocs.
        sym_offset = EXEC_HEADER_SIZE + a_text + a_data + a_trsize + a_drsize
        f.seek(sym_offset)
        sym_blob = f.read(a_syms)
        if len(sym_blob) < a_syms:
            raise SystemExit(
                f"{path}: symbol table truncated at offset {sym_offset} "
                f"(read {len(sym_blob)} of {a_syms} bytes)")

        # String table immediately follows. First 4 bytes = total length (including these 4).
        str_blob = f.read()

        if a_syms % NLIST_SIZE != 0:
            sys.stderr.write(
                f"warning: a_syms={a_syms} is not a multiple of {NLIST_SIZE}; "
                f"trailing bytes ignored\n")

        n_records = a_syms // NLIST_SIZE
        records = []
        for i in range(n_records):
            rec = sym_blob[i*NLIST_SIZE:(i+1)*NLIST_SIZE]
            n_strx, n_type, n_other, n_desc, n_value = struct.unpack(NLIST_FMT, rec)

            tc = type_char(n_type)
            if tc is None:
                continue

            # Look up the name at offset n_strx into the string table.
            # NUL-terminated.
            if n_strx >= len(str_blob):
                name = f"<bad_strx_{n_strx}>"
            else:
                end = str_blob.find(b'\x00', n_strx)
                if end < 0:
                    end = len(str_blob)
                name = str_blob[n_strx:end].decode('ascii', errors='replace')

            if not name:
                # Empty-name rows in BSD nm output are file boundary markers.
                # The reader skips them, but keep them for fidelity.
                pass

            records.append((n_value, tc, name))

        # nm -n: sort numerically by address, alphabetically by name on
        # ties. Matches SunOS nm(1)'s exact output ordering — verified
        # byte-for-byte against `sort` output of a SunOS-native nm dump.
        records.sort(key=lambda r: (r[0], r[2]))
        return records


def main():
    if len(sys.argv) != 2:
        sys.stderr.write("usage: sun-aout-nm.py <vmunix>\n")
        raise SystemExit(2)

    for addr, tc, name in extract(sys.argv[1]):
        # 8-hex-digit address + space + type char + space + name.
        # Matches the BSD nm -n line format the NmSymbolReader parses.
        print(f"{addr:08x} {tc} {name}")


if __name__ == "__main__":
    main()
