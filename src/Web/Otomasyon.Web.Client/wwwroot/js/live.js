// Live updates (issue 17, K10): tells the app when it comes back to the foreground, and how long it was hidden. A phone
// (an iOS home-screen app above all) lets the live connection die in the background; the app reconnects and reads again.
let receiver = null;
let hiddenAt = null;

function changed() {
    if (document.visibilityState === "hidden") {
        hiddenAt = Date.now();
        return;
    }

    const hidden = hiddenAt === null ? 0 : Date.now() - hiddenAt;
    hiddenAt = null;
    receiver?.invokeMethodAsync("OnVisible", hidden).catch(() => { });
}

export function watch(dotNet) {
    unwatch();
    receiver = dotNet;
    document.addEventListener("visibilitychange", changed);
}

export function unwatch() {
    document.removeEventListener("visibilitychange", changed);
    receiver = null;
    hiddenAt = null;
}
