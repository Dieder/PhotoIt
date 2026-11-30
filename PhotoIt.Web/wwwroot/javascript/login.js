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

function updateRegistrationFeedback(form) {
    const password = form.querySelector("[data-password-policy]");
    if (!(password instanceof HTMLInputElement)) {
        return;
    }

    const value = password.value;
    const characters = value.split("");
    const checks = {
        length: { passes: characters.length >= 8 },
        uppercase: { passes: characters.some(character => /\p{Lu}/u.test(character)) },
        lowercase: { passes: characters.some(character => /\p{Ll}/u.test(character)) },
        number: { passes: characters.some(character => /\p{Nd}/u.test(character)) },
        symbol: { passes: characters.some(character => !/[\p{L}\p{Nd}]/u.test(character)) }
    };

    for (const [rule, check] of Object.entries(checks)) {
        const item = form.querySelector(`[data-password-rule="${rule}"]`);
        if (!item) {
            continue;
        }

        item.dataset.valid = String(check.passes);
        const status = item.querySelector("[data-password-rule-state]");
        if (status) {
            status.textContent = check.passes ? "Met" : "Not met";
        }
        const marker = item.querySelector("span");
        if (marker) {
            marker.textContent = check.passes ? "✓" : "○";
        }
    }

    const strength = form.querySelector("[data-password-strength]");
    const strengthLabel = form.querySelector("#password-strength-label");
    const score = Object.values(checks).filter(check => check.passes).length;
    if (strength) {
        strength.setAttribute("aria-valuenow", String(score));
        strength.dataset.strength = value.length === 0
            ? "empty"
            : score <= 2 ? "weak"
                : score === 3 ? "fair"
                    : score === 4 ? "good" : "strong";
        const bar = strength.querySelector("span");
        if (bar) {
            bar.style.width = `${score * 20}%`;
        }
    }

    if (strengthLabel) {
        strengthLabel.textContent = value.length === 0
            ? "Not entered"
            : score <= 2 ? "Weak"
                : score === 3 ? "Fair"
                    : score === 4 ? "Good" : "Strong";
    }

    const confirmation = form.querySelector("[data-password-confirm]");
    const matchStatus = form.querySelector("[data-password-match-status]");
    if (confirmation instanceof HTMLInputElement && matchStatus) {
        if (confirmation.value.length === 0) {
            matchStatus.textContent = "Enter your password again to confirm.";
            delete matchStatus.dataset.match;
        } else if (confirmation.value === value) {
            matchStatus.textContent = "Passwords match.";
            matchStatus.dataset.match = "true";
        } else {
            matchStatus.textContent = "Passwords don't match.";
            matchStatus.dataset.match = "false";
        }
    }
}

function updateRegistrationForm(event) {
    const target = event.target;
    if (!(target instanceof Element)) {
        return;
    }

    const form = target.closest("form[data-register-form]");
    if (form instanceof HTMLFormElement) {
        updateRegistrationFeedback(form);
    }
}

docum1ent.addEventListener("input", updateRegistrationForm);
document.addEventListener("change", updateRegistrationForm);
document.addEventListener("DOMContentLoaded", () => {
    document.querySelectorAll("form[data-register-form]").forEach(updateRegistrationFeedback);
});
document.addEventListener("enhancedload", () => {
    document.querySelectorAll("form[data-register-form]").forEach(updateRegistrationFeedback);
});
