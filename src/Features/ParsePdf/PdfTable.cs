using ScheduleLib.Import.Pdf.Mathematics;

namespace ScheduleLib.Import.Pdf;

/// <summary>PDF points with the origin at the top left of the page.</summary>
public readonly record struct PdfBox(
    double Left,
    double Top,
    double Right,
    double Bottom)
{
    public double CenterX => Left.Midpoint(Right);

    public double CenterY => Top.Midpoint(Bottom);

    public bool Contains(double x, double y)
    {
        if (!SpansColumn(x))
        {
            return false;
        }

        if (!SpansRow(y))
        {
            return false;
        }

        return true;
    }

    /// <summary>Whether a vertical line at <paramref name="x"/> goes through the box.</summary>
    public bool SpansColumn(double x)
    {
        return IsWithin(
            start: Left,
            position: x,
            end: Right);
    }

    /// <summary>Whether a horizontal line at <paramref name="y"/> goes through the box.</summary>
    public bool SpansRow(double y)
    {
        return IsWithin(
            start: Top,
            position: y,
            end: Bottom);
    }

    private static bool IsWithin(
        double start,
        double position,
        double end)
    {
        // Keep the negated comparison so NaN coordinates return false.
        if (!(start <= position))
        {
            return false;
        }

        if (position < end)
        {
            return true;
        }

        return false;
    }
}

public readonly record struct PdfBorder(
    bool Vertical,
    double Position,
    double Start,
    double End);

public sealed record PdfTableCell(PdfBox Bounds, string Text);

public sealed record PdfScheduleTable(int Page, IReadOnlyList<PdfBorder> Borders, IReadOnlyList<PdfTableCell> Cells);

/// <param name="Tables">At least one.</param>
/// <param name="PagesWithoutTable">The pages after the first table on which none was found.</param>
public sealed record PdfTablesAfterTitlePages(
    IReadOnlyList<PdfScheduleTable> Tables,
    IReadOnlyList<PdfScheduleTableNotFoundException> PagesWithoutTable);

public sealed record PdfScheduleCell(
    string Source,
    int Page,
    string[] Groups,
    string Day,
    string Start,
    string Text,
    string? Alternative = null,
    string RawText = "",
    PdfBox Bounds = default,
    string? Cohort = null,
    string? Repair = null);
