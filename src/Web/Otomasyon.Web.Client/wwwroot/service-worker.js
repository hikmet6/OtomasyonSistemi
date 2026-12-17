// In development, always fetch from the network and do not enable offline support.
// This is because caching would make development more difficult (changes would not
// be reflected on the first load after each change).
self.addEventListener('fetch', () => { });

// A worker registered earlier in this browser may still wait; js/pwa.js then offers "Yenile", which only works when the
// waiting worker answers the message (browser re-check). The same handler as the published worker's.
self.addEventListener('message', event => {
    if (event.data === 'skipWaiting') {
        self.skipWaiting();
    }
});
