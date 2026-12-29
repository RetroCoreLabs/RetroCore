//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The transformation part of the GX card's TEC: 64 data registers, two matrices, and the indexed
    /// address registers that transform a point and hand it to the FBC.
    /// </summary>
    /// <remarks>
    /// Source: Sun, "TEC Reference Manual" version 3.0, January 1988, chapters 2 to 5. The cursor and
    /// the raster timing (chapters 6 and 7) are in <see cref="SunCgSix"/>.
    /// The scan lacks the first page of the register summary. The addresses from there come from the
    /// server of OpenWindows 3 on SunOS 4.1.4: it writes 0x90321236 to 0x010 after the point at 0x1C8
    /// and the matrix at 0x148, and reads the result at 0x1D8, which is COMMAND1 with A=DATA50,
    /// B=DATA18, C=DATA54 and the data registers at 0x100. COMMAND2 to 4 are taken to follow COMMAND1.
    /// The registers hold a double here. The chip has 36 bits in a format that "is not accessable by the
    /// user" (3.1), so the last bits of a result can differ from the chip's.
    /// Not in the manual, and chosen here: a value becomes a whole number by going to the nearest one,
    /// half way upwards, as the FBC does for its edges (FBC manual 5.2).
    /// </remarks>
    internal sealed class SunGxTec
    {
        private const uint REG_MV_MATRIX = 0x000;
        private const uint REG_CLIPCHECK = 0x004;
        private const uint REG_VDC_MATRIX = 0x008;
        private const uint REG_COMMAND1 = 0x010;
        private const uint REG_COMMAND4 = 0x01C;
        private const uint REG_DATA = 0x100;
        private const uint REG_DATA_END = 0x200;

        // The indexed registers: signed integer at 0x800, as in the FBC, fixed point at 0xA00 and
        // floating point at 0xC00. Each block has five objects of 0x20 bytes, 0x40 apart.
        private const uint REG_INDEXED = 0x800;
        private const int INDEXED_TYPE_SHIFT = 9;
        private const uint INDEXED_BLOCK_MASK = 0x1FF;
        private const uint INDEXED_BLOCK_END = 0x120;
        private const uint INDEXED_OBJECT_MASK = 0x1C0;
        private const uint INDEXED_GAP = 0x20;
        private const uint INDEXED_RELATIVE = 0x10;
        private const uint INDEXED_AXIS_MASK = 0x0C;

        // MV_MATRIX (Figure 3-4).
        private const uint MV_DIVIDE_EN = 1u << 15;
        private const uint MV_AUTOLOAD_EN = 1u << 14;
        private const uint MV_SIZE_HAS_W = 1u << 13;
        private const uint MV_SIZE_HAS_Z = 1u << 12;
        private const uint MV_FOUR_ROWS = 1u << 10;
        private const int MV_COLUMNS_SHIFT = 8;
        private const uint MV_MASK = 0x0000F73F;

        // VDC_MATRIX (Figure 3-7).
        private const int VDC_TYPE_SHIFT = 13;
        private const uint VDC_EN = 1u << 12;
        private const uint VDC_3D = 1u << 8;
        private const uint VDC_MASK = 0x0000F13F;

        // CLIPCHECK (Figure 3-5). Each axis has the same six bits; Z is 16 bits above X, Y 8 above X.
        private const uint CLIP_EXCEPTION = 1u << 31;
        private const uint CLIP_HIDDEN = 1u << 30;
        private const uint CLIP_INTERSECT = 1u << 29;
        private const uint CLIP_VISIBLE = 1u << 28;
        private const uint CLIP_ENABLE = 1u << 24;
        private const uint CLIP_MASK = 0x81FFFFFF;
        private const uint AXIS_ACC_BACKSIDE = 1u << 7;
        private const uint AXIS_ACC_LT = 1u << 6;
        private const uint AXIS_ACC_INSIDE = 1u << 5;
        private const uint AXIS_ACC_GT = 1u << 4;
        private const uint AXIS_ACC_ALL = 0xF0;
        private const uint AXIS_LT = 1u << 3;
        private const uint AXIS_GT = 1u << 2;
        private const uint AXIS_LT_EN = 1u << 1;
        private const uint AXIS_GT_EN = 1u << 0;
        private const int AXIS_SHIFT = 8;

        private const uint POINTER_MASK = 0x3F;
        private const int DATA_COUNT = 64;
        // Where the pipeline keeps the point, the result of MV and the result of VDC (3.2, 3.5).
        private const int DATA_POINT = 0;
        private const int DATA_MV_OUT = 4;
        private const int DATA_VDC_OUT = 8;
        private const double FIXED_ONE = 65536.0;

        private readonly double[] _data = new double[DATA_COUNT];
        private readonly LoadFbcHandler _loadFbc;
        private uint _mvMatrix;
        private uint _clipCheck;
        private uint _vdcMatrix;
        private uint _command;

        /// <summary>
        /// Takes one coordinate that the TEC loads into the FBC.
        /// </summary>
        /// <param name="fbcRegister">
        /// The offset of the FBC's indexed address register.
        /// </param>
        /// <param name="value">
        /// The coordinate, a whole number.
        /// </param>
        internal delegate void LoadFbcHandler(uint fbcRegister, int value);

        // The three formats of a coordinate or a data register, and the two for saving the registers.
        private enum DataType : uint
        {
            Integer = 0,
            Fixed = 1,
            Float = 2,
            Internal0 = 4,
            Internal1 = 5,
        }

        /// <summary>
        /// Creates the chip with every register at zero.
        /// </summary>
        /// <param name="loadFbc">
        /// Called for every coordinate that AUTOLOAD gives to the FBC.
        /// </param>
        internal SunGxTec(LoadFbcHandler loadFbc)
        {
            _loadFbc = loadFbc;
        }

        /// <summary>
        /// The CLIPCHECK register.
        /// </summary>
        /// <remarks>
        /// The manual says that the collected bits are "combined to tell if the object is totally hidden,
        /// intersected, or visible" and not how. Here an object is hidden when every point lies on the
        /// same outer side of one axis, visible when every point is inside on every axis, and
        /// intersecting otherwise. With CLIP ENABLE off, or no point yet, all three read 0.
        /// </remarks>
        internal uint ClipCheck
        {
            get
            {
                if ((_clipCheck & CLIP_ENABLE) == 0) return _clipCheck;
                bool any = false;
                bool hidden = false;
                bool visible = true;
                for (int axis = 0; axis < 3; axis++)
                {
                    uint collected = (_clipCheck >> (axis * AXIS_SHIFT)) & AXIS_ACC_ALL;
                    if (collected == 0) continue;
                    any = true;
                    if (collected == AXIS_ACC_LT || collected == AXIS_ACC_GT) hidden = true;
                    if (collected != AXIS_ACC_INSIDE) visible = false;
                }
                if (!any) return _clipCheck;
                return _clipCheck | (hidden ? CLIP_HIDDEN : visible ? CLIP_VISIBLE : CLIP_INTERSECT);
            }
            // HIDDEN, INTERSECT and VISIBLE are read only (Figure 3-5).
            set { _clipCheck = value & CLIP_MASK; }
        }

        /// <summary>
        /// Clears every register.
        /// </summary>
        internal void Reset()
        {
            Array.Clear(_data);
            _mvMatrix = 0;
            _clipCheck = 0;
            _vdcMatrix = 0;
            _command = 0;
        }

        /// <summary>
        /// Reads one 32-bit register.
        /// </summary>
        /// <param name="offset">
        /// Word offset in the TEC page.
        /// </param>
        /// <returns>
        /// The value; 0 for the indexed address registers, which are write only (chapter 4), and for an
        /// offset the manual does not list.
        /// </returns>
        internal uint Read(uint offset)
        {
            if (offset >= REG_DATA && offset < REG_DATA_END)
                return ToRegister(_data[(offset - REG_DATA) >> 2], (DataType)(_vdcMatrix >> VDC_TYPE_SHIFT));
            if (offset >= REG_COMMAND1 && offset <= REG_COMMAND4) return _command;
            switch (offset)
            {
                case REG_MV_MATRIX: return _mvMatrix;
                case REG_CLIPCHECK: return ClipCheck;
                case REG_VDC_MATRIX: return _vdcMatrix;
                default: return 0;
            }
        }

        /// <summary>
        /// Writes one 32-bit register. A command and an X coordinate start their calculation.
        /// </summary>
        /// <param name="offset">
        /// Word offset in the TEC page.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        internal void Write(uint offset, uint value)
        {
            if (offset >= REG_INDEXED)
            {
                WriteIndexed(offset - REG_INDEXED, value);
                return;
            }
            if (offset >= REG_DATA && offset < REG_DATA_END)
            {
                int index = (int)((offset - REG_DATA) >> 2);
                _data[index] = FromRegister(value, (DataType)(_vdcMatrix >> VDC_TYPE_SHIFT), _data[index]);
                return;
            }
            if (offset >= REG_COMMAND1 && offset <= REG_COMMAND4)
            {
                _command = value;
                RunCommand(value, (int)((offset - REG_COMMAND1) >> 2) + 1);
                return;
            }
            switch (offset)
            {
                case REG_MV_MATRIX: _mvMatrix = value & MV_MASK; return;
                case REG_CLIPCHECK: ClipCheck = value; return;
                case REG_VDC_MATRIX: _vdcMatrix = value & VDC_MASK; return;
            }
        }

        // The product of chapter 5: C = A x I x B, with I a diagonal of ones and minus ones. The
        // elements of A and C lie `step` registers apart; B is stored column by column.
        private void RunCommand(uint command, int step)
        {
            int rows = (int)(command >> 30) + 1;
            int columns = (int)((command >> 28) & 3) + 1;
            uint a = command >> 16;
            uint b = command >> 8;
            Span<double> result = stackalloc double[4];
            for (int column = 0; column < columns; column++)
            {
                double sum = 0;
                for (int row = 0; row < rows; row++)
                {
                    double term = Data(a + (uint)(row * step)) * Data(b + (uint)(column * rows + row));
                    bool minus = ((command >> (27 - row)) & 1) != 0;
                    sum += minus ? -term : term;
                }
                result[column] = sum;
            }
            // Stored after the last column, so that C may lie over A or B.
            for (int column = 0; column < columns; column++)
                Store(command + (uint)(column * step), result[column]);
        }

        // An indexed address register: Y, Z and W only go to their data register, X starts the
        // transformation (chapter 4). "The size and the sign are cleared whenever an X value is
        // entered" (3.2), so Z and W count for the X that follows them.
        private void WriteIndexed(uint offset, uint value)
        {
            uint block = offset & INDEXED_BLOCK_MASK;
            uint type = offset >> INDEXED_TYPE_SHIFT;
            if (type > (uint)DataType.Float || block >= INDEXED_BLOCK_END || (block & INDEXED_GAP) != 0) return;

            uint axis = (block & INDEXED_AXIS_MASK) >> 2;
            _data[DATA_POINT + axis] = FromRegister(value, (DataType)type, 0);
            if (axis == 2) _mvMatrix |= MV_SIZE_HAS_Z;
            if (axis == 3) _mvMatrix |= MV_SIZE_HAS_W;
            if (axis != 0) return;

            TransformPoint((block & INDEXED_RELATIVE) != 0, REG_INDEXED + (block & INDEXED_OBJECT_MASK));
            _mvMatrix &= ~(MV_SIZE_HAS_Z | MV_SIZE_HAS_W);
        }

        // The pipeline of Figure 3-1. `fbcObject` is the FBC register of the same object, absolute X.
        private void TransformPoint(bool relative, uint fbcObject)
        {
            bool homogeneous = (_mvMatrix & MV_SIZE_HAS_W) != 0;
            double z = (_mvMatrix & MV_SIZE_HAS_Z) != 0 ? _data[DATA_POINT + 2] : 0;
            double w = homogeneous ? _data[DATA_POINT + 3] : 1;
            int columns = (int)((_mvMatrix >> MV_COLUMNS_SHIFT) & 3) + 1;
            bool hasZRow = (_mvMatrix & MV_FOUR_ROWS) != 0;
            uint rows = hasZRow ? 4u : 3u;

            Span<double> output = stackalloc double[4];
            for (int column = 0; column < columns; column++)
            {
                uint first = _mvMatrix + (uint)column * rows;
                // A relative point is added to the last result, which takes the place of the matrix's
                // translation row (3.2).
                double translation = relative ? _data[DATA_MV_OUT + column] : Data(first + rows - 1);
                output[column] = _data[DATA_POINT] * Data(first) + _data[DATA_POINT + 1] * Data(first + 1)
                               + (hasZRow ? z * Data(first + 2) : 0) + w * translation;
            }
            for (int column = 0; column < columns; column++)
                Store((uint)(DATA_MV_OUT + column), output[column]);

            double size = columns == 4 ? output[3] : w;
            bool clip = (_clipCheck & CLIP_ENABLE) != 0;
            if (clip) CheckClip(output, columns, size, w < 0);

            bool divide = (_mvMatrix & MV_DIVIDE_EN) != 0;
            // "The VDC is assumed to be enabled if the perspective divide is enabled" (3.5).
            bool vdc = divide || (_vdcMatrix & VDC_EN) != 0;
            bool load = (_mvMatrix & MV_AUTOLOAD_EN) != 0;
            if (!vdc)
            {
                // The result of MV is loaded with "not setting any clip check, divide, or VDC enable
                // bits" (3.2).
                if (load && !clip) LoadFbc(fbcObject, DATA_MV_OUT, columns >= 3, columns >= 2);
                return;
            }

            bool hasZ = (_vdcMatrix & VDC_3D) != 0;
            int axes = hasZ ? 3 : 2;
            for (int axis = 0; axis < axes; axis++)
            {
                double value = divide ? output[axis] / size : output[axis];
                uint element = _vdcMatrix + (uint)(axis * 2);
                Store((uint)(DATA_VDC_OUT + axis), value * Data(element) + Data(element + 1));
            }
            if (load) LoadFbc(fbcObject, DATA_VDC_OUT, hasZ, true);
        }

        // Z, then Y, then X (3.2, 3.5). The result of a relative point is already a whole position, so
        // it goes to the absolute registers; the FBC adds its raster offset there.
        private void LoadFbc(uint fbcObject, int source, bool hasZ, bool hasY)
        {
            if (hasZ) _loadFbc(fbcObject + 8, ToWhole(_data[source + 2], 1));
            if (hasY) _loadFbc(fbcObject + 4, ToWhole(_data[source + 1], 1));
            _loadFbc(fbcObject, ToWhole(_data[source], 1));
        }

        // The comparisons of Figure 3-5 for each axis, and what they collect. X and Y lie between -w
        // and w, Z between 0 and w.
        private void CheckClip(ReadOnlySpan<double> output, int columns, double w, bool negative)
        {
            int axes = Math.Min(columns, 3);
            for (int axis = 0; axis < axes; axis++)
            {
                int shift = axis * AXIS_SHIFT;
                uint bits = _clipCheck >> shift;
                bool lowOn = (bits & AXIS_LT_EN) != 0;
                bool highOn = (bits & AXIS_GT_EN) != 0;
                double value = output[axis];
                double low = axis == 2 ? 0 : -w;
                bool below = negative ? value <= low || !lowOn : value < low && lowOn;
                bool above = negative ? value >= w || !highOn : value > w && highOn;

                uint result = below && above ? AXIS_ACC_BACKSIDE : below ? AXIS_ACC_LT : above ? AXIS_ACC_GT : AXIS_ACC_INSIDE;
                if (below) result |= AXIS_LT;
                if (above) result |= AXIS_GT;
                _clipCheck = (_clipCheck & ~((AXIS_LT | AXIS_GT) << shift)) | (result << shift);
            }
        }

        // A pointer into the registers has six bits, so it runs on from DATA63 to DATA00.
        private double Data(uint pointer)
        {
            return _data[pointer & POINTER_MASK];
        }

        // Overflows and divisions by zero are collected in TEC EXCEPTION (3.3).
        private void Store(uint pointer, double value)
        {
            if (!double.IsFinite(value))
            {
                _clipCheck |= CLIP_EXCEPTION;
                value = 0;
            }
            _data[pointer & POINTER_MASK] = value;
        }

        // INTERNAL0 and INTERNAL1 save and bring back a register in two parts. Their layout is not
        // published; here they are the high and the low half of the double, so nothing gets lost.
        private double FromRegister(uint value, DataType type, double old)
        {
            switch (type)
            {
                case DataType.Integer: return (int)value;
                case DataType.Fixed: return (int)value / FIXED_ONE;
                case DataType.Internal0:
                    return BitConverter.UInt64BitsToDouble(((ulong)value << 32) | (uint)BitConverter.DoubleToUInt64Bits(old));
                case DataType.Internal1:
                    return BitConverter.UInt64BitsToDouble((BitConverter.DoubleToUInt64Bits(old) & 0xFFFFFFFF00000000UL) | value);
                case DataType.Float:
                    float number = BitConverter.UInt32BitsToSingle(value);
                    if (float.IsFinite(number)) return number;
                    _clipCheck |= CLIP_EXCEPTION;
                    return 0;
                default: return old;
            }
        }

        private uint ToRegister(double value, DataType type)
        {
            switch (type)
            {
                case DataType.Integer: return (uint)ToWhole(value, 1);
                case DataType.Fixed: return (uint)ToWhole(value, FIXED_ONE);
                case DataType.Float: return BitConverter.SingleToUInt32Bits((float)value);
                case DataType.Internal0: return (uint)(BitConverter.DoubleToUInt64Bits(value) >> 32);
                case DataType.Internal1: return (uint)BitConverter.DoubleToUInt64Bits(value);
                default: return 0;
            }
        }

        // The nearest whole number of value x scale. One that does not fit ends at the largest number
        // and sets TEC EXCEPTION ("output conversions", 3.3).
        private int ToWhole(double value, double scale)
        {
            double whole = Math.Floor(value * scale + 0.5);
            if (whole >= int.MinValue && whole <= int.MaxValue) return (int)whole;
            _clipCheck |= CLIP_EXCEPTION;
            return whole > 0 ? int.MaxValue : int.MinValue;
        }
    }
}
