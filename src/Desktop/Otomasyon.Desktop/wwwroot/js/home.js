// People come back to the home view to go somewhere else. Each time its tab is shown again its search box is ready for the next word, whatever was pressed
// there before; the first time the box takes the keyboard itself.
document.addEventListener("visibilitychange", () => {
    if (document.visibilityState === "visible") {
        document.querySelector(".desk-search input")?.focus();
    }
});

// A button that goes when its work is done takes the keyboard with it. The heading of its panel gets it: the rows come next.
window.focusPanel = id => {
    const heading = document.getElementById(id);
    if (heading) {
        heading.tabIndex = -1;
        heading.focus();
    }
};
