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

/*
 * 
 * This class converts a general way to do Floating Point operations to and from binary values
 * 
 * The IEEE 754 Standard is available here:
 * https://en.wikipedia.org/wiki/IEEE_754
 * 
 * To learn how this really work, I recommend these videos:
 * 
 *      IEEE 754 Standard for Floating Point Binary Arithmetic
 *      https://www.youtube.com/watch?v=RuKkePyo9zk&ab_channel=ComputerScience
 * 
 *      Binary 1 - Converting to and from Denary
 *      https://www.youtube.com/watch?v=cJNm938Xwao
 *      
 *      Binary 2 - Two's Complement Representation of Negative Numbers
 *      https://www.youtube.com/watch?v=mRvcGijXI9w
 *      
 *      Binary 3 – Fixed Point Binary Fractions
 *      https://www.youtube.com/watch?v=QFlbvSeBkwY
 *      
 *      Binary 4 – Floating Point Binary Fractions 1
 *      https://www.youtube.com/watch?v=L8OYx1I8qNg
 *      
 *      Binary 5 – Floating Point Range versus Precision
 *      https://www.youtube.com/watch?v=A2HflP5sa_0&ab_channel=ComputerScience
 *      
 *      Binary 6 – Normalized Floating Point Binary Fractions
 *      https://www.youtube.com/watch?v=otjHbynpxNs&ab_channel=ComputerScience
 *      
 *      Binary 7 – Floating Point Binary Addition
 *      https://www.youtube.com/watch?v=aH11flclJDI
 *      
 *      Binary 8 – Floating Point Binary Subtraction
 *      https://www.youtube.com/watch?v=JnorFLL86DE
 *      
 *      
 * See also : https://jonskeet.uk/csharp/DoubleConverter.cs
 * 
 * Look into Berkley Softfloat: http://www.jhauser.us/arithmetic/SoftFloat.html https://github.com/ucb-bar/berkeley-softfloat-3
 *  
*/
namespace RetroCore.CPU.ND100.Lib
{

    public enum FPPError
    {
        NO_ERROR,
        UNDERFLOW,
        OVERFLOW,
    }

    public class FPP
    {

        internal FPPType fpp_type { get; }
        FPPError Error { get; set; }
        public int ExponentLength { get; }
        public int MantissaLength { get; }
        public int Bias { get; }
        public bool HiddenBit { get; }


        public ulong Mantissa { get; set; }
        public int Exponent { get; set; }

        /// <summary>
        /// Set to true for NEGATIVE numbers
        /// </summary>
        public bool Sign { get; set; }

