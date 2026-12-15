const state = {
  apiUrl: "http://localhost:5001",
  selectedTicketId: null,
  hubConnection: null,
  seenEventIds: new Set(),
  currentUserSubscription: "user-01"
};

const els = {
  activeUserId: document.getElementById("activeUserId"),
  monitorAllToggle: document.getElementById("monitorAllToggle"),
  applySubscriptionBtn: document.getElementById("applySubscriptionBtn"),
  signalrBadge: document.getElementById("signalrBadge"),

  createTicketForm: document.getElementById("createTicketForm"),
  formUserId: document.getElementById("formUserId"),
  formSenderName: document.getElementById("formSenderName"),
  formTitle: document.getElementById("formTitle"),
  formPriority: document.getElementById("formPriority"),
  formDescription: document.getElementById("formDescription"),
  createFeedback: document.getElementById("createFeedback"),

  realtimeFeed: document.getElementById("realtimeFeed"),
  clearFeedBtn: document.getElementById("clearFeedBtn"),

  filterStatus: document.getElementById("filterStatus"),
  filterPriority: document.getElementById("filterPriority"),
  onlyMyUserToggle: document.getElementById("onlyMyUserToggle"),
  refreshTicketsBtn: document.getElementById("refreshTicketsBtn"),
  ticketList: document.getElementById("ticketList"),

  ticketDetailEmpty: document.getElementById("ticketDetailEmpty"),
  ticketDetailContent: document.getElementById("ticketDetailContent"),
  detailTitle: document.getElementById("detailTitle"),
  detailStatusBadge: document.getElementById("detailStatusBadge"),
  detailId: document.getElementById("detailId"),
  detailCorrelation: document.getElementById("detailCorrelation"),
  detailSender: document.getElementById("detailSender"),
  detailUserId: document.getElementById("detailUserId"),
  detailPriority: document.getElementById("detailPriority"),
  detailAssignee: document.getElementById("detailAssignee"),
  detailUpdatedAt: document.getElementById("detailUpdatedAt"),
  detailDescription: document.getElementById("detailDescription"),

  updateStatusForm: document.getElementById("updateStatusForm"),
  updateStatusSelect: document.getElementById("updateStatusSelect"),
  updateAssigneeInput: document.getElementById("updateAssigneeInput"),
  updateChangedByInput: document.getElementById("updateChangedByInput"),
  updateNoteInput: document.getElementById("updateNoteInput"),
  updateFeedback: document.getElementById("updateFeedback"),
  historyTimeline: document.getElementById("historyTimeline")
};

function escapeHtml(value) {
  const div = document.createElement("div");
  div.textContent = value ?? "";
  return div.innerHTML;
}

function formatTime(iso) {
  if (!iso) return "";
  return new Date(iso).toLocaleString("vi-VN");
}

function showFeedback(el, message, isError = false) {
  el.textContent = message;
  el.className = `feedback ${isError ? "err" : "ok"}`;
  el.classList.remove("hidden");
}

async function loadConfig() {
  try {
    const res = await fetch("/config");
    if (res.ok) {
      const data = await res.json();
      if (data.supportApiUrl) {
        state.apiUrl = data.supportApiUrl;
      }
    }
  } catch (err) {
    console.warn("Using default Support API URL:", state.apiUrl, err);
  }
}

async function startSignalR() {
  if (!window.signalR) {
    els.signalrBadge.textContent = "SignalR: Không tải được thư viện";
    return;
  }

  const connection = new signalR.HubConnectionBuilder()
    .withUrl(`${state.apiUrl}/hubs/tickets`)
    .withAutomaticReconnect([1000, 3000, 5000, 10000])
    .build();

  connection.on("ReceiveTicketNotification", async (notification) => {
    if (state.seenEventIds.has(notification.eventId)) {
      return;
    }
    state.seenEventIds.add(notification.eventId);

    appendRealtimeFeed(notification);
    await loadTickets();

    if (state.selectedTicketId === notification.ticketId) {
      await loadTicketDetail(notification.ticketId);
    }
  });

  connection.onreconnecting(() => {
    setSignalRStatus(false, "SignalR: Đang kết nối lại...");
  });

  connection.onreconnected(async () => {
    setSignalRStatus(true, "SignalR: Đã kết nối");
    await syncSubscriptions();
  });

  connection.onclose(() => {
    setSignalRStatus(false, "SignalR: Mất kết nối");
  });

  state.hubConnection = connection;

  try {
    await connection.start();
    setSignalRStatus(true, "SignalR: Đã kết nối");
    await syncSubscriptions();
  } catch (err) {
    setSignalRStatus(false, "SignalR: Chưa kết nối được");
    console.error("SignalR connection failed:", err);
  }
}

function setSignalRStatus(connected, text) {
  els.signalrBadge.textContent = text;
  els.signalrBadge.className = `status-pill ${connected ? "connected" : "disconnected"}`;
}

