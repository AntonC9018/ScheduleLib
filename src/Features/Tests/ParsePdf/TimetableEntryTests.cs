using FmiScheduleUpdates;
using ScheduleLib;

namespace ParsePdf.Tests;

public sealed class TimetableEntryTests
{
    /// <summary>Texts of the published timetables, line breaks and mistakes included.</summary>
    [Theory]
    [InlineData(
        "HTML si CSS. de progr. (prel), \nJ. Isac, 122/4",
        "- Prelegere [HTML si CSS. de progr.] J. Isac @122/4")]
    [InlineData(
        " I. HTML si CSS. de progr. (lab), \nJ. Isac, 216a/4a\n II. Fundam program (lab), \nC. Crudu, 326/4",
        "- Lab [HTML si CSS. de progr.] J. Isac @216a/4a I",
        "- Lab [Fundam program] C. Crudu @326/4 II")]
    [InlineData(
        "11.30-13:15\nPI: Metode de optimizare (sem),(lab) \nA. Tkacenko409/4",
        "11:30-13:15 Seminar,Lab [PI: Metode de optimizare] A. Tkacenko @409/4")]
    [InlineData(
        "16:45-19:00\nExamen\nSec. retelelor \nSec. aplic. web\nI. Tican, 401/4",
        "16:45-19:00 Exam [Sec. retelelor] I. Tican @401/4",
        "16:45-19:00 Exam [Sec. aplic. web] I. Tican @401/4")]
    [InlineData(
        "din 12.10.2026 Algebra A. Popa",
        "- Unspecified [din 12.10.2026 Algebra] A. Popa @")]
    [InlineData(
        "Antreprenoriat inovativ\nV. Cazacu 407/4",
        "- Unspecified [Antreprenoriat inovativ] V. Cazacu @407/4")]
    [InlineData(
        "Algebra (sem), A. Popa\nLogica (lab), I. Rusu, 009/2anexa",
        "- Seminar [Algebra] A. Popa @009/2anexa",
        "- Lab [Logica] I. Rusu @009/2anexa")]
    public void ReadsTheCellsOfPartTimeStudents(string text, params string[] expected)
    {
        var entries = TimetableEntry.ParseAll(text, LessonType.Unspecified);

        Assert.Equal(expected: expected, actual: entries.Select(Describe));
    }

    [Theory]
    [InlineData(
        "8:00 Baze de date, L.Novac, D.Semeniuc 213a/4",
        "8:00 Exam [Baze de date] L. Novac,D. Semeniuc @213a/4")]
    [InlineData(
        "8:00 Algebra (curs) A.-M. Popa 145/4, 145a/4 11:00 Logica St.Ciobanu 412/c",
        "8:00 Exam [Algebra] A.-M. Popa @145/4,145a/4",
        "11:00 Exam [Logica] St. Ciobanu @412/c")]
    public void ReadsTheCellsOfExams(string text, params string[] expected)
    {
        var entries = TimetableEntry.ParseAll(text, LessonType.Exam);

        Assert.Equal(expected: expected, actual: entries.Select(Describe));
    }

    [Fact]
    public void ATeacherBelongsToACourse()
    {
        var exception = Assert.Throws<EntryWithoutCourseException>(
            () => TimetableEntry.ParseAll("8:00 L. Novac 213a/4", LessonType.Exam));

        Assert.Equal(expected: "L. Novac", actual: exception.Detail);
    }

    private static string Describe(TimetableEntry entry)
    {
        var time = DescribeTime(entry);
        var types = string.Join(',', entry.Types);
        var teachers = string.Join(',', entry.Teachers);
        var rooms = string.Join(',', entry.Rooms);
        var description = $"{time} {types} [{entry.Course}] {teachers} @{rooms} {entry.SubGroup.Value}";
        return description.TrimEnd();
    }

    private static string DescribeTime(TimetableEntry entry)
    {
        if (entry.Start is not { } start)
        {
            return "-";
        }
        if (entry.End is not { } end)
        {
            return $"{start:H:mm}";
        }
        return $"{start:H:mm}-{end:H:mm}";
    }
}
