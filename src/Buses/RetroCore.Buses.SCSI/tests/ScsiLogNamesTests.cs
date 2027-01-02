//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// The texts of commands, stores and mode pages in the log stay what they were, whatever the members are
    /// called in the code.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class ScsiLogNamesTests
    {
        /// <summary>
        /// The text of each command in the log.
        /// </summary>
        /// <param name="number">
        /// The operation code.
        /// </param>
        /// <param name="text">
        /// The text the log has always had for it.
        /// </param>
        [TestCase(0, "SC_TEST_UNIT_READY")]
        [TestCase(1, "SC_REZERO_UNIT")]
        [TestCase(3, "SC_REQUEST_SENSE")]
        [TestCase(4, "SC_FORMAT_UNIT")]
        [TestCase(5, "SC_READ_BLOCK_LIMITS")]
        [TestCase(7, "SC_REASSIGN_BLOCKS")]
        [TestCase(8, "SC_READ_6")]
        [TestCase(10, "SC_PRINT")]
        [TestCase(11, "SC_SLEW_AND_PRINT")]
        [TestCase(15, "SC_READ_REVERSE")]
        [TestCase(16, "SC_SYNCHRONIZE_BUFFER")]
        [TestCase(17, "SC_SPACE")]
        [TestCase(18, "SC_INQUIRY")]
        [TestCase(19, "SC_VERIFY_6")]
        [TestCase(20, "SC_RECOVER_BUFFERED_DATA")]
        [TestCase(21, "SC_MODE_SELECT_6")]
        [TestCase(22, "SC_RESERVE")]
        [TestCase(23, "SC_RELEASE_UNIT")]
        [TestCase(24, "SC_COPY")]
        [TestCase(25, "SC_ERASE")]
        [TestCase(26, "SC_MODE_SENSE_6")]
        [TestCase(27, "SC_LOAD_UNLOAD")]
        [TestCase(28, "SC_RECEIVE_DIAGNOSTIC_RESULTS")]
        [TestCase(29, "SC_SEND_DIAGNOSTIC")]
        [TestCase(30, "SC_PREVENT_ALLOW_MEDIUM_REMOVAL")]
        [TestCase(36, "SC_SET_WINDOW")]
        [TestCase(37, "SC_READ_CD_ROM_CAPACITY")]
        [TestCase(40, "SC_READ_10")]
        [TestCase(41, "SC_READ_GENERATION")]
        [TestCase(42, "SC_SEND_MESSAGE_10")]
        [TestCase(43, "SC_LOCATE")]
        [TestCase(44, "SC_ERASE_10")]
        [TestCase(45, "SC_READ_UPDATED_BLOCK")]
        [TestCase(46, "SC_WRITE_AND_VERIFY_10")]
        [TestCase(47, "SC_VERIFY_10")]
        [TestCase(48, "SC_SEARCH_DATA_HIGH_10")]
        [TestCase(49, "SC_OBJECT_POSITION")]
        [TestCase(50, "SC_SEARCH_DATA_LOW_10")]
        [TestCase(51, "SC_SET_LIMITS_10")]
        [TestCase(52, "SC_PRE_FETCH")]
        [TestCase(53, "SC_SYNCHRONIZE_CACHE")]
        [TestCase(54, "SC_LOCK_UNLOCK_CACHE")]
        [TestCase(55, "SC_READ_DEFECT_DATA_10")]
        [TestCase(56, "SC_MEDIUM_SCAN")]
        [TestCase(57, "SC_COMPARE")]
        [TestCase(58, "SC_COPY_AND_VERIFY")]
        [TestCase(59, "SC_WRITE_BUFFER")]
        [TestCase(60, "SC_READ_BUFFER")]
        [TestCase(61, "SC_UPDATE_BLOCK")]
        [TestCase(62, "SC_READ_LONG")]
        [TestCase(63, "SC_WRITE_LONG")]
        [TestCase(64, "SC_CHANGE_DEFINITION")]
        [TestCase(65, "SC_WRITE_SAME")]
        [TestCase(66, "SC_READ_SUB_CHANNEL")]
        [TestCase(67, "SC_READ_TOC")]
        [TestCase(68, "SC_READ_HEADER")]
        [TestCase(69, "SC_PLAY_AUDIO_10")]
        [TestCase(71, "SC_PLAY_AUDIO_MSF")]
        [TestCase(72, "SC_PLAY_AUDIO_TRACK_INDEX")]
        [TestCase(73, "SC_PLAY_TRACK_RELATIVE_10")]
        [TestCase(75, "SC_PAUSE_RESUME")]
        [TestCase(76, "SC_LOG_SELECT")]
        [TestCase(77, "SC_LOG_SENSE")]
        [TestCase(85, "SC_MODE_SELECT_10")]
        [TestCase(90, "SC_MODE_SENSE_10")]
        [TestCase(165, "SC_PLAY_AUDIO_12")]
        [TestCase(166, "SC_EXCHANGE_MEDIUM")]
        [TestCase(168, "SC_GET_MESSAGE_12")]
        [TestCase(169, "SC_PLAY_TRACK_RELATIVE_12")]
        [TestCase(170, "SC_SEND_MESSAGE_12")]
        [TestCase(172, "SC_ERASE_12")]
        [TestCase(174, "SC_WRITE_AND_VERIFY_12")]
        [TestCase(175, "SC_VERIFY_12")]
        [TestCase(176, "SC_SEARCH_DATA_HIGH_12")]
        [TestCase(177, "SC_SEARCH_DATA_EQUAL_12")]
        [TestCase(178, "SC_SEARCH_DATA_LOW_12")]
        [TestCase(179, "SC_SET_LIMITS_12")]
        [TestCase(181, "SC_REQUEST_VOLUME_ELEMENT_ADDRESS")]
        [TestCase(182, "SC_SEND_VOLUME_TAG")]
        [TestCase(183, "SC_READ_DEFECT_DATA_12")]
        [TestCase(184, "SC_READ_ELEMENT_STATUS")]
        public void Commands_ArePrintedWithTheTextTheyAlwaysHad(int number, string text)
        {
            Assert.That(ScsiLogNames.Of((SCSICommands)number), Is.EqualTo(text));
        }

        /// <summary>
        /// The text of each store in the log.
        /// </summary>
        /// <param name="number">
        /// The number of the store.
        /// </param>
        /// <param name="text">
        /// The text the log has always had for it.
        /// </param>
        [TestCase(0, "SBUF_MAIN")]
        [TestCase(1, "SBUF_SENSE")]
        [TestCase(2, "SBUF_DATA")]
        [TestCase(3, "TAPE_PL_BUF_ID")]
        [TestCase(4, "SBUF_SENSE_REPLY")]
        public void Stores_ArePrintedWithTheTextTheyAlwaysHad(int number, string text)
        {
            Assert.That(ScsiLogNames.Of((TargetStore)number), Is.EqualTo(text));
        }

        /// <summary>
        /// The text of each mode page in the log.
        /// </summary>
        /// <param name="number">
        /// The page code.
        /// </param>
        /// <param name="text">
        /// The text the log has always had for it.
        /// </param>
        [TestCase(0, "SPC_VENDOR_SPECIFIC")]
        [TestCase(1, "SPC_READ_WRITE_ERROR_RECOVERY_PAGE")]
        [TestCase(2, "SPC_DISCONNECT_RECONNECT_PAGE")]
        [TestCase(3, "SPC_FORMAT_DEVICE_PAGE")]
        [TestCase(4, "SPC_RIGID_DISK_GEOMETRY_PAGE")]
        [TestCase(5, "SPC_FLEXIBLE_DISK_PAGE")]
        [TestCase(6, "SPC_OPTICAL_MEMORY_PAGE")]
        [TestCase(7, "SPC_VERIFY_ERROR_RECOVERY_PAGE")]
        [TestCase(8, "SPC_CACHING_PAGE")]
        [TestCase(9, "SPC_PERIPHERAL_DEVICE_PAGE")]
        [TestCase(10, "SPC_CONTROL_MODE_PAGE")]
        [TestCase(11, "SPC_MEDIUM_TYPES_SUPPORTED_PAGE")]
        [TestCase(12, "SPC_NOTCH_AND_PARTITION_PAGE")]
        [TestCase(13, "SPC_CD_ROM_PAGE")]
        [TestCase(14, "SPC_CD_ROM_AUDIO_CONTROL_PAGE")]
        [TestCase(16, "SPC_DEVICE_CONFIGURATION_PAGE")]
        [TestCase(17, "SPC_MEDIUM_PARTITION_PAGE_1")]
        [TestCase(18, "SPC_MEDIUM_PARTITION_PAGE_2")]
        [TestCase(19, "SPC_MEDIUM_PARTITION_PAGE_3")]
        [TestCase(20, "SPC_MEDIUM_PARTITION_PAGE_4")]
        [TestCase(29, "SPC_ELEMENT_ADDRESS_ASSIGNMENT_PAGE")]
        [TestCase(30, "SPC_TRANSPORT_GEOMETRY_PARAMETERS_PAGE")]
        [TestCase(31, "SPC_DEVICE_CAPABILITIES_PAGE")]
        [TestCase(63, "SPC_RETURN_ALL_MODE_PAGES")]
        public void ModePages_ArePrintedWithTheTextTheyAlwaysHad(int number, string text)
        {
            Assert.That(ScsiLogNames.Of((SCSIModeSelectSense)number), Is.EqualTo(text));
        }

        /// <summary>
        /// A number nobody gave a text is printed as a ten-based number.
        /// </summary>
        [Test]
        public void ANumberWithoutAText_IsPrintedAsTheNumber()
        {
            Assert.That(ScsiLogNames.Of((SCSICommands)0xC2), Is.EqualTo("194"));
            Assert.That(ScsiLogNames.Of((TargetStore)77), Is.EqualTo("77"));
            Assert.That(ScsiLogNames.Of((SCSIModeSelectSense)0x3E), Is.EqualTo("62"));
        }
    }
}
