(function () {
  const TOKEN_KEY = "rose_messenger_token_v1";
  const state = {
    token: window.localStorage.getItem(TOKEN_KEY) || "",
    authMode: "login",
    bootstrap: null,
    conversation: null,
    groupId: null,
    editingMessageId: null,
    pollingId: 0,
    refreshLock: false,
    mediaRecorder: null,
    mediaStream: null,
    mediaChunks: [],
    recordingStartedAt: 0,
    recordingBusy: false
  };
  const dom = {};

  document.addEventListener("DOMContentLoaded", init);

  function init() {
    cacheDom();
    bindEvents();
    bootstrapSession();
    render();
  }

  function cacheDom() {
    dom.body = document.body;
    dom.authScreen = document.getElementById("authScreen");
    dom.appShell = document.getElementById("appShell");
    dom.loginTabButton = document.getElementById("loginTabButton");
    dom.registerTabButton = document.getElementById("registerTabButton");
    dom.loginForm = document.getElementById("loginForm");
    dom.registerForm = document.getElementById("registerForm");
    dom.loginMessage = document.getElementById("loginMessage");
    dom.registerMessage = document.getElementById("registerMessage");
    dom.profileCard = document.getElementById("profileCard");
    dom.themeButton = document.getElementById("themeButton");
    dom.logoutButton = document.getElementById("logoutButton");
    dom.avatarInput = document.getElementById("avatarInput");
    dom.avatarMessage = document.getElementById("avatarMessage");
    dom.memberCount = document.getElementById("memberCount");
    dom.membersList = document.getElementById("membersList");
    dom.groupHeader = document.getElementById("groupHeader");
    dom.messageList = document.getElementById("messageList");
    dom.editingBanner = document.getElementById("editingBanner");
    dom.editingText = document.getElementById("editingText");
    dom.cancelEditButton = document.getElementById("cancelEditButton");
    dom.uploadBanner = document.getElementById("uploadBanner");
    dom.recordingStatus = document.getElementById("recordingStatus");
    dom.composerForm = document.getElementById("composerForm");
    dom.messageInput = document.getElementById("messageInput");
    dom.imageInput = document.getElementById("imageInput");
    dom.cameraInput = document.getElementById("cameraInput");
    dom.documentInput = document.getElementById("documentInput");
    dom.recordButton = document.getElementById("recordButton");
    dom.sendButton = document.getElementById("sendButton");
    dom.sendButtonLabel = dom.sendButton.querySelector("span");
    dom.toastStack = document.getElementById("toastStack");
  }

  function bindEvents() {
    dom.loginTabButton.addEventListener("click", function () {
      state.authMode = "login";
      renderAuth();
    });

    dom.registerTabButton.addEventListener("click", function () {
      state.authMode = "register";
      renderAuth();
    });

    dom.loginForm.addEventListener("submit", async function (event) {
      event.preventDefault();
      clearMessage(dom.loginMessage);
      try {
        const payload = await apiFetch("/api/auth/login", {
          method: "POST",
          body: {
            identifier: dom.loginForm.identifier.value,
            password: dom.loginForm.password.value
          }
        });
        dom.loginForm.reset();
        handleAuthSuccess(payload);
      } catch (error) {
        setMessage(dom.loginMessage, error.message, "error");
      }
    });

    dom.registerForm.addEventListener("submit", async function (event) {
      event.preventDefault();
      clearMessage(dom.registerMessage);
      try {
        const payload = await apiFetch("/api/auth/register", {
          method: "POST",
          body: {
            displayName: dom.registerForm.displayName.value,
            username: dom.registerForm.username.value,
            email: dom.registerForm.email.value,
            password: dom.registerForm.password.value
          }
        });
        dom.registerForm.reset();
        handleAuthSuccess(payload);
      } catch (error) {
        setMessage(dom.registerMessage, error.message, "error");
      }
    });

    dom.themeButton.addEventListener("click", toggleTheme);
    dom.logoutButton.addEventListener("click", logout);

    dom.avatarInput.addEventListener("change", async function () {
      if (!dom.avatarInput.files || !dom.avatarInput.files[0]) {
        return;
      }
      clearMessage(dom.avatarMessage);
      try {
        const formData = new FormData();
        formData.append("file", dom.avatarInput.files[0]);
        const updated = await apiFetch("/api/profile/avatar", {
          method: "POST",
          body: formData,
          isFormData: true
        });
        applySelfUpdate(updated);
        await refreshEverything();
        setMessage(dom.avatarMessage, "Foto actualizada.", "success");
      } catch (error) {
        setMessage(dom.avatarMessage, error.message, "error");
      } finally {
        dom.avatarInput.value = "";
      }
    });

    dom.composerForm.addEventListener("submit", async function (event) {
      event.preventDefault();
      await sendTextMessage();
    });

    dom.messageInput.addEventListener("input", autoResizeComposer);
    dom.messageInput.addEventListener("keydown", function (event) {
      if (event.key === "Enter" && !event.shiftKey) {
        event.preventDefault();
        dom.composerForm.requestSubmit();
      }
    });

    dom.cancelEditButton.addEventListener("click", function () {
      state.editingMessageId = null;
      dom.messageInput.value = "";
      renderComposerState();
    });

    dom.messageList.addEventListener("click", async function (event) {
      const action = event.target.closest("[data-message-action]");
      if (!action) {
        return;
      }

      const messageId = Number(action.getAttribute("data-message-id"));
      const type = action.getAttribute("data-message-action");
      const message = state.conversation && state.conversation.messages.find(function (item) { return item.id === messageId; });
      if (!message) {
        return;
      }

      if (type === "edit") {
        state.editingMessageId = message.id;
        dom.messageInput.value = message.text;
        autoResizeComposer();
        renderComposerState();
        dom.messageInput.focus();
        return;
      }

      if (type === "delete" && window.confirm("Quieres borrar este mensaje?")) {
        try {
          await apiFetch("/api/messages/" + message.id, { method: "DELETE" });
          state.editingMessageId = null;
          dom.messageInput.value = "";
          showToast("Mensaje eliminado.", "success");
          await refreshEverything();
        } catch (error) {
          showToast(error.message, "error");
        }
      }
    });

    dom.imageInput.addEventListener("change", function () {
      uploadSharedFile(dom.imageInput.files && dom.imageInput.files[0]);
    });

    dom.cameraInput.addEventListener("change", function () {
      uploadSharedFile(dom.cameraInput.files && dom.cameraInput.files[0]);
    });

    dom.documentInput.addEventListener("change", function () {
      uploadSharedFile(dom.documentInput.files && dom.documentInput.files[0]);
    });

    dom.recordButton.addEventListener("click", function () {
      if (state.mediaRecorder && state.mediaRecorder.state === "recording") {
        stopRecording();
      } else {
        startRecording();
      }
    });
  }

  async function bootstrapSession() {
    if (!state.token) {
      render();
      return;
    }

    try {
      const bootstrap = await apiFetch("/api/bootstrap");
      applyBootstrap(bootstrap);
      await loadConversation();
      startPolling();
    } catch (error) {
      clearSession(true);
    }
  }

  function applyBootstrap(bootstrap) {
    state.bootstrap = bootstrap;
    state.groupId = bootstrap && bootstrap.conversations && bootstrap.conversations[0]
      ? bootstrap.conversations[0].id
      : null;
    render();
  }

  async function loadConversation() {
    if (!state.groupId || !state.token) {
      state.conversation = null;
      renderConversation();
      return;
    }
    try {
      state.conversation = await apiFetch("/api/conversations/" + state.groupId);
      renderConversation();
    } catch (error) {
      showToast(error.message, "error");
    }
  }

  async function refreshEverything() {
    const bootstrap = await apiFetch("/api/bootstrap");
    applyBootstrap(bootstrap);
    await loadConversation();
  }

  function handleAuthSuccess(payload) {
    state.token = payload.token;
    window.localStorage.setItem(TOKEN_KEY, state.token);
    state.editingMessageId = null;
    dom.messageInput.value = "";
    applyBootstrap(payload.bootstrap);
    loadConversation();
    startPolling();
    showToast("Bienvenido a Rose Messenger.", "success");
  }

  async function sendTextMessage() {
    const text = dom.messageInput.value.trim();
    if (!state.groupId) {
      return;
    }
    if (!text && !state.editingMessageId) {
      showToast("Escribe algo antes de enviar.", "error");
      return;
    }

    try {
      if (state.editingMessageId) {
        await apiFetch("/api/messages/" + state.editingMessageId, {
          method: "PATCH",
          body: { text: dom.messageInput.value }
        });
        showToast("Mensaje editado.", "success");
      } else {
        await apiFetch("/api/messages", {
          method: "POST",
          body: {
            conversationId: state.groupId,
            contactId: null,
            type: "text",
            text: dom.messageInput.value,
            mediaUrl: null,
            durationSeconds: null
          }
        });
      }
      state.editingMessageId = null;
      dom.messageInput.value = "";
      autoResizeComposer();
      await refreshEverything();
    } catch (error) {
      showToast(error.message, "error");
    }
  }

  async function uploadSharedFile(file) {
    if (!file || !state.groupId) {
      return;
    }
    setBanner(dom.uploadBanner, "Subiendo " + file.name + "...");
    try {
      const formData = new FormData();
      formData.append("file", file);
      const uploaded = await apiFetch("/api/media/file", {
        method: "POST",
        body: formData,
        isFormData: true
      });
      await apiFetch("/api/messages", {
        method: "POST",
        body: {
          conversationId: state.groupId,
          contactId: null,
          type: uploaded.type,
          text: uploaded.fileName,
          mediaUrl: uploaded.url,
          durationSeconds: null
        }
      });
      showToast("Archivo compartido.", "success");
      await refreshEverything();
    } catch (error) {
      showToast(error.message, "error");
    } finally {
      clearBanner(dom.uploadBanner);
      dom.imageInput.value = "";
      dom.cameraInput.value = "";
      dom.documentInput.value = "";
    }
  }

  async function toggleTheme() {
    const me = getMe();
    if (!me) {
      return;
    }
    try {
      const nextTheme = me.theme === "light" ? "rose" : "light";
      const updated = await apiFetch("/api/profile", {
        method: "PATCH",
        body: {
          displayName: me.displayName,
          bio: me.bio || "",
          theme: nextTheme === "rose" ? "dark" : "light"
        }
      });
      applySelfUpdate(updated);
      showToast("Tema actualizado.", "success");
    } catch (error) {
      showToast(error.message, "error");
    }
  }

  async function startRecording() {
    if (!navigator.mediaDevices || !window.MediaRecorder) {
      showToast("Tu navegador no soporta audios.", "error");
      return;
    }
    try {
      state.mediaStream = await navigator.mediaDevices.getUserMedia({ audio: true });
      state.mediaChunks = [];
      state.recordingStartedAt = Date.now();
      state.mediaRecorder = new MediaRecorder(state.mediaStream);
      state.mediaRecorder.addEventListener("dataavailable", function (event) {
        if (event.data && event.data.size > 0) {
          state.mediaChunks.push(event.data);
        }
      });
      state.mediaRecorder.addEventListener("stop", uploadAudioNote);
      state.mediaRecorder.start();
      renderRecordingStatus("Grabando audio...");
    } catch (error) {
      showToast("No pude abrir el microfono.", "error");
    }
  }

  function stopRecording(silent) {
    if (state.mediaRecorder && state.mediaRecorder.state === "recording") {
      state.mediaRecorder.stop();
    }
    if (state.mediaStream) {
      state.mediaStream.getTracks().forEach(function (track) { track.stop(); });
      state.mediaStream = null;
    }
    if (!silent && !state.recordingBusy) {
      renderRecordingStatus("Procesando audio...");
    }
  }

  async function uploadAudioNote() {
    if (!state.mediaChunks.length || !state.groupId) {
      clearBanner(dom.recordingStatus);
      return;
    }
    state.recordingBusy = true;
    renderRecordingStatus("Subiendo audio...");
    try {
      const blob = new Blob(state.mediaChunks, { type: "audio/webm" });
      const formData = new FormData();
      formData.append("file", blob, "audio.webm");
      formData.append("durationSeconds", String(Math.max(1, Math.round((Date.now() - state.recordingStartedAt) / 1000))));
      const uploaded = await apiFetch("/api/media/audio", {
        method: "POST",
        body: formData,
        isFormData: true
      });
      await apiFetch("/api/messages", {
        method: "POST",
        body: {
          conversationId: state.groupId,
          contactId: null,
          type: "audio",
          text: "Audio",
          mediaUrl: uploaded.url,
          durationSeconds: uploaded.durationSeconds
        }
      });
      showToast("Audio enviado.", "success");
      await refreshEverything();
    } catch (error) {
      showToast(error.message, "error");
    } finally {
      state.recordingBusy = false;
      state.mediaRecorder = null;
      state.mediaChunks = [];
      clearBanner(dom.recordingStatus);
    }
  }

  function render() {
    dom.authScreen.classList.toggle("hidden", Boolean(state.token));
    dom.appShell.classList.toggle("hidden", !state.token);
    renderAuth();
    renderProfile();
    renderMembers();
    renderConversation();
  }

  function renderAuth() {
    const isLogin = state.authMode === "login";
    dom.loginTabButton.classList.toggle("active", isLogin);
    dom.registerTabButton.classList.toggle("active", !isLogin);
    dom.loginForm.classList.toggle("hidden", !isLogin);
    dom.registerForm.classList.toggle("hidden", isLogin);
  }

  function renderProfile() {
    const me = getMe();
    if (!me) {
      dom.profileCard.innerHTML = "";
      return;
    }
    dom.body.setAttribute("data-theme", me.theme === "light" ? "light" : "rose");
    dom.profileCard.innerHTML =
      avatarMarkup(me, false) +
      "<div><strong>" + escapeHtml(me.displayName) + "</strong><div class=\"profile-meta\">@" + escapeHtml(me.username) + "</div></div>";
  }

  function renderMembers() {
    const me = getMe();
    const contacts = getMembers();
    const everyone = me ? [me].concat(contacts) : contacts;
    dom.memberCount.textContent = String(everyone.length);
    if (!everyone.length) {
      dom.membersList.innerHTML = "<div class=\"member-row\"><div class=\"member-meta\">Todavia no hay personas en el grupo.</div></div>";
      return;
    }

    dom.membersList.innerHTML = everyone.map(function (member) {
      const selfLabel = me && member.id === me.id ? " (tu)" : "";
      const status = member.statusLabel || "En el grupo";
      return "<div class=\"member-row\">" + avatarMarkup(member, true) +
        "<div class=\"member-meta\"><strong>" + escapeHtml(member.displayName + selfLabel) + "</strong><div>" + escapeHtml(status) + "</div></div></div>";
    }).join("");
  }

  function renderConversation() {
    if (!state.conversation) {
      dom.groupHeader.innerHTML = "<div class=\"group-copy\"><h3>Rose Messenger</h3><div class=\"message-subtle\">Cargando grupo...</div></div>";
      dom.messageList.innerHTML = "<div class=\"empty-state\"><h3>Cargando mensajes</h3></div>";
      renderComposerState();
      return;
    }

    dom.groupHeader.innerHTML =
      "<div class=\"group-copy\"><h3>" + escapeHtml(state.conversation.contact.displayName) + "</h3><div class=\"message-subtle\">" +
      escapeHtml(state.conversation.contact.bio || "Grupo compartido de pantalla completa") + "</div></div>" +
      "<span class=\"pill\">" + state.conversation.messages.length + " mensajes</span>";

    if (!state.conversation.messages.length) {
      dom.messageList.innerHTML = "<div class=\"empty-state\"><h3>El grupo esta listo</h3><p>Escribe el primer mensaje, manda una foto o sube un documento.</p></div>";
    } else {
      const me = getMe();
      dom.messageList.innerHTML = state.conversation.messages.map(function (message) {
        const self = me && message.senderId === me.id;
        const deleted = Boolean(message.deletedAt);
        const body = renderMessageBody(message, deleted);
        const note = message.editedAt && !deleted ? "<div class=\"message-subtle\">Editado</div>" : "";
        const actions = !deleted && (message.canEdit || message.canDelete)
          ? "<div class=\"message-actions\">" +
            (message.canEdit ? "<button class=\"message-action\" data-message-action=\"edit\" data-message-id=\"" + message.id + "\" type=\"button\">Editar</button>" : "") +
            (message.canDelete ? "<button class=\"message-action\" data-message-action=\"delete\" data-message-id=\"" + message.id + "\" type=\"button\">Borrar</button>" : "") +
            "</div>"
          : "";
        return "<div class=\"message-row " + (self ? "self" : "other") + "\"><div class=\"message-card\"><div class=\"message-top\"><strong>" +
          escapeHtml(self ? "Tu" : message.senderName) + "</strong><span class=\"message-subtle\">" +
          escapeHtml(formatClock(message.createdAt)) + "</span></div>" + body + note + actions + "</div></div>";
      }).join("");
      dom.messageList.scrollTop = dom.messageList.scrollHeight;
    }

    renderComposerState();
  }

  function renderMessageBody(message, deleted) {
    if (deleted) {
      return "<div class=\"message-body\"><em>Mensaje eliminado</em></div>";
    }
    if (message.type === "audio") {
      return "<div class=\"message-body\"><audio class=\"audio-player\" controls src=\"" + escapeHtml(message.mediaUrl || "") + "\"></audio></div>";
    }
    if (message.type === "image") {
      return "<div class=\"message-body\"><div>" + escapeHtml(message.text || "Imagen") + "</div><img src=\"" + escapeHtml(message.mediaUrl || "") + "\" alt=\"imagen\"></div>";
    }
    if (message.type === "file") {
      return "<div class=\"message-body\"><div>" + escapeHtml(message.text || "Documento") + "</div><a class=\"message-link\" href=\"" + escapeHtml(message.mediaUrl || "") + "\" target=\"_blank\" rel=\"noopener\">Abrir o descargar archivo</a></div>";
    }
    return "<div class=\"message-body\">" + escapeHtml(message.text).replace(/\n/g, "<br>") + "</div>";
  }

  function renderComposerState() {
    if (state.editingMessageId && state.conversation) {
      const message = state.conversation.messages.find(function (item) { return item.id === state.editingMessageId; });
      if (message) {
        dom.editingBanner.classList.remove("hidden");
        dom.editingText.textContent = truncate(message.text, 90);
        dom.sendButtonLabel.textContent = "Guardar";
        return;
      }
    }
    dom.editingBanner.classList.add("hidden");
    dom.editingText.textContent = "";
    dom.sendButtonLabel.textContent = "Enviar";
  }

  function renderRecordingStatus(text) {
    if (!text) {
      clearBanner(dom.recordingStatus);
      dom.recordButton.classList.remove("active");
      return;
    }
    setBanner(dom.recordingStatus, text);
    dom.recordButton.classList.add("active");
  }

  function setBanner(node, text) {
    node.textContent = text;
    node.classList.remove("hidden");
  }

  function clearBanner(node) {
    node.textContent = "";
    node.classList.add("hidden");
  }

  function startPolling() {
    stopPolling();
    state.pollingId = window.setInterval(async function () {
      if (!state.token || state.refreshLock) {
        return;
      }
      state.refreshLock = true;
      try {
        await refreshEverything();
      } catch (error) {
      } finally {
        state.refreshLock = false;
      }
    }, 2200);
  }

  function stopPolling() {
    if (state.pollingId) {
      window.clearInterval(state.pollingId);
      state.pollingId = 0;
    }
  }

  async function logout() {
    try {
      await apiFetch("/api/auth/logout", { method: "POST" });
    } catch (error) {
    }
    clearSession();
  }

  function clearSession(silent) {
    state.token = "";
    state.bootstrap = null;
    state.conversation = null;
    state.groupId = null;
    state.editingMessageId = null;
    stopPolling();
    stopRecording(true);
    window.localStorage.removeItem(TOKEN_KEY);
    render();
    if (!silent) {
      showToast("Sesion cerrada.", "success");
    }
  }

  function applySelfUpdate(updated) {
    if (!state.bootstrap) {
      return;
    }
    state.bootstrap.me = updated;
    renderProfile();
  }

  async function apiFetch(url, options) {
    const config = options || {};
    const headers = config.isFormData ? {} : { "Content-Type": "application/json" };
    if (state.token) {
      headers.Authorization = "Bearer " + state.token;
    }
    const response = await fetch(url, {
      method: config.method || "GET",
      headers: headers,
      body: config.isFormData ? config.body : (config.body ? JSON.stringify(config.body) : undefined)
    });
    const data = await response.json().catch(function () { return {}; });
    if (!response.ok) {
      if (response.status === 401) {
        clearSession(true);
      }
      throw new Error(data.error || "Error en la solicitud.");
    }
    return data;
  }

  function getMe() {
    return state.bootstrap ? state.bootstrap.me : null;
  }

  function getMembers() {
    return state.bootstrap ? state.bootstrap.contacts : [];
  }

  function autoResizeComposer() {
    dom.messageInput.style.height = "auto";
    dom.messageInput.style.height = Math.min(dom.messageInput.scrollHeight, 180) + "px";
  }

  function avatarMarkup(entity, small) {
    const className = small ? "avatar small" : "avatar";
    const initials = firstLetters(entity.displayName || entity.username || "RS");
    if (entity.avatarUrl) {
      return "<div class=\"" + className + "\"><img src=\"" + escapeHtml(entity.avatarUrl) + "\" alt=\"avatar\"></div>";
    }
    return "<div class=\"" + className + "\">" + escapeHtml(initials) + "</div>";
  }

  function showToast(message, type) {
    const toast = document.createElement("div");
    toast.className = "toast" + (type ? " " + type : "");
    toast.textContent = message;
    dom.toastStack.appendChild(toast);
    window.setTimeout(function () { toast.remove(); }, 3600);
  }

  function setMessage(node, text, type) {
    node.textContent = text || "";
    node.className = "form-message " + (type || "");
  }

  function clearMessage(node) {
    node.textContent = "";
    node.className = "form-message";
  }

  function firstLetters(value) {
    return String(value || "")
      .trim()
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map(function (part) { return part.charAt(0).toUpperCase(); })
      .join("") || "RS";
  }

  function truncate(value, limit) {
    const text = String(value || "");
    return text.length <= limit ? text : text.slice(0, limit - 3) + "...";
  }

  function formatClock(value) {
    return new Date(value).toLocaleTimeString("es-GT", { hour: "2-digit", minute: "2-digit" });
  }

  function escapeHtml(value) {
    return String(value || "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }
})();
