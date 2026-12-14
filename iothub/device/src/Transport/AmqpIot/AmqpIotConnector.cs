// Copyright (c) Microsoft. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Amqp;
using Microsoft.Azure.Amqp.Framing;
using Microsoft.Azure.Amqp.Transport;
using Microsoft.Azure.Devices.Client.Extensions;
using Microsoft.Azure.Devices.Client.Transport.AmqpIot;
using Microsoft.Azure.Devices.Shared;

#if NET451
using System.Configuration;
#endif

namespace Microsoft.Azure.Devices.Client.Transport.Amqp
{
    internal class AmqpIotConnector : IDisposable
    {
#if NET451
        private const string DisableServerCertificateValidationKeyName = "Microsoft.Azure.Devices.DisableServerCertificateValidation";
#endif
        private static readonly AmqpVersion s_amqpVersion_1_0_0 = new AmqpVersion(1, 0, 0);
        private static readonly bool s_disableServerCertificateValidation = InitializeDisableServerCertificateValidation();

        private readonly AmqpTransportSettings _amqpTransportSettings;
        private readonly string _hostName;

        private AmqpIotTransport _amqpIotTransport;

        internal AmqpIotConnector(AmqpTransportSettings amqpTransportSettings, string hostName)
        {
            _amqpTransportSettings = amqpTransportSettings;
            _hostName = hostName;
        }

        public async Task<AmqpIotConnection> OpenConnectionAsync(CancellationToken cancellationToken)
        {
            if (Logging.IsEnabled)
                Logging.Enter(this, nameof(OpenConnectionAsync));

            var amqpTransportProvider = new AmqpTransportProvider();
            amqpTransportProvider.Versions.Add(s_amqpVersion_1_0_0);

            var amqpSettings = new AmqpSettings();
            amqpSettings.TransportProviders.Add(amqpTransportProvider);

            var amqpConnectionSettings = new AmqpConnectionSettings
            {
                MaxFrameSize = AmqpConstants.DefaultMaxFrameSize,
                ContainerId = CommonResources.GetNewStringGuid(),
                HostName = _hostName,
                IdleTimeOut = Convert.ToUInt32(_amqpTransportSettings.IdleTimeout.TotalMilliseconds),
            };

            _amqpIotTransport = new AmqpIotTransport(amqpSettings, _amqpTransportSettings, _hostName, s_disableServerCertificateValidation);

            TransportBase transportBase = await _amqpIotTransport.InitializeAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var amqpConnection = new AmqpConnection(transportBase, amqpSettings, amqpConnectionSettings);
                amqpConnection.Opening += ConfigureKeepAliveInterval;
                var amqpIotConnection = new AmqpIotConnection(amqpConnection);
                amqpConnection.Closed += amqpIotConnection.AmqpConnectionClosed;
                await amqpConnection.OpenAsync(cancellationToken).ConfigureAwait(false);

                if (Logging.IsEnabled)
                    Logging.Exit(this, $"{nameof(OpenConnectionAsync)}");

                return amqpIotConnection;
            }
            catch (Exception ex) when (!ex.IsFatal())
            {
                transportBase?.Close();
                _amqpIotTransport?.Dispose();
                throw;
            }
            finally
            {
                if (Logging.IsEnabled)
                    Logging.Exit(this, nameof(OpenConnectionAsync));
            }
        }

        internal void ConfigureKeepAliveInterval(object sender, OpenEventArgs args)
        {
            double ratio = _amqpTransportSettings.KeepAliveIntervalRatio;
            if (ratio == AmqpTransportSettings.DefaultKeepAliveIntervalRatio
                || !(args.Command is Open open)
                || !open.IdleTimeOut.HasValue
                || open.IdleTimeOut.Value == 0
                || open.IdleTimeOut.Value == uint.MaxValue)
            {
                return;
            }

            // Temporary workaround until native heartbeat interval configuration is available:
            // https://github.com/Azure/azure-amqp/issues/330
            // Replace this timeout adjustment with the upstream setting once supported.
            // AMQP 2.6.9 creates its heartbeat timer after this callback and uses 7/8 of this peer timeout.
            // Adjust only that local scheduling input; the timeout advertised to the service is unchanged.
            double timeout = open.IdleTimeOut.Value * ratio / AmqpTransportSettings.DefaultKeepAliveIntervalRatio;

            // The library multiplies using uint arithmetic. Avoid overflow and a zero-interval timer.
            open.IdleTimeOut = (uint)Math.Max(2, Math.Min(uint.MaxValue / 7, Math.Floor(timeout)));
        }

        private static bool InitializeDisableServerCertificateValidation()
        {
#if !NET451
            return AppContext.TryGetSwitch("DisableServerCertificateValidationKeyName", out bool flag) && flag;
#else
            string value = ConfigurationManager.AppSettings[DisableServerCertificateValidationKeyName];
            return !string.IsNullOrEmpty(value) && bool.Parse(value);
#endif
        }

        public void Dispose()
        {
            _amqpIotTransport?.Dispose();
            _amqpIotTransport = null;
        }
    }
}