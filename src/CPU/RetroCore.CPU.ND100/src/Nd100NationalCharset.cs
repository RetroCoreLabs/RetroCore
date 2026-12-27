//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// National 7-bit ISO 646 charset variants for the LOCAL console only.
    /// </summary>
    public enum Nd100Charset
    {
        /// <summary>ASCII passthrough (default). '{ | } [ \ ]' stay literal.</summary>
        Off = 0,
        /// <summary>NS 4551 — Norwegian / Danish.</summary>
        Norwegian = 1,
        /// <summary>SEN 850200 — Swedish / Finnish (basic Annex B).</summary>
        Swedish = 2,
        /// <summary>DIN 66003 — German.</summary>
        German = 3
    }

    /// <summary>
    /// National 7-bit charset translation for the ND-100 LOCAL console only.
    ///
    /// The emulated terminal speaks 7-bit ISO 646. National variants reuse the
    /// ASCII positions <c>[ \ ] ^ { | } ~</c> (and, for German, <c>@</c>) for
    /// accented letters. This helper maps those positions to/from Unicode so a
    /// modern UTF-8 console shows the national letters, and a national keyboard
    /// key reaches the ND as the correct 7-bit code.
    ///
    /// IMPORTANT: this is a PRESENTATION layer for the native local console
    /// (screen + physical keyboard) ONLY. The telnet/TCP path is NEVER routed
    /// through here — those bytes stay raw 7-bit. That separation is enforced by
    /// where this is called: only <see cref="ND100Machine"/>'s local
    /// <c>ConsoleOutput</c> / <c>ConsoleKeyPressed</c> chokepoints invoke it;
    /// telnet devices go straight through ConnectionManager's TCP path.
    ///
    /// This mirrors the fix already made in the C nd100x emulator
    /// (src/frontend/nd100x/charset.c). CRITICAL: the Norwegian NS 4551 table
    /// maps ONLY the six bracket positions — <c>@ ^ ` ~</c> stay plain ASCII
    /// (a common bug is to pattern-copy the Swedish table and wrongly remap
    /// <c>@ ^ \` ~</c>). Swedish and German legitimately remap some of those
    /// extra positions; Norwegian does not.
    /// </summary>
    public static class Nd100NationalCharset
    {
        /// <summary>
        /// One mapped position in an ISO 646 national variant.
        /// <c>SevenBit</c> is the code the ND uses (e.g. 0x7B for '{');
        /// <c>Letter</c> is the Unicode national letter (all in the Latin-1
        /// range, so a bare Latin-1 input char equals its code point — that is
        /// what lets us accept both UTF-8 and Latin-1 keyboard input cheaply).
        /// </summary>
        private readonly struct Entry
        {
            public readonly byte SevenBit;
            public readonly char Letter;
            public Entry(byte sevenBit, char letter)
            {
                SevenBit = sevenBit;
                Letter = letter;
            }
        }

        // Norwegian / Danish — NS 4551. ONLY the six bracket positions change;
        // '@ ^ ` ~' deliberately stay plain ASCII.
        private static readonly Entry[] NorwegianTable =
        {
            new Entry(0x5B, 'Æ'), // [  -> Æ
            new Entry(0x5C, 'Ø'), // \  -> Ø
            new Entry(0x5D, 'Å'), // ]  -> Å
            new Entry(0x7B, 'æ'), // {  -> æ
            new Entry(0x7C, 'ø'), // |  -> ø
            new Entry(0x7D, 'å'), // }  -> å
        };

        // Swedish / Finnish — SEN 850200 (basic Annex B). '@' and '`' stay ASCII;
        // '^' and '~' DO change.
        private static readonly Entry[] SwedishTable =
        {
            new Entry(0x5B, 'Ä'), // [  -> Ä
            new Entry(0x5C, 'Ö'), // \  -> Ö
            new Entry(0x5D, 'Å'), // ]  -> Å
            new Entry(0x5E, 'Ü'), // ^  -> Ü
            new Entry(0x7B, 'ä'), // {  -> ä
            new Entry(0x7C, 'ö'), // |  -> ö
            new Entry(0x7D, 'å'), // }  -> å
            new Entry(0x7E, 'ü'), // ~  -> ü
        };

        // German — DIN 66003. '^' and '`' stay ASCII; '@' and '~' change.
        private static readonly Entry[] GermanTable =
        {
            new Entry(0x40, '§'), // @  -> §
            new Entry(0x5B, 'Ä'), // [  -> Ä
            new Entry(0x5C, 'Ö'), // \  -> Ö
            new Entry(0x5D, 'Ü'), // ]  -> Ü
            new Entry(0x7B, 'ä'), // {  -> ä
            new Entry(0x7C, 'ö'), // |  -> ö
            new Entry(0x7D, 'ü'), // }  -> ü
            new Entry(0x7E, 'ß'), // ~  -> ß
        };

        /// <summary>Return the mapping table for a variant, or null for Off.</summary>
        private static Entry[] TableFor(Nd100Charset v)
        {
            switch (v)
            {
                case Nd100Charset.Norwegian: return NorwegianTable;
                case Nd100Charset.Swedish: return SwedishTable;
                case Nd100Charset.German: return GermanTable;
                default: return null; // Off
            }
        }

        /// <summary>
        /// OUTPUT (ND -> local screen): translate one emulated 7-bit code to the
        /// Unicode national letter for display. Codes not in the active variant's
        /// table (and everything outside the 7-bit range) pass through unchanged,
        /// so ASCII, control chars and CSI/escape bytes are never disturbed.
        /// </summary>
        public static char SevenBitToDisplay(char c, Nd100Charset v)
        {
            Entry[] t = TableFor(v);
            if (t != null && c < 0x80)
            {
                byte b = (byte)c;
                for (int i = 0; i < t.Length; i++)
                {
                    if (t[i].SevenBit == b)
                        return t[i].Letter;
                }
            }
            return c;
        }

        /// <summary>
        /// INPUT (local keyboard -> ND): translate a host Unicode character back
        /// to its 7-bit ISO 646 position, INDEPENDENT of the host keyboard layout.
        /// The active variant wins (resolving cross-layout conflicts such as
        /// Swedish vs German 'ü'); the other national variants then fill in the
        /// rest, so a Norwegian physical keyboard can still drive a Swedish or
        /// German emulated charset — the key's *position* is what reaches the ND.
        ///
        /// Plain ASCII and control chars (&lt; 0x80) pass through untouched. An
        /// unmapped non-ASCII code point is left as-is (the caller's byte queue
        /// truncates it, matching the pre-existing behaviour).
        /// </summary>
        public static char DisplayToSevenBit(char c, Nd100Charset v)
        {
            // ASCII / control / escape sequences: never remap on input.
            if (c < 0x80) return c;

            // Active variant first — it wins any cross-variant conflict.
            Entry[] act = TableFor(v);
            if (act != null)
            {
                for (int i = 0; i < act.Length; i++)
                {
                    if (act[i].Letter == c)
                        return (char)act[i].SevenBit;
                }
            }

            // Fall back to the other national variants (host-layout independence).
            for (int vi = (int)Nd100Charset.Norwegian; vi <= (int)Nd100Charset.German; vi++)
            {
                if (vi == (int)v) continue;
                Entry[] t = TableFor((Nd100Charset)vi);
                for (int i = 0; i < t.Length; i++)
                {
                    if (t[i].Letter == c)
                        return (char)t[i].SevenBit;
                }
            }

            // Unmapped non-ASCII: leave as-is (pre-existing truncation behaviour).
            return c;
        }

        /// <summary>Human-readable name of a variant ("Norwegian" / "Off").</summary>
        public static string Name(Nd100Charset v)
        {
            switch (v)
            {
                case Nd100Charset.Norwegian: return "Norwegian";
                case Nd100Charset.Swedish: return "Swedish";
                case Nd100Charset.German: return "German";
                default: return "Off";
            }
        }

        /// <summary>
        /// Parse a CLI / config name into a variant. Accepts short codes and full
        /// names (off, none, ascii, no, norwegian, norsk, dk, danish, se, swedish,
        /// fi, finnish, de, german). Returns false on no match.
        /// </summary>
        public static bool TryParse(string s, out Nd100Charset variant)
        {
            variant = Nd100Charset.Off;
            if (string.IsNullOrWhiteSpace(s)) return false;

            switch (s.Trim().ToLowerInvariant())
            {
                case "off":
                case "none":
                case "ascii":
                    variant = Nd100Charset.Off; return true;
                case "no":
                case "norwegian":
                case "norsk":
                case "dk":
                case "danish":
                    variant = Nd100Charset.Norwegian; return true;
                case "se":
                case "swedish":
                case "fi":
                case "finnish":
                    variant = Nd100Charset.Swedish; return true;
                case "de":
                case "german":
                    variant = Nd100Charset.German; return true;
                default:
                    return false;
            }
        }
    }
}
