using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Anton.Utilities;
using ClosedXML.Excel;
using FmiWebsiteInterop.Teachers;
using Microsoft.Extensions.Logging;
using ScheduleLib.Builders;
using ScheduleLib.Excel.Helper;
using ScheduleLib.Helper.Excel;
using Anton.Utilities.Parsing;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.Excel;
using ScheduleLib.Theses.Parsing;
using TruePath;

namespace ScheduleLib.Application.Core;

public sealed class ScheduleLoader
{
    public string? CachedPath { get; set; }
    public string ConfigurationIdentity { get; set; } = "";
    public List<IScheduleLoaderComponent> Components { get; set; } = new();

    public async ValueTask<Schedule> Load(
        ScheduleImportContext context,
        CancellationToken cancellationToken,
        bool bypassCache = false)
    {
        // One local writer owns a cache key through the entire rebuild. Readers wait
        // and reopen after publication; the live file is never truncated in place.
        await using var cacheLock = CachedPath is { } cachePath
            ? await LocalFileLock.Acquire(
                $"{cachePath}.lock",
                cancellationToken,
                wait: true)
            : null;
        string? hashHex = null;
        if (CachedPath != null)
        {
            hashHex = await ComputeHash(context, cancellationToken);
        }

        if (!bypassCache)
        {
            if (await TryReadCache(hashHex, cancellationToken) is { } cached)
            {
                return cached;
            }
        }

        foreach (var loader in Components)
        {
            await loader.Apply(context, cancellationToken);
        }

        var schedule = context.Schedule.Build();
        if (CachedPath is { } destination)
        {
            await ScheduleSerializer.Serialize()
                .Input(schedule)
                .Output(destination)
                .Hash(hashHex!)
                .ExecuteAsync(cancellationToken);
        }
        return schedule;
    }

