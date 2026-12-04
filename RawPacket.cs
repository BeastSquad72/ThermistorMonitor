namespace ThermistorMonitor.Core.Models;

/// <summary>One text line as received from the data source, before parsing.</summary>
public sealed record RawPacket(string Line, DateTime ReceivedUtc);
