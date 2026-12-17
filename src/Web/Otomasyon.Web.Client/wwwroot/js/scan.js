// Tara's camera and image reader (issue 16b, K9 and K10): zxing-wasm's reader build, served from wwwroot/lib (no CDN).
import { prepareZXingModule, readBarcodes } from "../lib/zxing-wasm/reader/index.js";

const wasmUrl = new URL("../lib/zxing-wasm/reader/zxing_reader.wasm", import.meta.url).href;

prepareZXingModule({
    overrides: {
        locateFile: (path, prefix) => (path.endsWith(".wasm") ? wasmUrl : prefix + path),
    },
});

const readerOptions = {
    formats: ["QRCode", "EAN13", "EAN8", "UPCA", "UPCE", "Code128", "Code39", "ITF", "DataMatrix"],
    tryHarder: true,
    maxNumberOfSymbols: 1,
};

// About six frames a second, not every frame.
const frameInterval = 160;

let stream = null;
let video = null;
let timer = 0;
let busy = false;
let canvas = null;
let run = 0;
let onVisible = null;

export function probe() {
    return {
        isSecureContext: window.isSecureContext === true,
        hasMediaDevices: !!(navigator.mediaDevices && navigator.mediaDevices.getUserMedia),
    };
}

export async function start(element, receiver) {
    stop();
    const support = probe();
    if (!support.isSecureContext || !support.hasMediaDevices) {
        return "NotSupportedError";
    }

    const mine = ++run;
    try {
        const opened = await navigator.mediaDevices.getUserMedia({
            audio: false,
            video: { facingMode: { ideal: "environment" }, width: { ideal: 1280 }, height: { ideal: 720 } },
        });
        if (mine !== run) {
            opened.getTracks().forEach((track) => track.stop());
            return null;
        }

        stream = opened;
        video = element;
        element.muted = true;
        element.setAttribute("playsinline", "");
        element.srcObject = opened;
        await element.play();
        if (mine !== run) {
            return null;
        }

        watchForLoss(opened, element, receiver, mine);
        timer = setInterval(() => readFrame(receiver, mine), frameInterval);
        return null;
    } catch (error) {
        // Only this start's camera: a newer start may already have its own running (review 16b platform M1).
        if (mine === run) {
            stop();
        }

        return (error && error.name) || "Error";
    }
}

// The camera can go away under the dialog: another app takes it, or iOS ends the track while the page is in the
// background. Then the dialog is told, so it can say so and offer to open the camera again (review 16b platform M2).
function watchForLoss(opened, element, receiver, mine) {
    const lost = () => {
        if (mine !== run) {
            return;
        }

        stop();
        receiver.invokeMethodAsync("OnLost").catch(() => {});
    };

    opened.getTracks().forEach((track) => track.addEventListener("ended", lost));
    onVisible = () => {
        if (document.visibilityState !== "visible" || mine !== run) {
            return;
        }

        if (opened.getTracks().some((track) => track.readyState === "ended")) {
            lost();
        } else if (element.paused) {
            element.play().catch(lost);
        }
    };
    document.addEventListener("visibilitychange", onVisible);
}

async function readFrame(receiver, mine) {
    if (busy || mine !== run || !video || video.readyState < 2 || !video.videoWidth) {
        return;
    }

    busy = true;
    try {
        canvas ??= document.createElement("canvas");
        if (canvas.width !== video.videoWidth || canvas.height !== video.videoHeight) {
            // Setting the size clears the canvas and its memory; only when the camera's size changes (platform N4).
            canvas.width = video.videoWidth;
            canvas.height = video.videoHeight;
        }

        const context = canvas.getContext("2d", { willReadFrequently: true });
        context.drawImage(video, 0, 0, canvas.width, canvas.height);
        const results = await readBarcodes(context.getImageData(0, 0, canvas.width, canvas.height), readerOptions);
        const hit = results.find((result) => result.isValid && result.text);
        if (hit && mine === run) {
            await receiver.invokeMethodAsync("OnRead", hit.text);
        }
    } catch {
        // A frame that fails to read is skipped; the next one is tried.
    } finally {
        busy = false;
    }
}

export function stop() {
    run++;
    if (onVisible) {
        document.removeEventListener("visibilitychange", onVisible);
        onVisible = null;
    }

    if (timer) {
        clearInterval(timer);
        timer = 0;
    }

    if (stream) {
        stream.getTracks().forEach((track) => track.stop());
        stream = null;
    }

    if (video) {
        video.srcObject = null;
        video = null;
    }
}

export async function decodeFile(input) {
    const file = input && input.files && input.files[0];
    if (!file) {
        return null;
    }

    try {
        const results = await readBarcodes(file, readerOptions);
        const hit = results.find((result) => result.isValid && result.text);
        return hit ? hit.text : null;
    } catch {
        return null;
    } finally {
        input.value = "";
    }
}

// Leaving the page turns the camera off too.
window.addEventListener("pagehide", stop);
