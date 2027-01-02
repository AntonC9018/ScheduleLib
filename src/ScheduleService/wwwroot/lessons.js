import { createElement } from "./elements.js";
import { createIcon } from "./icons.js";

const timeZone = "Europe/Chisinau";

const dayNames = {
    monday: "Luni",
    tuesday: "Marți",
    wednesday: "Miercuri",
    thursday: "Joi",
    friday: "Vineri",
    saturday: "Sâmbătă",
    sunday: "Duminică",
};

const typeNames = {
    lab: "laborator",
    seminar: "seminar",
    curs: "curs",
    prelegere: "curs",
    exam: "examen",
    consultation: "consultație",
};

const shortParityNames = {
    oddWeek: "săpt. impară",
    evenWeek: "săpt. pară",
};

const parityNames = {
    oddWeek: "săptămâna impară",
    evenWeek: "săptămâna pară",
};

const emptyDays = {
    teaching: "Nu sunt lecții în această zi.",
    examSession: "Nu sunt examene în această zi.",
    holiday: "Zi liberă.",
    outsideSemester: "Ziua nu este în perioada de studii.",
};

/** All days with lessons, and today even without them, because the list opens there. */
export function renderDates(answer, state) {
    const withoutDates = describeGroupsWithoutDates(answer);
    if (answer.dates.length === 0) {
        return { message: joinKnown(["Nu sunt lecții.", withoutDates], " ") };
    }
    const lessons = new Map(answer.lessons.map(lesson => [lesson.id, lesson]));
    const days = answer.dates.map(day => ({
        ...day,
        lessons: day.lessonIds.map(id => lessons.get(id)),
    }));
    const today = currentMoment().date;
    if (!days.some(day => day.date === today)) {
        days.push({ date: today, weekParity: null, lessons: [] });
        days.sort((left, right) => left.date.localeCompare(right.date));
    }

    const isOver = days.at(-1).lessons.length === 0;
    const withoutLessons = isOver
        ? "Nu mai sunt lecții sau examene în acest semestru. Cele trecute sunt mai sus."
        : "Nu sunt lecții.";
    const sections = days.map(day => {
        const section = createDateSection(day, today, state);
        if (day.lessons.length === 0) {
            section.append(createElement("p", "details", withoutLessons));
        }
        return section;
    });
    return {
        message: withoutDates,
        sections,
        today: sections[days.findIndex(day => day.date === today)],
    };
}

function createDateSection(day, today, state) {
    const isToday = day.date === today;
    const title = capitalize(joinKnown([
        isToday ? "azi" : "",
        describeDate(day.date, { year: undefined }),
    ], ", "));
    const section = createDaySection({ ...day, title }, state);
    section.classList.toggle("past", day.date < today);
    return section;
}

function createDaySection(day, state) {
    const section = createSection(day.title, day.lessons, state, isNowOn(day.date));
    const parity = shortParityNames[day.weekParity];
    if (parity !== undefined) {
        section.querySelector("h2")
            .append(createElement("small", "", parity));
    }
    return section;
}

export function renderDay(answer, state) {
    const title = capitalize(describeDate(answer.date));
    const withoutDates = describeGroupsWithoutDates(answer);
    if (answer.lessons.length === 0) {
        return {
            message: joinKnown([`${title}.`, emptyDays[answer.status], withoutDates], " "),
            sections: [],
        };
    }
    return {
        message: withoutDates,
        sections: [createDaySection({ ...answer, title }, state)],
    };
}

/** Without the dates of the semester, weekly lessons are on no day. */
function describeGroupsWithoutDates({ groupsWithoutTeachingDates: groups }) {
    return groups.length === 0
        ? ""
        : `Nu se știe perioada de studii pentru ${groups.join(", ")}, `
            + "așa că lecțiile lor sunt doar în „Tot orarul”.";
}

/** Day groups have the same lessons each week, and part-time groups have a date for each one. */
export function renderTimetable(lessons, state) {
    const weekly = Object.keys(dayNames).map(day => ({
        title: dayNames[day],
        lessons: lessons.filter(lesson => lesson.date === null && lesson.day === day),
    }));
    const dated = groupByDate(lessons.filter(lesson => lesson.date !== null));
    return {
        message: lessons.length === 0 ? "Nu sunt lecții." : "",
        sections: createSections([...weekly, ...dated], state),
    };
}

export function renderExams(exams, state) {
    return {
        message: exams.length === 0 ? "Nu sunt examene publicate." : "",
        sections: createSections(groupByDate(exams), state),
    };
}

