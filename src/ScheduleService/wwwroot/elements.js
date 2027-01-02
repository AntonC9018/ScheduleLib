export const byId = id => document.getElementById(id);

export function createElement(name, className = "", text = "") {
    const element = document.createElement(name);
    element.className = className;
    element.textContent = text;
    return element;
}
