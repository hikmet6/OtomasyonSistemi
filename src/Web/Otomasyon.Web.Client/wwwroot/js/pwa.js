// The installable app (issue 16b, K12): registers the service worker where the browser has one, and offers a new
// version without forcing it: "Yeni sürüm hazır · Yenile" appears when a new worker waits; Yenile lets it take over and
// reloads. Nothing skips waiting on its own, so a form being filled in is never reloaded under the user.
(function () {
    if ('serviceWorker' in navigator) {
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
        }).catch(function () {
            // No offline support then; the app works as a plain web page.
        });

        var reloading = false;
        navigator.serviceWorker.addEventListener('controllerchange', function () {
            if (reloading) {
                window.location.reload();
            }
        });

        function offer(worker) {
            if (document.getElementById('pwa-update')) {
                return;
            }

            var bar = document.createElement('div');
            bar.id = 'pwa-update';
            bar.className = 'pwa-update';
            bar.setAttribute('role', 'status');
            var text = document.createElement('span');
            text.textContent = 'Yeni sürüm hazır';
            var button = document.createElement('button');
            button.type = 'button';
            button.textContent = 'Yenile';
            button.addEventListener('click', function () {
                reloading = true;
                button.disabled = true;
                worker.postMessage('skipWaiting');
            });
            bar.appendChild(text);
            bar.appendChild(document.createTextNode(' · '));
            bar.appendChild(button);
            document.body.appendChild(bar);
        }
    }
})();