async function syncSubscriptions() {
  if (!state.hubConnection || state.hubConnection.state !== signalR.HubConnectionState.Connected) {
    return;
  }

  const nextUser = els.activeUserId.value.trim();
  if (state.currentUserSubscription && state.currentUserSubscription !== nextUser) {
    await state.hubConnection.invoke("LeaveUserGroup", state.currentUserSubscription);
  }

  if (nextUser) {
    await state.hubConnection.invoke("JoinUserGroup", nextUser);
    state.currentUserSubscription = nextUser;
  }

  if (els.monitorAllToggle.checked) {
    await state.hubConnection.invoke("JoinMonitors");
  }
}

function appendRealtimeFeed(n) {
  const empty = els.realtimeFeed.querySelector(".empty-state");
  if (empty) {
    empty.remove();
  }

  const item = document.createElement("div");
  item.className = "feed-item";
  item.innerHTML = `
    <div>
      <strong>${escapeHtml(n.eventType)}</strong> &bull;
      <span class="badge badge-${escapeHtml(n.newStatus)}">${escapeHtml(n.newStatus)}</span>
    </div>
    <div>Ticket: <strong>${escapeHtml(n.title)}</strong> (${escapeHtml(n.userId)})</div>
    <div>Xử lý: <strong>${escapeHtml(n.newAssignee || "Chưa gán")}</strong> &bull; ${escapeHtml(n.note)}</div>
    <div style="color:#64748b;font-size:0.75rem;">${escapeHtml(formatTime(n.occurredAt))} &bull; Corr: <code>${escapeHtml(n.correlationId)}</code></div>
  `;

  item.addEventListener("click", () => selectTicket(n.ticketId));
  els.realtimeFeed.prepend(item);
}

async function loadTickets() {
  let url;
  if (els.onlyMyUserToggle.checked && els.activeUserId.value.trim()) {
    const userId = encodeURIComponent(els.activeUserId.value.trim());
    url = `${state.apiUrl}/users/${userId}/tickets`;
  } else {
    const params = new URLSearchParams();
    if (els.filterStatus.value) params.set("status", els.filterStatus.value);
    if (els.filterPriority.value) params.set("priority", els.filterPriority.value);
    const qs = params.toString();
    url = `${state.apiUrl}/tickets${qs ? "?" + qs : ""}`;
  }

  try {
    const res = await fetch(url);
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const tickets = await res.json();
    renderTicketList(tickets);
  } catch (err) {
    els.ticketList.innerHTML = `<div class="empty-state">Không tải được danh sách ticket (${escapeHtml(err.message)}).</div>`;
  }
}

function renderTicketList(tickets) {
  if (!tickets.length) {
    els.ticketList.innerHTML = `<div class="empty-state">Chưa có yêu cầu hỗ trợ nào phù hợp.</div>`;
    return;
  }

  els.ticketList.innerHTML = "";
  for (const t of tickets) {
    const div = document.createElement("div");
    div.className = `ticket-item ${t.id === state.selectedTicketId ? "active" : ""}`;
    div.innerHTML = `
      <div class="ticket-item-top">
        <div class="ticket-item-title">${escapeHtml(t.title)}</div>
        <span class="badge badge-${escapeHtml(t.status)}">${escapeHtml(t.status)}</span>
      </div>
      <div class="ticket-item-meta">
        <span>User: <strong>${escapeHtml(t.senderName)}</strong> (${escapeHtml(t.userId)})</span>
        <span class="priority-${escapeHtml(t.priority)}">${escapeHtml(t.priority)}</span>
        <span>Xử lý: <strong>${escapeHtml(t.assignedTo || "Đang chờ Worker...")}</strong></span>
        <span>${escapeHtml(formatTime(t.createdAt))}</span>
      </div>
    `;
    div.addEventListener("click", () => selectTicket(t.id));
    els.ticketList.appendChild(div);
  }
}

async function selectTicket(ticketId) {
  state.selectedTicketId = ticketId;
  if (state.hubConnection && state.hubConnection.state === signalR.HubConnectionState.Connected) {
    await state.hubConnection.invoke("JoinTicketGroup", ticketId);
  }
  await Promise.all([loadTicketDetail(ticketId), loadTickets()]);
}

async function loadTicketDetail(ticketId) {
  try {
    const res = await fetch(`${state.apiUrl}/tickets/${ticketId}`);
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const ticket = await res.json();

    els.ticketDetailEmpty.classList.add("hidden");
    els.ticketDetailContent.classList.remove("hidden");

    els.detailTitle.textContent = ticket.title;
    els.detailStatusBadge.textContent = ticket.status;
    els.detailStatusBadge.className = `badge badge-${ticket.status}`;
    els.detailId.textContent = ticket.id;
    els.detailCorrelation.textContent = ticket.correlationId;
    els.detailSender.textContent = ticket.senderName;
    els.detailUserId.textContent = ticket.userId;
    els.detailPriority.textContent = ticket.priority;
    els.detailAssignee.textContent = ticket.assignedTo || "Chưa gán";
    els.detailUpdatedAt.textContent = formatTime(ticket.updatedAt);
    els.detailDescription.textContent = ticket.description;

    if (ticket.status !== "New") {
      els.updateStatusSelect.value = ticket.status === "Assigned" ? "InProgress" : ticket.status;
    }
    els.updateAssigneeInput.value = ticket.assignedTo || "";

    renderHistory(ticket.histories || []);
  } catch (err) {
    showFeedback(els.updateFeedback, `Không tải được chi tiết: ${err.message}`, true);
  }
}

