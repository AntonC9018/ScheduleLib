using ScheduleLib.Parsing.CourseName;
using ScheduleLib.ScheduleDefaults;

namespace FmiScheduleUpdates;

/// <summary>
/// The names of courses when the exams are read too, which their timetable spells differently than the
/// weekly ones.
/// </summary>
internal static class ExamCourseNames
{
    private static readonly CourseNameMapping[] Spellings =
    [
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
    ];

    public static readonly CourseNameUnifierConfig Unifier = CourseNameUnifierConfig.Create(
        Config.CourseNameParser,
        [.. Config.CourseNameUnificationConfig, .. Spellings]);
}
