// Sign-in and sign-up forms on the home page.
// Access and refresh tokens are not displayed, logged, or stored, and passwords are cleared after submit.
(() => {
    const fieldLabels = {
        FullName: "Full name",
        Email: "Email",
        Password: "Password",
        ConfirmPassword: "Confirm password"
    };

    function showMessage(kind, title, errors) {
        const box = document.getElementById("auth-message");
        box.className = "alert alert-" + kind;

        document.getElementById("auth-message-title").textContent = title;

        const list = document.getElementById("auth-message-errors");
        list.replaceChildren();
        for (const text of errors) {
            const item = document.createElement("li");
            item.textContent = text;
            list.appendChild(item);
        }
        list.classList.toggle("d-none", errors.length === 0);
    }

    function validationErrors(body) {
        const errors = [];
        if (body && body.errors && typeof body.errors === "object") {
            for (const [field, messages] of Object.entries(body.errors)) {
                const label = fieldLabels[field] || field;
                for (const message of [].concat(messages)) {
                    errors.push(label ? label + ": " + message : message);
                }
            }
        }
        return errors;
    }

    function describe(endpoint, status, body) {
        if (endpoint.endsWith("/signin") && status === 200) {
            const user = body && body.user;
            const name = (user && (user.fullName || user.email)) || "your account";
            return ["success", "Signed in as " + name + ".", []];
        }

        if (endpoint.endsWith("/signup") && (status === 201 || status === 202)) {
            return ["success", (body && body.message) || "Account created.", []];
        }

        if (status === 429) {
            return ["warning", (body && body.title) || "Too many attempts. Try again later.", []];
        }

        const title = (body && body.title) || "Something went wrong. Please try again.";
        return ["danger", title, validationErrors(body)];
    }

    async function submit(event) {
        event.preventDefault();
        const form = event.currentTarget;
        const button = form.querySelector("button[type=submit]");
        const endpoint = form.dataset.endpoint;
        const payload = Object.fromEntries(new FormData(form).entries());

        for (const input of form.querySelectorAll("input[type=password]")) {
            input.value = "";
        }

        button.disabled = true;
        try {
            const response = await fetch(endpoint, {
                method: "POST",
                headers: { "Content-Type": "application/json", "Accept": "application/json" },
                body: JSON.stringify(payload),
                credentials: "same-origin",
                cache: "no-store"
            });

            let body = null;
            try {
                body = await response.json();
            } catch {
                body = null;
            }

            const [kind, title, errors] = describe(endpoint, response.status, body);
            showMessage(kind, title, errors);
        } catch {
            showMessage("danger", "The request could not be sent. Check your connection and try again.", []);
        } finally {
            button.disabled = false;
        }
    }

    for (const form of document.querySelectorAll("form.auth-form")) {
        form.addEventListener("submit", submit);
    }
})();
