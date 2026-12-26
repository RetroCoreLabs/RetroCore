//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Dasd
{
    /// <summary>
    /// How the records of a track are laid out in time around the track, per drive family.
    /// </summary>
    /// <remarks>
    /// Each rule gives the length of one record in the drive's own time units ("cells"), so the
    /// angular position of every record follows from the records ahead of it on the track.
    /// </remarks>
    public enum S370DasdLayoutRule
    {
        /// <summary>
        /// 3330: record length KL + DL + C, C = 135 without a key and 191 with one; record 1
        /// starts 237 cells after index; 13440 cells per track (128 sectors of 105).
        /// GA26-1592-5 page 70 and GA26-1661-9 page 5-9.
        /// </summary>
        Ibm3330 = 0,

        /// <summary>
        /// 3350: record length KL + DL + C, C = 187 without a key and 267 with one; record 1
        /// starts 389 cells after index; 19968 cells (128 sectors of 156). GA26-1661-9 page 5-9.
        /// </summary>
        Ibm3350 = 1,

        /// <summary>
        /// 3380: KL and DL each plus 12 rounded up to a multiple of 32 (KL zero stays zero),
        /// C = 480 without a key and 704 with one; record 1 starts 1248 cells after index;
        /// 49728 cells (222 sectors of 224). GA26-1661-9 page 5-9.
        /// </summary>
        Ibm3380 = 2,

        /// <summary>
        /// 3390: cells = 10 + K + D, K = 0 without a key, else 9 + ceil((KL + 6 KN + 6) / 34)
        /// with KN = ceil((KL + 6) / 232), D likewise for DL; 1749 cells per track counting
        /// record 0 (GX26-4577-0 "Determining Track Capacity"). Where the home address sits and
        /// how cells map to sectors is not in that card: see <see cref="S370DasdProfile.Ibm3390"/>.
        /// </summary>
        Ibm3390 = 3,

        /// <summary>
        /// 3340/3344: record length KL + DL + C, C = 167 without a key and 242 with one; record 1
        /// starts 353 cells after index; 8960 cells (64 sectors, 0-63, of 140).
        /// GA26-1661-9 pages 5-9 and 4-75 (Set Sector ranges).
        /// </summary>
        Ibm3340 = 4,

        /// <summary>
        /// 3375: KL and DL each rounded up to a multiple of 32, C = 384 without a key and 544
        /// with one; record 1 starts 832 cells after index; 37632 cells (196 sectors, 0-195, of
        /// 192). GA26-1661-9 pages 5-9 and 4-75.
        /// </summary>
        Ibm3375 = 5,

        /// <summary>
        /// 2314: a data record (not the last) is 101 + 2137 DL / 2048 bytes without a key and
        /// 146 + 2137 (KL + DL) / 2048 with one; the last record is DL, or 45 + KL + DL with a
        /// key; 7294 bytes a track with the standard record 0 (A26-3599-4 Figures 13 and 14,
        /// page 13: the formula reproduces every column of Figure 14 with the division rounded down).
        /// </summary>
        Ibm2314 = 6,

        /// <summary>
        /// 2311: a data record (not the last) is 61 + 537 (KL + DL) / 512 bytes, plus 20 with a
        /// key; the last record is KL + DL, plus 20 with a key; 3625 bytes a track (X20-1705-1;
        /// the formula gives the card's 3605 for one keyed record and 1111 for three).
        /// </summary>
        Ibm2311 = 7,
    }

    /// <summary>
    /// The control unit a drive is attached through; it decides the command table and the sense layout.
    /// </summary>
    public enum S370DasdControlUnit
    {
        /// <summary>
        /// IBM 3830 Storage Control Model 1 (3330), GA26-1592-5.
        /// </summary>
        Ibm3830Model1 = 0,

        /// <summary>
        /// IBM 3880 Storage Control (3350, 3380), GA26-1661-9.
        /// </summary>
        Ibm3880 = 1,

        /// <summary>
        /// IBM 3990 Storage Control Model 3 (3390). IBM's own reference (GA32-0099) has not been
        /// found; the 3990-3 interface is taken from a compatible control unit's reference that
        /// documents it, the StorageTek 9500 Shared Virtual Array Reference MP4005C (June 2000):
        /// Sense (32 bytes, chapter 3), Sense ID (page 45) and Read Device Characteristics
        /// (page 35, Appendix A). Bytes that reference marks "Reserved for the SVA" or that
        /// describe the SVA's own hardware are not known for an IBM 3990 and are given as zero.
        /// </summary>
        Ibm3990 = 2,

        /// <summary>
        /// The 2314's own storage control (or a 2844), A26-3599-4: six sense bytes (Figure 23),
        /// the command set of Figure 19 (no Space Count, no rotational position sensing, no Sense ID).
        /// </summary>
        Ibm2314 = 3,

        /// <summary>
        /// IBM 2841 Storage Control with 2311 drives, GA26-5988-7: six sense bytes (Figures 15
        /// and 16), the command set of Figure 10 (Space Count, no rotational position sensing, no Sense ID).
        /// </summary>
        Ibm2841 = 4,

        /// <summary>
        /// IBM 3830 Storage Control Model 2 with the microcode that supports the 3350,
        /// GA26-1617-5 (April 1977, revised by TNL GN26-0338, January 1978): command summary
        /// Figure 11 (page 18), 3350 sense Figures 32-37 (pages 95-100).
        /// </summary>
        Ibm3830Model2 = 5,
    }

    /// <summary>
    /// One drive model on one control unit: the command table, the track layout in time, and the
    /// mechanical times, each with its source.
    /// </summary>
    /// <remarks>
    /// <para>Times are settable: a figure that comes from a manual says so in the factory method;
    /// a figure that is chosen (no source found) says "chosen".</para>
    /// <para>Seek time between cylinders is not given as a curve by any manual read. The model
    /// uses the three figures the manuals give (one cylinder, average, full stroke) and draws
    /// straight lines between them, with the average at one third of the cylinders: GA26-1664-3
    /// (3380, Figure 15, note 1) defines its average that way. The straight lines are chosen.</para>
    /// </remarks>
    public sealed class S370DasdProfile
    {
        private S370DasdProfile(string name, ushort deviceType, S370DasdControlUnit controlUnit, S370DasdLayoutRule layout)
        {
            Name = name;
            DeviceType = deviceType;
            ControlUnit = controlUnit;
            Layout = layout;
        }

        /// <summary>
        /// Gets the model name, for example "3330 on 3830-1".
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the device type the image must hold, for example 0x3330.
        /// </summary>
        public ushort DeviceType { get; }

        /// <summary>
        /// Gets the control unit.
        /// </summary>
        public S370DasdControlUnit ControlUnit { get; }

        /// <summary>
        /// Gets the track layout rule.
        /// </summary>
        public S370DasdLayoutRule Layout { get; }

        /// <summary>
        /// Gets or sets the time of one disk revolution in nanoseconds.
        /// </summary>
        public long RevolutionNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets the number of layout cells in one revolution.
        /// </summary>
        public int CellsPerRevolution { get; set; }

        /// <summary>
        /// Gets or sets the cell where record 1 starts when record 0 is the standard one (no key,
        /// 8 data bytes); record 0 starts that many cells earlier than its own length.
        /// </summary>
        public int Record1Start { get; set; }

        /// <summary>
        /// Gets or sets the number of sectors (rotational position sensing) per track.
        /// </summary>
        public int Sectors { get; set; }

        /// <summary>
        /// Gets or sets the cells per sector.
        /// </summary>
        public int CellsPerSector { get; set; }

        /// <summary>
        /// Gets or sets how much smaller than the Set Sector value a Read Sector answers when no
        /// record was processed since; -1 when the manual says the value is unpredictable (then
        /// zero is answered: reference behaviour, no IBM source found).
        /// </summary>
        public int ReadSectorAfterSetSector { get; set; }

        /// <summary>
        /// Gets or sets the seek time for one cylinder, in nanoseconds.
        /// </summary>
        public long SeekOneCylinderNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets the average seek time (one third of the cylinders), in nanoseconds.
        /// </summary>
        public long SeekAverageNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets the full-stroke seek time, in nanoseconds.
        /// </summary>
        public long SeekMaximumNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets the time to switch heads within a cylinder (Seek Head), in nanoseconds.
        /// Chosen as 0 for every model: no manual read gives it.
        /// </summary>
        public long HeadSwitchNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets the seven Sense ID bytes, or null when the control unit has no Sense ID
        /// command (the 3830 Model 1: unit check, command reject, GA26-1592-5 Figure 12).
        /// </summary>
        public byte[]? SenseIdBytes { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether Read Multiple Count, Key and Data (5E) is in
        /// the command table (GA26-1661-9 page 4-54; not in the 3830 Model 1 table).
        /// </summary>
        public bool HasReadMultipleCkd { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the drive has record overflow: Write Special
        /// Count, Key and Data, and reads and writes that go on across the head switch at index
        /// while a segment's flag byte bit 4 is on. GA26-1661-9 page 1-6: "a standard feature on
        /// 3330, 3333, 3340, 3344, and 3350 devices; it is not applicable on 3370s, 3375s, or
        /// 3380s"; GA26-1592-5 page 67 for the 3330 on the 3830-1. Off for the 3390: no source
        /// read gives the feature for it.
        /// </summary>
        public bool RecordOverflow { get; set; }

        /// <summary>
        /// Gets or sets the drive model byte where the sense layout depends on it (0x11 for the
        /// 3330 Model 11: GA26-1661-9 page 8-7 gives sense byte 6 bits 1 and 2 as cylinder 512
        /// and 256 for it, bit 1 as cylinder 256 for Models 1 and 2). Zero when it does not matter.
        /// </summary>
        public byte DeviceModel { get; set; }

        /// <summary>
        /// Gets or sets the physical drive number 0-7 reported in sense byte 4.
        /// </summary>
        public int PhysicalDrive { get; set; }

        /// <summary>
        /// Gets the number of sense bytes the Sense command transfers: 24 on the 3830 and 3880
        /// (GA26-1592-5 page 49, GA26-1661-9 chapter 12), 32 on the 3990 (SVA reference page 44).
        /// </summary>
        public int SenseLength => ControlUnit == S370DasdControlUnit.Ibm3990 ? 32 : IsSixByteSense ? 6 : 24;

        /// <summary>
        /// Gets a value indicating whether the control unit has the six-byte sense of the 2314
        /// and 2841 (A26-3599-4 Figure 23, GA26-5988-7 Figures 15 and 16): byte 3 drive status,
        /// byte 4 the drive, byte 5 the overflow restart code.
        /// </summary>
        public bool IsSixByteSense => ControlUnit == S370DasdControlUnit.Ibm2314 || ControlUnit == S370DasdControlUnit.Ibm2841;

        /// <summary>
        /// Gets or sets the cell a last record may not go past, where the manuals charge the last
        /// record on a track less than the others (2311, 2314); zero means the end of the revolution.
        /// </summary>
        public int TrackEndCell { get; set; }

        /// <summary>
        /// Gets or sets the 3990 storage control model byte given in Sense ID byte 3 and Read
        /// Device Characteristics byte 2. SVA reference page 46 Table 2-15 and Appendix A: 0xCC
        /// a 3990-3 on a synchronous (parallel) channel, 0xEC nonsynchronous. Chosen 0xCC: the
        /// model 3 is the only one that reference documents, and the channel here is parallel.
        /// </summary>
        public byte ControlUnitModel { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the 3880 has the "speed matching buffer for 3380"
        /// feature (GA26-1661-9 page 1-5). Only with it are Define Extent, Locate Record, Write
        /// Update Data, Write Update Key and Data and Write CKD Next Track valid (pages 4-23,
        /// 4-26, 4-85, 4-86, 4-87). It cannot be used with the 3380 Extended Attachment (page
        /// 1-5). CHOSEN default: off.
        /// </summary>
        public bool SpeedMatchingBuffer { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the drive has the dynamic path selection
        /// function (3380 AA4 on a 3880 Model 2 or 3, GA26-1661-9 page 4-1). Only with it are Set
        /// Path Group ID, Sense Path Group ID and Suspend Multipath Reconnection valid (pages
        /// 4-19, 4-20, 4-60; sense byte 0 bit 0, page 12-1). The 3990 always has these commands
        /// (SVA reference Table 2-2 page 30). CHOSEN default: off.
        /// </summary>
        public bool DynamicPathSelection { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the 3880 Model 3 has the 3380 Extended Attachment
        /// (GA26-1661-9 page 1-9). Read Device Characteristics is "supported only by the 3380
        /// Extended Attachment feature and the 3880 Model 3 with ... Feature 3005" (page 4-69).
        /// CHOSEN default: off.
        /// </summary>
        public bool ExtendedAttachment { get; set; }

        /// <summary>
        /// Gets the layout cells one record takes on the track.
        /// </summary>
        /// <param name="keyLength">KL.</param>
        /// <param name="dataLength">DL.</param>
        /// <returns>The record length in cells.</returns>
        public int RecordCells(int keyLength, int dataLength)
        {
            switch (Layout)
            {
                // The 2314 and 2311 round down once over KL + DL, so the total is not the sum
                // of the parts (A26-3599-4 Figure 13, X20-1705-1).
                case S370DasdLayoutRule.Ibm2314:
                    return keyLength == 0 ? 101 + (2137 * dataLength / 2048) : 146 + (2137 * (keyLength + dataLength) / 2048);
                case S370DasdLayoutRule.Ibm2311:
                    return 61 + (keyLength == 0 ? 0 : 20) + (537 * (keyLength + dataLength) / 512);
                default:
                    return CountCells(keyLength) + KeyCells(keyLength) + DataCells(dataLength);
            }
        }

        /// <summary>
        /// Gets the cells a record takes when it is the last one on the track (the formula the
        /// manuals use for the track capacity check).
        /// </summary>
        /// <param name="keyLength">KL.</param>
        /// <param name="dataLength">DL.</param>
        /// <returns>Cells.</returns>
        public int LastRecordCells(int keyLength, int dataLength)
        {
            switch (Layout)
            {
                case S370DasdLayoutRule.Ibm2314:
                    return keyLength == 0 ? dataLength : 45 + keyLength + dataLength;
                case S370DasdLayoutRule.Ibm2311:
                    return keyLength + dataLength + (keyLength == 0 ? 0 : 20);
                default:
                    return RecordCells(keyLength, dataLength);
            }
        }

        /// <summary>
        /// Gets the cells from the start of a record to the end of its count area.
        /// </summary>
        /// <param name="keyLength">KL (some rules charge a key gap).</param>
        /// <returns>Cells.</returns>
        /// <remarks>
        /// The manuals give one total per record, not a split between count, key and data. The
        /// split is chosen: the count area takes the whole overhead of a keyless record (the C
        /// value without a key), the key takes KL plus the extra overhead a key costs, and the
        /// data takes DL. For the 3390 the card's own terms (C, K, D) are used directly.
        /// </remarks>
        public int CountCells(int keyLength)
        {
            switch (Layout)
            {
                case S370DasdLayoutRule.Ibm3330: return 135;
                case S370DasdLayoutRule.Ibm3350: return 187;
                case S370DasdLayoutRule.Ibm3380: return 480;
                case S370DasdLayoutRule.Ibm3340: return 167;
                case S370DasdLayoutRule.Ibm3375: return 384;
                case S370DasdLayoutRule.Ibm2314: return 101;
                case S370DasdLayoutRule.Ibm2311: return 61;
                default: return 10;
            }
        }

        /// <summary>
        /// Gets the cells of the key area (zero for KL zero).
        /// </summary>
        /// <param name="keyLength">KL.</param>
        /// <returns>Cells.</returns>
        public int KeyCells(int keyLength)
        {
            if (keyLength == 0) return 0;
            switch (Layout)
            {
                case S370DasdLayoutRule.Ibm3330: return keyLength + (191 - 135);
                case S370DasdLayoutRule.Ibm3350: return keyLength + (267 - 187);
                case S370DasdLayoutRule.Ibm3380: return RoundUp32(keyLength + 12) + (704 - 480);
                case S370DasdLayoutRule.Ibm3340: return keyLength + (242 - 167);
                case S370DasdLayoutRule.Ibm3375: return RoundUp32(keyLength) + (544 - 384);
                case S370DasdLayoutRule.Ibm2314: return 45 + (2137 * keyLength / 2048);
                case S370DasdLayoutRule.Ibm2311: return 20 + (537 * keyLength / 512);
                default: return Cells3390(keyLength);
            }
        }

        /// <summary>
        /// Gets the cells of the data area.
        /// </summary>
        /// <param name="dataLength">DL.</param>
        /// <returns>Cells.</returns>
        public int DataCells(int dataLength)
        {
            switch (Layout)
            {
                case S370DasdLayoutRule.Ibm3330:
                case S370DasdLayoutRule.Ibm3350:
                case S370DasdLayoutRule.Ibm3340:
                    return dataLength;
                case S370DasdLayoutRule.Ibm3375:
                    return RoundUp32(dataLength);
                case S370DasdLayoutRule.Ibm2314:
                    return 2137 * dataLength / 2048;
                case S370DasdLayoutRule.Ibm2311:
                    return 537 * dataLength / 512;
                case S370DasdLayoutRule.Ibm3380:
                    return RoundUp32(dataLength + 12);
                default:
                    return Cells3390(dataLength);
            }
        }

        /// <summary>
        /// Seek time from one cylinder to another.
        /// </summary>
        /// <param name="from">Cylinder now.</param>
        /// <param name="to">Target cylinder.</param>
        /// <param name="cylinders">Cylinders of the volume.</param>
        /// <returns>Nanoseconds (0 when no movement).</returns>
        public long SeekNanoseconds(int from, int to, int cylinders)
        {
            int d = Math.Abs(to - from);
            if (d == 0) return 0;
            int third = Math.Max(2, (cylinders - 1) / 3);
            int full = Math.Max(third + 1, cylinders - 1);
            if (d <= third)
            {
                return SeekOneCylinderNanoseconds + ((SeekAverageNanoseconds - SeekOneCylinderNanoseconds) * (d - 1) / (third - 1));
            }

            if (d >= full) return SeekMaximumNanoseconds;
            return SeekAverageNanoseconds + ((SeekMaximumNanoseconds - SeekAverageNanoseconds) * (d - third) / (full - third));
        }

        /// <summary>
        /// A 3330 on a 3830 Storage Control Model 1 (GA26-1592-5).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// Page 3: seek 10 ms one cylinder, 30 ms average, 55 ms maximum; rotational delay
        /// maximum 16.7 ms (one revolution); 806 thousand bytes per second, which matches the
        /// 13440 cells of page 70 (806000 x 0.0167 = 13460). Page 48: Read Sector after Set
        /// Sector answers the Set Sector value minus 3.
        /// </remarks>
        public static S370DasdProfile Ibm3330() => new S370DasdProfile("3330 on 3830-1", 0x3330, S370DasdControlUnit.Ibm3830Model1, S370DasdLayoutRule.Ibm3330)
        {
            RevolutionNanoseconds = 16_700_000,
            CellsPerRevolution = 128 * 105,
            Record1Start = 237,
            Sectors = 128,
            CellsPerSector = 105,
            ReadSectorAfterSetSector = 3,
            SeekOneCylinderNanoseconds = 10_000_000,
            SeekAverageNanoseconds = 30_000_000,
            SeekMaximumNanoseconds = 55_000_000,
            SenseIdBytes = null,
            HasReadMultipleCkd = false,
            RecordOverflow = true,
        };

        /// <summary>
        /// A 3330 Model 11 on a 3880 Storage Control (GA26-1661-9, GA26-1615-3).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// The 3830 Model 1 (GA26-1592-5) does not attach the Model 11; the 3880 does
        /// (GA26-1661-9 chapter 8, "Sense Bytes - 3330"). The track is the 3330 one: GA26-1661-9
        /// page 5-9 gives one 3330 formula for all models (13440 cells, record 1 at 237).
        /// GA26-1615-3 "Access Motion Time": 10 ms cylinder to cylinder, 30 ms average, 55 ms
        /// maximum; "Rotational Delay": maximum 16.7 ms; 806,000 bytes per second.
        /// GA26-1661-9 page 4-57: Read Sector after Set Sector answers the value minus four
        /// (3330/3350); page 4-59 Figure 4-3: Sense ID FF 3880 01 3330 11. Record overflow is
        /// standard on the 3330 (page 1-6).
        /// </remarks>
        public static S370DasdProfile Ibm3330Model11() => new S370DasdProfile("3330-11 on 3880", 0x3330, S370DasdControlUnit.Ibm3880, S370DasdLayoutRule.Ibm3330)
        {
            RevolutionNanoseconds = 16_700_000,
            CellsPerRevolution = 128 * 105,
            Record1Start = 237,
            Sectors = 128,
            CellsPerSector = 105,
            ReadSectorAfterSetSector = 4,
            SeekOneCylinderNanoseconds = 10_000_000,
            SeekAverageNanoseconds = 30_000_000,
            SeekMaximumNanoseconds = 55_000_000,
            SenseIdBytes = new byte[] { 0xFF, 0x38, 0x80, 0x01, 0x33, 0x30, 0x11 },
            HasReadMultipleCkd = true,
            RecordOverflow = true,
            DeviceModel = 0x11,
        };

        /// <summary>
        /// A 3350 in native mode on a 3880 Storage Control (GA26-1661-9, GX20-1983-0).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// GX20-1983-0 "Speed": seek 10 ms cylinder to cylinder, 25 ms average, 50 ms maximum;
        /// latency maximum 16.7 ms; 1198 KB per second (x 0.0167 = 20007, the layout has 19968
        /// cells). GA26-1661-9 page 4-57: Read Sector after Set Sector answers the value minus
        /// four; page 4-59: Sense ID FF 3880 01 3350 00.
        /// </remarks>
        public static S370DasdProfile Ibm3350() => new S370DasdProfile("3350 on 3880", 0x3350, S370DasdControlUnit.Ibm3880, S370DasdLayoutRule.Ibm3350)
        {
            RevolutionNanoseconds = 16_700_000,
            CellsPerRevolution = 128 * 156,
            Record1Start = 389,
            Sectors = 128,
            CellsPerSector = 156,
            ReadSectorAfterSetSector = 4,
            SeekOneCylinderNanoseconds = 10_000_000,
            SeekAverageNanoseconds = 25_000_000,
            SeekMaximumNanoseconds = 50_000_000,
            SenseIdBytes = new byte[] { 0xFF, 0x38, 0x80, 0x01, 0x33, 0x50, 0x00 },
            HasReadMultipleCkd = true,
            RecordOverflow = true,
        };

        /// <summary>
        /// A 3340 with a 3348 data module on a 3880 Storage Control (GA26-1661-9, GA26-1619-4).
        /// </summary>
        /// <param name="seventyMegabyte">True for a 3348 Model 70 module, false for Model 35.</param>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// GA26-1619-4 "Access Motion Time": at least 10 ms to the next cylinder, 50 ms maximum,
        /// 25 ms average; "Rotational Delay": maximum 20.24 ms. GX20-1979-0: 885 KB per second,
        /// track capacity 8368. GA26-1661-9 page 5-8: rotational position sensing is a special
        /// feature on the 3340; this profile has it installed (a drive without it answers Read
        /// Sector differently, page 4-57, and is not modelled). Page 4-57: Read Sector after Set
        /// Sector is minus three on the 3340/3344. Page 4-59 Figure 4-3: Sense ID FF 3880 01 3340
        /// then 01 (35 MB module) or 02 (70 MB). Page 1-6: record overflow is standard.
        /// </remarks>
        public static S370DasdProfile Ibm3340(bool seventyMegabyte) => new S370DasdProfile(seventyMegabyte ? "3340-70 on 3880" : "3340-35 on 3880", 0x3340, S370DasdControlUnit.Ibm3880, S370DasdLayoutRule.Ibm3340)
        {
            RevolutionNanoseconds = 20_240_000,
            CellsPerRevolution = 64 * 140,
            Record1Start = 353,
            Sectors = 64,
            CellsPerSector = 140,
            ReadSectorAfterSetSector = 3,
            SeekOneCylinderNanoseconds = 10_000_000,
            SeekAverageNanoseconds = 25_000_000,
            SeekMaximumNanoseconds = 50_000_000,
            SenseIdBytes = new byte[] { 0xFF, 0x38, 0x80, 0x01, 0x33, 0x40, (byte)(seventyMegabyte ? 0x02 : 0x01) },
            HasReadMultipleCkd = true,
            RecordOverflow = true,
        };

        /// <summary>
        /// A 3375 on a 3880 Storage Control without the speed matching buffer (GA26-1661-9, GA26-1666-2).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// GA26-1666-2 Figure 1: average seek 19 ms, full track rotation 20.2 ms, 1.859 MB per
        /// second, 959 cylinders of 12 tracks, 35,616 bytes a track. That manual gives no
        /// one-cylinder or full-stroke seek time; the 3350's 10 ms and 50 ms are NOT used:
        /// <see cref="SeekOneCylinderNanoseconds"/> and <see cref="SeekMaximumNanoseconds"/> are
        /// set to the average as well, so every move takes the one published figure. GA26-1661-9
        /// page 4-57: Read Sector after Set Sector is unpredictable on a 3375 (zero is answered).
        /// Page 4-59 Figure 4-3: Sense ID FF 3880 01 3375 00 (byte 3 is C1 or E1 with the speed
        /// matching buffer, which is not set here). Page 1-6 and GA26-1666-2: no record overflow.
        /// </remarks>
        public static S370DasdProfile Ibm3375() => new S370DasdProfile("3375 on 3880", 0x3375, S370DasdControlUnit.Ibm3880, S370DasdLayoutRule.Ibm3375)
        {
            RevolutionNanoseconds = 20_200_000,
            CellsPerRevolution = 196 * 192,
            Record1Start = 832,
            Sectors = 196,
            CellsPerSector = 192,
            ReadSectorAfterSetSector = -1,
            SeekOneCylinderNanoseconds = 19_000_000,
            SeekAverageNanoseconds = 19_000_000,
            SeekMaximumNanoseconds = 19_000_000,
            SenseIdBytes = new byte[] { 0xFF, 0x38, 0x80, 0x01, 0x33, 0x75, 0x00 },
            HasReadMultipleCkd = true,
        };

        /// <summary>
        /// A 2314 Model 1 with its own storage control (A26-3599-4).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// Page 13: one revolution 25 ms; Figure 15: access 25 ms minimum, 75 ms average, 135 ms
        /// maximum (Model 1); page 12: 312,000 bytes per second, so a revolution is 7800 bytes.
        /// The cells are bytes. Record 1 starts 7800 - 7294 = 506 bytes after index, so a full
        /// track record ends at index: the manual gives the track capacity, not where the home
        /// address gaps fall, so that split is derived, not read. Record 0 used for data then
        /// holds 7403 (Figure 14), which the formula gives too. Page 4: record overflow is standard.
        /// </remarks>
        public static S370DasdProfile Ibm2314() => new S370DasdProfile("2314", 0x2314, S370DasdControlUnit.Ibm2314, S370DasdLayoutRule.Ibm2314)
        {
            RevolutionNanoseconds = 25_000_000,
            CellsPerRevolution = 7800,
            Record1Start = 506,
            TrackEndCell = 7800,
            ReadSectorAfterSetSector = -1,
            SeekOneCylinderNanoseconds = 25_000_000,
            SeekAverageNanoseconds = 75_000_000,
            SeekMaximumNanoseconds = 135_000_000,
            RecordOverflow = true,
        };

        /// <summary>
        /// A 2311 on a 2841 Storage Control (GA26-5988-7, X20-1705-1).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// X20-1705-1: 0.0064103 ms a byte (156,000 bytes per second), average rotational delay
        /// 12.5 ms, so a 25 ms revolution of 3900 bytes; average access 75 ms. GA26-5988-7 PDF page 59,
        /// Figure 41 "2311 Access Times": 25 ms to the next cylinder, 135 ms from cylinder 202
        /// to 000. Record 1 starts 3900 - 3625 = 275 bytes after index (derived as for the 2314).
        /// The 2841 command table (Figure 10) has Write Special CKD and sense byte 5 the overflow
        /// restart codes, so record overflow is on.
        /// </remarks>
        public static S370DasdProfile Ibm2311() => new S370DasdProfile("2311 on 2841", 0x2311, S370DasdControlUnit.Ibm2841, S370DasdLayoutRule.Ibm2311)
        {
            RevolutionNanoseconds = 25_000_000,
            CellsPerRevolution = 3900,
            Record1Start = 275,
            TrackEndCell = 3900,
            ReadSectorAfterSetSector = -1,
            SeekOneCylinderNanoseconds = 25_000_000,
            SeekAverageNanoseconds = 75_000_000,
            SeekMaximumNanoseconds = 135_000_000,
            RecordOverflow = true,
        };

        /// <summary>
        /// A 3350 in native mode on a 3830 Storage Control Model 2 (GA26-1617-5, GA26-1638-0).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// The drive and its track are the same as <see cref="Ibm3350"/> (GA26-1638-0,
        /// GA26-1661-9 page 5-9). GA26-1617-5 page 47: Sense I/O Type FF 3830 02 3350 00.
        /// Page 46 gives Read Sector after Set Sector (no record processed) as "the value derived
        /// from the last Set Sector command" without the amount; the four of the same drive on a
        /// 3880 (GA26-1661-9 page 4-57) is CHOSEN.
        /// Sense bytes 4-6 have the 3880 layout (Figures 35 and 36, pages 98-99).
        /// </remarks>
        public static S370DasdProfile Ibm3350On3830Model2() => new S370DasdProfile("3350 on 3830-2", 0x3350, S370DasdControlUnit.Ibm3830Model2, S370DasdLayoutRule.Ibm3350)
        {
            RevolutionNanoseconds = 16_700_000,
            CellsPerRevolution = 128 * 156,
            Record1Start = 389,
            Sectors = 128,
            CellsPerSector = 156,
            ReadSectorAfterSetSector = 4,
            SeekOneCylinderNanoseconds = 10_000_000,
            SeekAverageNanoseconds = 25_000_000,
            SeekMaximumNanoseconds = 50_000_000,
            SenseIdBytes = new byte[] { 0xFF, 0x38, 0x30, 0x02, 0x33, 0x50, 0x00 },
            HasReadMultipleCkd = true,
            RecordOverflow = true,
        };

        /// <summary>
        /// A 3380 (models A04, AA4, B04) on a 3880 Storage Control (GA26-1661-9, GA26-1664-3).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// GA26-1664-3 Figure 15: seek 3 ms minimum, 16 ms average, 30 ms maximum, average
        /// rotational delay 8.3 ms, 3.0 MB per second; GX26-4577-0 gives the full rotation as
        /// 16.6 ms. GA26-1661-9 page 4-57: Read Sector after Set Sector is unpredictable on a
        /// 3380. Page 4-59: Sense ID FF 3880 03 3380 then the model byte (AA4 and B04 = 02).
        /// </remarks>
        public static S370DasdProfile Ibm3380() => new S370DasdProfile("3380 on 3880", 0x3380, S370DasdControlUnit.Ibm3880, S370DasdLayoutRule.Ibm3380)
        {
            RevolutionNanoseconds = 16_600_000,
            CellsPerRevolution = 222 * 224,
            Record1Start = 1248,
            Sectors = 222,
            CellsPerSector = 224,
            ReadSectorAfterSetSector = -1,
            SeekOneCylinderNanoseconds = 3_000_000,
            SeekAverageNanoseconds = 16_000_000,
            SeekMaximumNanoseconds = 30_000_000,
            SenseIdBytes = new byte[] { 0xFF, 0x38, 0x80, 0x03, 0x33, 0x80, 0x02 },
            HasReadMultipleCkd = true,
        };

        /// <summary>
        /// A 3390 model 1, 2 or 3 on a 3990 Storage Control Model 3 (GX26-4577-0; the 3990-3
        /// interface from the SVA reference MP4005C, see <see cref="S370DasdControlUnit.Ibm3990"/>).
        /// </summary>
        /// <returns>A new profile.</returns>
        /// <remarks>
        /// GX26-4577-0: seek 1.5 ms single cylinder, 9.5 ms average, 18 ms maximum (A14/B14,
        /// A18/B18, B1C), full rotation 14.1 ms, 1749 cells per track counting standard record 0.
        /// CHOSEN, no source read: record 0 starts at cell 0 (the home address takes no time),
        /// 224 sectors of 1749/224 cells, and Read Sector after Set Sector answers zero. The
        /// command table is the 3880 one with the 3990 commands of the Memorex and SVA manuals. Sense ID and
        /// Read Device Characteristics are built from the mounted volume's cylinders
        /// (<see cref="Ibm3390Characteristics"/>), so <see cref="SenseIdBytes"/> stays null.
        /// </remarks>
        public static S370DasdProfile Ibm3390() => new S370DasdProfile("3390 on 3990", 0x3390, S370DasdControlUnit.Ibm3990, S370DasdLayoutRule.Ibm3390)
        {
            RevolutionNanoseconds = 14_100_000,
            CellsPerRevolution = 1749,
            Record1Start = 20,
            Sectors = 224,
            CellsPerSector = 0,
            ReadSectorAfterSetSector = -1,
            SeekOneCylinderNanoseconds = 1_500_000,
            SeekAverageNanoseconds = 9_500_000,
            SeekMaximumNanoseconds = 18_000_000,
            SenseIdBytes = null,
            HasReadMultipleCkd = true,
            ControlUnitModel = 0xCC,
        };

        /// <summary>
        /// The 64 Read Device Characteristics bytes of a 3390 on this 3990, by the cylinders of
        /// the volume, or null when the profile is not a 3390.
        /// </summary>
        /// <param name="cylinders">Cylinders of the mounted volume.</param>
        /// <returns>64 bytes, or null.</returns>
        /// <remarks>
        /// <para>SVA reference Appendix A Table A-1 (pages 223-224), models 1, 2 and 3; the meaning
        /// of each byte is Table 2-6 (page 36). A volume is taken as a model when its cylinders
        /// are the model's primary cylinders (bytes 12-13), or those plus the alternate cylinder
        /// (bytes 28-31: 15 alternate tracks, one cylinder, starting at the first cylinder after
        /// the primary ones). Model 9: 10017 primary and 12 alternate cylinders; its column gives
        /// "3390" as the storage control type in bytes 0-1, taken as a misprint for 3990 (every
        /// other column and every other byte of it agree).</para>
        /// <para>A volume of another size is the smallest model that holds it, with its own
        /// cylinder count as the primary cylinders and the other cylinder numbers moved with
        /// it: reference behaviour, no IBM source found.</para>
        /// <para>Byte 47 (track set) is zero on a parallel channel (note 5). Bytes 54-57 are zero:
        /// in the table they hold the SVA's own features (RAID, compression, snapshot) and its
        /// "real" control unit and OBR codes, which page 42 says are non-zero only when the
        /// device is emulated by another one. That a real 3990 gives zero there is chosen.</para>
        /// </remarks>
        public byte[]? Ibm3390Characteristics(int cylinders)
        {
            if (Layout != S370DasdLayoutRule.Ibm3390) return null;

            // Per model: model byte (5), device type code (11, and the MDR/OBR ids 40-41),
            // primary cylinders (12-13, also the first alternate cylinder 28-29), first
            // diagnostic cylinder (32-33), first device support cylinder (36-37).
            byte model;
            byte typeCode;
            int primary;
            int diagnostic;
            int support;
            int alternateTracks = 0x0F;
            int supportTracks = 0x1E;
            if (cylinders <= 0x459 + 1)
            {
                model = 0x02; typeCode = 0x26; primary = 0x459; diagnostic = 0x45B; support = 0x481;
            }
            else if (cylinders <= 0x8B2 + 1)
            {
                model = 0x06; typeCode = 0x27; primary = 0x8B2; diagnostic = 0x8B4; support = 0x8D9;
            }
            else if (cylinders <= 0xD0B + 1)
            {
                model = 0x0A; typeCode = 0x24; primary = 0xD0B; diagnostic = 0xD0D; support = 0xD19;
            }
            else
            {
                model = 0x0C; typeCode = 0x32; primary = 0x2721; diagnostic = 0x2727; support = 0x274B;
                alternateTracks = 0xB4;
                supportTracks = 0x5A;
            }

            int alternateCylinders = alternateTracks / 15;
            if (cylinders != primary && cylinders != primary + alternateCylinders)
            {
                diagnostic += cylinders - primary;
                support += cylinders - primary;
                primary = cylinders;
            }

            byte[] b = new byte[64];
            b[0] = 0x39; b[1] = 0x90;                  // storage control type 3990
            b[2] = ControlUnitModel;                   // CC = model 3, synchronous
            b[3] = 0x33; b[4] = 0x90;                  // device type 3390
            b[5] = model;
            b[6] = 0xD0; b[7] = 0x00; b[8] = 0x10; b[9] = 0x96; // facilities, model 3 with NVS
            b[10] = 0x20;                              // device class code
            b[11] = typeCode;
            b[12] = (byte)(primary >> 8); b[13] = (byte)primary;
            b[14] = 0x00; b[15] = 0x0F;                // tracks per cylinder
            b[16] = 0xE0;                              // sectors
            b[17] = 0x00; b[18] = 0xE5; b[19] = 0xA2;  // track length 58786
            b[20] = 0x05; b[21] = 0x94;                // length of HA and R0
            b[22] = 0x02;                              // track capacity formula
            b[23] = 0x22;                              // F1
            b[24] = 0x13; b[25] = 0x09;                // F2 F3
            b[26] = 0x06; b[27] = 0x74;                // F4 F5
            b[28] = (byte)(primary >> 8); b[29] = (byte)primary; // first alternate cylinder
            b[30] = 0x00; b[31] = (byte)alternateTracks;
            b[32] = (byte)(diagnostic >> 8); b[33] = (byte)diagnostic;
            b[34] = 0x00; b[35] = (byte)alternateTracks; // diagnostic tracks (the same number)
            b[36] = (byte)(support >> 8); b[37] = (byte)support;
            b[38] = 0x00; b[39] = (byte)supportTracks; // device support tracks
            b[40] = typeCode;                          // MDR record ID
            b[41] = typeCode;                          // OBR record ID
            b[42] = 0x06;                              // control unit type code, model 3
            b[43] = 0x00;                              // parameter length, synchronous
            b[44] = 0xDF; b[45] = 0xEE;                // maximum record zero length 57326
            b[48] = 0x06;                              // F6
            b[49] = 0x77; b[50] = 0x08;                // RPS factors F7 F8
            return b;
        }

        /// <summary>
        /// The cell where a sector starts.
        /// </summary>
        /// <param name="sector">Sector number.</param>
        /// <returns>Cell.</returns>
        public int SectorCell(int sector)
        {
            if (CellsPerSector > 0) return sector * CellsPerSector;
            return (int)((long)sector * CellsPerRevolution / Sectors);
        }

        /// <summary>
        /// The sector a record starts in, by the record's start cell.
        /// </summary>
        /// <param name="cell">Start cell of the record.</param>
        /// <returns>Sector.</returns>
        public int SectorOf(int cell)
        {
            if (CellsPerSector > 0) return cell / CellsPerSector;
            return (int)((long)cell * Sectors / CellsPerRevolution);
        }

        private static int RoundUp32(int value) => (value + 31) & ~31;

        private static int Cells3390(int length)
        {
            int n = (length + 6 + 231) / 232;
            return 9 + ((length + (6 * n) + 6 + 33) / 34);
        }
    }
}
