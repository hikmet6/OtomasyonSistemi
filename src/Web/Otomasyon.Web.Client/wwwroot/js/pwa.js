// The installable app (issue 16b, K12): registers the service worker where the browser has one, and offers a new
// version without forcing it: "Yeni sürüm hazır · Yenile" appears when a new worker waits; Yenile lets it take over and
// reloads. Nothing skips waiting on its own, so a form being filled in is never reloaded under the user. When another
// tab let the new version take over, this tab says "Yeni sürüm etkin · Yenile" instead (review 16b platform M5): its
// page is the old version under a new worker until it reloads, which again is the user's choice.
(function () {
    if ('serviceWorker' in navigator) {
        var reloading = false;

        navigator.serviceWorker.register('service-worker.js', { updateViaCache: 'none' }).then(function (registration) {
            if (registration.waiting && navigator.serviceWorker.controller) {
                offer(registration.waiting);
            }

            registration.addEventListener('updatefound', function () {
                var installing = registration.installing;
                if (!installing) {
                    return;
                }

                installing.addEventListener('statechange', function () {
                    if (installing.state === 'installed' && navigator.serviceWorker.controller) {
                        offer(installing);
                    }
                });
            });

            // An app left open on a phone for days looks for a new version whenever it comes back to the front.
            document.addEventListener('visibilitychange', function () {
                if (document.visibilityState === 'visible') {
                    registration.update().catch(function () {
                        // Offline or the server is away: the next time.
                    });
                }
            });
        }).catch(function () {
            // No offline support then; the app works as a plain web page.
        });

        navigator.serviceWorker.addEventListener('controllerchange', function () {
            if (reloading) {
                window.location.reload();
            } else {
                // Another tab chose Yenile: the waiting offer here is stale, the reload is what is left.
                show('Yeni sürüm etkin', function () {
                    window.location.reload();
                });
            }
        });

        function offer(worker) {
            show('Yeni sürüm hazır', function () {
                reloading = true;
                worker.postMessage('skipWaiting');
            });
        }

        function show(message, onClick) {
            var old = document.getElementById('pwa-update');
            if (old) {
                old.remove();
            }

            var bar = document.createElement('div');
            bar.id = 'pwa-update';
            bar.className = 'pwa-update';
            bar.setAttribute('role', 'status');
            var text = document.createElement('span');
            text.textContent = message;
            var button = document.createElement('button');
            button.type = 'button';
            button.textContent = 'Yenile';
            button.addEventListener('click', function () {
                button.disabled = true;
                onClick();
            });
            bar.appendChild(text);
            bar.appendChild(document.createTextNode(' · '));
            bar.appendChild(button);
            document.body.appendChild(bar);
        }
    }
})();
