import { byId } from "./elements.js";
import { createUrl, loadState, saveState } from "./state.js";
import {
    describeStatus,
    nameOption,
    renderDates,
    renderDay,
    renderExams,
    renderTimetable,
} from "./lessons.js";
import { createIcon } from "./icons.js";
import { openSubscription } from "./subscription.js";

const state = loadState();
const refreshInterval = 60_000;
let groups = [];
let lastRequest = 0;
let isReading = false;
let isLoading = false;
let isLoaded = false;
let todaySection = null;
const todayVisibility = new IntersectionObserver(offerToday, { root: document });

async function ask(path) {
    const response = await fetch(path);
    if (response.ok) {
        return await response.json();
    }
    if (response.status === 429) {
        throw new Error("Prea multe cereri. Încearcă din nou peste un minut.");
    }
    if (response.status === 503) {
        // Once there are groups, only the dates of a group's semester can be missing.
        throw new Error(groups.length === 0
            ? "Orarul încă nu este încărcat. Încearcă din nou peste un minut."
            : "Nu se știe perioada de studii a grupei, așa că lecțiile ei sunt doar în „Tot orarul”.");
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
    const chosen = state.options.filter(option => choice.options.includes(option));
    const values = [[], ...choice.options.map(option => [option])];
    if (chosen.length > 1) {
        // Only a link can choose several.
        values.push(chosen);
    }

    const select = document.createElement("select");
    select.append(...values.map(options => new Option(nameOptions(options))));
    select.selectedIndex = values.findIndex(options => options.length === chosen.length
        && options.every(option => chosen.includes(option)));
    select.addEventListener("change", () => {
        const others = state.options.filter(option => !choice.options.includes(option));
        state.options = [...others, ...values[select.selectedIndex]];
        update();
    });

    const label = document.createElement("label");
    label.append(choice.name, select);
    return label;
}

function nameOptions(options) {
    return options.length === 0
        ? "toate"
        : options.map(nameOption)
            .join(" + ");
}

async function readView() {
    switch (state.view) {
        case "list": {
            const answer = await ask(createUrl("api/v1/lessons/dates", state));
            return renderDates(answer, state);
        }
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

/** Gives null instead of an answer, or an error, that a later request makes outdated. */
async function readNewest() {
    lastRequest += 1;
    const request = lastRequest;
    isReading = true;
    try {
        const view = await readView();
        return request === lastRequest ? view : null;
    } catch (error) {
        if (request === lastRequest) {
            throw error;
        }
        return null;
    } finally {
        if (request === lastRequest) {
            isReading = false;
        }
    }
}

async function update() {
    saveState(state);
    byId("view").value = state.view;
    byId("view").hidden = !isChosen();
    byId("lessons").classList.toggle("dates", isShown("list"));
    byId("days").hidden = !isShown("day");
    byId("subscribe").hidden = !isChosen();
    byId("name").textContent = describeChoice();
    if (!isChosen()) {
        // An answer about the earlier choice can still arrive.
        lastRequest += 1;
        show({ message: "Alege grupa sau profesorul." });
        return;
    }

    try {
        const view = await readNewest();
        if (view !== null) {
            show(view);
            scrollToStart();
        }
    } catch (error) {
        show({ message: error.message });
    }
}

function isChosen() {
    return state.group !== "" || state.teacher !== "";
}

function isShown(view) {
    return isChosen() && state.view === view;
}

function describeChoice() {
    if (!isChosen()) {
        return "Alege grupa";
    }
    return [state.group, state.teacher, ...state.options.map(nameOption)].filter(Boolean)
        .join(" · ");
}

/**
 * What is going on now, and which day is today, change while the page is open. A page that opened while
 * the service was unavailable loads once it answers.
 */
async function followTime() {
    if (!isLoaded) {
        await load();
        return;
    }
    const changesWithTime = isShown("list") || isShown("day");
    if (document.hidden || !changesWithTime || isReading) {
        return;
    }
    try {
        const view = await readNewest();
        if (view !== null) {
            show(view);
        }
    } catch {
        // The lessons on the page are still right, so they stay until the next try.
    }
}

function show({ message, sections = [], today = null, date = null }) {
    byId("message").textContent = message;
    byId("lessons").replaceChildren(...sections);
    todayVisibility.disconnect();
    todaySection = today;
    byId("to-today").hidden = today === null;
    if (today !== null) {
        todayVisibility.observe(today);
    }
    if (date !== null) {
        byId("date").value = date;
    }
}

function scrollToStart() {
    if (todaySection === null) {
        window.scrollTo(0, 0);
    } else {
        todaySection.scrollIntoView();
    }
}

/** A phone confirms each choice in its own list, while arrow keys go through all values. */
function closeWhenChosen() {
    const isConfirmed = matchMedia("(pointer: coarse)").matches;
    const hasChoices = byId("choices").childElementCount > 0;
    if (isConfirmed && isChosen() && !hasChoices) {
        byId("who").close();
    }
}

function offerToday([entry]) {
    const isAbove = entry.boundingClientRect.top < 0;
    byId("to-today").classList.toggle("needless", entry.isIntersecting);
    byId("to-today").replaceChildren(createIcon(isAbove ? "up" : "down"), "Azi");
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
        closeWhenChosen();
        update();
    });
    byId("teacher").addEventListener("change", event => {
        state.teacher = event.target.value;
        state.group = "";
        state.options = [];
        byId("group").value = "";
        renderChoices();
        closeWhenChosen();
        update();
    });
    byId("chosen").addEventListener("click", () => byId("who").showModal());
    byId("view").addEventListener("change", event => {
        state.view = event.target.value;
        update();
    });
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
    byId("to-today").addEventListener("click", scrollToStart);
    byId("subscribe").addEventListener("click", () => {
        openSubscription(new URL(createUrl("api/v1/calendar.ics", state), document.baseURI).href);
    });
    document.addEventListener("visibilitychange", followTime);
    setInterval(followTime, refreshInterval);
}

async function load() {
    if (document.hidden || isLoading) {
        return;
    }
    isLoading = true;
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
        isLoaded = true;
    } catch (error) {
        show({ message: error.message });
        return;
    } finally {
        isLoading = false;
    }
    byId("group").value = state.group;
    byId("teacher").value = state.teacher;
    renderChoices();
    if (!isChosen()) {
        byId("who").showModal();
    }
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

listen();
await load();
