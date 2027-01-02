import { createIcon } from "./icons.js";

const byId = id => document.getElementById(id);

/** Most applications know this scheme as a calendar to subscribe to, not a file to import. */
const toWebcal = url => url.replace(/^https?:/, "webcal:");

const everyFewHours = "Calendarul caută singur schimbări la fiecare câteva ore.";

const targets = [
    {
        name: "iPhone, iPad",
        icon: "tablet-phone",
        isHere: /iPhone|iPad/,
        steps: [
            "Apasă butonul de mai jos.",
            "Alege „Subscribe” (abonare), apoi „Done” sau „Add”.",
            "Dacă nu se deschide nimic, copiază linkul. În aplicația Calendar apasă „Calendars”, "
                + "„Add Calendar”, „Add Subscription Calendar” și lipește-l.",
        ],
        action: "Deschide în Calendar",
        createLink: toWebcal,
        refresh: everyFewHours,
    },
    {
        name: "Android",
        icon: "phone",
        isHere: /Android/,
        steps: [
            "Google Calendar poate fi abonat doar de pe un calculator. Dacă ai unul la îndemână, "
                + "alege „Google Calendar” mai sus.",
            "Fără calculator, instalează ICSx⁵, o aplicație gratuită pe F-Droid.",
            "Apasă butonul de mai jos și deschide linkul cu ICSx⁵.",
            "Salvează. Lecțiile apar în aplicația de calendar a telefonului.",
        ],
        action: "Deschide în ICSx⁵",
        createLink: toWebcal,
        refresh: "Cât de des caută schimbări alegi în ICSx⁵.",
    },
    {
        name: "Google Calendar",
        icon: "browser",
        isHere: /Windows|Linux|CrOS/,
        steps: [
            "Deschide această pagină pe un calculator. Pe telefon, Google nu permite abonarea.",
            "Apasă butonul de mai jos și confirmă cu „Add” (adaugă).",
            "Pe telefon, calendarul apare singur în aplicația Google Calendar cu același cont.",
        ],
        action: "Deschide Google Calendar",
        createLink: url => {
            const calendar = encodeURIComponent(toWebcal(url));
            return `https://calendar.google.com/calendar/r?cid=${calendar}`;
        },
        refresh: "Google caută singur schimbări de câteva ori pe zi, uneori abia a doua zi.",
    },
    {
        name: "Mac",
        icon: "laptop",
        isHere: /Macintosh/,
        steps: [
            "Apasă butonul de mai jos și alege „Subscribe” (abonare).",
            "La „Location” alege iCloud, ca lecțiile să apară și pe iPhone.",
            "Confirmă cu „OK”.",
        ],
        action: "Deschide în Calendar",
        createLink: toWebcal,
        refresh: everyFewHours,
    },
    {
        name: "Outlook",
        icon: "mail",
        steps: [
            "Copiază linkul de mai jos.",
            "Deschide Outlook.com și intră în „Calendar”.",
            "Alege „Add calendar”, apoi „Subscribe from web”.",
            "Lipește linkul și apasă „Import”.",
        ],
        action: "Deschide Outlook",
        createLink: () => "https://outlook.live.com/calendar/",
        refresh: everyFewHours,
    },
    {
        name: "Altă aplicație",
        icon: "link",
        steps: [
            "Copiază linkul de mai jos.",
            "În aplicație caută abonarea la un calendar după link (ICS, iCal sau webcal) și lipește-l.",
            "Nu descărca fișierul ca să-l imporți, pentru că atunci nu se mai actualizează.",
        ],
        refresh: "Cât de des caută schimbări decide aplicația.",
    },
];

/** @param url The address of the calendar. */
export function openSubscription(url) {
    byId("calendar-url").value = url;
    showCopied({ icon: "copy", text: "" });
    const target = targets.find(({ isHere }) => isHere?.test(navigator.userAgent)) ?? targets.at(-1);
    showTarget(target, url);
    byId("calendar").showModal();
}

function showTarget(shown, url) {
    byId("targets").replaceChildren(...targets.map(target => {
        const button = createElement("button", target.name);
        button.prepend(createIcon(target.icon));
        button.type = "button";
        button.setAttribute("aria-pressed", String(target === shown));
        button.addEventListener("click", () => showTarget(target, url));
        return button;
    }));
    byId("steps").replaceChildren(...shown.steps.map(step => createElement("li", step)));
    byId("refresh").textContent = shown.refresh;

    const link = byId("open-calendar");
    link.hidden = shown.createLink === undefined;
    if (!link.hidden) {
        link.textContent = shown.action;
        link.href = shown.createLink(url);

        // Another application opens the other links, and a new tab would stay empty.
        link.target = link.protocol === "https:" ? "_blank" : "";
    }
}

function showCopied({ icon, text }) {
    byId("copy").replaceChildren(createIcon(icon));
    byId("copied").textContent = text;
}

function createElement(name, text) {
    const element = document.createElement(name);
    element.textContent = text;
    return element;
}

byId("copy").addEventListener("click", async () => {
    const field = byId("calendar-url");
    field.select();
    try {
        await navigator.clipboard.writeText(field.value);
        showCopied({ icon: "done", text: "copiat" });
    } catch {
        // Browsers let only pages with HTTPS copy, but the link is selected.
        showCopied({ icon: "copy", text: "este selectat, copiază-l" });
    }
});
