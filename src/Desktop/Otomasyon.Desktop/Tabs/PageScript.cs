namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// What runs in the page before its own scripts: the bridge Blazor's script expects, and one thing the browser does not tell the host. Asked for a new
/// window, it gives the address, but not whether the person wanted to stay where he is (Ctrl, middle button).
/// </summary>
internal static class PageScript
{
    private const string Behind = "sekme-arkada:";

    public const string Text = $$"""
        (() => {
            const host = window.chrome.webview;
            // The control answers this by closing the window it stands in: that is the whole program.
            window.close = () => { };
            window.external = {
                sendMessage: message => host.postMessage(message),
                receiveMessage: take => host.addEventListener('message', event => take(event.data)),
            };
            const openBehind = event => {
                const link = event.composedPath().find(part => part instanceof HTMLAnchorElement && part.href);
                if (!link || !(event.button === 1 || event.ctrlKey) || new URL(link.href).origin !== location.origin) return;
                event.preventDefault();
                host.postMessage('{{Behind}}' + link.href);
            };
            document.addEventListener('click', openBehind, true);
            document.addEventListener('auxclick', event => { if (event.button === 1) openBehind(event); }, true);
        })();
        """;

    /// <summary>The address to open behind, when this is that message.</summary>
    public static string? BehindIn(string message) => message.StartsWith(Behind, StringComparison.Ordinal) ? message[Behind.Length..] : null;
}