export function nameOption(option) {
    return option === "nuîncepători" ? "neîncepători" : option;
}

function describeDate(date, format = {}) {
    return new Date(`${date}T00:00:00Z`).toLocaleDateString("ro", {
        timeZone: "UTC",
        weekday: "long",
        day: "numeric",
        month: "long",
        year: "numeric",
        ...format,
    });
}

function capitalize(text) {
    return text[0].toUpperCase() + text.slice(1);
}

export function describeStatus(status) {
    const changed = new Date(status.changedAt).toLocaleString("ro", {
        timeZone,
        dateStyle: "long",
        timeStyle: "short",
    });
    const problems = status.problems.length === 0
        ? ""
        : " O parte din orarul oficial nu a putut fi citită, așa că verifică și acolo.";
    return `Ultima modificare a orarului: ${changed}.${problems}`;
}

function groupByDate(lessons) {
    const dates = Map.groupBy(lessons, lesson => lesson.date);
    return [...dates].map(([date, lessonsOfDate]) => ({
        title: capitalize(describeDate(date)),
        lessons: lessonsOfDate,
    }));
}

function createSections(groups, state) {
    return groups.filter(group => group.lessons.length > 0)
        .map(group => createSection(group.title, group.lessons, state));
}

function createSection(title, lessons, state, isHighlighted = () => false) {
    const list = createElement("ul", "lessons");
    list.append(...lessons.map(lesson => createLesson(lesson, state, isHighlighted(lesson))));
    const section = createElement("section");
    section.append(createElement("h2", "", title), list);
    return section;
}

function createLesson(lesson, state, isHighlighted) {
    const time = createElement("div", "time", shortTime(lesson.start));
    if (lesson.end !== null) {
        time.append(createElement("small", "", shortTime(lesson.end)));
    }

    // The other views have the date, and with it the week.
    const parity = state.view === "all" ? parityNames[lesson.parity] : "";
    const otherTeachers = lesson.teachers.filter(teacher => teacher !== state.teacher);
    const isForTeacher = state.group === "";
    const details = createElement("div", "details");
    addDetail(details, lesson.room, "place");
    addDetail(details, typeNames[lesson.type]);
    addDetail(details, parity);
    addDetail(details, describeAttendance(lesson, state), isForTeacher ? "people" : null);
    addDetail(details, otherTeachers.join(", "), "person");
    const text = createElement("div");
    text.append(createElement("div", "course", lesson.course), details);

    const item = createElement("li", isHighlighted ? "lesson now" : "lesson");
    item.append(time, text);
    return item;
}

function addDetail(details, text, iconName = null) {
    if (!text) {
        return;
    }
    if (details.hasChildNodes()) {
        details.append(" · ");
    }
    if (iconName !== null) {
        details.append(createIcon(iconName));
    }
    details.append(text);
}

/** A group wants to know which part of it attends, and a teacher which groups do. */
function describeAttendance(lesson, state) {
    const parts = state.group === ""
        ? lesson.attendance.map(part => joinKnown([part.group, describeOptions(part, lesson)], " "))
        : lesson.attendance.filter(part => part.group === state.group)
            .map(part => describeOptions(part, lesson));
    return [...new Set(parts)].filter(Boolean)
        .join(", ");
}

function describeOptions(part, lesson) {
    return part.options.map(({ choice, option }) => {
        // An optional subject is already the name of the lesson.
        return option === lesson.course
            ? choice
            : `${choice}: ${nameOption(option)}`;
    })
        .join(", ");
}

function joinKnown(parts, separator = " · ") {
    return parts.filter(Boolean)
        .join(separator);
}

function shortTime(time) {
    return time.slice(0, 5);
}

function currentMoment() {
    // Sweden writes dates the way the API does.
    const [date, time] = new Date().toLocaleString("sv", { timeZone })
        .split(" ");
    return { date, time };
}

function isNowOn(date) {
    const now = currentMoment();
    return lesson => date === now.date && isDuring(lesson, now.time);
}

function isDuring(lesson, time) {
    return lesson.start <= time && time < (lesson.end ?? likelyEndOf(lesson.start));
}

/** Only the start of an exam is published. It lasts as long here as in the calendars. */
function likelyEndOf(start) {
    const hour = Number(start.slice(0, 2)) + 3;
    return hour < 24
        ? `${hour}`.padStart(2, "0") + start.slice(2)
        : "23:59:00";
}
