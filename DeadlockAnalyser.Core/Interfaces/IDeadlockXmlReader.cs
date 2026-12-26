using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Interfaces;

public interface IDeadlockXmlReader
{
    /// <summary>Reads the caller-owned stream from its current position and leaves it open.</summary>
    DeadlockGraph[] Read(Stream input, out bool repairedClosingTag, CancellationToken token = default);
}