        internal bool _isZero;
        /*
         *
         * 1 - 8 -23
         *
            IEEE 754 single-precision binary floating-point format
            ======================================================
            https://en.wikipedia.org/wiki/Single-precision_floating-point_format

            Visualizer tool: https://float-visualizer.surge.sh/
            Single-precision floating-point format (sometimes called FP32 or float32)
            The data format of floating point words uses 24 bits (23 bit explicitly stored) for the mantissa, one bit for sign and 8 bits for *biased* exponent.


            The IEEE 754 standard specifies a binary32 as having:

                +------+-----------------+-------------------------------+
                | 31	| 30 -        23 | 22          -              0  |
                +------+-----------------+-------------------------------+
                | Sign | Exponent 8-bit  | fraction/mantissa  23 bit     |
                +------+-----------------+-------------------------------+
                The exponent is biassed with 127 


                Sign bit: 1 bit
                Exponent width: 8 bits
                Significand precision: 24 bits (23 explicitly stored)


            IEEE 754 double-precision binary floating-point format: binary64
            =================================================================
            https://en.wikipedia.org/wiki/Double-precision_floating-point_format

            Double-precision binary floating-point is a commonly used format on PCs, due to its wider range over single-precision floating point, 
            in spite of its performance and bandwidth cost. 

            It is commonly known simply as double. The IEEE 754 standard specifies a binary64 as having:


                +------+-----------------+-------------------------------+
                | 63   | 62 -         52 | 51          -              0  |
                +------+-----------------+-------------------------------+
                | Sign | Exponent 11-bit | fraction/mantissa  52 bit     |
                +------+-----------------+-------------------------------+
                The exponent is biassed with 2^10 -1 (1023)


                Sign bit: 1 bit
                Exponent: 11 bits
                Significand precision: 53 bits (52 explicitly stored)


            ND-100 32 BIT FPP
            =================

            The data format of floating point words uses 22 bits for the mantissa, one bit for sign and 9 bits for *biased* exponent.

                +------+-----------------+-------------------------------+
                | 31   | 30 -         22 | 21          -              0  |
                +------+-----------------+-------------------------------+
                | Sign | Exponent 9-bit  | fraction/mantissa  22 bit     |
                +------+-----------------+-------------------------------+
                The exponent is biassed with 2^8 (256)

                range			: 10 ^-76 < x < 10 ^76
                accuracy		: 23 bits (approximately 7 decimal places)
                floating zero	: 0 in all 32 bits

                 Example:
                                octal
                    +-----------+-----------+-----------+
                    |integer	| A word	|  D word   |
                    +-----------+-----------+-----------+
                    |0			|  000000	| 000000	|
                    +-----------+-----------+-----------+
                    |+1			|  040100	| 000000	|
                    +-----------+-----------+-----------+
                    |-1			|  140100	| 000000	|
                    +-----------+-----------+-----------+
                    |+3			|  040240	| 000000	|
                    +-----------+-----------+-----------+


            ND-100 48 bit floating point
            ============================

            The data format of floating point words uses 32 bits for the mantissa, one bit for sign and 15 bits for *biased* exponent.

                +------+-----------------+---------------+---------------+
                | 47	| 46 -        32 | 31         16 |  15   -    0  |
                +------+-----------------+---------------+---------------+
                | Sign | Exponent 15-bit | fraction/mantissa  32 bit     |
                +------+-----------------+---------------+---------------+

                The exponent is biased with 2^14 (16384)

                Range			: 10 ^-4920 < x < 10  ^4920
                Accuracy		: 32 bits (approximately 10 decimal digits)
                Floating Zero	: 0 in all bits


                Examples

                                octal
                +-----------+-----------+-----------+-----------+
                |integer	| T word	|  A word   |  D word   |
                +-----------+-----------+-----------+-----------+
                |0			|  000000	| 000000	| 000000	|
                +-----------+-----------+-----------+-----------+
                |+1			|  040001	| 100000	| 000000	|
                +-----------+-----------+-----------+-----------+
                |-1			|  140001	| 100000	| 000000	|
                +-----------+-----------+-----------+-----------+
                |+3			|  040240	| 100000	| 000000	|
                +-----------+-----------+-----------+-----------+


            PDP11 2-Words (32 bits)
            ========================
            https://nssdc.gsfc.nasa.gov/nssdc/formats/PDP-11.htm

            Floating point numbers for PDP computers are stored in either 2 words (totaling 32 bits) or 4 words (totaling 64 bits). 
            The normalized bit is assumed to be 1 unless the exponent is 0 (corresponding to 2 to the 128) in which case that bit is assumed to be 0.  
            The value 0 is represented by two (or four) words of all zeros.



                +------+-----------------+-------------------------------+
                | 31   | 30 -         23 | 22          -              0  |
                +------+-----------------+-------------------------------+
                | Sign | Exponent 8-bit  | fraction/mantissa  23 bit     |
                +------+-----------------+-------------------------------+
                The exponent is biased with 127


                Sign bit: 1 bit
                Exponent: 8 bits
                Significand precision: 24 bits (23 explicitly stored)

            For instance, 2.0 is 40200 in octal or 0100000010000000 in binary (remember the 128 bias and the hidden bit), plus a following 16-bit word of all zeros.

            PDP11 4-Words (64 bits)
            ========================
            https://nssdc.gsfc.nasa.gov/nssdc/formats/PDP-11.htm

            Floating point numbers for PDP computers are stored in either 2 words (totaling 32 bits) or 4 words (totaling 64 bits). 
            The normalized bit is assumed to be 1 unless the exponent is 0 (corresponding to 2 to the 128) in which case that bit is assumed to be 0.  
            The value 0 is represented by two (or four) words of all zeros.



            The 4 word (64Bits) is similar to the 2 word, execpt it adds 32 bits more to the mantissa (16+16)
            Four word floating point numbers add two more words for the fraction of decreasing significance and increasing precision.

                +------+-----------------+-------------------------------+
                | 31   | 30 -         58 | 54          -              0  |
                +------+-----------------+-------------------------------+
                | Sign | Exponent 8-bit  | fraction/mantissa  55 bit     |
                +------+-----------------+-------------------------------+
                The exponent is biased with 127


                Sign bit: 1 bit
                Exponent: 8 bits
                Significand precision: 56 bits (55 explicitly stored)

            For instance, 2.0 is 40200 in octal or 0100000010000000 in binary (remember the 128 bias and the hidden bit), plus a following 16-bit word of all zeros.



         */

