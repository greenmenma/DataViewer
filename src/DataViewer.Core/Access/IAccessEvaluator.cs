namespace DataViewer.Core.Access;

public sealed record AccessDecision(bool IsAllowed, bool IsAdministrator);

/// <summary>このシステムを利用できる人かを判定する。</summary>
public interface IAccessEvaluator
{
    ValueTask<AccessDecision> EvaluateAsync(string userId, CancellationToken ct);
}
