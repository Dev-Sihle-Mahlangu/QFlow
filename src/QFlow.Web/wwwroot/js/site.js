/* QFlow shared client script: anti-forgery helper, toasts, live (SignalR) connection and notification badge. */
window.qflow = (function () {
  const isAuth = document.body.dataset.auth === "true";
  let connection = null;

  function token() {
    const input = document.querySelector('#af-form input[name="__RequestVerificationToken"]');
    return input ? input.value : "";
  }

  async function api(url, options) {
    const opts = Object.assign({ credentials: "same-origin" }, options || {});
    opts.headers = Object.assign({ "RequestVerificationToken": token() }, opts.headers || {});
    if (opts.body && typeof opts.body !== "string") {
      opts.body = JSON.stringify(opts.body);
      opts.headers["Content-Type"] = "application/json";
    }
    return fetch(url, opts);
  }

  function toast(message, kind) {
    let host = document.getElementById("toast-host");
    if (!host) {
      host = document.createElement("div");
      host.id = "toast-host";
      host.className = "toast-container position-fixed top-0 end-0 p-3";
      document.body.appendChild(host);
    }
    const el = document.createElement("div");
    el.className = "toast align-items-center border-0 text-bg-" + (kind || "dark");
    el.setAttribute("role", "status");
    el.innerHTML = '<div class="d-flex"><div class="toast-body"></div><button type="button" class="btn-close btn-close-white me-2 m-auto" data-bs-dismiss="toast" aria-label="Close"></button></div>';
    el.querySelector(".toast-body").textContent = message;
    host.appendChild(el);
    const t = new bootstrap.Toast(el, { delay: 7000 });
    t.show();
    el.addEventListener("hidden.bs.toast", () => el.remove());
  }

  function setBadge(count) {
    const badge = document.getElementById("notif-badge");
    if (!badge) return;
    badge.textContent = count > 99 ? "99+" : count;
    badge.style.display = count > 0 ? "inline-block" : "none";
  }

  async function refreshBadge() {
    if (!isAuth) return;
    try {
      const r = await api("/api/notifications/unread-count");
      if (r.ok) setBadge((await r.json()).count);
    } catch (e) { /* offline */ }
  }

  function setDot(state) {
    const dot = document.getElementById("live-dot");
    if (!dot) return;
    dot.className = "live-dot " + state;
    dot.title = state === "live" ? "Live updates connected" : state === "offline" ? "Live updates disconnected - reconnecting" : "Connecting...";
  }

  function connect() {
    if (!isAuth || !window.signalR) return;
    connection = new signalR.HubConnectionBuilder().withUrl("/hubs/queue").withAutomaticReconnect().build();

    connection.on("NotificationReceived", (n, unread) => {
      setBadge(unread);
      toast(n.message, "dark");
      document.dispatchEvent(new CustomEvent("qflow:notification", { detail: n }));
    });
    connection.on("QueueUpdated", (t) => document.dispatchEvent(new CustomEvent("qflow:tracker", { detail: t })));
    connection.on("BranchQueueChanged", () => document.dispatchEvent(new Event("qflow:branchqueue")));

    connection.onreconnecting(() => setDot("offline"));
    connection.onreconnected(() => {
      setDot("live");
      refreshBadge();
      // Messages may have been missed while disconnected, so pages re-fetch full state.
      document.dispatchEvent(new Event("qflow:resync"));
    });
    connection.onclose(() => setDot("offline"));

    setDot("");
    connection.start().then(() => { setDot("live"); refreshBadge(); }).catch(() => setDot("offline"));
  }

  document.addEventListener("DOMContentLoaded", () => {
    const toggle = document.getElementById("sidebar-toggle");
    const sidebar = document.getElementById("sidebar");
    if (toggle && sidebar) toggle.addEventListener("click", () => sidebar.classList.toggle("open"));

    // Disable submit buttons after click to avoid double submissions and show a loading state.
    document.querySelectorAll("form[data-loading]").forEach((form) => {
      form.addEventListener("submit", () => {
        const btn = form.querySelector('button[type="submit"]');
        if (btn) { btn.disabled = true; btn.dataset.text = btn.innerHTML; btn.innerHTML = '<span class="spinner-border spinner-border-sm me-1"></span>Please wait...'; }
      });
    });

    // Confirmation dialogs for destructive actions: <form data-confirm="Are you sure?">
    document.querySelectorAll("form[data-confirm]").forEach((form) => {
      form.addEventListener("submit", (e) => { if (!confirm(form.dataset.confirm)) e.preventDefault(); });
    });

    connect();
  });

  return { api, toast, token, refreshBadge };
})();