function renderHistory(histories) {
  if (!histories.length) {
    els.historyTimeline.innerHTML = `<div class="empty-state">Chưa có lịch sử thay đổi.</div>`;
    return;
  }

  els.historyTimeline.innerHTML = "";
  for (const h of histories) {
    const item = document.createElement("div");
    item.className = "timeline-item";
    const statusText = h.previousStatus ? `${h.previousStatus} → ${h.newStatus}` : h.newStatus;
    const assigneeText = h.newAssignee ? ` | Xử lý: ${h.newAssignee}` : "";
    item.innerHTML = `
      <div class="timeline-item-head">
        <span>${escapeHtml(statusText)}${escapeHtml(assigneeText)}</span>
        <span>${escapeHtml(formatTime(h.changedAt))}</span>
      </div>
      <div>${escapeHtml(h.note)}</div>
      <div style="color:#64748b;font-size:0.75rem;">Bởi: ${escapeHtml(h.changedBy)} &bull; Corr: <code>${escapeHtml(h.correlationId)}</code></div>
    `;
    els.historyTimeline.appendChild(item);
  }
}

els.createTicketForm.addEventListener("submit", async (e) => {
  e.preventDefault();
  els.createFeedback.classList.add("hidden");

  const payload = {
    userId: els.formUserId.value.trim(),
    senderName: els.formSenderName.value.trim(),
    title: els.formTitle.value.trim() || null,
    description: els.formDescription.value.trim(),
    priority: els.formPriority.value
  };

  try {
    const res = await fetch(`${state.apiUrl}/tickets`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    });
    const data = await res.json();
    if (!res.ok) {
      throw new Error(data.error || `HTTP ${res.status}`);
    }

    showFeedback(els.createFeedback, `Đã tạo ticket ${data.id.slice(0, 8)}... (trạng thái New, đang chờ Worker phân công).`);
    els.formTitle.value = "";
    els.formDescription.value = "";
    await selectTicket(data.id);
  } catch (err) {
    showFeedback(els.createFeedback, `Lỗi tạo yêu cầu: ${err.message}`, true);
  }
});

els.updateStatusForm.addEventListener("submit", async (e) => {
  e.preventDefault();
  if (!state.selectedTicketId) return;
  els.updateFeedback.classList.add("hidden");

  const payload = {
    status: els.updateStatusSelect.value,
    assignedTo: els.updateAssigneeInput.value.trim() || null,
    changedBy: els.updateChangedByInput.value.trim() || "SupportAgent",
    note: els.updateNoteInput.value.trim() || null
  };

  try {
    const res = await fetch(`${state.apiUrl}/tickets/${state.selectedTicketId}/status`, {
      method: "PATCH",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    });
    const data = await res.json();
    if (!res.ok) {
      throw new Error(data.error || `HTTP ${res.status}`);
    }

    showFeedback(els.updateFeedback, `Đã cập nhật trạng thái thành ${data.status}.`);
    els.updateNoteInput.value = "";
    await loadTicketDetail(state.selectedTicketId);
    await loadTickets();
  } catch (err) {
    showFeedback(els.updateFeedback, `Lỗi cập nhật: ${err.message}`, true);
  }
});

document.querySelectorAll(".btn-chip[data-preset]").forEach((btn) => {
  btn.addEventListener("click", () => {
    const preset = btn.getAttribute("data-preset");
    if (preset === "billing") {
      els.formTitle.value = "Lỗi thanh toán trùng hóa đơn";
      els.formPriority.value = "High";
      els.formDescription.value = "Khách hàng bị trừ tiền 2 lần khi thanh toán hóa đơn tháng 12, cần hoàn tiền giao dịch dư.";
    } else if (preset === "tech") {
      els.formTitle.value = "Không đăng nhập được hệ thống";
      els.formPriority.value = "Medium";
      els.formDescription.value = "API đăng nhập trả về lỗi 500 timeout khi bấm nút xác thực tài khoản.";
    } else if (preset === "critical") {
      els.formTitle.value = "Hệ thống sản xuất bị gián đoạn";
      els.formPriority.value = "Critical";
      els.formDescription.value = "Dịch vụ đặt hàng bị treo hoàn toàn, cần nhóm phản ứng nhanh kiểm tra ngay.";
    }
  });
});

els.applySubscriptionBtn.addEventListener("click", async () => {
  await syncSubscriptions();
  await loadTickets();
});

els.refreshTicketsBtn.addEventListener("click", loadTickets);
els.filterStatus.addEventListener("change", loadTickets);
els.filterPriority.addEventListener("change", loadTickets);
els.onlyMyUserToggle.addEventListener("change", loadTickets);
els.clearFeedBtn.addEventListener("click", () => {
  els.realtimeFeed.innerHTML = `<div class="empty-state">Chờ sự kiện từ Notification Service...</div>`;
});

(async function init() {
  await loadConfig();
  await Promise.all([loadTickets(), startSignalR()]);
})();
