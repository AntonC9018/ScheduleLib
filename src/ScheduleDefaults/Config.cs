using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using Anton.Utilities;
using Anton.Utilities.Parsing;
using ScheduleLib.Import.Pdf;
using ScheduleLib.Parsing.CourseName;
using ScheduleLib.Parsing.Lesson;
using ScheduleLib.Parsing.Lesson.Internal;

namespace ScheduleLib.ScheduleDefaults;

public static class Config
{
    public const string RegistryCredentialsConfigKey = "Curmanschii Anton:Registry";

    /// <summary>Restores parity markers missing from the 2026 first-semester source PDFs.</summary>
    private static readonly PdfParityRepairs Sem1Of2026ParityRepairs = new(
        Reference:
        "https://github.com/AntonC9018/ScheduleLib/blob/7e46e5bcfeaec550775243e610b34812475c4dcf/docs/wayfinder/2026-sem1-clash-fixes.md",
        Rules:
        [
            new(
                Group: "IA2603(ru)",
                Day: "Joi",
                Start: "13:15",
                Course: "Limba straina",
                Teacher: "G.Ciudin",
                Parity: "par"),
            new(
                Group: "IA2604(ru)",
                Day: "Joi",
                Start: "13:15",
                Course: "Limba straina",
                Teacher: "O.Basirov",
                Parity: "imp"),
            new(
                Group: "I2502(ru)",
                Day: "Vineri",
                Start: "11:30",
                Course: "Baze de date",
                Teacher: "Cr.Ulmanu",
                Parity: "imp"),
        ]);

    /// <summary>Only periods whose source PDFs were verified get repairs; others are imported unchanged.</summary>
    public static PdfParityRepairs PdfParityRepairsForPeriod(DateOnly? periodStart)
    {
        if (periodStart
            >= new DateOnly(
                year: 2026,
                month: 8,
                day: 1)
            && periodStart
            < new DateOnly(
                year: 2027,
                month: 2,
                day: 1))
        {
            return Sem1Of2026ParityRepairs;
        }
        return PdfParityRepairs.None;
    }

    public static CourseNameParserConfig CourseNameParser
    {
        get
        {
            return new(new()
            {
                ProgrammingLanguages = ["Java", "C++", "C#", "Python", "Node.js", "PHP"],
                IgnoredFullWords = ["p/u", "pentru", "Modele", "jocuri"],
                IgnoredShortenedWords = ["Opț"],
                IgnoredProgrammingRelatedWords = ["Programare", "limbaj"],
                MinUsefulWordLength = 3,
            });
        }
    }

    public static ReadOnlySpan<CourseNameMapping> CourseNameUnificationConfig
    {
        get
        {
            return new CourseNameMapping[]
            {
                new(From: "Dezv. apl. server-side cu Node.js", To: "Node.js"),
                new(From: "HTML", To: "HTML și CSS"),
                new(From: "Modele design soft", To: "Design Soft"),
                new(From: "Python pentru aplicații", To: "Python"),
                new(From: "Dezvoltare WEB avansată cu PHP", To: "PHP"),
                new(From: "Dezvoltare WEB avansată", To: "PHP"),
                new(From: "Dezvoltare WEB PHP", To: "PHP"),
                new(From: "DA S-S", To: "Server-side"),
                new(From: "Dezvoltarea de aplicații server-side", To: "Server-side"),
                new(From: "Cloud", To: "Cloud Computing"),
                new(From: "RA U&Vuforia", To: "U&Vuforia"),
                // "UI/UX" is mis-tokenized into "U X" by one of the docs.
                new(From: "Designul UI/U X", To: "Designul UI/UX"),
                // The exam timetable spells these courses differently than the weekly ones.
                new(From: "Designul UI / UX", To: "Designul UI/UX"),
                new(From: "L.str.", To: "Limba straina"),
                new(From: "Calcul Dif.și Int.", To: "Calcul difer. și integral"),
                new(From: "Visual scripting p/u dezvoltarea jocurilor", To: "VSDG"),
                new(From: "Grafică și anim.2D", To: "Grafică și animație 2D"),
                new(From: "Antrepren.", To: "Antreprenoriat inovativ"),
                new(From: "Dezvoltarea jocurilor 3D pe platforma Unity", To: "DJ 3DU"),
                new(From: "Pachet opțional (modul)", To: "Pachet opțional"),
                new(From: "Sisteme de Monitorizare & Analiză a infrastructurii IT", To: "SMAI"),
                new(From: "Fotogrametria și scanarea 3D", To: "Fotogrametrie și scanare 3D"),
                new(From: "Dezv. aplicațiilor RA cu Unity și Vuforia", To: "U&Vuforia"),
            };
        }
    }

