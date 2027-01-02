using System.Collections.Immutable;
using FmiScheduleUpdates;
using FmiWebsiteInterop;
using ScheduleService.Timetables;

namespace ScheduleService.Updates;

/// <summary>
/// The published files that belong to one semester. The faculty replaces the file of each year at its
/// own time, so for a while the website can have files of two semesters.
/// </summary>
/// <param name="Term">The semester that is being taught, or else the next one.</param>
/// <param name="PeriodStart">The first teaching day of the semester.</param>
/// <param name="Downloads">The files of the semester.</param>
public sealed record SourceSelection(
    Term Term,
    DateOnly PeriodStart,
    ImmutableArray<FmiScheduleDownload> Downloads)
{
    public ImmutableArray<ScheduleSourceHash> Sources => [.. Downloads.Select(ScheduleSourceHash.Of)];

    public static SourceSelection Select(IReadOnlyList<FmiScheduleDownload> downloads, DateOnly today)
    {
        var terms = downloads.Select(download => download.Link.TeachingDates)
            .OfType<FmiTeachingDates>()
            .GroupBy(dates => Term.Of(dates.Start))
            .Select(PublishedTerm.Of)
            .OrderBy(term => term.Start)
            .ToArray();
        if (terms.Length == 0)
        {
            var assumedTerm = Term.Of(today);
            return new(
                assumedTerm,
                assumedTerm.GetUsualStart(),
                [.. downloads]);
        }

        var selected = terms.FirstOrDefault(
            term => term.EndInclusive >= today,
            defaultValue: terms[^1]);
        return new(
            selected.Term,
            selected.Start,
            [.. downloads.Where(IsInSelectedTerm)]);

        bool IsInSelectedTerm(FmiScheduleDownload download)
        {
            if (download.Link.TeachingDates is not { } dates)
            {
                return true;
            }
            if (Term.Of(dates.Start) != selected.Term)
            {
                return false;
            }
            return true;
        }
    }

    private readonly record struct PublishedTerm(
        Term Term,
        DateOnly Start,
        DateOnly EndInclusive)
    {
        public static PublishedTerm Of(IGrouping<Term, FmiTeachingDates> dates)
        {
            var start = dates.Min(range => range.Start);
            var end = dates.Max(range => range.EndInclusive);
            return new(
                dates.Key,
                Start: start,
                EndInclusive: end);
        }
    }

    public bool HasSameSourcesAs(SourceSelection? other)
    {
        if (other is null)
        {
            return false;
        }
        if (other.PeriodStart != PeriodStart)
        {
            return false;
        }
        if (!Sources.SequenceEqual(other.Sources))
        {
            return false;
        }
        return true;
    }
}
