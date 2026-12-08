// Copyright (c) Microsoft. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Azure.Devices.E2ETests.Helpers;
using Microsoft.Rest;

namespace Microsoft.Azure.Devices.E2ETests.IotHub.Service
{
    // TEMPORARY: logs why the digital twin command API rejects a Microsoft Entra token. Remove before merge.
    public partial class DigitalTwinClientE2ETests
    {
        private static async Task<T> WithInvokeCommandDiagnosticsAsync<T>(Func<Task<T>> invokeCommand, string deviceId, string commandName, string payload)
        {
            try
            {
                return await invokeCommand().ConfigureAwait(false);
            }
            catch (HttpOperationException ex)
            {
                VerboseTestLogger.WriteLine($"DIAG InvokeCommand {(int?)ex.Response?.StatusCode}: {ex.Response?.Content}");
                VerboseTestLogger.WriteLine($"DIAG request: {ex.Request?.Method} {ex.Request?.RequestUri}");
                if (ex.Response?.Headers != null)
                {
                    foreach (var header in ex.Response.Headers)
                    {
                        VerboseTestLogger.WriteLine($"DIAG response header {header.Key}: {string.Join(",", header.Value)}");
                    }
                }

                AccessToken token = await TestConfiguration.IotHub.GetServiceCredential()
                    .GetTokenAsync(new TokenRequestContext(new[] { "https://iothubs.azure.net/.default" }), CancellationToken.None)
                    .ConfigureAwait(false);
                using var httpClient = new HttpClient();
                foreach (string apiVersion in new[] { "2020-09-30", "2021-04-12" })
                {
                    using var request = new HttpRequestMessage(
                        HttpMethod.Post,
                        $"https://{TestConfiguration.IotHub.HostName}/digitaltwins/{Uri.EscapeDataString(deviceId)}/commands/{Uri.EscapeDataString(commandName)}?api-version={apiVersion}");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
                    request.Content = new StringContent(payload ?? string.Empty, Encoding.UTF8, "application/json");
                    using HttpResponseMessage response = await httpClient.SendAsync(request).ConfigureAwait(false);
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    string errorCode = response.Headers.TryGetValues("iothub-errorcode", out var values) ? values.First() : string.Empty;
                    VerboseTestLogger.WriteLine($"DIAG raw POST api-version={apiVersion}: {(int)response.StatusCode} iothub-errorcode={errorCode} body={body}");
                }

                throw;
            }
        }
    }
}
