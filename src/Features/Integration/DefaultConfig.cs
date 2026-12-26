using System.Diagnostics;
using System.Drawing;
using Anton.Utilities.Layers;
using Anton.Utilities.Trees;
using OnlineRegistry.OnlineRegistry.Impl;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core.Topics;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Scraping.Common.Config;

namespace ScheduleLib.Application.Core;

public static class DefaultConfig
{
    public static void AddDefaultConfig(this TreeBuilder b)
    {
        Debug.Assert(b.BaseNode.ChildNodes.Count == 0, "Adding the default config twice is not supported.");
        b.BaseNode.GetOrAdd<ScheduleDerivationConfig>()
            .SetValue(new()
            {
                AutoMergeLabSubGroups = false,
            });
        b.Defaults.Configure(defaults =>
        {
            defaults.Registry()
                .Configure(x =>
                {
                    x.ExtraLessonAction(ExtraLessonInstanceAction.LeaveAlone);
                    x.CommandDerivation<AnyDayDerivation>();

                    var f = CommandProcessingConfig.Process
                        .WithLog(LessonEquationCommandTypes.All);
                    x.ProcessingFlags(f);
                    x.Credentials()
                        .FromConfig();
                    x.Value().GroupMatchRules
                        .Add(new()
                        {
                            Faculty = "DJ",
                            SubGroup = SpecialSubGroups.Eng.Value!,
                            Language = Language.En,
                            MatchByLanguage = true,
                            AllowParentGroup = true,
                        });
                });

            defaults.LessonTopics()
                .Manifest(topics =>
                {
                    _ = topics;
                });

            defaults.Moodle()
                .Credentials()
                .FromConfig();

            defaults.DeadlinesExcel()
                .ConfigureValue(x =>
                {
                    x.BadColor = Color.Red;
                    x.GoodColor = Color.LightGreen;
                    x.LessonDelayLimit = 3;
                    x.MaxTaskRows = 40;
                    x.ColumnWidth = 5;
                });

            var credentials = new GoogleCredentialsConfig
            {
                CredentialsPath = "google_token_store",
                SaveCredentials = true,
                ApiKeysSource = new GlobalConfigurationApiKeysSource("Google"),
            };

            defaults.GoogleDrive()
                .ConfigureValue(x =>
                {
                    x.Credentials = credentials;
                    x.DriveFolderName = "orar";
                });
            defaults.GoogleCalendar()
                .ConfigureValue(x =>
                {
                    x.Credentials = credentials;
                    x.CalendarName = "lessons";
                });

            defaults.Builder<RegistryLessonFilterConfig>()
                .ConfigureValue(x =>
                {
                });
        });

        b.Defaults.TeacherLayer(
            "Curmanschii Anton",
            t =>
            {
                t.LessonTopics()
                    .Configure(x =>
                    {
                        x.FallbackProvider(LessonType.Lab, new NoNameProvider());
                        x.FallbackProvider(LessonType.Curs, new NoNameProvider());
                        x.FallbackProvider(LessonType.Prelegere, new NoNameProvider());
                    });

                t.LabTasks()
                    .ConfigureValue(x =>
                    {
                        const string baseUrl =
                            "https://github.com/AntonC9018/uniCourse_dataStructuresAndAlgorithms/blob/master/ru/labs/";

                        x.Course("C++")
                            .Option(opt =>
                            {
                                opt.Language(Language.Ru);
                            })
                            .ManualSource(s =>
                            {
                                s.Add(new()
                                {
                                    Name = "Архитектура компьютера",
                                    Difficulty = 1,
                                    Url = $"{baseUrl}common/01_computer_architecture.md",
                                });
                                s.Add(new()
                                {
                                    Name = "lab 3",
                                });
                                s.Add(new()
                                {
                                    Name = "lab 2",
                                });
                            });
                    });
            });

        b.Defaults.TeacherLayer(
            "Iatasina Tamara",
            t =>
            {
                t.Moodle()
                    .Remove();
                t.LessonTopics()
                    .Configure(x =>
                    {
                        x.FallbackProvider(LessonType.Lab, new LabAutoNumberingNameProviderFactory());
                        x.FallbackProvider(LessonType.Prelegere, new NoNameProvider());
                        x.FallbackProvider(LessonType.Curs, new NoNameProvider());
                    });
                t.Builder<RegistryLessonFilterConfig>()
                    .ConfigureValue(x =>
                    {
                        x.SkipAttendance = AttendanceMode.FrecventaRedusa;
                    });
            });

        b.Defaults.TeacherLayer(
            "Nartea Nichita",
            t =>
            {
                t.Moodle()
                    .Remove();
                t.GoogleDrive()
                    .Remove();
                t.Registry()
                    .ExtraLessonAction(ExtraLessonInstanceAction.LeaveAlone);

                t.LessonTopics()
                    .Configure(x =>
                    {
                        x.FallbackProvider(LessonType.Curs, new NoNameProvider());
                        x.FallbackProvider(LessonType.Lab, new NoNameProvider());
                    });
            });

        foreach (var teacher in new[]
                 {
                     "Visnevschi Vlada",
                     "Pugaci Diana",
                     "Tretiacova Elizaveta",
                     "Plesca Natalia",
                 })
        {
            b.Defaults.TeacherLayer(
                teacher,
                t =>
                    t.Registry()
                        .ExtraLessonAction(ExtraLessonInstanceAction.LeaveAlone));
        }
    }
}
