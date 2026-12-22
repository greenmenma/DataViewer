using System.Collections.Concurrent;
using DataViewer.Core.Queries;

namespace DataViewer.Tests.Shared;

/// <summary>更新の代用品。渡された手順を記録し、決めた結果を返す。既定はすべて保存できたものとする。</summary>
public sealed class FakeScreenWriter : IScreenWriter
{
    public ConcurrentQueue<IReadOnlyList<WriteStep>> Calls { get; } = new();

    public Func<IReadOnlyList<WriteStep>, Task<WriteResult>> OnSave { get; set; }
        = steps => Task.FromResult(new WriteResult(true, [.. steps.Select(x => new StepResult(x.ClientId, ChangeOutcome.Saved))]));

    public Task<WriteResult> SaveAsync(string connectionId, IReadOnlyList<WriteStep> steps, int timeoutSeconds, CancellationToken ct)
    {
        Calls.Enqueue(steps);
        return OnSave(steps);
    }
}
