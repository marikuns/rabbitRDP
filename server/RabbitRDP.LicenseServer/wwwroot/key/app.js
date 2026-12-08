(() => {
    "use strict";

    const CONFIG_URL = "/v1/public/telegram/config";
    const KEYS_URL = "/v1/public/telegram/keys";

    const $ = (id) => document.getElementById(id);

    const esc = (value) => String(value ?? "").replace(/[&<>"']/g, (ch) => ({
        "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
    }[ch]));

    const editionLabel = (edition) => ({
        pro: "Pro",
        vip: "VIP",
    }[edition] || edition || "—");

    const fmtDate = (seconds) => {
        if (!seconds) return "—";
        return new Date(seconds * 1000).toLocaleString("ru-RU", {
            day: "2-digit", month: "2-digit", year: "numeric",
            hour: "2-digit", minute: "2-digit",
        });
    };

    function showStatus(message, kind) {
        const el = $("status");
        el.textContent = message;
        el.className = "status " + (kind || "");
        el.classList.toggle("hidden", !message);
    }

    function showLogin(visible) {
        $("login").classList.toggle("hidden", !visible);
    }

    async function loadConfig() {
        try {
            const response = await fetch(CONFIG_URL, { headers: { Accept: "application/json" } });
            if (!response.ok) return { enabled: false, botUsername: "" };
            return await response.json();
        } catch {
            return { enabled: false, botUsername: "" };
        }
    }

    async function postKeys(payload) {
        const response = await fetch(KEYS_URL, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify(payload),
        });
        const text = await response.text();
        let body = null;
        try { body = text ? JSON.parse(text) : null; } catch { /* not json */ }

        if (!response.ok) {
            const error = new Error((body && body.message) || `HTTP ${response.status}`);
            error.status = response.status;
            throw error;
        }
        return body;
    }

    function renderKeys(data) {
        const list = $("keys");
        const items = (data && data.keys) || [];
        list.innerHTML = "";

        $("login").classList.add("hidden");
        $("result").classList.remove("hidden");

        const user = (data && data.user) || {};
        const who = user.username ? "@" + user.username : "ваш аккаунт";
        $("result-title").textContent = "Ключи для " + who;

        if (!items.length) {
            $("empty").classList.remove("hidden");
            return;
        }
        $("empty").classList.add("hidden");

        for (const item of items) {
            const li = document.createElement("li");
            li.className = "key-item";
            li.innerHTML = `
                <div class="key-top">
                    <span class="badge ${item.edition === "vip" ? "vip" : "pro"}">${esc(editionLabel(item.edition))}</span>
                    <span class="muted">${esc(item.productName || "")}</span>
                    <span class="muted when">${esc(fmtDate(item.createdAt))}</span>
                </div>
                <div class="key-row">
                    <code>${esc(item.key)}</code>
                    <button class="copy" type="button">Копировать</button>
                </div>`;
            li.querySelector(".copy").addEventListener("click", async () => {
                try {
                    await navigator.clipboard.writeText(item.key || "");
                    showStatus("Ключ скопирован.", "ok");
                } catch {
                    showStatus("Не удалось скопировать — выделите ключ вручную.", "bad");
                }
            });
            list.appendChild(li);
        }
    }

    function addWidget(botUsername) {
        const script = document.createElement("script");
        script.async = true;
        script.src = "https://telegram.org/js/telegram-widget.js?22";
        script.setAttribute("data-telegram-login", botUsername);
        script.setAttribute("data-size", "large");
        script.setAttribute("data-userpic", "false");
        script.setAttribute("data-radius", "10");
        script.setAttribute("data-auth-url", location.origin + "/key/");
        $("widget").appendChild(script);
    }

    async function showLoginOrUnavailable() {
        const config = await loadConfig();
        showLogin(true);

        if (!config.enabled) {
            $("login-hint").textContent =
                "Вход через Telegram пока не настроен. Напишите в поддержку — ключ выдадут вручную.";
            $("login-hint").className = "hint warn";
            return;
        }

        addWidget(config.botUsername);
        $("login-hint").textContent =
            "Если бот не открывается, откройте эту страницу в браузере, где выполнен вход в Telegram.";
    }

    async function main() {
        const params = new URLSearchParams(location.search);
        if (params.get("hash") && params.get("id")) {
            const payload = {};
            for (const [key, value] of params) payload[key] = value;

            // Drop the signed payload from the address bar so a refresh does not replay it.
            history.replaceState(null, "", location.pathname);

            showLogin(false);
            showStatus("Проверяем вход через Telegram…");
            try {
                renderKeys(await postKeys(payload));
                showStatus("");
            } catch (error) {
                showStatus(error.status === 401
                    ? "Не удалось проверить вход. Попробуйте войти ещё раз."
                    : (error.message || "Ошибка запроса."), "bad");
                await showLoginOrUnavailable();
            }
            return;
        }

        await showLoginOrUnavailable();
    }

    main();
})();
