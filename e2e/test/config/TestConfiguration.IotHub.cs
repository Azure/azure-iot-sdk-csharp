// Copyright (c) Microsoft. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Security.Cryptography.X509Certificates;
using System.Net;
using System.Globalization;
using System.Text;
using System.Security.Cryptography;

#if !NET451

using Azure.Core;
using Azure.Identity;
using Azure;

#endif

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.Azure.Devices.E2ETests
{
    public static partial class TestConfiguration
    {
        public static partial class IotHub
        {
            public static string ConnectionString => GetValue("IOTHUB_CONNECTION_STRING");
            public static string X509ChainDeviceName => GetValue("IOTHUB_X509_CHAIN_DEVICE_NAME");

            /// <summary>
            /// The IoT hub host name, from IOTHUB_HOSTNAME or, when unset, from <see cref="ConnectionString"/>.
            /// </summary>
            public static string HostName
            {
                get
                {
                    string hostName = GetValue("IOTHUB_HOSTNAME", string.Empty);
                    return string.IsNullOrEmpty(hostName)
                        ? new ConnectionStringParser(ConnectionString).IotHubHostName
                        : hostName;
                }
            }

            public static string GetIotHubHostName()
            {
                return HostName;
            }

#if !NET451

            private static readonly Lazy<TokenCredential> s_serviceCredential = new Lazy<TokenCredential>(CreateServiceCredential);

            /// <summary>
            /// The Microsoft Entra credential the tests use for IoT hub service APIs.
            /// </summary>
            /// <remarks>
            /// In an Azure Pipelines AzureCLI@2 task, this is the task's service connection (workload identity federation),
            /// which keeps issuing tokens for the whole job; SYSTEM_ACCESSTOKEN must be set.
            /// Elsewhere, <see cref="DefaultAzureCredential"/> (for example, after "az login").
            /// One instance is shared so its tokens are cached.
            /// </remarks>
            public static TokenCredential GetServiceCredential()
            {
                return s_serviceCredential.Value;
            }

            public static RegistryManager CreateRegistryManager(HttpTransportSettings transportSettings = default)
            {
                return RegistryManager.Create(HostName, GetServiceCredential(), transportSettings);
            }

            public static ServiceClient CreateServiceClient(
                TransportType transportType = TransportType.Amqp,
                ServiceClientTransportSettings transportSettings = default,
                ServiceClientOptions options = default)
            {
                return ServiceClient.Create(HostName, GetServiceCredential(), transportType, transportSettings, options);
            }

            public static JobClient CreateJobClient(HttpTransportSettings transportSettings = default)
            {
                return JobClient.Create(HostName, GetServiceCredential(), transportSettings);
            }

            public static DigitalTwinClient CreateDigitalTwinClient()
            {
                return DigitalTwinClient.Create(HostName, GetServiceCredential());
            }

            private static TokenCredential CreateServiceCredential()
            {
                string serviceConnectionId = GetValue("AZURESUBSCRIPTION_SERVICE_CONNECTION_ID", string.Empty);
                return string.IsNullOrEmpty(serviceConnectionId)
                    ? new DefaultAzureCredential()
                    : new AzurePipelinesCredential(
                        GetValue("AZURESUBSCRIPTION_TENANT_ID"),
                        GetValue("AZURESUBSCRIPTION_CLIENT_ID"),
                        serviceConnectionId,
                        GetValue("SYSTEM_ACCESSTOKEN"));
            }

            public static string GetIotHubSharedAccessSignature(TimeSpan timeToLive)
            {
                var connectionString = new ConnectionStringParser(ConnectionString);
                return GenerateSasToken(
                    connectionString.IotHubHostName,
                    connectionString.SharedAccessKey,
                    timeToLive,
                    connectionString.SharedAccessKeyName);
            }

#endif

            public static string UserAssignedMsiResourceId => GetValue("IOTHUB_USER_ASSIGNED_MSI_RESOURCE_ID");

            public static X509Certificate2 GetCertificateWithPrivateKey()
            {
                const string hubPfxCert = "IOTHUB_X509_DEVICE_PFX_CERTIFICATE";
                X509Certificate2 cert = GetBase64EncodedCertificate(hubPfxCert, defaultValue: string.Empty);
                Assert.IsTrue(cert.NotAfter > DateTime.UtcNow, $"The X509 cert from {hubPfxCert} has expired.");
                return cert;
            }

            public static X509Certificate2 GetChainDeviceCertificateWithPrivateKey()
            {
                const string hubPfxCert = "IOTHUB_X509_CHAIN_DEVICE_PFX_CERTIFICATE";
                X509Certificate2 cert = GetBase64EncodedCertificate(hubPfxCert, defaultValue: string.Empty);
                Assert.IsTrue(cert.NotAfter > DateTime.UtcNow, $"The X509 cert from {hubPfxCert} has expired.");
                return cert;
            }

            public static string ConnectionStringInvalidServiceCertificate => GetValue("IOTHUB_CONN_STRING_INVALIDCERT", string.Empty);

            public static string DeviceConnectionStringInvalidServiceCertificate => GetValue("IOTHUB_DEVICE_CONN_STRING_INVALIDCERT", string.Empty);

            // See the test proxy project folder at the root of this repo for details on this proxy
            public static string ProxyServerAddress = "127.0.0.1:9000";

            /// <summary>
            /// A proxy server that should not exist (on local host)
            /// </summary>
            public const string InvalidProxyServerAddress = "127.0.0.1:1234";

#if !NET451

            private static string GenerateSasToken(string resourceUri, string sharedAccessKey, TimeSpan timeToLive, string policyName = default)
            {
                var epochTime = new DateTime(1970, 1, 1);
                DateTime expiresOn = DateTime.UtcNow.Add(timeToLive);
                TimeSpan secondsFromEpochTime = expiresOn.Subtract(epochTime);
                long seconds = Convert.ToInt64(secondsFromEpochTime.TotalSeconds, CultureInfo.InvariantCulture);
                string expiry = Convert.ToString(seconds, CultureInfo.InvariantCulture);

                string stringToSign = WebUtility.UrlEncode(resourceUri) + "\n" + expiry;

                using var hmac = new HMACSHA256(Convert.FromBase64String(sharedAccessKey));
                string signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign)));

                // SharedAccessSignature sr=ENCODED(dh://myiothub.azure-devices.net/a/b/c?myvalue1=a)&sig=<Signature>&se=<ExpiresOnValue>[&skn=<KeyName>]
                string token = string.Format(
                    CultureInfo.InvariantCulture,
                    "SharedAccessSignature sr={0}&sig={1}&se={2}",
                    WebUtility.UrlEncode(resourceUri),
                    WebUtility.UrlEncode(signature),
                    expiry);

                if (!string.IsNullOrWhiteSpace(policyName))
                {
                    token += "&skn=" + policyName;
                }

                return token;
            }

#endif

            public class ConnectionStringParser
            {
                public ConnectionStringParser(string connectionString)
                {
                    string[] parts = connectionString.Split(';');
                    foreach (string part in parts)
                    {
                        string[] tv = part.Split('=');

                        switch (tv[0].ToUpperInvariant())
                        {
                            case "HOSTNAME":
                                IotHubHostName = part.Substring("HOSTNAME=".Length);
                                break;

                            case "SHAREDACCESSKEY":
                                SharedAccessKey = part.Substring("SHAREDACCESSKEY=".Length);
                                break;

                            case "DEVICEID":
                                DeviceId = part.Substring("DEVICEID=".Length);
                                break;

                            case "SHAREDACCESSKEYNAME":
                                SharedAccessKeyName = part.Substring("SHAREDACCESSKEYNAME=".Length);
                                break;

                            default:
                                throw new NotSupportedException("Unrecognized tag found in test ConnectionString.");
                        }
                    }
                }

                public string IotHubHostName { get; private set; }

                public string DeviceId { get; private set; }

                public string SharedAccessKey { get; private set; }

                public string SharedAccessKeyName { get; private set; }
            }
        }
    }
}
