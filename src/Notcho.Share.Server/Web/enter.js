"use strict";

(() => {
    const form = document.getElementById("form");
    const input = document.getElementById("code");
    const error = document.getElementById("error");
    const go = document.getElementById("go");
    // The page's words in the visitor's language, put in the page by the server.
    const T = JSON.parse(document.getElementById("strings")?.textContent || "{}");

    // Typed as XXXX-XXXX: letters and digits only, upper case, a dash after the fourth.
    input.addEventListener("input", () => {
        const raw = input.value.toUpperCase().replace(/[^A-Z0-9]/g, "").slice(0, 8);
        input.value = raw.length > 4 ? `${raw.slice(0, 4)}-${raw.slice(4)}` : raw;
        error.textContent = "";
        input.classList.remove("shake");
    });

    form.addEventListener("submit", async (e) => {
        e.preventDefault();
        go.disabled = true;
        try {
            const response = await fetch("/_/enter", {
                method: "POST",
                headers: { "Content-Type": "application/json", "X-Notcho-Share": "1" },
                body: JSON.stringify({ code: input.value }),
                credentials: "same-origin"
            });
            if (response.ok) {
                // Back where they were going: the viewer, when a link to a picture brought them here, else the folder.
                const viewer = location.pathname.startsWith("/_/view");
                location.replace((viewer ? "/_/view/" : "/") + location.hash);
                return;
            }
            const body = await response.json().catch(() => ({}));
            error.textContent = body.error || T.TryAgain;
            input.classList.remove("shake");
            void input.offsetWidth;
            input.classList.add("shake");
            input.select();
        } catch {
            error.textContent = T.CantReach;
        } finally {
            go.disabled = false;
        }
    });
})();
