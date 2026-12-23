(() => {
    if (window.parkingMenuInitialized) return;
    window.parkingMenuInitialized = true;

    let animationTimer;

    function resetMenu() {
        clearTimeout(animationTimer);
        const shell = document.querySelector(".app-shell");
        if (!shell) return;
        shell.classList.remove("menu-open", "menu-animated");
        shell.querySelector(".menu-toggle")?.setAttribute("aria-expanded", "false");
    }

    function changeMenu(open, restoreFocus = false) {
        const shell = document.querySelector(".app-shell");
        const toggle = shell?.querySelector(".menu-toggle");
        if (!shell || !toggle) return;

        clearTimeout(animationTimer);
        shell.classList.add("menu-animated");
        shell.classList.toggle("menu-open", open);
        toggle.setAttribute("aria-expanded", String(open));
        if (restoreFocus) toggle.focus();
        animationTimer = setTimeout(() => shell.classList.remove("menu-animated"), 450);
    }

    document.addEventListener("click", event => {
        if (!(event.target instanceof Element)) return;

        if (event.target.closest("button.menu-toggle")) {
            changeMenu(!document.querySelector(".app-shell")?.classList.contains("menu-open"));
            return;
        }
        if (event.target.closest(".app-menu-backdrop")) {
            changeMenu(false, true);
            return;
        }

        // Links and form buttons never toggle the menu.
        if (event.target.closest("a, .app-sidebar button")) resetMenu();
    }, true);

    document.addEventListener("submit", resetMenu, true);
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && document.querySelector(".app-shell.menu-open")) {
            changeMenu(false, true);
        }
    });
    window.addEventListener("pageshow", resetMenu);
    if (window.Blazor?.addEventListener) {
        window.Blazor.addEventListener("enhancedload", resetMenu);
    }
    resetMenu();
})();
