namespace ScheduleLib.Application.Core.Topics;

public sealed class NoLessonNameProviderForLessonTypeException(LessonType lessonType, string courses)
    : InvalidOperationException($"No provider for lesson type {lessonType} for courses {courses}.")
{
    public LessonType LessonType { get; } = lessonType;
    public string Courses { get; } = courses;
}

public sealed class FallbackLessonNameProviderMissingException(LessonType lessonType)
    : InvalidOperationException($"The fallback for lesson type {lessonType} has no name provider.")
{
    public LessonType LessonType { get; } = lessonType;
}
