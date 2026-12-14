// Copyright (c) Microsoft. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Threading.Tasks;
using Microsoft.Azure.Amqp;
using Microsoft.Azure.Amqp.Framing;
using Microsoft.Azure.Amqp.Transport;
using Microsoft.Azure.Devices.Client.Transport.Amqp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.Azure.Devices.Client.Test.Transport
{
    [TestClass]
    [TestCategory("Unit")]
    public class AmqpIotConnectorTests
    {
        [DataTestMethod]
        [DataRow(TransportType.Amqp_Tcp_Only)]
        [DataRow(TransportType.Amqp_WebSocket_Only)]
        public async Task KeepAliveIntervalRatio_SendsEarlierHeartbeat_WithoutChangingLocalTimeout(TransportType transportType)
        {
            var settings = new AmqpTransportSettings(transportType)
            {
                KeepAliveIntervalRatio = 0.05,
            };
            using var connector = new AmqpIotConnector(settings, "test.azure-devices.net");
            var heartbeatSent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var transport = new Mock<TransportBase>("test");
            transport.Setup(t => t.WriteAsync(It.IsAny<TransportAsyncCallbackArgs>()))
                .Callback<TransportAsyncCallbackArgs>(args =>
                {
                    args.BytesTransfered = args.Count;
                    if (args.Count == 8)
                    {
                        heartbeatSent.TrySetResult(true);
                    }
                })
                .Returns(false);
            var connectionSettings = new AmqpConnectionSettings
            {
                ContainerId = "test",
                IdleTimeOut = 60000,
                MinIdleTimeout = 0,
            };
            var connection = new TestAmqpConnection(transport.Object, connectionSettings);
            connection.Opening += connector.ConfigureKeepAliveInterval;

            try
            {
                connection.ReceiveOpen(new Open { ContainerId = "service", IdleTimeOut = 5000 });

                Task completed = await Task.WhenAny(heartbeatSent.Task, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);

                Assert.AreSame(heartbeatSent.Task, completed, "The configured heartbeat should be sent after about 250 ms, not the default 4375 ms.");
                Assert.AreEqual(60000u, connection.Settings.IdleTimeOut);
            }
            finally
            {
                connection.Abort();
            }
        }

        [DataTestMethod]
        [DataRow(0.875, 240000u, 240000u)]
        [DataRow(0.5, 240000u, 137142u)]
        [DataRow(0.25, 240000u, 68571u)]
        [DataRow(double.Epsilon, 240000u, 2u)]
        [DataRow(0.5, 0u, 0u)]
        [DataRow(0.5, uint.MaxValue, uint.MaxValue)]
        [DataRow(0.5, uint.MaxValue - 1, uint.MaxValue / 7)]
        public void KeepAliveIntervalRatio_AdjustsOnlyFinitePeerTimeout(double ratio, uint peerTimeout, uint expectedTimeout)
        {
            var settings = new AmqpTransportSettings(TransportType.Amqp_Tcp_Only)
            {
                KeepAliveIntervalRatio = ratio,
            };
            using var connector = new AmqpIotConnector(settings, "test.azure-devices.net");
            var open = new Open { IdleTimeOut = peerTimeout };

            connector.ConfigureKeepAliveInterval(null, new OpenEventArgs(open));

            Assert.AreEqual(expectedTimeout, open.IdleTimeOut);
        }

        [TestMethod]
        public void KeepAliveIntervalRatio_UnspecifiedPeerTimeout_RemainsUnspecified()
        {
            var settings = new AmqpTransportSettings(TransportType.Amqp_Tcp_Only)
            {
                KeepAliveIntervalRatio = 0.5,
            };
            using var connector = new AmqpIotConnector(settings, "test.azure-devices.net");
            var open = new Open();

            connector.ConfigureKeepAliveInterval(null, new OpenEventArgs(open));

            Assert.IsNull(open.IdleTimeOut);
        }

        private sealed class TestAmqpConnection : AmqpConnection
        {
            public TestAmqpConnection(TransportBase transport, AmqpConnectionSettings settings)
                : base(transport, CreateAmqpSettings(), settings)
            {
                State = AmqpObjectState.OpenSent;
            }

            public void ReceiveOpen(Open open)
            {
                OnFrameBuffer(Frame.EncodeCommand(FrameType.Amqp, 0, open, 0));
            }

            private static AmqpSettings CreateAmqpSettings()
            {
                var provider = new AmqpTransportProvider();
                provider.Versions.Add(new AmqpVersion(1, 0, 0));
                var settings = new AmqpSettings();
                settings.TransportProviders.Add(provider);
                return settings;
            }
        }
    }
}