        public enum FPPType
        {
            UNKNOWN,
            IEEE754_SinglePrecision,
            IEEE754_DoublePrecision,
            ND32Bit,
            ND48Bit,
            PDP32Bit,
            PDP64Bit
        }

        public FPP(FPPType type)
        {
            fpp_type = type;

            switch (type)
            {
                case FPPType.IEEE754_SinglePrecision:
                    ExponentLength = 8;
                    MantissaLength = 23;
                    Bias = 127;
                    HiddenBit = false;
                    break;

                case FPPType.IEEE754_DoublePrecision:
                    ExponentLength = 11;
                    MantissaLength = 52;
                    Bias = 1023;
                    HiddenBit = false;
                    break;

                case FPPType.ND32Bit:
                    ExponentLength = 9;
                    MantissaLength = 22;
                    Bias = 257;
                    HiddenBit = true;
                    break;

                case FPPType.ND48Bit:
                    ExponentLength = 15;
                    MantissaLength = 32;
                    Bias = 16384;
                    HiddenBit = true;
                    break;

                case FPPType.PDP32Bit:
                    ExponentLength = 8;
                    MantissaLength = 23;
                    Bias = 128;
                    HiddenBit = true;
                    break;
                case FPPType.PDP64Bit:
                    ExponentLength = 8;
                    MantissaLength = 55; // 23 +32
                    Bias = 127;
                    HiddenBit = true;
                    break;
                default:
                    throw new Exception("Unknown FPP Type");
            }
        }

        public FPP(int exponentLength, int mantissaLength, int bias, bool hiddenBit)
        {
            fpp_type = FPPType.UNKNOWN;
            ExponentLength = exponentLength;
            MantissaLength = mantissaLength;
            Bias = bias;
            HiddenBit = hiddenBit;

            Error = FPPError.NO_ERROR;
        }


        void SetZero()
        {
            Mantissa = 0;
            Exponent = 0;
            Sign = false;
            _isZero = true;
        }

        public void FromLong(ulong bits)
        {
            int totalBitLen = ExponentLength + MantissaLength + 1; // +1 because first bit is always the negative bit.

            ulong mantissaMask = (ulong)(Math.Pow(2, MantissaLength) - 1);
            int exponentMask = (int)(Math.Pow(2, ExponentLength) - 1);


            if (bits == 0)
            {
                SetZero();
                return;
            }
            _isZero = false;

            // Save the Mantissa Bits
            Mantissa = (bits & mantissaMask);

            // Determine the sign in denary
            Sign = ((bits >> (MantissaLength + ExponentLength)) & 0x01) != 0;

            // Determine the exponent in Denery and remove the exponent bias
            Exponent = ((int)(bits >> MantissaLength) & exponentMask) - Bias;
        }

