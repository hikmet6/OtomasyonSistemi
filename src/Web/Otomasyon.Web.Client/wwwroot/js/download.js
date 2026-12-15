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
