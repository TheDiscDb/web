const prefix = 'thediscdb:contribution-reminder:';

export function isDismissed(scope, version) {
    if (!scope || !version) return false;
    try {
        const key = prefix + scope;
        const previous = localStorage.getItem(key);
        if (previous === version) return true;
        localStorage.removeItem(key);
    } catch { /* Storage can be disabled or unavailable. */ }
    return false;
}

export function dismiss(scope, version) {
    if (!scope || !version) return;
    try {
        localStorage.setItem(prefix + scope, version);
    } catch { /* Dismissal still applies to the current page. */ }
}