    private async ValueTask<string> ComputeHash(ScheduleImportContext context, CancellationToken cancellationToken)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hasher.AppendFileName(ConfigurationIdentity);
        foreach (var loader in Components)
        {
            hasher.AppendFileName(loader.GetType().FullName!);
            await loader.Hash(hasher, cancellationToken);
        }
        // The implicit split configuration participates in the hash: editing it
        // invalidates the cache instead of silently reusing one built without
        // the assignments.
        hasher.AppendImplicitSplitConfig(context.Schedule.ImplicitSplitConfig);
        return hasher.ToHexString();
    }

    private async ValueTask<Schedule?> TryReadCache(
        string? hashHex,
        CancellationToken cancellationToken)
    {
        if (CachedPath is not { } existingPath)
        {
            return null;
        }
        if (!File.Exists(existingPath))
        {
            return null;
        }

        SerializationModels.ScheduleModel model;
        try
        {
            await using var input = new FileStream(
                existingPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            model = await ScheduleSerializer.Deserialize(input, cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        catch (InvalidDataException)
        {
            return null;
        }

        if (model.Hash != hashHex)
        {
            return null;
        }

        return SerializationModels.ConvertToSchedule(model);
    }
}

public interface IScheduleLoaderComponent
{
    public ValueTask Hash(IncrementalHash hasher, CancellationToken cancellationToken);
    public ValueTask Apply(ScheduleImportContext context, CancellationToken cancellationToken);
}

public sealed class DirectoryScheduleLoaderComponent : IScheduleLoaderComponent
{
    public required AbsolutePath DirectoryPath { get; init; }

    public async ValueTask Hash(IncrementalHash hasher, CancellationToken cancellationToken)
    {
        hasher.AppendFileName(DirectoryPath.Value);
        await hasher.AppendDirectory(DirectoryPath.Value, cancellationToken);
    }

    public async ValueTask Apply(ScheduleImportContext context, CancellationToken cancellationToken)
    {
        await TasksHelper.ParseDocumentDirIntoSchedule(
            context,
            DirectoryPath.Value,
            cancellationToken: cancellationToken);
    }
}

public sealed class EnrichWithTeacherFullNamesFromWordScheduleLoaderComponent : IScheduleLoaderComponent
{
    public required string FilePath
    {
        get;
        init => field = Path.GetFullPath(value);
    }

    public async ValueTask Hash(IncrementalHash hasher, CancellationToken cancellationToken)
    {
        await hasher.TryAppendFileContents(
            absolutePath: FilePath,
            cancellationToken: cancellationToken);
    }

    public ValueTask Apply(ScheduleImportContext context, CancellationToken cancellationToken)
    {
        TasksHelper.OptionallyEnrichContextWithTeacherFullNames(context.Schedule, FilePath);
        return ValueTask.CompletedTask;
    }
}

public sealed class EnrichWithTeacherFullNamesFromWebsite(
    ItUsmWebsiteTeacherDataProvider _provider,
    ILogger<EnrichWithTeacherFullNamesFromWebsite> _logger) : IScheduleLoaderComponent
{
    public ValueTask Hash(IncrementalHash hasher, CancellationToken cancellationToken)
    {
        _ = hasher;
        _ = cancellationToken;
        // Can't determine this here.
        // Might just do this once in like a week.
        // But not from this method.
        return ValueTask.CompletedTask;
    }

    public async ValueTask Apply(ScheduleImportContext context, CancellationToken cancellationToken)
    {
        var teachers = await _provider.Get(cancellationToken);
        foreach (var t in teachers)
        {
            var addingName = t.Name.ToNameModel();

            // Feels like a hack
            int TeacherCount() => context.Schedule.Teachers.Count;
            int prevCount = TeacherCount();

            context.Schedule.Teacher(addingName);

            if (prevCount != TeacherCount())
            {
                _logger.LogWarning("Teacher {TeacherName} not in schedule but on website", t.Name);
            }
        }
    }
}

// ReSharper disable once InconsistentNaming
public sealed class ScheduleDirectoryExcelLoaderComponent : IScheduleLoaderComponent
{
    public required ExcelScheduleParser.Config Config { get; init; }
    public required AbsolutePath DirectoryPath { get; init; }

    public async ValueTask Hash(IncrementalHash hasher, CancellationToken cancellationToken)
    {
        hasher.AppendFileName(System.Text.Json.JsonSerializer.Serialize(new
        {
            Config.DayParseMode,
            AttendanceModes = Config.AllowedAttendanceModes.ToArray(),
            QualificationTypes = Config.AllowedQualificationTypes.ToArray(),
            Handler = Config.AddLessonHandler.GetType().AssemblyQualifiedName,
            Config.ExpectBullshitRow,
        }));
        hasher.AppendFileName(DirectoryPath.Value);
        await hasher.AppendDirectory(DirectoryPath.Value, cancellationToken);
    }

    public async ValueTask Apply(ScheduleImportContext context, CancellationToken cancellationToken)
    {
        foreach (var filePath in Directory.EnumerateFiles(
                     path: DirectoryPath.Value,
                     searchPattern: "*.xlsx",
                     SearchOption.AllDirectories))
        {
            await using var inputFile = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            try
            {
                await ExcelScheduleParser.ParseIntoSchedule(
                    Config,
                    new()
                    {
                        Context = context,
                        InputFile = inputFile,
                        StringBuilder = new(),
                    });
            }
            catch (Exception e)
            {
                throw new ScheduleFileReadException(filePath, e);
            }
        }
    }
}

public sealed class ConsultationsLoaderComponent(
    DriveFileLoader _driveFileLoader)
    : IScheduleLoaderComponent, IDisposable
{
    const string fileId = "1SKqhQjIesic_23haSKSwjDZc8-lLYcIA";

    private MemoryStream? _docStream;

    private async ValueTask<MemoryStream> LazyFile(CancellationToken cancellationToken)
    {
        if (_docStream is null)
        {
            var downloaded = new MemoryStream();
            try
            {
                var progress = await _driveFileLoader.Load(
                    downloaded,
                    fileId,
                    DriveFileType.Excel,
                    cancellationToken);
                progress.ThrowIfNotComplete();
                _docStream = downloaded;
            }
            catch
            {
                downloaded.Dispose();
                throw;
            }
        }
        _docStream.Seek(0, SeekOrigin.Begin);
        return _docStream;
    }

    public async ValueTask Hash(IncrementalHash hasher, CancellationToken cancellationToken)
    {
        hasher.AppendFileName(fileId);

        var file = await LazyFile(cancellationToken);
        hasher.AppendMemoryStream(file);
    }

    public async ValueTask Apply(ScheduleImportContext context, CancellationToken cancellationToken)
    {
        var file = await LazyFile(cancellationToken);
        ProcessExcel(context, file);
    }

    public void Dispose()
    {
        _docStream?.Dispose();
    }

    private enum Column
    {
        Name,
        Day,
        Time,
        Room,
    }

    private static readonly ColumnSearchRules<Column> ColumnNames = ColumnSearchRules.Create<Column>(b =>
    {
        b.Column(Column.Name)
            .ExactMatch("Numele/Prenumele");
        b.Column(Column.Day)
            .ExactMatch("Ziua");
        b.Column(Column.Time)
            .ExactMatch("Ora");
        b.Column(Column.Room)
            .ExactMatch("Sala");
    });

    private struct RowData()
    {
        public Name? Name = null;
        public DayOfWeek Day;
        public List<TimeSlot> Time = new();
        public string? Room = null!;
    }

    private struct Processor : ICellProcessor<Column>
    {
        private readonly LessonTimeConfig _timeConfig;
        private readonly DayNameParser _dayParser;

        public Processor(
            LessonTimeConfig timeConfig,
            DayNameParser dayParser)
        {
            _timeConfig = timeConfig;
            _dayParser = dayParser;
            Data = new();
        }

        public RowData Data;

        public void Clear()
        {
            Data.Time.Clear();
            Data.Name = null;
            Data.Room = null;
        }

        public bool Process(Column column, IXLCell cell)
        {
            if (!cell.TryGetValue(out string t))
            {
                return false;
            }
            switch (column)
            {
                case Column.Name:
                    {
                        var parser = new SequenceReader(t);
                        var name = NameHelper.TryParseName(ref parser);

                        if (!parser.IsEmpty || name is null)
                        {
                            throw cell.Exception($"'{t}' did not parser as a name");
                        }
                        Data.Name = name;
                        return true;
                    }
                case Column.Time:
                    {
                        TimeInterval interval;
                        if (cell.TryGetValue(out TimeSpan time))
                        {
                            var startTime = new TimeOnly(hour: time.Hours, minute: time.Minutes);
                            var consultationDuration = _timeConfig.LessonDuration;
                            interval = new TimeInterval(
                                Start: startTime,
                                End: startTime.Add(consultationDuration));
                        }
                        else
                        {
                            var parser = new SequenceReader(t);
                            interval = parser.ParseTimeInterval(allowOpenInterval: true);
                            if (!parser.IsEmpty)
                            {
                                throw cell.Exception("Not consumed the interval fully.");
                            }
                        }

                        _timeConfig.GetTimeSlotsThatInclude(interval, Data.Time);
                        if (Data.Time.Count == 0)
                        {
                            throw cell.Exception("The given time doesn't match a single time slot");
                        }
                        return true;
                    }
                case Column.Day:
                    {
                        if (_dayParser.Map(t) is not { } day)
                        {
                            throw cell.Exception($"Unknown day of week '{t}'");
                        }
                        Data.Day = day;
                        return true;
                    }
                case Column.Room:
                    {
                        Data.Room = t;
                        return true;
                    }
                default:
                    {
                        throw Unreachable();
                    }
            }
        }
    }

    private static void ProcessExcel(ScheduleImportContext context, MemoryStream file)
    {
        var consultationCourseId = context.Schedule.Course("Consultație");

        using var workbook = new XLWorkbook(file);
        var worksheet = workbook.Worksheets.First();
        const int uselessRowCount = 3;

        const int headerRowNumber = uselessRowCount + 1;
        var headerRow = worksheet.Row(headerRowNumber);
        using var mappings = headerRow.FindMappings(ColumnNames);

        const int dataRowStart = headerRowNumber + 1;
        int potentialDataRowEnd = worksheet.LastRowUsed()!
            .RowNumber();
        var dataRows = worksheet.Rows(firstRow: dataRowStart, lastRow: potentialDataRowEnd);
        var processor = new Processor(context.TimeConfig, context.DayNameParser);
        foreach (var dataRow in dataRows)
        {
            processor.Clear();
            var setRows = dataRow.Cells()
                .ProcessRow(ref processor, mappings);
            if (setRows.AreNoneSet)
            {
                break;
            }

            var notSetRows = setRows.Flipped;
            if (!notSetRows.IsEmpty)
            {
                throw dataRow.Exception($"The following rows were not set: '{notSetRows}'");
            }

            ref var data = ref processor.Data;
            var teacher = context.Schedule.Teacher(data.Name!.ToNameModel());
            var room = context.GetOrAddRoom(data.Room!);

            foreach (var timeSlot in data.Time)
            {
                var lesson = context.Schedule.RegularLesson();
                lesson.Teacher(teacher);
                lesson.Room(room);
                lesson.TimeSlot(timeSlot);
                lesson.DayOfWeek(data.Day);
                lesson.Type(LessonType.Consultation);
                lesson.Course(consultationCourseId);
            }
        }
    }
}

public static class HashHelper
{
    extension(IncrementalHash hasher)
    {
        public string ToHexString()
        {
            var hashLen = hasher.HashLengthInBytes;
            using var hash = new RentedBuffer<byte>(hashLen);
            int len = hasher.GetCurrentHash(hash.Span);
            Debug.Assert(len == hashLen);
            return Convert.ToHexStringLower(hash.Span);
        }

        // Scope and course order carry no meaning, so both are normalized: the same configuration
        // hashes the same however it was written down. A null config hashes distinctly from an empty one.
        public void AppendImplicitSplitConfig(ImplicitSplitConfig? config)
        {
            if (config is null)
            {
                AppendByte(0);
                return;
            }
            AppendByte(1);
            AppendInt32(config.Scopes.Count);
            var scopes = config.Scopes.ToArray();
            Array.Sort(scopes, CompareScopes);
            foreach (var scope in scopes)
            {
                AppendNullableInt(scope.StudyYear?.Value);
                AppendNullableInt(scope.Grade?.Value);
                AppendString(scope.Faculty?.Name);
                AppendNullableInt((int?) scope.AttendanceMode);
                AppendNullableInt((int?) scope.Qualification);
                AppendCourses(scope.SpecializationCourses, static s => s.Value);
                AppendCourses(scope.AlternativeCourses, static a => a.Value);
                AppendInt32(scope.ChoiceBlocs.Length);
                foreach (var bloc in scope.ChoiceBlocs)
                {
                    AppendChoiceBloc(bloc);
                }
            }
            return;

            void AppendChoiceBloc(ChoiceBlocDeclaration bloc)
            {
                AppendString(bloc.Name);
                AppendString(bloc.Declined.Value);
                AppendInt32(bloc.Options.Length);
                foreach (var option in bloc.Options)
                {
                    AppendString(option.Value.Value);
                    AppendInt32(option.CourseNames.Length);
                    foreach (var name in option.CourseNames)
                    {
                        AppendString(name);
                    }
                }
            }

            void AppendByte(byte value)
            {
                Span<byte> buffer = stackalloc byte[1];
                buffer[0] = value;
                hasher.AppendData(buffer);
            }

            void AppendInt32(int value)
            {
                Span<byte> buffer = stackalloc byte[sizeof(int)];
                BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
                hasher.AppendData(buffer);
            }

            void AppendNullableInt(int? value)
            {
                if (value is not { } v)
                {
                    AppendByte(0);
                    return;
                }
                AppendByte(1);
                AppendInt32(v);
            }

            void AppendString(string? value)
            {
                if (value is null)
                {
                    AppendInt32(-1);
                    return;
                }
                var bytes = Encoding.UTF8.GetBytes(value);
                AppendInt32(bytes.Length);
                hasher.AppendData(bytes);
            }

            void AppendCourses<T>(IReadOnlyDictionary<string, T> courses, Func<T, string?> value)
                where T : struct
            {
                AppendInt32(courses.Count);
                foreach (var (name, v) in courses.OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    AppendString(name);
                    AppendString(value(v));
                }
            }

            static int CompareScopes(ImplicitSplitScope x, ImplicitSplitScope y)
            {
                return FirstDifference(
                    () => Nullable.Compare(n1: x.StudyYear?.Value, n2: y.StudyYear?.Value),
                    () => Nullable.Compare(n1: x.Grade?.Value, n2: y.Grade?.Value),
                    () => string.Compare(
                        strA: x.Faculty?.Name,
                        strB: y.Faculty?.Name,
                        StringComparison.Ordinal),
                    () => Nullable.Compare(n1: x.AttendanceMode, n2: y.AttendanceMode),
                    () => Nullable.Compare(n1: x.Qualification, n2: y.Qualification),
                    () => CompareCourses(
                        xs: x.SpecializationCourses,
                        ys: y.SpecializationCourses,
                        static s => s.Value),
                    () => CompareCourses(
                        xs: x.AlternativeCourses,
                        ys: y.AlternativeCourses,
                        static a => a.Value),
                    () => string.Compare(
                        strA: BlocNames(x),
                        strB: BlocNames(y),
                        StringComparison.Ordinal));
            }

            static string BlocNames(ImplicitSplitScope scope)
            {
                return string.Join('\n', scope.ChoiceBlocs.Select(bloc => bloc.Name));
            }

            static int FirstDifference(params ReadOnlySpan<Func<int>> comparisons)
            {
                foreach (var compare in comparisons)
                {
                    int c = compare();
                    if (c != 0)
                    {
                        return c;
                    }
                }
                return 0;
            }

            static int CompareCourses<T>(
                IReadOnlyDictionary<string, T> xs,
                IReadOnlyDictionary<string, T> ys,
                Func<T, string?> value)
                where T : struct
            {
                if (xs.Count != ys.Count)
                {
                    return xs.Count.CompareTo(ys.Count);
                }
                using var xe = xs.OrderBy(x => x.Key, StringComparer.Ordinal)
                    .GetEnumerator();
                using var ye = ys.OrderBy(x => x.Key, StringComparer.Ordinal)
                    .GetEnumerator();
                while (xe.MoveNext() && ye.MoveNext())
                {
                    int c = string.Compare(
                        strA: xe.Current.Key,
                        strB: ye.Current.Key,
                        StringComparison.Ordinal);
                    if (c != 0)
                    {
                        return c;
                    }
                    string? leftValue = value(xe.Current.Value);
                    string? rightValue = value(ye.Current.Value);
                    c = string.Compare(
                        strA: leftValue,
                        strB: rightValue,
                        StringComparison.Ordinal);
                    if (c != 0)
                    {
                        return c;
                    }
                }
                return 0;
            }
        }

        public async ValueTask AppendDirectory(
            string srcFullPath,
            CancellationToken cancellationToken,
            string searchPattern = "*",
            bool hashPaths = true,
            bool hashContents = true)
        {
            Debug.Assert(srcFullPath == Path.GetFullPath(srcFullPath));

            var filePaths = Directory.GetFiles(
                    path: srcFullPath,
                    searchPattern: searchPattern,
                    SearchOption.AllDirectories)
                .OrderBy(p => p)
                .ToArray();

            foreach (var filePath in filePaths)
            {
                if (hashPaths)
                {
                    var relativePath = filePath.AsSpan(srcFullPath.Length + 1);
                    hasher.AppendFileName(relativePath);
                }
                if (hashContents)
                {
                    await hasher.TryAppendFileContents(filePath, cancellationToken);
                }
            }
        }

        public void AppendFileName(
            ReadOnlySpan<char> relativePath)
        {
            const int maxPathBytes = 4096;
            using var pathBuffer = new RentedBuffer<byte>(maxPathBytes);

            int byteCount = Encoding.UTF8.GetBytes(relativePath, pathBuffer.Span);
            hasher.AppendData(pathBuffer.Span[..byteCount]);
        }

        public async ValueTask TryAppendFileContents(
            string absolutePath,
            CancellationToken cancellationToken)
        {
            const int bufferSize = 8192;
            using var readBuffer = new RentedBuffer<byte>(bufferSize);

            try
            {
                await using var fs = File.OpenRead(absolutePath);
                int read;
                while ((read = await fs.ReadAsync(readBuffer.Memory, cancellationToken)) > 0)
                {
                    hasher.AppendData(readBuffer.Span[..read]);
                }
            }
            catch (FileNotFoundException)
            {
            }
        }

        public void AppendMemoryStream(MemoryStream stream)
        {
            stream.TryGetBuffer(out var buffer);
            var span = buffer.AsSpan();
            hasher.AppendData(span);
        }
    }
}
