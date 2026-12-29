//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;

using static System.Net.Mime.MediaTypeNames;


// Status:
//   BOP instructions implemented
// TODO:
//	Add some more  test code to test all different scenarios


namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region BOP Instructions

        /*

		Chapter 3.2.2.6, page 3-53 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		
		+-----------+------------+-------+-------+
		|15  -   11 |10   -    7 | 6 - 3 | 2-1-0 |
		+-----------+------------+-------+-------+
		|   BOP     | sub-instr  |  bn   |  dr   |
		+-----------+------------+-------+-------+
		

		During fetch() this is set for BitOperationInstruction

			case InstrType.BitOperationInstruction:
						di.roDst = (ROPRegister)(di.opcode & 0x07); // Bit 2-0 / Reuse roDst field
						di.bopBN = (byte)((di.opcode >> 3) & 0xF); // Fetch bit 6-3 and store them in BN field
						di.bopStatus
		*/



        #region BIT SKIP INSTRUCTIONS

        // Four sub-instructions are available to test the setting of the specified bit.

        /// <summary>
        /// BSKP ZRO &lt;bn&gt; &lt;dr&gt;
        /// Skip next instruction if bit = O.
        /// </summary>
        public void BSKP_ZRO()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                if (!GetSTSRegister(regs.fetched.bopStatusRegister))
                    regs.currentRegisters.P++;
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                if (!isBitSet(dest_value, regs.fetched.bopBN))
                {
                    regs.currentRegisters.P++;
                }
            }
        }



        /// <summary>
        /// BSKP ONE &lt;bn&gt; &lt;dr&gt;
        /// Skip next instruction if bit = I
        /// </summary>
        public void BSKP_ONE()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                if (GetSTSRegister(regs.fetched.bopStatusRegister))
                    regs.currentRegisters.P++;
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                if (isBitSet(dest_value, regs.fetched.bopBN))
                {
                    regs.currentRegisters.P++;
                }
            }
        }

        /// <summary>
        /// BSKP BCM &lt;bn&gt; &lt;dr&gt;
        /// Skip next instruction if bito = K 
        /// </summary>
        public void BSKP_BCM()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                if (GetSTSRegister(regs.fetched.bopStatusRegister) != regs.currentRegisters.STS.K)
                    regs.currentRegisters.P++;
            }
            else
            {

                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                if (isBitSet(dest_value, regs.fetched.bopBN) != regs.currentRegisters.STS.K)
                {
                    regs.currentRegisters.P++;
                }
            }
        }

        /// <summary>
        /// BSKP BAC &lt;bn&gt; &lt;dr&gt;
        /// Skip next instruction if bit = K
        /// </summary>
        public void BSKP_BAC()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                if (GetSTSRegister(regs.fetched.bopStatusRegister) == regs.currentRegisters.STS.K)
                    regs.currentRegisters.P++;
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                if (isBitSet(dest_value, regs.fetched.bopBN) == regs.currentRegisters.STS.K)
                {
                    regs.currentRegisters.P++;
                }
            }
        }

        #endregion BIT SKIP INSTRUCTIONS


        #region BIT SET INSTRUCTIONS
        // Four sub-instructions are available to set the specified bit.


        /// <summary>
        /// BSET ZRO &lt;bn&gt; &lt;dr&gt;
        /// bit &lt;- 0
        /// </summary>
        public void BSET_ZRO()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                SetSTSRegister(regs.fetched.bopStatusRegister, false);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                dest_value = clearBit(dest_value, regs.fetched.bopBN);
                SetRopRegister(regs.fetched.roDst, dest_value);
            }
        }



        /// <summary>
        /// BSET ONE &lt;bn&gt;&lt;dr&gt;
        /// bit &lt;- 1
        /// </summary>
        public void BSET_ONE()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                SetSTSRegister(regs.fetched.bopStatusRegister, true);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                dest_value = setBit(dest_value, regs.fetched.bopBN);
                SetRopRegister(regs.fetched.roDst, dest_value);
            }

        }

        /// <summary>
        /// BSET BCM &lt;bn&gt; &lt;dr&gt;
        /// bit &lt;- bito, complement bit
        /// </summary>
        public void BSET_BCM()
        {

            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                bool stsValue = GetSTSRegister(regs.fetched.bopStatusRegister);
                SetSTSRegister(regs.fetched.bopStatusRegister, !stsValue);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                dest_value = flipBit(dest_value, regs.fetched.bopBN);
                SetRopRegister(regs.fetched.roDst, dest_value);
            }

        }

        /// <summary>
        /// BSET BAC &lt;bn&gt; &lt;dr&gt;
        /// bit &lt;- K
        /// </summary>
        public void BSET_BAC()
        {

            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                SetSTSRegister(regs.fetched.bopStatusRegister, regs.currentRegisters.STS.K);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);

                dest_value = setBitK(dest_value, regs.fetched.bopBN, regs.currentRegisters.STS.K);
                SetRopRegister(regs.fetched.roDst, dest_value);
            }
        }



        #endregion BIT SET INSTRUCTIONS


        #region ONE BIT ACCUMULATOR INSTRUCTIONS

        // Eight sub-instructions are available to specify operations between the specified bit and the one bit accumulator, K.


        /// <summary>
        /// BSTA &lt;bn&gt; &lt;dr&gt;
        /// bit &lt;- k , K = 0/false
        /// Store and clear K
        /// </summary>
        public void BSTA()
        {

            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                SetSTSRegister(regs.fetched.bopStatusRegister, regs.currentRegisters.STS.K);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                dest_value = setBitK(dest_value, regs.fetched.bopBN, regs.currentRegisters.STS.K);

                SetRopRegister(regs.fetched.roDst, dest_value);
            }

            regs.currentRegisters.STS.K = false;
        }


        /// <summary>
        /// BSTC &lt;bn&gt; &lt;dr&gt;
        /// bit = /K, K = 1/true
        /// Store and complement and set K
        /// </summary>
        public void BSTC()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                SetSTSRegister(regs.fetched.bopStatusRegister, !regs.currentRegisters.STS.K);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                dest_value = setBitK(dest_value, regs.fetched.bopBN, !regs.currentRegisters.STS.K);

                SetRopRegister(regs.fetched.roDst, dest_value);
            }
            regs.currentRegisters.STS.K = true;

        }
        /// <summary>
        /// BLDA &lt;bn&gt; &lt;dr&gt;
        /// K &lt;-bit
        /// Load
        /// </summary>
        public void BLDA()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                regs.currentRegisters.STS.K = GetSTSRegister(regs.fetched.bopStatusRegister);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);

                regs.currentRegisters.STS.K = isBitSet(dest_value, regs.fetched.bopBN);
            }
        }

        /// <summary>
        /// BLDC &lt;bn&gt; &lt;dr&gt;
        /// K = /bit
        /// Load complement
        /// </summary>
        public void BLDC()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                regs.currentRegisters.STS.K = !GetSTSRegister(regs.fetched.bopStatusRegister);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                regs.currentRegisters.STS.K = !isBitSet(dest_value, regs.fetched.bopBN);
            }
        }

        /// <summary>
        /// BANC &lt;bn&gt; &lt;dr&gt;
        /// K &lt;- (/bit AND K)
        /// 
        /// Logical AND complement
        /// </summary>
        public void BANC()
        {
            bool bitSet;

            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                bitSet = GetSTSRegister(regs.fetched.bopStatusRegister);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                bitSet = isBitSet(dest_value, regs.fetched.bopBN);
            }

            regs.currentRegisters.STS.K = !bitSet && regs.currentRegisters.STS.K;
        }

        /// <summary>
        /// BORC &lt;bn&gt; &lt;dr&gt;
        /// K &lt;- (/bit OR K)
        /// 
        /// Logical OR complement
        /// </summary>
        public void BORC()
        {
            bool bitSet;

            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                bitSet = GetSTSRegister(regs.fetched.bopStatusRegister);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                bitSet = isBitSet(dest_value, regs.fetched.bopBN);
            }

            regs.currentRegisters.STS.K = !bitSet || regs.currentRegisters.STS.K;
        }

        /// <summary>
        /// BAND &lt;bn&gt; &lt;dr&gt;
        /// K &lt;- (bit AND K)
        /// Logical AND
        /// </summary>
        public void BAND()
        {

            bool bitSet;

            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                bitSet = GetSTSRegister(regs.fetched.bopStatusRegister);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                bitSet = isBitSet(dest_value, regs.fetched.bopBN);
            }

            regs.currentRegisters.STS.K = bitSet && regs.currentRegisters.STS.K;
        }

        /// <summary>
        /// BORA &lt;bn&gt; &lt;dr&gt;
        /// K &lt;- bit V K
        /// Logical OR
        /// </summary>
        public void BORA()
        {

            bool bitSet;

            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                bitSet = GetSTSRegister(regs.fetched.bopStatusRegister);
            }
            else
            {
                ushort dest_value = GetRopRegister(regs.fetched.roDst);
                bitSet = isBitSet(dest_value, regs.fetched.bopBN);
            }

            regs.currentRegisters.STS.K = bitSet || regs.currentRegisters.STS.K;
        }

        #endregion ONE BIT ACCUMULATOR INSTRUCTIONS



        #region Helper functions

        /// <summary>
        /// Set bit if K is true, else clear
        /// </summary>
        /// <param name="value"></param>
        /// <param name="bitNo"></param>
        /// <param name="K"></param>
        /// <returns></returns>
        private ushort setBitK(ushort value, ushort bitNo, bool K)
        {
            if (K)
            {
                return setBit(value, bitNo);
            }
            else
            {
                return clearBit(value, bitNo);
            }

        }

        /// <summary>
        /// Set bit
        /// </summary>
        /// <param name="value"></param>
        /// <param name="bitNo"></param>
        /// <returns></returns>
        private ushort setBit(ushort value, ushort bitNo)
        {
            value |= (ushort)(1 << bitNo);
            return value;
        }


        /// <summary>
        /// Clear bit
        /// </summary>
        /// <param name="value"></param>
        /// <param name="bitNo"></param>
        /// <returns></returns>
        private ushort clearBit(ushort value, ushort bitNo)
        {
            value &= (ushort)~(1 << bitNo);
            return value;
        }


        /// <summary>
        /// Flip (or complement) bit
        /// </summary>
        /// <param name="value"></param>
        /// <param name="bitNo"></param>
        /// <returns></returns>
        private ushort flipBit(ushort value, ushort bitNo)
        {
            if ((value & (1 << bitNo)) != 0)
            {
                return clearBit(value, bitNo);
            }
            else
            {
                return setBit(value, bitNo);
            }
        }


        private bool isBitSet(ushort value, ushort bitNo)
        {
            return ((value & (1 << bitNo)) != 0);
        }


        /// <summary>
        /// Fetch the boolean value from the named STS register
        /// </summary>
        /// <param name="bopStatusRegister"></param>
        /// <returns></returns>
        private bool GetSTSRegister(BOPStatusRegister bopStatusRegister)
        {
            switch (bopStatusRegister)
            {
                case BOPStatusRegister.SSPTM:
                    return regs.currentRegisters.STS.PTM;

                case BOPStatusRegister.SSTG:
                    return regs.currentRegisters.STS.TG;

                case BOPStatusRegister.SSK:
                    return regs.currentRegisters.STS.K;

                case BOPStatusRegister.SSZ:
                    return regs.currentRegisters.STS.Z;

                case BOPStatusRegister.SSQ:
                    return regs.currentRegisters.STS.Q;

                case BOPStatusRegister.SSO:
                    return regs.currentRegisters.STS.O;

                case BOPStatusRegister.SSC:
                    return regs.currentRegisters.STS.C;

                case BOPStatusRegister.SSM:
                    return regs.currentRegisters.STS.M;

                // UNDOCUMENTED HIGH BITS - Maybe add privilege check ?

                case BOPStatusRegister.ND100:
                    //Debug.Assert(false);
                    return true; // TODO: FIX

                case BOPStatusRegister.SEXI:
                    return regs.SEXI;

                case BOPStatusRegister.PONI:
                    return regs.PONI;

                case BOPStatusRegister.IONI:
                    return regs.IONI;
                default:
                    Debug.Assert(false);
                    break;

            }


            return false;
        }

        private void SetSTSRegister(BOPStatusRegister bopStatusRegister, bool value)
        {
            switch (bopStatusRegister)
            {
                case BOPStatusRegister.SSPTM:
                    regs.currentRegisters.STS.PTM = value;
                    break;

                case BOPStatusRegister.SSTG:
                    regs.currentRegisters.STS.TG = value;
                    break;

                case BOPStatusRegister.SSK:
                    regs.currentRegisters.STS.K = value;
                    break;

                case BOPStatusRegister.SSZ:
                    regs.currentRegisters.STS.Z = value;

                    // When Z is set, trigger IRQ 14, sublevel 5
                    cpu.CheckForInterruptSTS_Z();
                    break;

                case BOPStatusRegister.SSQ:
                    regs.currentRegisters.STS.Q = value;
                    break;

                case BOPStatusRegister.SSO:
                    regs.currentRegisters.STS.O = value;
                    break;

                case BOPStatusRegister.SSC:
                    regs.currentRegisters.STS.C = value;
                    break;

                case BOPStatusRegister.SSM:
                    regs.currentRegisters.STS.M = value;
                    break;

                // UNDOCUMENTED HIGH BITS

                case BOPStatusRegister.ND100:
                    Debug.Assert(false);
                    break;

                case BOPStatusRegister.SEXI:
                    Debug.Assert(false);
                    regs.SEXI = value;
                    break;

                case BOPStatusRegister.PONI:
                    Debug.Assert(false);
                    regs.PONI = value;
                    break;

                case BOPStatusRegister.IONI:
                    Debug.Assert(false);
                    regs.IONI = value;
                    break;
                default:
                    Debug.Assert(false);
                    break;

            }
        }


        #endregion Helper Functions

        #endregion BOP Instructions
    }
}
