const storageKey = "schedule";

/** What the page shows. It is in the address, so a link or a bookmark opens the same thing. */
export function loadState() {
    const address = new URLSearchParams(location.search);
    const parameters = address.size > 0
        ? address
        : new URLSearchParams(readStored());
    const view = parameters.get("view");
    const date = parameters.get("date");
    return {
        group: parameters.get("group") ?? "",
        teacher: parameters.get("teacher") ?? "",
        options: parameters.getAll("option"),
        view: ["list", "day", "all", "exams"].includes(view) ? view : "list",
        date: isDate(date) ? date : null,
    };
}

export function saveState(state) {
    const parameters = selectionOf(state);
    parameters.set("view", state.view);
    try {
        localStorage.setItem(storageKey, parameters.toString());
    } catch {
        // Without storage the page only forgets the group.
    }

    // The date is only in the address, so the next visit without a link opens the current day.
    if (state.date !== null) {
        parameters.set("date", state.date);
    }
    history.replaceState(null, "", `?${parameters}`);
}

/** Asks the API about the chosen group, options or teacher. */
export function createUrl(path, state) {
    return `${path}?${selectionOf(state)}`;
}

function selectionOf(state) {
    const parameters = new URLSearchParams();
    if (state.group !== "") {
        parameters.set("group", state.group);
    }
    if (state.teacher !== "") {
        parameters.set("teacher", state.teacher);
    }
    for (const option of state.options) {
        parameters.append("option", option);
    }
    return parameters;
}

function isDate(text) {
    const date = new Date(`${text}T00:00:00Z`);
    return !Number.isNaN(date.getTime()) && date.toISOString().startsWith(text);
}

function readStored() {
    try {
        return localStorage.getItem(storageKey) ?? "";
    } catch {
        return "";
    }
}