    public static CourseNameUnifierConfig CourseNameUnifier =>
        CourseNameUnifierConfig.Create(CourseNameParser, CourseNameUnificationConfig);

    /// <summary>
    /// The choice blocs of each study plan, and the courses whose lessons belong to a
    /// specialization even though the imported docs stopped carrying the labels. The blocs say
    /// what students choose; the specializations are the labels of the online registry's groups.
    /// Option courses are the names that the schedule uses, which abbreviate the plan's. Scopes carry the study year, so rebuilding an older
    /// semester applies only that year's entries.
    /// </summary>
    public static ImplicitSplitConfig ImplicitSplitConfig { get; } = CreateImplicitSplitConfig();

    private static ImplicitSplitConfig CreateImplicitSplitConfig()
    {
        var builder = new ImplicitSplitConfigBuilder();
        builder.Scope(x =>
        {
            x.StudyYear = new(2026);
            x.Grade = new(3);
            x.Faculty = new("IA");
            x.AttendanceMode = AttendanceMode.Zi;
            x.Qualification = QualificationType.Licenta;
            x.Specialization("Realitate virtuală și augmentată", Specialization.DJ);
            x.Specialization("Design audio și efecte vizuale", Specialization.DJ);
            x.Specialization("Fotogrametrie și scanare 3D", Specialization.DJ);
            x.Specialization("Server-side", Specialization.DezvoltareaAplicatiilor);
            x.Specialization("Dezvoltarea aplicațiilor mobile", Specialization.DezvoltareaAplicatiilor);
            x.Specialization("Securitatea aplicațiilor enterprise", Specialization.DezvoltareaAplicatiilor);
            x.Specialization("Securitatea aplicațiilor web și mobile", Specialization.DezvoltareaAplicatiilor);
            x.ChoiceBloc("Sem. V, bloc 1", b =>
            {
                b.Option("Securitatea aplicațiilor enterprise", "Securitatea aplicațiilor enterprise");
                b.Option("Dezvoltarea aplicațiilor mobile", "Dezvoltarea aplicațiilor mobile");
                b.Option("Design audio și efecte vizuale", "Design audio și efecte vizuale");
            });
            x.ChoiceBloc("Sem. V, bloc 2", b =>
            {
                b.Option("Securitatea aplicațiilor web și mobile", "Securitatea aplicațiilor web și mobile");
                b.Option("Securitatea rețelelor", "Securitatea rețelelor");
                b.Option("Realitate virtuală și augmentată", "Realitate virtuală și augmentată");
            });
            x.ChoiceBloc("Sem. V, bloc 3", b =>
            {
                b.Option("Dezvoltarea de aplicații server-side", "Server-side");
                b.Option("Dezvoltarea de aplicații client-side", "Dezvoltarea de aplicații client-side");
                b.Option("Fotogrametrie și scanare 3D", "Fotogrametrie și scanare 3D");
            });
        });
        builder.Scope(x =>
        {
            x.StudyYear = new(2026);
            x.Grade = new(3);
            x.Faculty = new("I");
            x.AttendanceMode = AttendanceMode.Zi;
            x.Qualification = QualificationType.Licenta;
            // The plan has more options. They are added once the schedule shows how it names them.
            x.ChoiceBloc("Sem. V, bloc 1", b =>
            {
                b.Option("Securitatea aplicațiilor web și mobile", "Securitatea aplicațiilor web și mobile");
            });
            x.ChoiceBloc("Sem. V, bloc 2", b =>
            {
                b.Option("Securitatea rețelelor", "Securitatea rețelelor");
                b.Option("SMAI", "SMAI");
            });
            x.ChoiceBloc("Sem. V, bloc 3", b =>
            {
                b.Option("Automatizare și scripting", "Autom. și script");
            });
        });
        builder.Scope(x =>
        {
            x.StudyYear = new(2026);
            x.Grade = new(2);
            x.Faculty = new("IA");
            x.AttendanceMode = AttendanceMode.Zi;
            x.Qualification = QualificationType.Licenta;
            x.Specialization("Grafică și animație 2D", Specialization.GA2D);
            x.Specialization("Designul UI/UX", Specialization.UI);
            x.ChoiceBloc("Sem. III, bloc 1", b =>
            {
                b.Option("Grafică și animație 2D", "Grafică și animație 2D");
                b.Option("Designul UI/UX", "Designul UI/UX");
            });
        });
        // Elective stacks students choose between. One scope covers every
        // faculty and attendance mode of the year because the joint elective
        // lessons span I, M, IA and DJ groups, including Dual ones. Both
        // cache variants of the same human course (the long "Disciplină
        // umanistică opțională: ..." form and the short form) point at the
        // same alternative.
        builder.Scope(x =>
        {
            x.StudyYear = new(2026);
            x.Grade = new(2);
            x.Qualification = QualificationType.Licenta;
            x.Alternative(
                "Disciplină umanistică opțională: Antreprenoriat inovativ",
                new("Antreprenoriat inovativ"));
            x.Alternative(
                "Antreprenoriat inovativ",
                new("Antreprenoriat inovativ"));
            x.Alternative(
                "Disciplină umanistică opțională: Psihologie",
                new("Psihologie"));
            x.Alternative(
                "Psihologie",
                new("Psihologie"));
            x.Alternative(
                "Opț. ped.",
                new("Opț. ped."));
            x.Alternative(
                "Cult. comun.",
                new("Cult. comun."));
            x.ChoiceBloc("Disciplină umanistică", b =>
            {
                b.Option("Antreprenoriat inovativ", "Antrepren.");
                b.Option("Psihologie");
                b.Option("Cult. comun.");
                b.Option("Integrare Europeană", "Integrare Europeană");
            });
            // Open to every student next to the humanistic discipline, which they still take.
            x.ChoiceBloc("Modulul psihopedagogic", b =>
            {
                b.Option("Opț. ped.");
                b.CanDecline("Fără modul psihopedagogic");
            });
        });
        return builder.Build();
    }

