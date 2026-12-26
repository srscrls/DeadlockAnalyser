using System.Xml;
using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Infrastructure.FileSystem;

public sealed class DeadlockFileReader(IDeadlockXmlReader xmlReader) : IDeadlockFileReader
{
    public Task<DeadlockImportResult> ReadAsync(string[] paths, CancellationToken token) =>
        Task.Run(() =>
        {
            var notes = new List<string>();
            var input = new List<(string, DeadlockGraph)>();
            foreach (var path in paths)
            {
                token.ThrowIfCancellationRequested();
                var name = Path.GetFileName(path);
                try
                {
                    using var file = File.OpenRead(path);
                    var graphs = xmlReader.Read(file, out var repaired, token);
                    if (repaired) notes.Add($"{name} – closing tag repaired in memory");
                    input.AddRange(graphs.Select((g, i) => ($"{name} · graph {i + 1}", g)));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException or UnauthorizedAccessException)
                {
                    notes.Add($"{name} – skipped. {ex.Message}");
                }
            }
            return new DeadlockImportResult(ComparisonBatch.Build(input, token), notes);
        }, token);
}
