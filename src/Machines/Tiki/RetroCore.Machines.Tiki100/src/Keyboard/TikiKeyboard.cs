//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.Machines.Tiki100.Keyboard
{
    /// <summary>
    /// TIKI-100 keyboard key-code constants and stub matrix scanner.
    /// The real matrix scan lives in the SDL2 runner (the runner owns the
    /// host key mapping); this class just holds the canonical Tiki key codes
    /// so machine glue can address them by name.
    /// </summary>
    public class TikiKeyboard
    {
        /* tastatur - ikke-alfanumeriske taster */

        const byte KEY_NONE = 0x80;
        const byte KEY_CTRL = 0x81;
        const byte KEY_SHIFT = 0x82;
        const byte KEY_BRYT = 0x03;
        const byte KEY_CR = 0x0d;
        const byte KEY_SPACE = 0x20;
        const byte KEY_SLETT = 0x7f;
        const byte KEY_GRAFIKK = 0x84;
        const byte KEY_ANGRE = 0x1a;
        const byte KEY_LOCK = 0x83;
        const byte KEY_HJELP = 0x0a;
        const byte KEY_LEFT = 0x08;
        const byte KEY_UTVID = 0x05;
        const byte KEY_F1 = 0x01;
        const byte KEY_F4 = 0x07;
        const byte KEY_RIGHT = 0x0c;
        const byte KEY_F2 = 0x02;
        const byte KEY_F3 = 0x06;
        const byte KEY_F5 = 0x0e;
        const byte KEY_F6 = 0x0f;
        const byte KEY_DOWN = 0x1c;
        const byte KEY_PGUP = 0x17;
        const byte KEY_PGDOWN = 0x1f;
        const byte KEY_UP = 0x0b;
        const byte KEY_HOME = 0x09;
        const byte KEY_TABLEFT = 0x1d;
        const byte KEY_TABRIGHT = 0x18;
        const byte KEY_NUMDIV = 0x80 | 0x2f;
        const byte KEY_NUMPLUS = 0x80 | 0x2b;
        const byte KEY_NUMMINUS = 0x80 | 0x2d;
        const byte KEY_NUMMULT = 0x80 | 0x2a;
        const byte KEY_NUMPERCENT = 0x80 | 0x25;
        const byte KEY_NUMEQU = 0x80 | 0x3d;
        const byte KEY_ENTER = 0x80 | 0x0d;
        const byte KEY_NUM0 = 0x80 | 0x30;
        const byte KEY_NUM1 = 0x80 | 0x31;
        const byte KEY_NUM2 = 0x80 | 0x32;
        const byte KEY_NUM3 = 0x80 | 0x33;
        const byte KEY_NUM4 = 0x80 | 0x34;
        const byte KEY_NUM5 = 0x80 | 0x35;
        const byte KEY_NUM6 = 0x80 | 0x36;
        const byte KEY_NUM7 = 0x80 | 0x37;
        const byte KEY_NUM8 = 0x80 | 0x38;
        const byte KEY_NUM9 = 0x80 | 0x39;
        const byte KEY_NUMDOT = 0x80 | 0x2e;


        /* Tenn/slukk lock lys */
        void lockLight(bool status)
        {
        }

        /* Tenn/slukk grafikk lys */
        void grafikkLight(bool status)
        {

        }
        /* Tenn/slukk disk lys for gitt stasjon */
        void diskLight(int drive, bool status)
        {

        }


        /* Sjekk status til hver av de gitte tastene
        * Sett bit n i returkode hvis tast n IKKE er nedtrykt
        * Taster er enten ascii-kode eller en av konstantene over
        * 
        * byte keys[8]
        */
        byte testKey(byte[] keys)
        {
            return 0;
        }

        /// <summary>Return the currently-scanned key column byte — stub returning a fixed value; real scan is driven by the SDL2 runner.</summary>
        public byte readKeyboard()
        {
            return 0x32;
        }

        /// <summary>Reset the scan column counter and clear all pressed-key state.</summary>
        public void resetKeyboard()
        {

        }
    }
}
