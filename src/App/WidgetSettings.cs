using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

sealed class WidgetSettings
{
    private readonly string file;
    private readonly HashSet<string> hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> order = new List<string>();
    private readonly Dictionary<string, int> thresholds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> alerted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public bool OnlyWithCharge;

    public WidgetSettings(string file)
    {
        this.file = file;
        try
        {
            if (!File.Exists(file)) return;
            var root = XDocument.Load(file).Root;
            if (root == null || root.Name != "batteryWidget") return;
            bool.TryParse((string)root.Attribute("onlyWithCharge"), out OnlyWithCharge);
            foreach (var item in root.Elements("hidden"))
                if (item.Value.Length > 0) hidden.Add(item.Value);
            foreach (var item in root.Elements("alias"))
                SetAlias((string)item.Attribute("id"), item.Value);
            var savedOrder = root.Element("order");
            if (savedOrder != null)
                order.AddRange(savedOrder.Elements("device").Select(item => item.Value)
                    .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase));
            foreach (var item in root.Elements("threshold"))
            {
                var id = (string)item.Attribute("id");
                int value;
                if (!string.IsNullOrWhiteSpace(id) && int.TryParse(item.Value, out value) && value >= 0 && value <= 99)
                    thresholds[id] = value;
            }
            foreach (var item in root.Elements("alerted"))
                if (item.Value.Length > 0) alerted.Add(item.Value);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (XmlException) { }
    }

    public bool IsEnabled(string id) { return !hidden.Contains(id); }

    public void SetEnabled(string id, bool enabled)
    {
        if (enabled) hidden.Remove(id);
        else hidden.Add(id);
    }

    public string AliasFor(string id)
    {
        string alias;
        return aliases.TryGetValue(id, out alias) ? alias : "";
    }

    public void SetAlias(string id, string value)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        var alias = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (alias.Length == 0) aliases.Remove(id);
        else aliases[id] = alias;
    }

    public IEnumerable<Reading> InDisplayOrder(IEnumerable<Reading> readings)
    {
        var ranks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < order.Count; i++) ranks.Add(order[i], i);
        return readings.OrderBy(reading =>
        {
            int position;
            return ranks.TryGetValue(reading.Id, out position) ? position : int.MaxValue;
        });
    }

    public void SetOrder(IEnumerable<string> editedIds)
    {
        var pending = new Queue<string>(editedIds.Distinct(StringComparer.OrdinalIgnoreCase));
        var edited = new HashSet<string>(pending, StringComparer.OrdinalIgnoreCase);
        // Keep disconnected devices in their existing slots while reordering the devices in the editor.
        for (int i = 0; i < order.Count; i++)
            if (edited.Contains(order[i])) order[i] = pending.Dequeue();
        order.AddRange(pending);
    }

    public int ThresholdFor(Reading reading)
    {
        int value;
        if (thresholds.TryGetValue(reading.Id, out value)) return value;
        switch (reading.Kind)
        {
            case DeviceKind.Mouse: return 15;
            case DeviceKind.Headphones: return 25;
            case DeviceKind.Keyboard: return 20;
            default: return 0;
        }
    }

    public void SetThreshold(Reading reading, int threshold)
    {
        if (threshold == ThresholdFor(reading)) return;
        thresholds[reading.Id] = threshold;
        // The next fresh reading should be evaluated against the newly selected threshold.
        alerted.Remove(reading.Id);
    }

    public bool ObserveLowCharge(Reading reading, out bool changed)
    {
        changed = false;
        int threshold = ThresholdFor(reading);
        if (threshold == 0 || !reading.Level.HasValue || reading.IsStale) return false;
        if (reading.Level.Value >= Math.Min(100, threshold + 5))
        {
            changed = alerted.Remove(reading.Id);
            return false;
        }
        if (reading.Level.Value > threshold || reading.Charging == true || reading.UsbPowered) return false;
        changed = alerted.Add(reading.Id);
        return changed;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        var temporary = file + ".tmp";
        var root = new XElement("batteryWidget", new XAttribute("onlyWithCharge", OnlyWithCharge),
            hidden.OrderBy(id => id).Select(id => new XElement("hidden", id)),
            aliases.OrderBy(item => item.Key).Select(item => new XElement("alias", new XAttribute("id", item.Key), item.Value)),
            new XElement("order", order.Select(id => new XElement("device", id))),
            thresholds.OrderBy(item => item.Key).Select(item => new XElement("threshold", new XAttribute("id", item.Key), item.Value)),
            alerted.OrderBy(id => id).Select(id => new XElement("alerted", id)));
        try
        {
            new XDocument(root).Save(temporary);
            if (File.Exists(file)) File.Replace(temporary, file, null);
            else File.Move(temporary, file);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
