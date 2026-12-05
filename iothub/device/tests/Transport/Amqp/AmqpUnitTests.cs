// Copyright (c) Microsoft. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Azure.Amqp;
using Microsoft.Azure.Devices.Client.Transport;
using Microsoft.Azure.Devices.Client.Transport.Amqp;
using Microsoft.Azure.Devices.Client.Transport.AmqpIot;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.Azure.Devices.Client.Test.Transport
{
    [TestClass]
    [TestCategory("Unit")]
    public class AmqpUnitTests
    {
        [DataTestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public async Task AmqpUnit_LinkClosesAfterSessionReplacement_NotifiesDisconnection(bool useTwinLinks, bool closeReceiver)
        {
            using var firstSession = new TestAmqpIotSession();
            using var secondSession = new TestAmqpIotSession();
            using var thirdSession = new TestAmqpIotSession();
            var connectionHolder = new Mock<IAmqpConnectionHolder>();
            connectionHolder
                .SetupSequence(holder => holder.OpenSessionAsync(It.IsAny<IDeviceIdentity>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(firstSession)
                .ReturnsAsync(secondSession)
                .ReturnsAsync(thirdSession);

            int disconnections = 0;
            using var unit = CreateUnit(connectionHolder.Object, () => disconnections++);
            TestAmqpIotSession[] sessions = { firstSession, secondSession, thirdSession };

            for (int i = 0; i < sessions.Length; i++)
            {
                await EnableLinksAsync(unit, useTwinLinks).ConfigureAwait(false);

                if (closeReceiver)
                {
                    sessions[i].ReceivingLink.SafeClose();
                }
                else
                {
                    sessions[i].SendingLink.SafeClose();
                }

                sessions[i].IsClosing().Should().BeTrue("a link failure must close its owning session");
                disconnections.Should().Be(i + 1, "each session must notify the transport to recover");

                // These links are not attached to a connection, so simulate the remaining session teardown.
                sessions[i].CloseLinks();
            }
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task AmqpUnit_DisableLinksAfterSessionReplacement_DoesNotDisconnect(bool useTwinLinks)
        {
            using var firstSession = new TestAmqpIotSession();
            using var secondSession = new TestAmqpIotSession();
            var connectionHolder = new Mock<IAmqpConnectionHolder>();
            connectionHolder
                .SetupSequence(holder => holder.OpenSessionAsync(It.IsAny<IDeviceIdentity>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(firstSession)
                .ReturnsAsync(secondSession);

            int disconnections = 0;
            using var unit = CreateUnit(connectionHolder.Object, () => disconnections++);
            await EnableLinksAsync(unit, useTwinLinks).ConfigureAwait(false);
            firstSession.SafeClose();
            firstSession.CloseLinks();
            await EnableLinksAsync(unit, useTwinLinks).ConfigureAwait(false);

            for (int i = 0; i < 2; i++)
            {
                if (useTwinLinks)
                {
                    await unit.DisableTwinLinksAsync(CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    await unit.DisableMethodsAsync(CancellationToken.None).ConfigureAwait(false);
                }

                secondSession.ReceivingLink.IsClosing().Should().BeTrue();
                secondSession.SendingLink.IsClosing().Should().BeTrue();
                secondSession.IsClosing().Should().BeFalse("deliberately disabling links must not close their session");
                disconnections.Should().Be(1);

                await EnableLinksAsync(unit, useTwinLinks).ConfigureAwait(false);
            }
        }

        private static AmqpUnit CreateUnit(IAmqpConnectionHolder connectionHolder, Action onUnitDisconnected)
        {
            var deviceIdentity = new Mock<IDeviceIdentity>();
            deviceIdentity.Setup(identity => identity.IsPooling()).Returns(true);
            deviceIdentity.Setup(identity => identity.AuthenticationModel).Returns(AuthenticationModel.SasGrouped);

            return new AmqpUnit(deviceIdentity.Object, connectionHolder, null, null, null, null, onUnitDisconnected);
        }

        private static Task EnableLinksAsync(AmqpUnit unit, bool useTwinLinks)
        {
            return useTwinLinks
                ? unit.EnableTwinLinksAsync(CancellationToken.None)
                : unit.EnableMethodsAsync(CancellationToken.None);
        }

        private sealed class TestAmqpIotSession : AmqpIotSession, IDisposable
        {
            private AmqpIotSendingLink _telemetryLink;

            public TestAmqpIotSession()
                : base(new AmqpSession(null, new AmqpSessionSettings(), null))
            {
            }

            public AmqpIotReceivingLink ReceivingLink { get; private set; }

            public AmqpIotSendingLink SendingLink { get; private set; }

            internal override Task<AmqpIotSendingLink> OpenTelemetrySenderLinkAsync(
                IDeviceIdentity deviceIdentity,
                CancellationToken cancellationToken)
            {
                _telemetryLink = CreateSendingLink();
                return Task.FromResult(_telemetryLink);
            }

            internal override Task<AmqpIotReceivingLink> OpenMethodsReceiverLinkAsync(
                IDeviceIdentity deviceIdentity,
                string correlationIdSuffix,
                CancellationToken cancellationToken)
            {
                return OpenReceiverLinkAsync();
            }

            internal override Task<AmqpIotSendingLink> OpenMethodsSenderLinkAsync(
                IDeviceIdentity deviceIdentity,
                string correlationIdSuffix,
                CancellationToken cancellationToken)
            {
                return OpenSenderLinkAsync();
            }

            internal override Task<AmqpIotReceivingLink> OpenTwinReceiverLinkAsync(
                IDeviceIdentity deviceIdentity,
                string correlationIdSuffix,
                CancellationToken cancellationToken)
            {
                return OpenReceiverLinkAsync();
            }

            internal override Task<AmqpIotSendingLink> OpenTwinSenderLinkAsync(
                IDeviceIdentity deviceIdentity,
                string correlationIdSuffix,
                CancellationToken cancellationToken)
            {
                return OpenSenderLinkAsync();
            }

            public void CloseLinks()
            {
                ReceivingLink?.SafeClose();
                SendingLink?.SafeClose();
            }

            public void Dispose()
            {
                SafeClose();
                CloseLinks();
                _telemetryLink?.SafeClose();
            }

            private Task<AmqpIotReceivingLink> OpenReceiverLinkAsync()
            {
                ReceivingLink = new TestAmqpIotReceivingLink(new ReceivingAmqpLink(new AmqpLinkSettings { Role = true }));
                return Task.FromResult(ReceivingLink);
            }

            private Task<AmqpIotSendingLink> OpenSenderLinkAsync()
            {
                SendingLink = CreateSendingLink();
                return Task.FromResult(SendingLink);
            }

            private static AmqpIotSendingLink CreateSendingLink()
            {
                return new TestAmqpIotSendingLink(new SendingAmqpLink(new AmqpLinkSettings { Role = false }));
            }
        }

        // Links in these tests are never attached to a connection, so a deliberate close is simulated with SafeClose.
        private sealed class TestAmqpIotReceivingLink : AmqpIotReceivingLink
        {
            public TestAmqpIotReceivingLink(ReceivingAmqpLink link)
                : base(link)
            {
            }

            internal override Task CloseAsync(CancellationToken cancellationToken)
            {
                SafeClose();
                return Task.CompletedTask;
            }
        }

        private sealed class TestAmqpIotSendingLink : AmqpIotSendingLink
        {
            public TestAmqpIotSendingLink(SendingAmqpLink link)
                : base(link)
            {
            }

            internal override Task CloseAsync(CancellationToken cancellationToken)
            {
                SafeClose();
                return Task.CompletedTask;
            }
        }
    }
}
