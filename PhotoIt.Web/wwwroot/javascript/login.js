document.addEventListener("click", event => {
    const target = event.target;
    if (!(target instanceof Element)) {
        return;
    }

    const button = target.closest("[data-password-toggle]");
    if (!(button instanceof HTMLButtonElement)) {
        return;
    }

    const inputId = button.getAttribute("aria-controls");
    const password = inputId ? document.getElementById(inputId) : null;
    if (!(password instanceof HTMLInputElement)) {
        return;
    }

    const isRevealed = password.type === "password";
    password.type = isRevealed ? "text" : "password";
    button.setAttribute("aria-pressed", String(isRevealed));
    button.setAttribute("aria-label", isRevealed ? "Hide password" : "Show password");
    button.textContent = isRevealed ? "Hide" : "Show";
});
