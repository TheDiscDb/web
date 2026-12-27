export function initialize(container) {
    const handler = event => {
        if (!container.isConnected || !event.ctrlKey || event.altKey || event.metaKey || event.shiftKey || event.repeat || event.defaultPrevented) return;
        if (event.target instanceof Element &&
            event.target.closest('input, textarea, select, [contenteditable]:not([contenteditable="false"]), [role="textbox"]')) return;
        if (document.querySelector('.modal.show, .e-dialog.e-popup-open, [role="dialog"][aria-modal="true"]')) return;
        const action = { ArrowLeft: "previous", ArrowRight: "next", Enter: "approve" }[event.key];
        if (!action) return;
        const button = container.querySelector(`[data-review-action="${action}"]`);
        if (!button || button.disabled) return;
        event.preventDefault();
        button.click();
    };
    document.addEventListener("keydown", handler);
    return { dispose: () => document.removeEventListener("keydown", handler) };
}
