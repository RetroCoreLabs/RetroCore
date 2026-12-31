//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/m6526.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// I/O Port state
    /// </summary>
    internal class PortRegs
    {
        internal PortType portType;

        internal byte ddr;      // directions: 0 = input, 1 = output
        internal byte latch;    // buffered output values

        internal byte port_in;  // todo: remove ?
        internal byte port_out;  // todo: remove ?

        internal byte mask_value; /* in READ operation the value can be forced by a extern electric circuit */

        public PortRegs()
        {
            Reset();
        }

        internal void Reset()
        {
            latch = 0;
            ddr = 0;
            port_in = 0;
            mask_value = 0xff;
        }
    }

    /// <summary>
    /// Port implementataion
    /// </summary>
    internal class Port
    {
        #region Constructor and events

        // Pull/push port hooks. These reuse the chip-level named delegates
        // (CiaPortWrite / CiaPortRead) so the owning MOS6526 can forward them
        // straight out of the chip without an extra adapter layer.
        public event CiaPortWrite? OnPortWrite;
        public event CiaPortRead? OnPortRead;


        internal PortRegs regs = new();
        internal State ciaState;


        internal Port(State cs, PortType pt)
        {
            regs.portType = pt;
            ciaState = cs;

        }

        #endregion Constructor and events

        #region  public API Interface

        internal void Reset()
        {
            regs.Reset();
            SetOutput(0xFF);
        }

        // peek: look only, and leave the chip as it is.
        internal byte ReadPort(bool peek = false)
        {
            return GetInput(peek);
        }

        internal void WritePort(byte portValue)
        {
            regs.latch = portValue;
            RefreshOutput();
        }

        internal void WriteDDR(byte value)
        {
            regs.ddr = value;
            RefreshOutput();

            //SetOutput((byte)(regs.latch | ~regs.ddr));
        }

        internal byte ReadDDR()
        {
            return regs.ddr;
        }

        #endregion  public API Interface


        #region Internal implementation of Port
        internal void SetOutput(byte outvalue)
        {
            regs.port_out = outvalue;

            if (OnPortWrite != null)
            {
                OnPortWrite(regs.portType, outvalue);
            }
        }

        internal byte GetInput(bool peek = false)
        {
            byte data = 0xFF;

            if (OnPortRead != null)
            {
                OnPortRead(regs.portType, ref data);
            }

            data = (byte)(((data & ~regs.ddr) | (regs.latch & regs.ddr)) & regs.mask_value);
            if (!peek) regs.port_in = data;

            return data;
        }

        internal void RefreshOutput()
        {
            byte outputValue = 0;
            switch (regs.portType)
            {
                case PortType.PORT_A:
                    outputValue = (byte)(regs.latch | ~regs.ddr);
                    break;
                case PortType.PORT_B:
                    outputValue = (byte)(regs.latch | ~regs.ddr);

                    //TODO: Fix
                    //outputValue = (byte)(outputValue & ~ciaState.bPB67TimerMode);
                    //outputValue = (byte)(outputValue | (ciaState.bPB67TimerOut & ciaState.bPB67TimerMode));
                    //outputValue = ((regs.latch | ~regs.ddr) & ~ ciaState.bPB67TimerMode) | (ciaState.bPB67TimerOut & ciaState.bPB67TimerMode));
                    break;
            }
            SetOutput(outputValue);


        }
        #endregion Internal implementation of Port

    }
}
