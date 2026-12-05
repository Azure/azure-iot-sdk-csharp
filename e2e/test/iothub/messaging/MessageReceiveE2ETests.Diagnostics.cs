// Copyright (c) Microsoft. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Azure.Devices.E2ETests.Helpers;

namespace Microsoft.Azure.Devices.E2ETests.Messaging
{
    // Temporary: captures AMQP and device client events while a test unsubscribes from C2D messages.
    public partial class MessageReceiveE2ETests
    {
        private sealed class ReceiveLinkDiagnosticListener : EventListener
        {
            private const int MaxEvents = 1500;
            private static readonly Regex s_sharedAccessSignature = new("SharedAccessSignature[^,;\\s]*", RegexOptions.Compiled);
            private readonly ConcurrentQueue<string> _events = new();

            protected override void OnEventSourceCreated(EventSource eventSource)
            {
                if (eventSource.Name == "Microsoft-Azure-Amqp"
                    || eventSource.Name == "Microsoft-Azure-Devices-Device-Client")
                {
                    EnableEvents(eventSource, EventLevel.Informational, EventKeywords.All);
                }
            }

            protected override void OnEventWritten(EventWrittenEventArgs eventData)
            {
                if (_events.Count >= MaxEvents)
                {
                    return;
                }

                string payload = eventData.Payload == null ? string.Empty : string.Join(", ", eventData.Payload);
                payload = s_sharedAccessSignature.Replace(payload, "SharedAccessSignature<redacted>");
                _events.Enqueue($"{DateTime.UtcNow.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{eventData.EventSource.Name}-{eventData.EventName}] {payload}");
            }

            public void WriteEvents()
            {
                foreach (string line in _events.ToArray())
                {
                    VerboseTestLogger.WriteLine(line);
                }
            }
        }
    }
}
