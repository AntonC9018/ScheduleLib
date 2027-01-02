namespace FmiScheduleUpdates;

public sealed class FutureScheduleUploadDateException(DateOnly period)
    : FormatException($"Schedule upload date {period:yyyy-MM-dd} is in the future.")
{
    public DateOnly Period { get; } = period;
}

public sealed class FmiScheduleHasNoCellsException()
    : FormatException("The PDFs contain no schedule cells.");
