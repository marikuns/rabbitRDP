(() => {
    "use strict";

    const TOKEN_KEY = "superrdp-admin-token";
    const PAGE_SIZE = 50;

    let token = sessionStorage.getItem(TOKEN_KEY) || "";
    let offset = 0;
    let total = 0;
    let searchTerm = "";
    let editionFilter = "";
    let searchTimer = null;
    let lastKey = "";

    const $ = (id) => document.getElementById(id);

    const esc = (value) => String(value ?? "").replace(/[&<>"']/g, (ch) => ({
        "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
    }[ch]));

    const shortId = (id) => (id && id.length > 12 ? id.slice(0, 8) + "…" : id || "—");

    const fmtDate = (seconds) => {
        if (!seconds) return "—";
        return new Date(seconds * 1000).toLocaleString("ru-RU", {
            day: "2-digit", month: "2-digit", year: "numeric",
            hour: "2-digit", minute: "2-digit",
        });
    };

    const editionLabel = (edition) => ({
        pro: "Pro",
        vip: "VIP",
    }[edition] || edition || "—");

    const editionBadge = (edition) =>
        `<span class="badge ${edition === "vip" ? "trial" : "active"}">${esc(editionLabel(edition))}</span>`;

    const money = (value) => `${Number(value || 0).toLocaleString("ru-RU")} ₽`;

    const sourceLabel = (source) => ({
        admin: "Админка",
        webhook: "Оплата",
    }[source] || source || "—");

    async function api(path, options = {}) {
        const headers = Object.assign({}, options.headers);
        if (token) headers["Authorization"] = "Bearer " + token;
        if (options.body && !headers["Content-Type"])
            headers["Content-Type"] = "application/json";

        const response = await fetch(path, Object.assign({}, options, { headers }));
        const text = await response.text();
        let body = null;
        try { body = text ? JSON.parse(text) : null; } catch { /* not json */ }

        if (!response.ok) {
            const error = new Error((body && body.message) || `HTTP ${response.status}`);
            error.status = response.status;
            error.code = body && body.error;
            throw error;
        }
        return body;
    }

    function toast(message, kind) {
        const el = $("toast");
        el.textContent = message;
        el.className = "toast " + (kind || "");
        clearTimeout(el._timer);
        el._timer = setTimeout(() => el.classList.add("hidden"), 4200);
    }

    function openModal(id) { $(id).classList.remove("hidden"); }
    function closeModal(id) { $(id).classList.add("hidden"); }

    function showApp() {
        $("login").classList.add("hidden");
        $("app").classList.remove("hidden");
        loadAll().catch((error) => handleError(error));
    }

    function showLogin(message) {
        $("app").classList.add("hidden");
        $("login").classList.remove("hidden");
        if (message) {
            $("login-error").textContent = message;
            $("login-error").classList.remove("hidden");
        }
    }

    function handleError(error) {
        if (error.status === 401) {
            token = "";
            sessionStorage.removeItem(TOKEN_KEY);
            showLogin("Неверный или истёкший токен администратора.");
            return;
        }
        toast(error.message || "Ошибка запроса", "bad");
    }

    async function checkHealth() {
        const pill = $("server-status");
        try {
            const health = await fetch("/health").then((r) => r.ok ? r.json() : Promise.reject());
            pill.textContent = "сервер онлайн · " + (health.kid || "");
            pill.className = "pill ok";
        } catch {
            pill.textContent = "сервер недоступен";
            pill.className = "pill bad";
        }
    }

    async function loadStats() {
        const stats = await api("/v1/admin/stats");
        $("stat-total").textContent = stats.total;
        $("stat-pro").textContent = stats.pro;
        $("stat-vip").textContent = stats.vip;
        $("stat-amount").textContent = Number(stats.amountRub || 0).toLocaleString("ru-RU");
    }

    async function loadDonations() {
        const params = new URLSearchParams({ limit: PAGE_SIZE, offset });
        if (searchTerm) params.set("query", searchTerm);
        if (editionFilter) params.set("edition", editionFilter);

        const data = await api("/v1/admin/keys?" + params.toString());
        total = data.total;
        renderDonations(data.items || []);
        renderPager();
    }

    function renderDonations(items) {
        const body = $("donations");
        const empty = $("empty");
        body.innerHTML = "";

        if (!items.length) {
            empty.classList.remove("hidden");
            return;
        }
        empty.classList.add("hidden");

        for (const item of items) {
            const row = document.createElement("tr");
            row.innerHTML = `
                <td class="id" title="${esc(item.id)}">${esc(shortId(item.id))}</td>
                <td>${esc(item.email || "—")}</td>
                <td>${editionBadge(item.edition)}</td>
                <td class="mono">${esc(money(item.amountRub))}</td>
                <td>${esc(sourceLabel(item.source))}</td>
                <td>${esc(fmtDate(item.createdAt))}</td>
                <td class="actions"><button class="ghost" data-open="${esc(item.id)}">Открыть</button></td>`;
            body.appendChild(row);
        }
    }

    function renderPager() {
        const from = total === 0 ? 0 : offset + 1;
        const to = Math.min(offset + PAGE_SIZE, total);
        $("page-info").textContent = `Показано ${from}–${to} из ${total}`;
        $("prev").disabled = offset <= 0;
        $("next").disabled = offset + PAGE_SIZE >= total;
    }

    async function loadAll() {
        await Promise.all([loadStats(), loadDonations()]);
    }

    async function openDetail(id) {
        $("detail-body").innerHTML = '<p class="muted">Загрузка…</p>';
        openModal("detail-modal");
        try {
            const data = await api("/v1/admin/keys/" + encodeURIComponent(id));
            renderDetail(data);
        } catch (error) {
            handleError(error);
            closeModal("detail-modal");
        }
    }

    function renderDetail(data) {
        const donation = data.donation || {};
        $("detail-id").textContent = donation.id || "";

        const audit = (data.audit || []).map((entry) => `
            <li>
                <span><strong>${esc(entry.action)}</strong>${entry.details ? " · " + esc(entry.details) : ""}</span>
                <span class="when">${esc(fmtDate(entry.at))}</span>
            </li>`).join("");

        $("detail-body").innerHTML = `
            <div class="detail-grid">
                <div class="field"><span>Редакция</span>${editionBadge(donation.edition)}</div>
                <div class="field"><span>Email</span>${esc(donation.email || "—")}</div>
                <div class="field"><span>Сумма</span>${esc(money(donation.amountRub))}</div>
                <div class="field"><span>Источник</span>${esc(sourceLabel(donation.source))}</div>
                <div class="field"><span>Платёж</span>${esc(donation.paymentId || "—")}</div>
                <div class="field"><span>Выдан</span>${esc(fmtDate(donation.createdAt))}</div>
            </div>
            <section>
                <h3>Аудит</h3>
                ${audit ? `<ul class="audit-list">${audit}</ul>` : '<p class="muted">Записей нет.</p>'}
            </section>`;
    }

    async function issueKey(event) {
        event.preventDefault();
        const email = $("issue-email").value.trim();
        const edition = $("issue-edition").value;
        const amountRaw = $("issue-amount").value.trim();
        const amountRub = amountRaw === "" ? null : Number(amountRaw);
        const errorEl = $("issue-error");
        errorEl.classList.add("hidden");

        try {
            const result = await api("/v1/admin/keys", {
                method: "POST",
                body: JSON.stringify({ email, edition, amountRub }),
            });
            lastKey = result.key;
            $("issued-key").textContent = result.key;
            closeModal("issue-modal");
            openModal("key-modal");
            $("issue-form").reset();
            await Promise.all([loadStats(), loadDonations()]);
        } catch (error) {
            if (error.status === 401) { handleError(error); return; }
            errorEl.textContent = error.message;
            errorEl.classList.remove("hidden");
        }
    }

    function bind() {
        $("login-form").addEventListener("submit", async (event) => {
            event.preventDefault();
            token = $("token").value.trim();
            if (!token) return;
            $("login-error").classList.add("hidden");
            try {
                await loadStats();
                sessionStorage.setItem(TOKEN_KEY, token);
                $("token").value = "";
                showApp();
            } catch (error) {
                if (error.status === 401) {
                    token = "";
                    $("login-error").textContent = "Неверный токен администратора.";
                    $("login-error").classList.remove("hidden");
                } else {
                    $("login-error").textContent = error.message || "Сервер недоступен.";
                    $("login-error").classList.remove("hidden");
                }
            }
        });

        $("logout").addEventListener("click", () => {
            token = "";
            sessionStorage.removeItem(TOKEN_KEY);
            showLogin();
        });

        $("refresh").addEventListener("click", () => loadAll().catch(handleError));
        $("search").addEventListener("input", (event) => {
            clearTimeout(searchTimer);
            searchTimer = setTimeout(() => {
                searchTerm = event.target.value.trim();
                offset = 0;
                loadDonations().catch(handleError);
            }, 250);
        });
        $("edition-filter").addEventListener("change", (event) => {
            editionFilter = event.target.value;
            offset = 0;
            loadDonations().catch(handleError);
        });
        $("prev").addEventListener("click", () => {
            offset = Math.max(0, offset - PAGE_SIZE);
            loadDonations().catch(handleError);
        });
        $("next").addEventListener("click", () => {
            offset += PAGE_SIZE;
            loadDonations().catch(handleError);
        });

        $("issue-open").addEventListener("click", () => {
            $("issue-error").classList.add("hidden");
            openModal("issue-modal");
            $("issue-email").focus();
        });
        $("issue-form").addEventListener("submit", issueKey);

        $("donations").addEventListener("click", (event) => {
            const button = event.target.closest("[data-open]");
            if (button) openDetail(button.dataset.open);
        });

        $("copy-key").addEventListener("click", async () => {
            try {
                await navigator.clipboard.writeText(lastKey);
                toast("Ключ скопирован.", "ok");
            } catch {
                toast("Не удалось скопировать — выделите ключ вручную.", "bad");
            }
        });

        document.querySelectorAll("[data-close]").forEach((button) => {
            button.addEventListener("click", () => closeModal(button.dataset.close));
        });
        document.querySelectorAll(".modal").forEach((modal) => {
            modal.addEventListener("mousedown", (event) => {
                if (event.target === modal) modal.classList.add("hidden");
            });
        });
        document.addEventListener("keydown", (event) => {
            if (event.key === "Escape")
                document.querySelectorAll(".modal").forEach((modal) => modal.classList.add("hidden"));
        });
    }

    bind();
    checkHealth();
    if (token) showApp();
    else showLogin();
})();
