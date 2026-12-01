const boundPopups = new WeakSet();

export function bind(popupId) {
    const popup = document.getElementById(popupId);
    if (!popup || boundPopups.has(popup)) return;

    // Let the close button run, then stop the native click before it reaches the map.
    popup.addEventListener("click", event => event.stopPropagation());
    boundPopups.add(popup);
}
