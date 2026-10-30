// Sign-in and sign-up forms for the website auth screens.
// The access token is kept in sessionStorage so the profile page can call the API.
// It is never shown on screen. The refresh token is not stored. Passwords are cleared after submit.
(() => {
    const root = document.querySelector(".sn-app");
    if (!root) {
        return;
    }

    const fieldLabels = {
        FullName: "Full name",
        Email: "Email",
        Password: "Password",
        ConfirmPassword: "Confirm password"
    };

    const copy = {
        signin: {
            title: "Welcome back!",
            subtitle: "Sign in to continue your journey"
        },
        signup: {
            title: "Create an account",
            subtitle: "Join Smart Nutrition and start your journey"
        }
    };

    function showMessage(kind, title, errors) {
        const box = document.getElementById("auth-message");
        box.className = "sn-message sn-message--" + kind;
        box.classList.remove("is-hidden", "d-none");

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

    function saveSession(body) {
        const expiresIn = Number(body && body.expiresIn) || 3600;
        const user = (body && body.user) || {};
        sessionStorage.setItem("smartnutrition.session", JSON.stringify({
            accessToken: body.accessToken,
            expiresAt: Date.now() + expiresIn * 1000,
            user: {
                id: user.id,
                email: user.email || null,
                fullName: user.fullName || null
            }
        }));
    }

    function describe(endpoint, status, body) {
        if (endpoint.endsWith("/signin") && status === 200 && body && body.accessToken) {
            saveSession(body);
            window.location.assign("/Home/Profile");
            return null;
        }

        if (endpoint.endsWith("/signup") && status === 201 && body && body.session && body.session.accessToken) {
            saveSession(body.session);
            window.location.assign("/Home/Profile");
            return null;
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

    function setMode(mode) {
        const next = mode === "signup" ? "signup" : "signin";
        const heading = document.getElementById("auth-heading");
        const subtitle = document.getElementById("auth-subtitle");
        const signinPane = document.getElementById("signin-pane");
        const signupPane = document.getElementById("signup-pane");

        if (heading) {
            heading.textContent = copy[next].title;
        }
        if (subtitle) {
            subtitle.textContent = copy[next].subtitle;
        }

        document.querySelectorAll(".sn-mode-btn[data-auth-mode]").forEach((button) => {
            const active = button.getAttribute("data-auth-mode") === next;
            button.classList.toggle("is-active", active);
            button.setAttribute("aria-selected", active ? "true" : "false");
        });

        if (signinPane && signupPane) {
            const showSignIn = next === "signin";
            signinPane.classList.toggle("is-active", showSignIn);
            signupPane.classList.toggle("is-active", !showSignIn);
            signinPane.hidden = !showSignIn;
            signupPane.hidden = showSignIn;
        }
    }

    function openForm(mode) {
        root.setAttribute("data-auth-stage", "form");
        const welcome = document.querySelector(".sn-screen-welcome");
        const form = document.querySelector(".sn-screen-form");
        if (welcome) {
            welcome.hidden = true;
        }
        if (form) {
            form.hidden = false;
        }
        setMode(mode);
        window.scrollTo({ top: 0, behavior: "smooth" });
    }

    function backToWelcome() {
        root.setAttribute("data-auth-stage", "welcome");
        const welcome = document.querySelector(".sn-screen-welcome");
        const form = document.querySelector(".sn-screen-form");
        if (welcome) {
            welcome.hidden = false;
        }
        if (form) {
            form.hidden = true;
        }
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

            const described = describe(endpoint, response.status, body);
            if (!described) {
                return;
            }
            const [kind, title, errors] = described;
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

    for (const button of document.querySelectorAll("[data-auth-open]")) {
        button.addEventListener("click", () => openForm(button.getAttribute("data-auth-open")));
    }

    for (const button of document.querySelectorAll("[data-auth-mode]")) {
        button.addEventListener("click", () => setMode(button.getAttribute("data-auth-mode")));
    }

    for (const button of document.querySelectorAll("[data-auth-back]")) {
        button.addEventListener("click", backToWelcome);
    }
})();
