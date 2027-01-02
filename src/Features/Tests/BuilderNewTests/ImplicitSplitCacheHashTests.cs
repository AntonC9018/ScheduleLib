using System.Security.Cryptography;
using ScheduleLib;
using ScheduleLib.Application.Core;

public sealed class ImplicitSplitCacheHashTests
{
    [Fact]
    public void CacheHashIgnoresTheOrderOfCourses()
    {
        var games = new SpecializationCourse("A", Specialization.DJ);
        var design = new SpecializationCourse("B", Specialization.UI);
        var hash = HashCourses(games, design);
        var reordered = HashCourses(design, games);
        var changed = HashCourses(
            games with
            {
                Specialization = Specialization.GA2D,
            },
            design);

        Assert.Equal(expected: hash, actual: reordered);
        Assert.NotEqual(expected: hash, actual: changed);
    }

    [Fact]
    public void CacheHashDependsOnTheOrderOfBlocsOfDifferentScopes()
    {
        var hash = HashBlocs("Humanities", "Design");
        var reordered = HashBlocs("Design", "Humanities");

        Assert.NotEqual(expected: hash, actual: reordered);
    }

    [Fact]
    public void NullConfigHashesDistinctlyFromEmptyConfig()
    {
        string expected2 = Hash(null);
        string actual2 = Hash(new ImplicitSplitConfigBuilder().Build());
        Assert.NotEqual(expected: expected2, actual: actual2);
    }

    private static string Hash(ImplicitSplitConfig? config)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hasher.AppendImplicitSplitConfig(config);
        return hasher.ToHexString();
    }

    private readonly record struct SpecializationCourse(string Course, Specialization Specialization);

    private static string HashCourses(params SpecializationCourse[] courses)
    {
        var builder = new ImplicitSplitConfigBuilder();
        builder.Scope(scope =>
        {
            scope.Grade = new(3);
            foreach (var (course, specialization) in courses)
            {
                scope.Specialization(course, specialization);
            }
        });
        return Hash(builder.Build());
    }

    private static string HashBlocs(params string[] names)
    {
        var builder = new ImplicitSplitConfigBuilder();
        foreach (var name in names)
        {
            builder.Scope(scope =>
            {
                scope.Grade = new(2);
                scope.ChoiceBloc(name, bloc => bloc.Option(name, name));
            });
        }
        return Hash(builder.Build());
    }
}