        public long ToLong()
        {

            if (_isZero) return 0;

            ulong res = 0;
            int totalBitLen = ExponentLength + MantissaLength + 1; // +1 because first bit is always the negative bit.

            ulong mantissaMask = (ulong)(Math.Pow(2, MantissaLength) - 1);
            ulong exponentMask = (ulong)(Math.Pow(2, ExponentLength) - 1);
            ulong allMask = (ulong)(Math.Pow(2, totalBitLen) - 1);

            ulong m = Mantissa;

            // Add MANTISSA
            res |= (m & mantissaMask);

            // Add EXPONENT
            res |= (ulong)((((ulong)Exponent + (ulong)Bias) & exponentMask) << MantissaLength);

            // Add SIGN
            if (Sign)
                res |= (ulong)(1U << (totalBitLen - 1));

            // Make sure there are no extra bits
            res &= allMask;


            return (long)res;
        }


        public void FromDouble(double val)
        {

            if (val == 0.0)
            {
                SetZero();
                return;
            }

            _isZero = false;

            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(val);


            // Note that the shift is sign-extended, hence the test against -1 not 1
            Sign = (bits & (1UL << 63)) != 0;
            Exponent = (int)((bits >> 52) & 0x7ffL);
            Exponent -= 1023; // Exponent for Double() is biased with 1023. Internal "Exponent" has no Bias. Re-Adds correct Bias when going via ToLong() and ToDouble()
            Mantissa = bits & 0xfffffffffffffUL;


            int bitMove;

            // Now update the class internal variables for Exponent and Mantissa to match FPP definition.           // 
            // Double - exponent is 11 bits
            // Double - mantissa is 52 bits
            // Now update the data to the internal format

            //// Exponent
            //if (ExponentLength >= 11)
            //{
            //    // Exponent in FPP has more bits then exponent in Double()
            //    bitMove = ExponentLength - 11;
            //    Exponent  = Exponent << bitMove;
            //}
            //else
            //{
            //    // Exponent in FPP has less bits then exponent in Double()
            //    bitMove = 11 - ExponentLength;
            //    Exponent = Exponent >> bitMove;
            //}

            // Mantissa
            if (MantissaLength >= 52)
            {
                // Mantissa in FPP has more bits then mantissa in Double()
                bitMove = (int)(MantissaLength - 52);
                Mantissa <<= bitMove;
            }
            else
            {
                // Mantissa in FPP has less bits then mantissa in Double()
                bitMove = (int)(52 - MantissaLength);
                Mantissa >>= bitMove;
            }

        }

#if _include_old_stuff_
        public void oldFromDouble(double val)
        {
            
            long e, m = 0;
            long mantissaMask = (long)(Math.Pow(2, MantissaLength) - 1);

            if (val == 0.0)
            {
                Sign = false;
                Mantissa = 0;
                Exponent = 0;
                return;
            }

            // Step 1. Determine the Sign bit            
            // https://www.youtube.com/watch?v=RuKkePyo9zk&t=248s&ab_channel=ComputerScience
            if (val < 0)
            {
                Sign = true;
                val = val * -1;
            }
            else
            {
                Sign = false;
            }

            // Step 2. Convert to pure binary
            long whole, fraction = 0;


            // Get the integer part of the number and store in whole
            whole = (long)val;

            // Calculate the fraction part            
            fraction = Double2Mantissa(val - whole);


            // Combine the bits
            long allBits = whole << (MantissaLength) | fraction; // When creating mantissa its at this point 1 bit longer then when its stored

            // Step 3. Normalize to determine the mantissa and the unbiased exponent (place the binary point after the leftmost 1)
            int leftMost1 = 0;
            for (int i = 0; i < MantissaLength; i++)
            {
                if ((whole & (1 << i)) != 0)
                {
                    leftMost1 = i;
                }
            }

            Exponent = leftMost1; // + Bias; Don't add Bias here, as Exponent is internally without Bias, only on Export via (ToLong() or ToDouble() the Bias will be added in the calculations)
            if (HiddenBit)
                Exponent += 1;

            Mantissa = (ulong)(allBits >> (leftMost1));
            Mantissa = (ulong)(Mantissa & (ulong)mantissaMask);

            // TODO: Add calculations based on ExponentLength
            if (Exponent > 32767)
                Error = FPPError.OVERFLOW;

        }
#endif


