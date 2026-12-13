namespace SlimCAB.Application.Common;

public sealed record SampleSeedResult(
    bool AlreadySeeded,
    int TeamsCreated,
    int SystemsCreated,
    int ChangesCreated,
    int MeetingsCreated,
    string Message);

/// <summary>
/// Populates an idempotent 30-day dataset of teams, systems, changes, meetings, and audit history for evaluation.
/// </summary>
public interface ISampleDataSeeder
{
    Task<SampleSeedResult> SeedAsync(CancellationToken cancellationToken = default);
}
