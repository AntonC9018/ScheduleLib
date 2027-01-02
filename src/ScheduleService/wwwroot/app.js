import { createUrl, loadState, saveState } from "./state.js";
import { describeStatus, nameOption, renderDay, renderExams, renderTimetable } from "./lessons.js";

const byId = id => document.getElementById(id);
const views = [...document.querySelectorAll("nav button")];

const state = loadState();
const refreshInterval = 60_000;
let groups = [];
let lastRequest = 0;

async function ask(path) {
    const response = await fetch(path);
    if (response.ok) {
        return await response.json();
    }
    if (response.status === 429) {
        throw new Error("Prea multe cereri. Încearcă din nou peste un minut.");
    }
    if (response.status === 503) {
        throw new Error("Orarul încă nu este încărcat. Încearcă din nou peste un minut.");
    }
    throw new Error("Orarul nu poate fi citit acum.");
}

function fill(select, names) {
    select.append(...names.map(name => new Option(name, name)));
}

function selectedGroup() {
    return groups.find(group => group.name === state.group);
}

function renderChoices() {
    const choices = selectedGroup()?.choices ?? [];
    byId("choices").replaceChildren(...choices.map(createChoice));
}

function createChoice(choice) {
    const select = document.createElement("select");
    select.append(new Option("toate", ""));
    select.append(...choice.options.map(option => new Option(nameOption(option), option)));
    select.value = state.options.find(option => choice.options.includes(option)) ?? "";
    select.addEventListener("change", () => {
        const others = state.options.filter(option => !choice.options.includes(option));
        state.options = select.value === ""
            ? others
            : [...others, select.value];
        update();
    });

    const label = document.createElement("label");
    label.append(choice.name, select);
    return label;
}

async function readView() {
    switch (state.view) {
        case "exams": {
            const answer = await ask(createUrl("api/v1/exams", state));
            return renderExams(answer.lessons, state);
        }
        case "all": {
            const answer = await ask(createUrl("api/v1/lessons", state));
            return renderTimetable(answer.lessons, state);
        }
        case "day": {
            const day = state.date === null
                ? "today"
                : `on/${state.date}`;
            const answer = await ask(createUrl(`api/v1/lessons/${day}`, state));
            return {
                ...renderDay(answer, state),
                date: answer.date,
            };
        }
        default:
            throw new RangeError(`There is no view '${state.view}'.`);
    }
}

async function update() {
    // An earlier answer can arrive after a later one.
    lastRequest += 1;
    const request = lastRequest;
    saveState(state);
    for (const button of views) {
        button.setAttribute("aria-pressed", String(button.dataset.view === state.view));
    }
    const isChosen = state.group !== "" || state.teacher !== "";
    byId("days").hidden = !isChosen || state.view !== "day";
    byId("calendar").hidden = !isChosen;
    if (!isChosen) {
        show({ message: "Alege grupa sau profesorul." });
        return;
    }

    const calendar = new URL(createUrl("api/v1/calendar.ics", state), document.baseURI).href;
    byId("copy").dataset.url = calendar;
    byId("subscribe").href = calendar.replace(/^https?:/, "webcal:");

    try {
        const view = await readView();
        if (request === lastRequest) {
            show(view);
        }
    } catch (error) {
        if (request === lastRequest) {
            show({ message: error.message });
        }
    }
}

/** What is going on now, and which day is today, change while the page is open. */
async function followTime() {
    if (document.hidden || byId("days").hidden) {
        return;
    }
    const request = lastRequest;
    try {
        const view = await readView();
        if (request === lastRequest) {
            show(view);
        }
    } catch {
        // The lessons on the page are still right, so they stay until the next try.
    }
}

function show({ message, sections = [], date = null }) {
    byId("message").textContent = message;
    byId("lessons").replaceChildren(...sections);
    if (date !== null) {
        byId("date").value = date;
    }
}

function moveDate(days) {
    const shown = state.date ?? byId("date").value;
    if (shown === "") {
        return;
    }
    const date = new Date(`${shown}T00:00:00Z`);
    date.setUTCDate(date.getUTCDate() + days);
    state.date = date.toISOString().slice(0, 10);
    update();
}

function listen() {
    byId("group").addEventListener("change", event => {
        state.group = event.target.value;
        state.options = [];
        state.teacher = "";
        byId("teacher").value = "";
        renderChoices();
        update();
    });
    byId("teacher").addEventListener("change", event => {
        state.teacher = event.target.value;
        state.group = "";
        state.options = [];
        byId("group").value = "";
        renderChoices();
        update();
    });
    for (const button of views) {
        button.addEventListener("click", () => {
            state.view = button.dataset.view;
            update();
        });
    }
    byId("previous").addEventListener("click", () => moveDate(-1));
    byId("next").addEventListener("click", () => moveDate(1));
    byId("today").addEventListener("click", () => {
        state.date = null;
        update();
    });
    byId("date").addEventListener("change", event => {
        state.date = event.target.value || null;
        update();
    });
    byId("copy").addEventListener("click", copyCalendarLink);
    document.addEventListener("visibilitychange", followTime);
    setInterval(followTime, refreshInterval);
}

async function copyCalendarLink() {
    const { url } = byId("copy").dataset;
    try {
        await navigator.clipboard.writeText(url);
        byId("copy").textContent = "Copiat";
    } catch {
        // Browsers let only pages with HTTPS copy.
        window.prompt("Linkul calendarului:", url);
    }
}

async function start() {
    listen();
    try {
        const [allGroups, teachers, status] = await Promise.all([
            ask("api/v1/groups"),
            ask("api/v1/teachers"),
            ask("api/v1/status"),
        ]);
        groups = allGroups;
        fill(byId("group"), groups.map(group => group.name));
        fill(byId("teacher"), teachers);
        byId("status").textContent = describeStatus(status);
        keepKnown(teachers);
    } catch (error) {
        show({ message: error.message });
        return;
    }
    byId("group").value = state.group;
    byId("teacher").value = state.teacher;
    renderChoices();
    await update();
}

// The link can be of an earlier semester.
function keepKnown(teachers) {
    const options = selectedGroup()?.choices.flatMap(choice => choice.options);
    if (options === undefined) {
        state.group = "";
    }
    state.options = state.options.filter(option => options?.includes(option));
    if (!teachers.includes(state.teacher)) {
        state.teacher = "";
    }
}

await start();
