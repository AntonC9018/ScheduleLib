namespace ScheduleLib.Dates;

public enum Semester
{
    Sem1,
    Sem2,
    Count = 2,
    Invalid = -1,
}

public static class SemesterHelper
{
    public static int AsOrdinal(this Semester semester)
    {
        return (int) semester + 1;
    }

    /// <summary>The number of the semester counted from the start of the group's study.</summary>
    public static int NumberInStudy(this Semester semester, Grade grade)
    {
        int semestersOfEarlierYears = (grade.Value - 1) * (int) Semester.Count;
        return semestersOfEarlierYears + semester.AsOrdinal();
    }

    public static Semester FromInt(int value)
    {
        return value switch
        {
            1 => Semester.Sem1,
            2 => Semester.Sem2,
            _ => throw new ArgumentException(message: "Invalid semester value", paramName: nameof(value)),
        };
    }
}