    /// <summary>
    /// Tolerated lesson overlaps. The elective entries are a permanent safety net
    /// for alternative lessons whose groups fall outside every implicit-split
    /// scope; the data-bug and language-block entries are temporary and are
    /// removed as the source docs get fixed.
    /// </summary>
    public static LessonOverlapValidationConfig OverlapValidationConfig { get; } = new()
    {
        StudyYear = new(2026),
        Allowlist =
        [
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Opț. ped.",
                CourseB = "Dezv. WEB.",
                GroupName = "I2501",
                Day = DayOfWeek.Tuesday,
                TimeSlot = new(4),
                Reason =
                    "Known website PDF source conflict at 15:00; retained without changing either lesson. See the 2026-10-11 capture.",
            },
            // Options of the humanistic choice bloc, which separates them. The entries stay as
            // a safety net for lessons whose groups fall outside every scope.
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Disciplină umanistică opțională: Antreprenoriat inovativ",
                CourseB = "Disciplină umanistică opțională: Psihologie",
                Reason = "Elective alternatives (Antreprenoriat vs Psihologie), separated by their choice bloc.",
            },
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Cult. comun.",
                CourseB = "Psihologie",
                Reason = "DJ-group elective alternatives, separated by their choice bloc.",
            },
            // The psycho-pedagogic module is chosen independently of the humanistic discipline,
            // so these overlaps are real for the students who take both.
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Opț. ped.",
                CourseB = "Disciplină umanistică opțională: Antreprenoriat inovativ",
                Reason = "Few students take both, and the source places them in parallel.",
            },
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Opț. ped.",
                CourseB = "Disciplină umanistică opțională: Psihologie",
                Reason = "Few students take both, and the source places them in parallel.",
            },
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Opț. ped.",
                CourseB = "Antreprenoriat inovativ",
                Reason = "Few students take both, and the source places them in parallel.",
            },
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Opț. ped.",
                CourseB = "Psihologie",
                Reason = "Few students take both, and the source places them in parallel.",
            },
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Baze de date",
                CourseB = "Tehnologii de programare",
                GroupName = "I2502",
                Day = DayOfWeek.Friday,
                Reason = "Data bug: two regular I2502 courses share the Friday slot in the An-II doc.",
            },
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Limba rom.",
                CourseB = "Limba straina",
                Reason = "An-I doc language block: the odd-week Limba rom. lesson meets the every-week straina lesson.",
            },
            new LessonOverlapAllowlistEntry
            {
                CourseA = "Limba straina",
                CourseB = "Educația fizică",
                Reason =
                    "An-I doc language block: the every-week straina lesson meets the even-week Educatia fizica lesson.",
            },
        ],
    };

    public static ReadOnlySet<string> GroupLabelsThatAreMaster => ["IASD", "MIA"];

    /// <summary>Uses the canonical extension accessors on Specialization (only visible in this config layer).</summary>
    public static SpecializationRegistry SpecializationRegistry { get; } = CreateSpecializationRegistry();

    private static SpecializationRegistry CreateSpecializationRegistry()
    {
        var b = new SpecializationRegistryBuilder();
        b.Set([Specialization.AlgoritmicaGrafurilor, Specialization.Logica])
            .ApplyTo(x =>
            {
                x.Grade = new(1);
                x.Faculty = new("I");
                x.AttendanceMode = AttendanceMode.Zi;
                x.Qualification = QualificationType.Licenta;
            });
        b.Set([Specialization.AlgoritmicaGrafurilor, Specialization.Logica])
            .ApplyTo(x =>
            {
                x.Grade = new(1);
                x.Faculty = new("IA");
                x.AttendanceMode = AttendanceMode.Zi;
                x.Qualification = QualificationType.Licenta;
            });
        b.Set([Specialization.AlgoritmicaGrafurilor, Specialization.Logica])
            .ApplyTo(x =>
            {
                x.Grade = new(1);
                x.Faculty = new("IA");
                x.AttendanceMode = AttendanceMode.DualZi;
                x.Qualification = QualificationType.Licenta;
            });
        b.Set([Specialization.Spring])
            .ApplyTo(x =>
            {
                x.Grade = new(2);
                x.Faculty = new("I");
                x.AttendanceMode = AttendanceMode.Zi;
                x.Qualification = QualificationType.Licenta;
            });
        b.Set([
                Specialization.CV,
                Specialization.DJ,
                Specialization.GA2D,
                Specialization.GA3D,
                Specialization.React,
                Specialization.Spring,
                Specialization.SSI,
                Specialization.UI,
            ])
            .ApplyTo(x =>
            {
                x.Grade = new(2);
                x.Faculty = new("IA");
                x.AttendanceMode = AttendanceMode.Zi;
                x.Qualification = QualificationType.Licenta;
            });
        b.Set([Specialization.DJ, Specialization.DezvoltareaAplicatiilor])
            .ApplyTo(x =>
            {
                x.Grade = new(3);
                x.Faculty = new("IA");
                x.AttendanceMode = AttendanceMode.Zi;
                x.Qualification = QualificationType.Licenta;
            });
        return b.Build();
    }

    public static WhiteSpaceResult WhiteSpaceActionCourseName(WhiteSpaceContext c)
    {
        Debug.Assert(!c.Lexer.IsEmpty);
        {
            var t = c.Lexer.Current;
            if (!t.IsAnyWord())
            {
                return c.DefaultAll();
            }

            var span = t.Value.Span;
            if (!span.StartsWith("Node"))
            {
                return c.DefaultAll();
            }
            c.Lexer.Move();
            if (c.Lexer.IsEmpty)
            {
                return c.DefaultAll();
            }
        }

        c.Lexer.TryConsume(TokenType.Whitespace);
        if (c.Lexer.IsEmpty)
        {
            return c.DefaultAll();
        }

        {
            var t = c.Lexer.Current;
            if (t.Type == LessonTokenType.Word
                && t.Value.Span.Equals("JS", StringComparison.OrdinalIgnoreCase))
            {
                return c.DontInsertAll(inclusive: false);
            }
        }

        return c.DefaultAll();
    }

    public static void ConfigureRemappings(Remappings remap)
    {
        // The 2025 first-semester source calls this group DU2501; its later
        // schedules identify it as DU-IA2501. DU alone does not identify a program.
        remap.GroupNameRemappings.Add(key: "DU2501", value: "DU-IA2501");
        var teach = remap.TeacherLastNameRemappings;
        teach.Add(a: "Curmanschi", b: "Curmanschii");
        teach.Add(a: "Curmanscii", b: "Curmanschii");
        teach.Add(a: "Curmansci", b: "Curmanschii");
        teach.Add(a: "Vișnevschi", b: "Vișnevschii");
        teach.Add(a: "Băț", b: "Beț");
        teach.Add(a: "Spincean", b: "Sprîncean");
        teach.Add(a: "Anghelov", b: "Anghelova");
        teach.Add(a: "Iațîșina", b: "Iațâșina");
        teach.Add(a: "Jelihovskii", b: "Jelihovschii");
        teach.Add(a: "Jelihovschi", b: "Jelihovschii");
        teach.Add(a: "Vișnevshi", b: "Vișnevschii");

        remap.TeacherFullNameRemappings.Add((ref x) =>
        {
            bool EqualFirstPart(
                ref TeacherBuilderModel.NameModel x,
                string first,
                string last)
            {
                if (!(x.FirstName.Longer()[0] is { } l))
                {
                    return false;
                }

                if (!new Word(l).Span.IsEitherShortForOther(new Word(first).Span.Shortened))
                {
                    return false;
                }

                if (IgnoreDiacriticsAndCaseComparer.Instance.Equals(x: x.LastName[0], y: last))
                {
                    return true;
                }

                return false;
            }

            if (EqualFirstPart(
                    ref x,
                    first: "Maria",
                    last: "Cristei"))
            {
                x = default;
                x.FirstName[0].Full = "Maria";
                x.FirstName[0].Short = "M";
                x.LastName[0] = "Marin";
                return true;
            }
            if (EqualFirstPart(
                    ref x,
                    first: "Gabriel",
                    last: "Stănescu"))
            {
                x = default;
                x.FirstName[0].Full = "Gabriel";
                x.FirstName[0].Short = "G";
                x.FirstName[1].Full = "Cătălin";
                x.FirstName[1].Short = "C";
                x.LastName[0] = "Stănescu";
                return true;
            }
            if (EqualFirstPart(
                    ref x,
                    first: "Eva",
                    last: "Arseni")
                || EqualFirstPart(
                    ref x,
                    first: "Mădălina",
                    last: "Arseni"))
            {
                x = default;
                x.FirstName[0].Full = "Eva";
                x.FirstName[0].Short = "E";
                x.FirstName[1].Full = "Mădălina";
                x.FirstName[1].Short = "M";
                x.LastName[0] = "Arseni";
                return true;
            }
            if (EqualFirstPart(
                    ref x,
                    first: "Anatol",
                    last: "Gladei"))
            {
                x = default;
                x.FirstName[0].Full = "Anatolie";
                x.FirstName[0].Short = "A";
                x.LastName[0] = "Gladei";
                return true;
            }
            return false;
        });

        var subgroup = remap.SubGroupNameRemappings;
        subgroup.ForAlias("AG")
            .To(Specialization.AlgoritmicaGrafurilor);
        subgroup.ForAlias("GR")
            .To(Specialization.GA2D);
        subgroup.ForAlias("SAWM")
            .To(Specialization.DezvoltareaAplicatiilor);
        subgroup.ForAlias("DAS-S")
            .To(Specialization.DezvoltareaAplicatiilor);
        subgroup.ForAlias("UI/UX")
            .To(Specialization.UI);
        subgroup.ForAlias("RVA")
            .To(Specialization.DJ);
        // "Node" is a grade-2 subgroup label aliasing the UI specialization
        // (see docs/domain-model.md).
        // It is unrelated to the grade-3 "Node.js" course ("Dezv. apl.
        // server-side cu Node.js"), whose server-side track maps to
        // Specialization.DezvoltareaAplicatiilor via the ImplicitSplitConfig
        // "Server-side" entry above.
        subgroup.ForAlias("Node")
            .To(Specialization.UI);

        for (int i = 1; i <= 10; i++)
        {
            int aliasIndex = i - 1;
            int letterCode = 'a' + aliasIndex;
            var from = $"{(char) letterCode}";
            var to = NumberHelper.ToRoman(i);
            subgroup.Add(key: from, value: to);
        }
    }

    // Source: https://usm.md/?page_id=731
    public static CurrentYearSemesterIntervalProvider SemesterIntervalProvider()
    {
        // No FMI document gives the exact DU dates. The maintainer confirmed on 2026-10-12
        // that dual groups use the frecvență zi calendar. DualFr remains unconfigured.
        var s = new CurrentYearSemesterIntervalBuilder();
        foreach (var mode in new[]
                 {
                     AttendanceMode.Zi,
                     AttendanceMode.DualZi,
                 })
        {
            s.Scope(x =>
            {
                x.AttendanceMode(mode);
                x.QualificationType(QualificationType.Licenta);

                {
                    x.Year(2026);
                    x.Semester(Semester.Sem1);
                    x.LessonsStart(month: 9, day: 1);
                    x.LessonsEndInclusive(month: 12, day: 13);
                    for (int i = 1; i <= 3; i++)
                    {
                        var r = x.Range();
                        Grade grade = new(i);
                        r.Grade(grade);
                    }
                }
                {
                    x.Year(2027);
                    x.Semester(Semester.Sem2);

                    x.LessonsStart(month: 2, day: 1);
                    x.Range(r =>
                    {
                        r.LessonsEndInclusive(month: 5, day: 1);
                        Grade grade = new(2);
                        r.Grade(grade);
                    });
                    x.Range(r =>
                    {
                        r.LessonsEndInclusive(month: 5, day: 1);
                        Grade grade = new(1);
                        r.Grade(grade);
                    });

                    x.Range(r =>
                    {
                        Grade grade = new(3);
                        r.Grade(grade);
                        r.LessonsStart(month: 2, day: 22);
                        r.LessonsEndInclusive(month: 4, day: 11);
                    });
                }
            });
        }

        s.Scope(x =>
        {
            x.AttendanceMode(AttendanceMode.FrecventaRedusa);
            x.QualificationType(QualificationType.Licenta);

            // Reduced-attendance calendars have several short teaching blocks and do not fit
            // this single-range model. Keep the academic-year envelope until the model supports them.
            x.LessonsStart(new DateOnly(
                year: 2026,
                month: 9,
                day: 1));
            var end = new DateOnly(
                year: 2027,
                month: 8,
                day: 31);
            x.LessonsEndInclusive(end);

            foreach (var sem in new EnumMembers<Semester>())
            {
                x.Semester(sem);
                for (int i = 1; i <= 3; i++)
                {
                    var r = x.Range();
                    Grade grade = new(i);
                    r.Grade(grade);
                }
            }
        });
        return s.Build();
    }

    /// <summary>
    /// Teaching weeks of the 2026-2027 academic year, verified against the official USM
    /// "Calendar academic Licenta 2026-2027" PDF (Licenta zi): semestrul I 01.09.2026-13.12.2026
    /// (15 saptamani), semestrul II 01.02.2027-01.05.2027 (13 saptamani). Each entry names its
    /// Monday explicitly instead of generating dates in a loop. Parity follows the continuous
    /// academic-year numbering (fall week 1 is even, so spring week 1 after the 15-week fall
    /// term is odd); the PDF fixes only the week counts and dates, not the parity.
    /// </summary>
    public static readonly ImmutableArray<StudyWeek> StudyWeeks =
    [
        // Semestrul I: 15 weeks starting with the Monday containing the first teaching day.
        new(
            new DateOnly(
                year: 2026,
                month: 8,
                day: 31),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2026,
                month: 9,
                day: 7),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2026,
                month: 9,
                day: 14),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2026,
                month: 9,
                day: 21),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2026,
                month: 9,
                day: 28),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2026,
                month: 10,
                day: 5),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2026,
                month: 10,
                day: 12),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2026,
                month: 10,
                day: 19),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2026,
                month: 10,
                day: 26),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2026,
                month: 11,
                day: 2),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2026,
                month: 11,
                day: 9),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2026,
                month: 11,
                day: 16),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2026,
                month: 11,
                day: 23),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2026,
                month: 11,
                day: 30),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2026,
                month: 12,
                day: 7),
            isOddWeek: false),
        // Semestrul II: 13 weeks, numbering continues from the fall term.
        new(
            new DateOnly(
                year: 2027,
                month: 2,
                day: 1),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2027,
                month: 2,
                day: 8),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2027,
                month: 2,
                day: 15),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2027,
                month: 2,
                day: 22),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2027,
                month: 3,
                day: 1),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2027,
                month: 3,
                day: 8),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2027,
                month: 3,
                day: 15),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2027,
                month: 3,
                day: 22),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2027,
                month: 3,
                day: 29),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2027,
                month: 4,
                day: 5),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2027,
                month: 4,
                day: 12),
            isOddWeek: true),
        new(
            new DateOnly(
                year: 2027,
                month: 4,
                day: 19),
            isOddWeek: false),
        new(
            new DateOnly(
                year: 2027,
                month: 4,
                day: 26),
            isOddWeek: true),
    ];

    public static HolidayPeriod[] HolidayPeriods
    {
        get
        {
            var octoberHoliday = new HolidayPeriod(new DateOnly(
                year: 2026,
                month: 10,
                day: 14));
            var januaryStart = new DateOnly(
                year: 2027,
                month: 1,
                day: 1);
            var januaryEnd = new DateOnly(
                year: 2027,
                month: 1,
                day: 25);
            var januaryHoliday = new HolidayPeriod(start: januaryStart, endExclusive: januaryEnd);
            var mayHoliday = new HolidayPeriod(new DateOnly(
                year: 2027,
                month: 5,
                day: 1));
            var earlyMayStart = new DateOnly(
                year: 2027,
                month: 5,
                day: 2);
            var earlyMayEnd = new DateOnly(
                year: 2027,
                month: 5,
                day: 11);
            var earlyMayHoliday = new HolidayPeriod(start: earlyMayStart, endExclusive: earlyMayEnd);
            return [octoberHoliday, januaryHoliday, mayHoliday, earlyMayHoliday];
        }
    }
}
