export function bind(container, callback) {
    // Capture the existing controls so both restore the current archive's extent.
    container.addEventListener("click", event => {
        const button = event.target.closest("button");
        if (!button || !container.contains(button)) return;
        if (button.dataset.thinkgeoMapTool !== "Home" &&
            button.getAttribute("aria-label") !== "Return to the navigation center") return;

        event.preventDefault();
        event.stopImmediatePropagation();
        callback.invokeMethodAsync("ResetArchiveViewAsync").catch(error => console.error(error));
    }, true);
}