        public double ToDouble()
        {

            if (_isZero) return 0.0;

            // Update frpm the class internal variables for Exponent and Mantissa to match FPP definition
            // Double - exponent is 11 bits
            // Double - mantissa is 52 bits

            int bitMove;

            long E = Exponent;
            long M = (long)Mantissa;

            // Exponent
            //if (ExponentLength >= 11)
            //{
            //    bitMove = ExponentLength - 11;
            //    E = E >> bitMove;
            //}
            //else
            //{
            //    bitMove = 11 - ExponentLength;
            //    E = E << bitMove;
            //}

            //Double() Exponent is Biased with 1023 - Add this here
            E += 1023;

            // Mantissa
            if (MantissaLength >= 52)
            {
                bitMove = MantissaLength - 52;
                M >>= bitMove;
            }
            else
            {
                bitMove = 52 - MantissaLength;
                M <<= bitMove;
            }


            long ieee = 0;
            if (Sign)
                ieee |= (1L << 63);
            ieee |= (E & 0x7ffL) << 52;
            ieee |= M & 0xfffffffffffffL;

            return BitConverter.Int64BitsToDouble(ieee);
        }

#if _include_old_stuff_
        public double oldToDouble()
        {
            // Convert the mantissa to Denery
            double man = Mantissa2Double();

            double value = man;

            // Add 1 to the mantissa 
            if (HiddenBit == false)
            {
                value += 1;
            }

            // Include the sign
            if (Sign)
                value *= -1;

            // Calculate the final result
            value *= Math.Pow(2, Exponent);

            return value;
        }
#endif


        internal double Mantissa2Double()
        {
            int mLen;
            double decimalTotal, decimalPart;
            mLen = MantissaLength;
            ulong man = Mantissa;
            if (HiddenBit)
            {
                mLen++;
                man |= 1UL << (mLen - 1);
            }

            decimalTotal = 0;
            for (int i = -1; i >= -MantissaLength; i--)
            {
                decimalPart = ((man >> (mLen - 1)) & 0x01) * Math.Pow(2, i);
                decimalTotal += decimalPart;
                mLen--;
            }
            return decimalTotal;
        }

        internal long Double2Mantissa(double value)
        {
            int mLen;
            double k, remaining;
            long res = 0;
            mLen = MantissaLength - 1;
            if (HiddenBit)
            {
                //   mLen++;
            }

            k = 0;
            for (int i = -1; i >= -MantissaLength; i--)
            {
                remaining = k + Math.Pow(2, i);
                if (remaining > value)
                {
                    res &= ~(1 << mLen); // Put in a ZERO at this position
                }
                else
                {
                    res |= (long)(1 << mLen); // Put in a ONE at this position
                    k = remaining;
                }
                mLen--;
            }
            return res;
        }

        /// <summary>
        /// Helper function to initialize FPP using 3x 16 bits words for 32 or 48 bits FPP
        /// </summary>
        /// <param name="bitsHi"></param>
        /// <param name="bitsMedium"></param>
        /// <param name="bitsLo"></param>
        public void From3Words(ushort bitsHi, ushort bitsMedium, ushort bitsLo)
        {
            ulong l = 0;

            l |= (ulong)bitsHi << 32;
            l |= (ulong)bitsMedium << 16;
            l |= (ulong)bitsLo;
            FromLong(l);
        }

        /// <summary>
        /// Converts the 'denary' number to a standard form floating number in the floating accumulator, using 'scaling' as a scaling factor.
        /// </summary>
        /// <param name="denary"></param>
        /// <param name="scaling"></param>
        public void Normalize(ushort denary, short scaling)
        {
            FromDouble(denary);
            Exponent += scaling;
        }

    }
}
