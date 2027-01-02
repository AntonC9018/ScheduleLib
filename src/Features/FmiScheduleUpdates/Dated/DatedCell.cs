using System.Collections.Immutable;

namespace FmiScheduleUpdates;

/// <summary>A place of a timetable with dates, and what stands there.</summary>
internal sealed record DatedCell
{
    /// <summary>Where a person finds it.</summary>
    public required string Place { get; init; }

    public required DateOnly Date { get; init; }

    /// <summary>Null when the timetable has no number for the time.</summary>
    public required int? Slot { get; init; }

    /// <summary>Null when only the text says the time.</summary>
    public required TimeRange? Time { get; init; }

    /// <summary>As their headers give them.</summary>
    public required ImmutableArray<string> Groups { get; init; }

    public required string Text { get; init; }
}

internal readonly record struct TimeRange(TimeOnly Start, TimeOnly End);

/// <summary>Collects what can't be read of one source, while the rest of it is.</summary>
internal sealed class UnreadEntries(string source)
{
    private readonly ImmutableArray<UnreadEntry>.Builder _entries = ImmutableArray.CreateBuilder<UnreadEntry>();

    public ImmutableArray<UnreadEntry> All => _entries.ToImmutable();

    public void Add(string place, string text, Exception reason)
    {
        _entries.Add(new(
            Source: source,
            Place: place,
            Text: text,
            Reason: reason.Message));
    }
}
