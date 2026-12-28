//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Server.Monitoring;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Monitoring
{
    /// <summary>
    /// The server's counts for a client over TCP: that it came and went, and how many requests,
    /// answers, events and bytes went each way. The test is the client itself, on a plain
    /// socket, so every byte count is known.
    /// </summary>
    [TestFixture]
    public class TcpConnectionCountTests
    {
        private const int WaitMs = 5000;

        private DapDebugSession _session = null!;
        // Completed by the server's threads when a client is noted as come and as gone. Tasks,
        // because a server thread may still be on its way to complete one after the test's end.
        private TaskCompletionSource<bool> _came = null!;
        private TaskCompletionSource<bool> _went = null!;

        [SetUp]
        public void SetUp()
        {
            _session = new DapDebugSession();
            _session.Attach(MockMachine.Create());
            _came = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _went = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            // The handler holds this test's own two signals, not the fields: a client of the
            // test before may be noted as gone by its server thread after this SetUp has run.
            TaskCompletionSource<bool> came = _came;
            TaskCompletionSource<bool> went = _went;
            _session.ActivityLog.EntryAdded += entry =>
            {
                if (entry.Command == "client.connected") came.TrySetResult(true);
                if (entry.Command == "client.disconnected") went.TrySetResult(true);
            };
            _session.StartTcp(port: 0);
        }

        [TearDown]
        public void TearDown()
        {
            _session.Dispose();
        }

        private TcpClient Connect()
        {
            TcpClient client = new TcpClient();
            client.Connect("127.0.0.1", _session.TcpPort);
            Assert.That(_came.Task.Wait(WaitMs), Is.True, "the server did not note the client");
            return client;
        }

        [Test]
        public void BeforeAnyClient_ThePortAndTheStartTimeAreKnown_AndNothingIsCounted()
        {
            Assert.That(_session.Statistics.ServerPort, Is.EqualTo(_session.TcpPort));
            Assert.That(_session.Statistics.ServerPort, Is.GreaterThan(0));
            Assert.That(_session.Statistics.ServerStartedAtUtc, Is.Not.Null);
            Assert.That(_session.Statistics.TotalConnections, Is.EqualTo(0));
            Assert.That(_session.Statistics.ActiveConnections, Is.EqualTo(0));
            Assert.That(_session.Statistics.CurrentConnection, Is.Null);
        }

        [Test]
        public void AClientThatComes_IsCounted_WithItsAddressAndPort()
        {
            using TcpClient client = Connect();

            DapClientConnectionInfo? info = _session.Statistics.CurrentConnection;
            Assert.That(_session.Statistics.TotalConnections, Is.EqualTo(1));
            Assert.That(_session.Statistics.ActiveConnections, Is.EqualTo(1));
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.ClientAddress, Is.EqualTo("127.0.0.1"));
            Assert.That(info.ClientPort, Is.EqualTo(((System.Net.IPEndPoint)client.Client.LocalEndPoint!).Port));
            Assert.That(info.IsConnected, Is.True);
            Assert.That(info.DisconnectedAtUtc, Is.Null);
        }

        [Test]
        public void ARequestAndItsAnswer_AreCounted_WithTheirBytes()
        {
            using TcpClient client = Connect();
            NetworkStream stream = client.GetStream();
            byte[] request = Encoding.UTF8.GetBytes("{\"seq\":1,\"type\":\"request\",\"command\":\"threads\"}");

            ContentLengthWriter.Write(stream, request);
            stream.Flush();
            byte[] answer = ContentLengthReader.Read(stream);

            Assert.That(((DapResponse)DapMessageParser.Parse(answer)).Command, Is.EqualTo("threads"));
            DapClientConnectionInfo info = _session.Statistics.CurrentConnection!;
            Assert.That(info.RequestsReceived, Is.EqualTo(1));
            Assert.That(info.BytesReceived, Is.EqualTo(request.Length));
            Assert.That(info.ResponsesSent, Is.EqualTo(1));
            Assert.That(info.EventsSent, Is.EqualTo(0));
            Assert.That(info.BytesSent, Is.EqualTo(answer.Length));
            Assert.That(_session.Statistics.TotalBytesReceived, Is.EqualTo(request.Length));
            Assert.That(_session.Statistics.TotalBytesSent, Is.EqualTo(answer.Length));
        }

        [Test]
        public void AskingForTheCounts_GivesThePort_TheClient_AndTheLastMessagesWithTheirSize()
        {
            using TcpClient client = Connect();
            NetworkStream stream = client.GetStream();
            byte[] request = Encoding.UTF8.GetBytes("{\"seq\":1,\"type\":\"request\",\"command\":\"noSuchRequest\"}");
            ContentLengthWriter.Write(stream, request);
            stream.Flush();
            byte[] answer = ContentLengthReader.Read(stream);

            // Asked inside the process, so the question itself goes over no TCP connection.
            DapResponse resp = _session.SendRequest(new DapRequest { Command = "getServerStatistics" });

            Assert.That(resp.Success, Is.True, resp.Message);
            RetroCore.Debugger.Dap.Protocol.Responses.GetServerStatisticsResponseBody body =
                (RetroCore.Debugger.Dap.Protocol.Responses.GetServerStatisticsResponseBody)resp.Body!;
            Assert.That(body.ServerPort, Is.EqualTo(_session.TcpPort));
            Assert.That(body.ServerStartedAt, Is.Not.Null);
            Assert.That(body.TotalConnections, Is.EqualTo(1));
            Assert.That(body.ActiveConnections, Is.EqualTo(1));
            Assert.That(body.TotalBytesReceived, Is.EqualTo(request.Length));
            Assert.That(body.TotalBytesSent, Is.EqualTo(answer.Length));
            Assert.That(body.Connections.Count, Is.EqualTo(1));
            Assert.That(body.Connections[0].ClientAddress, Is.EqualTo("127.0.0.1"));
            Assert.That(body.Connections[0].ClientPort, Is.EqualTo(((System.Net.IPEndPoint)client.Client.LocalEndPoint!).Port));
            Assert.That(body.Connections[0].DisconnectedAt, Is.Null);
            Assert.That(body.Connections[0].RequestsReceived, Is.EqualTo(1));
            Assert.That(body.Connections[0].ResponsesSent, Is.EqualTo(1));
            Assert.That(body.Connections[0].BytesReceived, Is.EqualTo(request.Length));
            Assert.That(body.Connections[0].BytesSent, Is.EqualTo(answer.Length));
            Assert.That(body.RecentMessages.Count, Is.EqualTo(2));
            Assert.That(body.RecentMessages[0].Direction, Is.EqualTo("received"));
            Assert.That(body.RecentMessages[0].Kind, Is.EqualTo("request"));
            Assert.That(body.RecentMessages[0].Command, Is.EqualTo("noSuchRequest"));
            Assert.That(body.RecentMessages[0].Bytes, Is.EqualTo(request.Length));
            Assert.That(body.RecentMessages[0].Success, Is.True);
            Assert.That(body.RecentMessages[1].Direction, Is.EqualTo("sent"));
            Assert.That(body.RecentMessages[1].Kind, Is.EqualTo("response"));
            Assert.That(body.RecentMessages[1].Bytes, Is.EqualTo(answer.Length));
            Assert.That(body.RecentMessages[1].Success, Is.False);
        }

        [Test]
        public void AnEventOverTcp_IsInTheLastMessages_WithItsSize()
        {
            using TcpClient client = Connect();
            NetworkStream stream = client.GetStream();

            _session.EmitEvent(new DapEvent { Event = "stopped" });
            byte[] evt = ContentLengthReader.Read(stream);

            DapCommunicationEvent[] recent = _session.Statistics.GetRecentMessages();
            Assert.That(recent.Length, Is.EqualTo(1));
            Assert.That(recent[0].Direction, Is.EqualTo(DapMessageDirection.Sent));
            Assert.That(recent[0].Kind, Is.EqualTo(DapServerHistoryKind.Event));
            Assert.That(recent[0].Command, Is.EqualTo("stopped"));
            Assert.That(recent[0].Bytes, Is.EqualTo(evt.Length));
        }

        [Test]
        public void AnEvent_IsCountedAsAnEvent_WithItsBytes()
        {
            using TcpClient client = Connect();
            NetworkStream stream = client.GetStream();

            _session.EmitEvent(new DapEvent { Event = "stopped" });
            byte[] evt = ContentLengthReader.Read(stream);

            DapClientConnectionInfo info = _session.Statistics.CurrentConnection!;
            Assert.That(info.EventsSent, Is.EqualTo(1));
            Assert.That(info.ResponsesSent, Is.EqualTo(0));
            Assert.That(info.BytesSent, Is.EqualTo(evt.Length));
            Assert.That(info.BytesReceived, Is.EqualTo(0));
        }

        [Test]
        public void AClientThatGoes_IsNotedAsGone_AndStaysInTheList()
        {
            TcpClient client = Connect();
            DapClientConnectionInfo info = _session.Statistics.CurrentConnection!;

            client.Dispose();

            Assert.That(_went.Task.Wait(WaitMs), Is.True, "the server did not note that the client went");
            Assert.That(info.IsConnected, Is.False);
            Assert.That(info.DisconnectedAtUtc, Is.Not.Null);
            Assert.That(info.DisconnectedAtUtc!.Value, Is.GreaterThanOrEqualTo(info.ConnectedAtUtc));
            Assert.That(_session.Statistics.TotalConnections, Is.EqualTo(1));
            Assert.That(_session.Statistics.ActiveConnections, Is.EqualTo(0));
            Assert.That(_session.Statistics.CurrentConnection, Is.Null);
        }

        [Test]
        public void WhenTheServerStops_ItsClientsAreNotedAsGone_Once()
        {
            using TcpClient client = Connect();
            DapClientConnectionInfo info = _session.Statistics.CurrentConnection!;
            int goneLines = 0;
            _session.ActivityLog.EntryAdded += entry => { if (entry.Command == "client.disconnected") Interlocked.Increment(ref goneLines); };

            _session.StopTransports();

            Assert.That(info.IsConnected, Is.False);
            Assert.That(goneLines, Is.EqualTo(1));
        }

        [Test]
        public void TheActivityLog_SaysWhoCame()
        {
            using TcpClient client = Connect();
            int port = ((System.Net.IPEndPoint)client.Client.LocalEndPoint!).Port;

            DapActivityEntry[] log = _session.ActivityLog.GetSnapshot();

            // Attaching the machine has left lines of its own in front.
            DapActivityEntry? came = null;
            for (int i = 0; i < log.Length; i++)
            {
                if (log[i].Command == "client.connected") came = log[i];
            }
            Assert.That(came, Is.Not.Null);
            Assert.That(came!.Direction, Is.EqualTo(DapActivityDirection.Event));
            Assert.That(came.Detail, Is.EqualTo("127.0.0.1:" + port));
        }
    }
}
