(() => {
    const root = document.getElementById("profile-main");
    const signOutButton = document.getElementById("profile-signout");
    if (!root || !signOutButton) {
        return;
    }

    const SESSION_KEY = "smartnutrition.session";

    function readSession() {
        try {
            const stored = JSON.parse(sessionStorage.getItem(SESSION_KEY) || "null");
            if (!stored || !stored.accessToken || !(stored.expiresAt > Date.now() + 30000)) {
                return null;
            }
            return stored;
        } catch {
            return null;
        }
    }

    function signOut() {
        sessionStorage.removeItem(SESSION_KEY);
        window.location.assign("/");
    }

    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) {
            node.className = className;
        }
        if (text != null) {
            node.textContent = text;
        }
        return node;
    }

    function message(kind, title) {
        const box = el("div", "sn-message sn-message--" + kind);
        box.append(el("p", "sn-message-title", title));
        return box;
    }

    function section(emoji, title) {
        const card = el("section", "sn-profile-card");
        const heading = el("h2", "sn-profile-card-title");
        heading.append(el("span", null, emoji + " "), document.createTextNode(title));
        card.append(heading);
        return card;
    }

    function row(label, value) {
        const line = el("div", "sn-profile-row");
        line.append(el("span", null, label), el("b", null, value || "Not set"));
        return line;
    }

    function chips(label, items, tint) {
        const wrap = el("div", "sn-profile-chips");
        wrap.append(el("span", "sn-profile-chip-label", label));
        const list = items && items.length ? items : ["None yet"];
        for (const item of list) {
            wrap.append(el("span", "sn-chip sn-chip--" + tint, item));
        }
        return wrap;
    }

    function labelOf(choices, value) {
        const match = (choices || []).find((choice) => choice.value === value);
        return match ? match.label : null;
    }

    function namesOf(lookup, ids) {
        const wanted = new Set(ids || []);
        return (lookup || []).filter((item) => wanted.has(item.id)).map((item) => item.name);
    }

    function renderEmpty(session) {
        const first = ((session.user && session.user.fullName) || "").trim().split(" ")[0];
        root.replaceChildren();
        const card = el("section", "sn-profile-card sn-profile-empty");
        card.append(
            el("p", "sn-profile-emoji", "🥗"),
            el("h1", "sn-profile-name", first ? "Hi " + first + ", let's set up your profile" : "Let's set up your profile"),
            el("p", "sn-profile-muted", "Your account is signed in. A nutrition profile has not been saved yet.")
        );
        root.append(card);
    }

    function renderProfile(profile, options) {
        root.replaceChildren();
        const initial = (profile.fullName || " ").trim().charAt(0).toUpperCase() || "🙂";
        const hero = el("section", "sn-profile-hero");
        hero.append(el("div", "sn-profile-avatar", initial));
        const who = el("div");
        who.append(el("h1", "sn-profile-name", profile.fullName || "Your profile"), el("p", "sn-profile-muted", profile.email || ""));
        hero.append(who);
        root.append(hero);

        if (profile.requiresDietitianReview) {
            root.append(message("warning", "A dietitian needs to review your medical conditions before automatic meal plans are created."));
        }

        const about = section("👤", "About you");
        about.append(
            row("Age", profile.age != null ? profile.age + " years" : null),
            row("Gender", labelOf(options.genders, profile.gender)),
            row("Height", profile.heightCm != null ? Number(profile.heightCm) + " cm" : null),
            row("Weight", profile.weightKg != null ? Number(profile.weightKg) + " kg" : null)
        );

        const activity = section("🏃", "Activity and goal");
        activity.append(
            row("Activity level", labelOf(options.activityLevels, profile.activityLevel)),
            row("Workout type", labelOf(options.workoutTypes, profile.workoutType)),
            row("Goal", labelOf(options.goals, profile.goal))
        );

        const food = section("🍽️", "Food preferences");
        food.append(
            chips("Allergies", namesOf(options.allergens, profile.allergenIds), "pink"),
            chips("Dietary preferences", namesOf(options.dietaryPreferences, profile.dietaryPreferenceIds), "green"),
            chips("Favourite cuisines", namesOf(options.cuisines, profile.cuisineIds), "blue"),
            chips("Foods you dislike", profile.foodDislikes, "pink")
        );

        const budget = profile.dailyBudget != null
            ? Number(profile.dailyBudget).toLocaleString() + (profile.budgetCurrency ? " " + profile.budgetCurrency : "")
            : null;
        const planning = section("🗓️", "Planning");
        planning.append(
            row("Meals per day", profile.preferredMealsPerDay ? String(profile.preferredMealsPerDay) : null),
            row("Daily budget", budget),
            row("Time zone", profile.timeZone)
        );
        if (profile.planningPreferences) {
            planning.append(el("p", "sn-profile-muted", profile.planningPreferences));
        }

        const health = section("🩺", "Health");
        if (!profile.medicalConditions || profile.medicalConditions.length === 0) {
            health.append(el("p", "sn-profile-muted", "No medical conditions recorded."));
        } else {
            for (const condition of profile.medicalConditions) {
                const line = el("div", "sn-profile-row");
                line.append(el("span", null, condition.name), el("b", null, condition.reviewStatus === "Reviewed" ? "Reviewed" : "Awaiting review"));
                health.append(line);
            }
        }

        root.append(about, activity, food, planning, health);
    }

    async function load() {
        const session = readSession();
        if (!session) {
            signOut();
            return;
        }

        const headers = { Accept: "application/json", Authorization: "Bearer " + session.accessToken };
        try {
            const [profileResponse, optionsResponse] = await Promise.all([
                fetch("/api/profile", { headers, cache: "no-store" }),
                fetch("/api/profile/options", { headers, cache: "no-store" })
            ]);

            if (profileResponse.status === 401 || optionsResponse.status === 401) {
                signOut();
                return;
            }

            if (profileResponse.status === 404) {
                renderEmpty(session);
                return;
            }

            if (!profileResponse.ok) {
                const body = await profileResponse.json().catch(() => null);
                root.replaceChildren(message("danger", (body && body.title) || "Your profile could not be loaded."));
                return;
            }

            const profile = await profileResponse.json();
            const options = optionsResponse.ok ? await optionsResponse.json() : {};
            renderProfile(profile, options);
        } catch {
            root.replaceChildren(message("danger", "The request could not be sent. Check your connection and try again."));
        }
    }

    signOutButton.addEventListener("click", signOut);
    load();
})();
