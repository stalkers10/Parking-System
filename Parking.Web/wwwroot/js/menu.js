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
        shell.querySelector(".app-main")?.removeAttribute("inert");
    }

    function changeMenu(open, restoreFocus = false) {
        const shell = document.querySelector(".app-shell");
        const toggle = shell?.querySelector(".menu-toggle");
        if (!shell || !toggle) return;

        clearTimeout(animationTimer);
        shell.classList.add("menu-animated");
        shell.classList.toggle("menu-open", open);
        toggle.setAttribute("aria-expanded", String(open));
        // The page behind the open menu cannot be reached with the keyboard.
        shell.querySelector(".app-main")?.toggleAttribute("inert", open);
        if (open) shell.querySelector(".app-sidebar a")?.focus({ focusVisible: false });
        else if (restoreFocus) toggle.focus();
        animationTimer = setTimeout(() => shell.classList.remove("menu-animated"), 450);
    }

    // The error and not-found pages mark their message with data-page-alert.
    function showPageAlert() {
        const text = document.querySelector("[data-page-alert]")?.textContent;
        if (text) setTimeout(() => alert(text));
    }

    function focusInvalid() {
        document.querySelector("main .invalid")?.focus();
    }

    // Pages disable their buttons while an action runs. The one that was pressed shows it.
    let pressed, pressedAt = 0;
    new MutationObserver(changes => {
        for (const { target } of changes) {
            if (!target.disabled) target.removeAttribute("aria-busy");
            else if (target === pressed && Date.now() - pressedAt < 2000) target.setAttribute("aria-busy", "true");
        }
    }).observe(document, { subtree: true, attributeFilter: ["disabled"] });

    // Called from Blazor components.
    window.parkingUi = {
        focusInvalid: () => setTimeout(focusInvalid, 50),
        toggleDialog(dialog, open) {
            if (open) {
                dialog.showModal();
                return;
            }
            dialog.close();
            // The button that opened it may be disabled or gone. Check once the fade has ended,
            // so focus never drops to the top of the page.
            setTimeout(() => {
                const heading = document.querySelector("main h1");
                if (document.activeElement !== document.body || !heading) return;
                heading.tabIndex = -1;
                heading.focus({ preventScroll: true });
            }, 250);
        }
    };

    document.addEventListener("click", event => {
        if (!(event.target instanceof Element)) return;

        // "#content" alone would open the home page, because of <base href="/">.
        if (event.target.closest(".pk-skip")) {
            event.preventDefault();
            document.getElementById("content")?.focus();
            return;
        }
        const button = event.target.closest("main .btn");
        if (button) {
            pressed = button;
            pressedAt = Date.now();
        }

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
        window.Blazor.addEventListener("enhancedload", showPageAlert);
    }
    resetMenu();
    showPageAlert();
    focusInvalid();
})();
