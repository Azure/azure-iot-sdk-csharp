// Copyright (c) Microsoft. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Azure.Devices.Shared;
using Microsoft.Azure.Devices.Client.Transport.AmqpIot;
using Microsoft.Azure.Devices.Client.Exceptions;

namespace Microsoft.Azure.Devices.Client.Transport.Amqp
{
    internal class AmqpUnitManager : IAmqpUnitManager
    {
        private static readonly AmqpUnitManager s_instance = new AmqpUnitManager();

        private readonly IDictionary<(string Host, double KeepAliveIntervalRatio), IAmqpUnitManager> _amqpConnectionPools;
        private readonly object _connectionPoolLock = new object();

        internal AmqpUnitManager()
        {
            _amqpConnectionPools = new Dictionary<(string Host, double KeepAliveIntervalRatio), IAmqpUnitManager>();
        }

        internal static AmqpUnitManager GetInstance()
        {
            return s_instance;
        }

        public AmqpUnit CreateAmqpUnit(
            IDeviceIdentity deviceIdentity,
            Func<MethodRequestInternal, Task> onMethodCallback,
            Action<Twin, string, TwinCollection, IotHubException> twinMessageListener,
            Func<string, Message, Task> onModuleMessageReceivedCallback,
            Func<Message, Task> onDeviceMessageReceivedCallback,
            Action onUnitDisconnected)
        {
            IAmqpUnitManager amqpConnectionPool = ResolveConnectionPool(deviceIdentity);
            return amqpConnectionPool.CreateAmqpUnit(
                deviceIdentity,
                onMethodCallback,
                twinMessageListener,
                onModuleMessageReceivedCallback,
                onDeviceMessageReceivedCallback,
                onUnitDisconnected);
        }

        public void RemoveAmqpUnit(AmqpUnit amqpUnit)
        {
            IAmqpUnitManager amqpConnectionPool = ResolveConnectionPool(amqpUnit.GetDeviceIdentity());
            amqpConnectionPool.RemoveAmqpUnit(amqpUnit);
            amqpUnit.Dispose();
        }

        internal IAmqpUnitManager ResolveConnectionPool(IDeviceIdentity deviceIdentity)
        {
            var key = (deviceIdentity.IotHubConnectionString.HostName, deviceIdentity.AmqpTransportSettings.KeepAliveIntervalRatio);
            lock (_connectionPoolLock)
            {
                _amqpConnectionPools.TryGetValue(key, out IAmqpUnitManager amqpConnectionPool);
                if (amqpConnectionPool == null)
                {
                    amqpConnectionPool = new AmqpConnectionPool();
                    _amqpConnectionPools.Add(key, amqpConnectionPool);
                }

                if (Logging.IsEnabled)
                    Logging.Associate(this, amqpConnectionPool, $"{nameof(ResolveConnectionPool)}");

                return amqpConnectionPool;
            }
        }
    }
}