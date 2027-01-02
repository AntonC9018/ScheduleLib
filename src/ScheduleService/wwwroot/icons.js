/** Creates an icon that is drawn once in the page, as the symbol with this name. */
export function createIcon(name) {
    const namespace = "http://www.w3.org/2000/svg";
    const icon = document.createElementNS(namespace, "svg");
    icon.setAttribute("aria-hidden", "true");
    const drawing = document.createElementNS(namespace, "use");
    drawing.setAttribute("href", `#icon-${name}`);
    icon.append(drawing);
    return icon;
}
