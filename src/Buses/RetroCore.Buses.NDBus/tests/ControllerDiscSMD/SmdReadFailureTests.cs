//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

using RetroCore.Abstractions.Storage;

namespace RetroCore.Buses.NDBus.Tests.ControllerDiscSMD
{
    /// <summary>
    /// What the SMD controller tells the driver when the disk gives no data for a sector.
    /// </summary>
    /// <remarks>
    /// ND-11.020.01 section 2.5: status bit 7 is "Disk fault, missing read clocks, missing servo
    /// clocks, ECC parity error"; section 3.7.2: that ends the operation abnormally, bit 12. The
    /// clocks of a read come out of the recorded data, so a disk that gives no data gives none.
    /// </remarks>
    [TestFixture]
    public class SmdReadFailureTests
    {
        private const int WMar = 1;
        private const int WBlock = 3;
        private const int RStatus = 4;
        private const int WControl = 5;
        private const int WWc = 7;
        private const ushort Active = 1 << 2;
        private const ushort DeviceClear = 1 << 4;
        private const ushort Multiplex = 0x8000;
        private const ushort Finished = 1 << 3;
        private const ushort OrOfErrors = 1 << 4;
        private const ushort DiskFault = 1 << 7;
        private const ushort AbnormalEnd = 1 << 12;

        [TestCase(0, false, TestName = "Read_NoDataFromTheDisk_SetsDiskFault")]
        [TestCase(2, false, TestName = "ReadParity_NoDataFromTheDisk_SetsDiskFault")]
        [TestCase(3, false, TestName = "Compare_NoDataFromTheDisk_SetsDiskFault")]
        [TestCase(0, true, TestName = "Read_WithData_SetsNoError")]
        [TestCase(2, true, TestName = "ReadParity_WithData_SetsNoError")]
        [TestCase(3, true, TestName = "Compare_WithData_SetsNoError")]
        public void OneSector(int operation, bool diskGivesData)
        {
            NDBusDiscControllerSMD card = new NDBusDiscControllerSMD(ControllerType.SMD_15MHZ_CONTR, 0);
            card.IsMountedCallback = (cid, unit) => unit == 0;
            card.DeviceInfoCallback = (cid, unit) => unit == 0
                ? new DeviceInfo { FilePath = "", Size = 400 * 1024, IsReadOnly = false }
                : null!;
            card.BlockReadCallback = (cid, unit, position, count) => diskGivesData ? new byte[count] : null!;
            card.OnReadWordByVirtualAddress += (uint address, out int data) => data = 0;

            card.Write(WControl, DeviceClear);
            card.Write(WControl, 0);
            card.Read(RStatus);
            card.Write(WMar, 0);
            card.Write(WMar, 0x100);
            card.Write(WWc, 0);
            card.Write(WWc, 512);
            card.Write(WBlock, 0);
            card.Write(WControl, Multiplex);
            card.Write(WBlock, 0);
            card.Write(WControl, (ushort)((operation << 11) | Active));

            int limit = NDBusDiscControllerSMD.SeekFullStrokeTicks + 8 * NDBusDiscControllerSMD.TicksPerRevolution;
            ushort status = card.Read(RStatus);
            for (int t = 0; t < limit && (status & Active) != 0; t++)
            {
                card.Clock();
                status = card.Read(RStatus);
            }

            Assert.That(status & (Active | Finished), Is.EqualTo(Finished), "the operation ended");
            Assert.That(status & (OrOfErrors | DiskFault | AbnormalEnd),
                Is.EqualTo(diskGivesData ? 0 : OrOfErrors | DiskFault | AbnormalEnd), "the error bits");
        }
    }
}
