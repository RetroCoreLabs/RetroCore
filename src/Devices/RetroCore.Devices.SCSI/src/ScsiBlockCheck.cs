//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// VERIFY (10) and REASSIGN BLOCKS of a hard disc: the two commands that take data from the
    /// computer without writing it to the disc.
    /// </summary>
    /// <remarks>
    /// One of these belongs to each hard disc target. The target calls <see cref="NewCommand"/> for
    /// every command, one of the two start methods for these commands, and hands on the bytes of a
    /// DATA OUT phase while <see cref="TakesData"/> is true.
    /// <para>
    /// SCSI-2 (X3.131-1994): 9.2.19 VERIFY, 9.2.11 REASSIGN BLOCKS, 8.2.14 for the sense data.
    /// </para>
    /// </remarks>
    internal sealed class ScsiBlockCheck
    {
        private readonly SCSIFullDevice _target;
        private readonly BlockReader _readBlock;
        private readonly LastBlockSource _lastBlock;

        // The block of data now coming in from the computer.
        private byte[] _incoming = System.Array.Empty<byte>();

        private Work _work;
        private uint _block;        // VERIFY: the block the incoming data is compared with
        private uint _blocksLeft;
        private int _listBytes;     // REASSIGN BLOCKS: length of the list after the header
        private uint _number;       // the block number (or header) now coming in, four bytes
        private bool _listHasBadBlock;
        private uint _badBlock;

        /// <summary>
        /// Creates the check for one hard disc.
        /// </summary>
        /// <param name="target">
        /// The disc on the SCSI bus.
        /// </param>
        /// <param name="readBlock">
        /// Reads one block of the disc.
        /// </param>
        /// <param name="lastBlock">
        /// Gives the number of the disc's last block.
        /// </param>
        public ScsiBlockCheck(SCSIFullDevice target, BlockReader readBlock, LastBlockSource lastBlock)
        {
            _target = target;
            _readBlock = readBlock;
            _lastBlock = lastBlock;
        }

        /// <summary>
        /// Reads one block of the disc.
        /// </summary>
        /// <param name="block">
        /// The block number.
        /// </param>
        /// <returns>
        /// The data, or null when the block cannot be read.
        /// </returns>
        public delegate ByteStore? BlockReader(int block);

        /// <summary>
        /// Gives the number of the last block, the one READ CAPACITY reports.
        /// </summary>
        /// <returns>
        /// The block number.
        /// </returns>
        public delegate uint LastBlockSource();

        private enum Work
        {
            None,
            Compare,
            ReassignHeader,
            ReassignList,
        }

        /// <summary>
        /// True while the bytes of the DATA OUT phase are for this class (<see cref="PutData"/>).
        /// </summary>
        public bool TakesData => _work != Work.None;

        /// <summary>
        /// A new command has come: whatever was going on is over (a bus reset can end a command in
        /// the middle of its data).
        /// </summary>
        public void NewCommand()
        {
            _work = Work.None;
        }

        /// <summary>
        /// Starts the VERIFY (10) in the target's command buffer.
        /// </summary>
        /// <remarks>
        /// Byte 1 bit 1 is BytChk, "byte check". 0: the drive reads the blocks and says whether they can be
        /// read. 1: the computer also sends the data, and the drive compares it byte by byte with what is
        /// on the disc.
        /// </remarks>
        /// <param name="blockBytes">
        /// The size of a block.
        /// </param>
        public void StartVerify(int blockBytes)
        {
            ByteStore cdb = _target.MainStore;
            bool compare = (cdb[1] & 0x02) != 0;
            _block = (uint)cdb.ReadInt32BigEndian(2);
            _blocksLeft = cdb.ReadUInt16BigEndian(7);
            _target.Log($"command VERIFY BytChk {(compare ? 1 : 0)} start=0x{_block:X8} blocks=0x{_blocksLeft:X4}");

            if (!Ready()) return;

            uint last = _lastBlock();
            if (_block > last || _blocksLeft > last - _block + 1)
            {
                _target.ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.LogicalBlockAddressOutOfRange);
                return;
            }

            if (compare && _blocksLeft > 0)
            {
                if (_incoming.Length != blockBytes) _incoming = new byte[blockBytes];
                _work = Work.Compare;
                _target.ReceiveData((int)TargetStore.DiskData, checked((int)_blocksLeft * blockBytes));
                return; // the status follows the last block compared
            }

            while (_blocksLeft > 0)
            {
                if (_readBlock((int)_block) == null)
                {
                    ReportBlock(SenseKey.MediumError, SCSIAdditionalSenseCodes.UnrecoveredReadError, _block);
                    return;
                }
                _block++;
                _blocksLeft--;
            }
            _target.CompleteWithStatus(SCSIStatus.Good);
        }

        /// <summary>
        /// Starts the REASSIGN BLOCKS in the target's command buffer.
        /// </summary>
        /// <remarks>
        /// The computer sends a header of four bytes, the last two the length of the list after it,
        /// and then the numbers of the blocks that shall have a new place on the disc, four bytes
        /// each. How long the list is, is known when the header is in, so the list is a second
        /// request for data in the same DATA OUT phase.
        /// </remarks>
        public void StartReassign()
        {
            _target.Log("command REASSIGN BLOCKS");
            if (!Ready()) return;

            DeviceInfo? info = _target.DeviceInfoCallback?.Invoke(_target.ControllerId, _target.DeviceUnit);
            if (info != null && info.IsReadOnly)
            {
                _target.ReportWriteProtected();
                return;
            }

            _number = 0;
            _listHasBadBlock = false;
            _work = Work.ReassignHeader;
            _target.ReceiveData((int)TargetStore.DiskData, 4);
        }

        /// <summary>
        /// One byte of the DATA OUT phase.
        /// </summary>
        /// <param name="pos">
        /// Its place in the phase.
        /// </param>
        /// <param name="data">
        /// The byte.
        /// </param>
        public void PutData(int pos, byte data)
        {
            if (_work == Work.Compare)
            {
                PutCompareByte(pos, data);
                return;
            }

            _number = (_number << 8) | data;
            if ((pos & 3) != 3) return;

            if (_work == Work.ReassignHeader)
            {
                HeaderIsIn();
            }
            else
            {
                NumberIsIn(pos + 1 == _listBytes);
            }
        }

        private void PutCompareByte(int pos, byte data)
        {
            int at = pos % _incoming.Length;
            _incoming[at] = data;
            if (at != _incoming.Length - 1) return;

            // A whole block is in: compare it with the disc's. The first block that is wrong ends the
            // command, and the drive changes to the status phase there.
            ByteStore? onDisc = _readBlock((int)_block);
            if (onDisc == null)
            {
                EndInError(SenseKey.MediumError, SCSIAdditionalSenseCodes.UnrecoveredReadError);
                return;
            }
            for (int i = 0; i < _incoming.Length; i++)
            {
                if (_incoming[i] != onDisc[i])
                {
                    EndInError(SenseKey.Miscompare, SCSIAdditionalSenseCodes.MiscompareDuringVerifyOperation);
                    return;
                }
            }

            _block++;
            _blocksLeft--;
            if (_blocksLeft == 0)
            {
                _work = Work.None;
                _target.CompleteWithStatus(SCSIStatus.Good);
            }
        }

        private void HeaderIsIn()
        {
            // Bytes 0 and 1 are reserved.
            _listBytes = (int)(_number & 0xFFFF);
            if ((_listBytes & 3) != 0)
            {
                _work = Work.None;
                _target.ReportInvalidParameterField();
                return;
            }
            if (_listBytes == 0)
            {
                _work = Work.None;
                _target.CompleteWithStatus(SCSIStatus.Good);
                return;
            }
            _work = Work.ReassignList;
            _target.ReceiveData((int)TargetStore.DiskData, _listBytes);
        }

        private void NumberIsIn(bool isLast)
        {
            if (!_listHasBadBlock && _number > _lastBlock())
            {
                _listHasBadBlock = true;
                _badBlock = _number;
            }
            if (!isLast) return;

            _work = Work.None;
            if (_listHasBadBlock)
            {
                ReportBlock(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.LogicalBlockAddressOutOfRange, _badBlock);
                return;
            }

            // The drive gives each block another place on the platters; its number stays the same.
            // The places are the drive's own business and no command shows them, and a disc image
            // holds the blocks by number, so nothing moves in the image. What a block holds
            // afterwards is the drive's choice (9.2.11); here it keeps its data.
            _target.CompleteWithStatus(SCSIStatus.Good);
        }

        // No pack in the drive: NOT READY, as TEST UNIT READY answers in SCSIFullDevice.
        private bool Ready()
        {
            if (_target.HasMedia()) return true;
            _target.ReportCheckCondition(SenseKey.NotReady, SCSIAdditionalSenseCodes.MediumNotPresent);
            return false;
        }

        private void EndInError(SenseKey key, SCSIAdditionalSenseCodes code)
        {
            _work = Work.None;
            _target.EndDataPhase();
            ReportBlock(key, code, _block);
        }

        // CHECK CONDITION with the number of the block in the sense data's information bytes.
        private void ReportBlock(SenseKey key, SCSIAdditionalSenseCodes code, uint block)
        {
            SenseDetails data = new SenseDetails();
            data.Information = (int)block;
            _target.ReportCheckCondition(key, code, data);
        }
    }
}
