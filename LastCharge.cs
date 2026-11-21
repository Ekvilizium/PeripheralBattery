using System;
using System.Collections.Generic;
using System.Linq;

sealed class LastCharge
{
    private sealed class Sample
    {
        public Reading Reading;
        public DateTimeOffset SeenAt;
    }

    private static readonly TimeSpan TransferWindow = TimeSpan.FromMinutes(2);
    private Dictionary<string, Sample> lastSamples = new Dictionary<string, Sample>(StringComparer.OrdinalIgnoreCase);
    private string lastMouseReceiver;
    private DateTimeOffset lastMouseReceiverSeen;

    public IList<Reading> Merge(IEnumerable<Reading> readings, DateTimeOffset sampledAt)
    {
        var devices = readings.ToList();
        var receivers = devices.Where(reading => reading.Kind == DeviceKind.Mouse && reading.ProductCode == Native.X3ReceiverProduct).ToList();
        if (receivers.Count == 1)
        {
            lastMouseReceiver = receivers[0].Id;
            lastMouseReceiverSeen = sampledAt;
        }
        else if (receivers.Count > 1) lastMouseReceiver = null;
        else if (lastMouseReceiver != null && sampledAt - lastMouseReceiverSeen <= TransferWindow)
        {
            var cables = devices.Where(reading => reading.UsbPowered && reading.ProductCode == Native.WiredX3Product).ToList();
            if (cables.Count == 1 && !devices.Any(reading => reading != cables[0] &&
                string.Equals(reading.Id, lastMouseReceiver, StringComparison.OrdinalIgnoreCase)))
            {
                devices[devices.IndexOf(cables[0])] = cables[0].WithId(lastMouseReceiver);
                lastMouseReceiverSeen = sampledAt;
            }
        }

        var result = new List<Reading>();
        var connectedSamples = new Dictionary<string, Sample>(StringComparer.OrdinalIgnoreCase);
        foreach (var reading in devices)
        {
            Reading sample;
            Sample previous;
            if (reading.Level.HasValue)
                sample = reading.WithSample(reading.Level.Value, sampledAt, false);
            else if (lastSamples.TryGetValue(reading.Id, out previous))
                sample = reading.WithSample(previous.Reading.Level.Value, previous.Reading.SampledAt.Value, true);
            else sample = reading;

            result.Add(sample);
            if (sample.Level.HasValue) connectedSamples[sample.Id] = new Sample { Reading = sample, SeenAt = sampledAt };
        }
        foreach (var entry in lastSamples)
        {
            var previous = entry.Value;
            if (previous.Reading.Kind == DeviceKind.Mouse &&
                (previous.Reading.ProductCode == Native.X3ReceiverProduct || previous.Reading.ProductCode == Native.WiredX3Product) &&
                sampledAt - previous.SeenAt <= TransferWindow && !connectedSamples.ContainsKey(entry.Key))
                connectedSamples.Add(entry.Key, previous);
        }
        lastSamples = connectedSamples;
        return result;
    }
}
