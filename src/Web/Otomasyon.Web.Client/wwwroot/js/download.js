// Saves a file the app received (Excel templates, exports, error reports; issue 13) through a blob URL.
window.otomasyonDownload = async (fileName, contentType, streamReference) => {
    const buffer = await streamReference.arrayBuffer();
    const url = URL.createObjectURL(new Blob([buffer], { type: contentType }));
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName ?? '';
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
    // Revoked a moment later: Firefox and older Safari can drop a download whose URL is revoked at once (fix round, N10).
    setTimeout(() => URL.revokeObjectURL(url), 1000);
};

// Shows a file the app received (the PDF of a quote, CRM-06) in a new tab. The tab opens with the press, before the file is asked for:
// browsers block one that comes later. Null when it was blocked all the same.
window.otomasyonViewer = {
    open: () => {
        const tab = window.open('', '_blank');
        if (!tab) {
            return null;
        }
        tab.opener = null;
        tab.document.title = 'Hazırlanıyor…';
        tab.document.body.textContent = 'Hazırlanıyor…';
        return {
            show: async (contentType, streamReference) => {
                const buffer = await streamReference.arrayBuffer();
                if (tab.closed) {
                    return;
                }
                const url = URL.createObjectURL(new Blob([buffer], { type: contentType }));
                tab.location.replace(url);
                // The viewer reads the file again when it is saved or reloaded, so the address lives as long as its tab.
                const watch = setInterval(() => {
                    if (tab.closed) {
                        clearInterval(watch);
                        URL.revokeObjectURL(url);
                    }
                }, 5000);
            },
            close: () => tab.close(),
        };
    },
};
