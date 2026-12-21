/* Live queue tracker. Data comes from GET /api/queue/{ticketId} and is refreshed by SignalR pushes. */
(function () {
  function setText(root, field, value) {
    root.querySelectorAll('[data-f="' + field + '"]').forEach((el) => { el.textContent = value; });
  }

  function render(root, t) {
    setText(root, "ticketNumber", t.ticketNumber);
    setText(root, "serviceName", t.serviceName);
    setText(root, "scheduled", t.scheduledTime);
    setText(root, "ahead", t.status === "Waiting" || t.status === "Confirmed" ? t.customersAhead : "-");
    setText(root, "serving", t.nowServing && t.nowServing.length ? t.nowServing.join(", ") : "None");
    setText(root, "wait", t.noCountersAvailable ? "Unavailable" : (t.estimatedWaitMinutes != null && !t.isFinished ? "about " + t.estimatedWaitMinutes + " min" : "-"));
    setText(root, "estTime", t.estimatedServiceTime ? t.estimatedServiceTime : "-");
    setText(root, "advice", t.arrivalMessage || "");
    setText(root, "updated", t.lastUpdated);
    setText(root, "counter", t.counterNumber ? "Counter " + t.counterNumber : "");

    const badge = root.querySelector('[data-f="statusBadge"]');
    if (badge) { badge.textContent = t.status.replace(/([a-z])([A-Z])/g, "$1 $2"); badge.className = "status-badge status-" + t.status; }

    const delay = root.querySelector('[data-f="delay"]');
    if (delay) {
      delay.classList.toggle("d-none", !(t.branchDelayMinutes > 0 && !t.isFinished));
      delay.textContent = "The branch is running about " + t.branchDelayMinutes + " minutes behind schedule.";
    }

    const adviceBox = root.querySelector('[data-f="adviceBox"]');
    if (adviceBox) adviceBox.classList.toggle("d-none", !t.arrivalMessage);

    const checkIn = root.querySelector('[data-f="checkIn"]');
    if (checkIn) checkIn.classList.toggle("d-none", !t.canCheckIn);

    const called = root.querySelector('[data-f="called"]');
    if (called) called.classList.toggle("d-none", t.status !== "Called");

    root.querySelectorAll(".skeleton").forEach((el) => el.classList.remove("skeleton"));
    root.classList.remove("loading");
  }

  async function load(root) {
    const id = root.dataset.ticketId;
    try {
      const r = await qflow.api("/api/queue/" + id);
      if (r.ok) render(root, await r.json());
    } catch (e) { /* will retry on reconnect */ }
  }

  document.addEventListener("DOMContentLoaded", () => {
    document.querySelectorAll("[data-tracker]").forEach((root) => {
      load(root);
      const id = parseInt(root.dataset.ticketId, 10);
      document.addEventListener("qflow:tracker", (e) => { if (e.detail.ticketId === id) render(root, e.detail); });
      // A notification can mean the ticket finished (it then drops out of the active push list), so re-fetch.
      document.addEventListener("qflow:notification", () => load(root));
      document.addEventListener("qflow:resync", () => load(root));
      // Fallback refresh so the "last updated" time and estimates stay fresh even if a push is missed.
      setInterval(() => load(root), 60000);
    });
  });
})();
