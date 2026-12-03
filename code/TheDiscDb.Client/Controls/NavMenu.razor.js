const WORK_CHANGED = 'thediscdb:contribution-work-changed';
const ON_WORK_CHANGED = 'OnContributionWorkChanged';

export function subscribe(receiver) {
    const controller = new AbortController();
    document.addEventListener(WORK_CHANGED, async () => {
        try {
            await receiver.invokeMethodAsync(ON_WORK_CHANGED);
        } catch { /* The component or its server circuit may have been disposed. */ }
    }, { signal: controller.signal });
    return { dispose: () => controller.abort() };
}

export function publish() {
    document.dispatchEvent(new Event(WORK_CHANGED));
}
