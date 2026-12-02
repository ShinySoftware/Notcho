"use strict";

(() => {
    const form = document.getElementById("form");
    const input = document.getElementById("code");
    const error = document.getElementById("error");
    const go = document.getElementById("go");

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
                location.replace("/" + location.hash);
                return;
            }
            const body = await response.json().catch(() => ({}));
            error.textContent = body.error || "That didn't work. Try again.";
            input.classList.remove("shake");
            void input.offsetWidth;
            input.classList.add("shake");
            input.select();
        } catch {
            error.textContent = "Couldn't reach the computer sharing this folder.";
        } finally {
            go.disabled = false;
        }
    });
})();
