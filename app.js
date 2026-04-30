(function () {
  const TOKEN_KEY = "rose_messenger_token_v2";
  const API_BASE = window.location.protocol === "file:" ? "http://127.0.0.1:5080" : "";
  const EMOJI_PACK = ["😀", "😂", "😍", "🥹", "🔥", "💖", "✨", "👍", "🎵", "😎", "🤍", "🎀"];
  const LETTERS_ONLY_REGEX = /^[\p{L} ]{2,80}$/u;
  const USERNAME_REGEX = /^[a-z][a-z0-9._-]{2,23}$/;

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
    recordingBusy: false,
    pickerOpen: false
  };

  const dom = {};

  document.addEventListener("DOMContentLoaded", init);

  function init() {
    cacheDom();
    renderEmojiPack();
    renderStickerPack([]);
    bindEvents();
    applyRestrictedInputRules();
    renderStaticHints();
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
    dom.serverHint = document.getElementById("serverHint");
    dom.profileCard = document.getElementById("profileCard");
    dom.themeButton = document.getElementById("themeButton");
    dom.logoutButton = document.getElementById("logoutButton");
    dom.avatarInput = document.getElementById("avatarInput");
    dom.avatarMessage = document.getElementById("avatarMessage");
    dom.profileForm = document.getElementById("profileForm");
    dom.profileNameInput = document.getElementById("profileNameInput");
    dom.profileBioInput = document.getElementById("profileBioInput");
    dom.profileMessage = document.getElementById("profileMessage");
    dom.deleteAccountButton = document.getElementById("deleteAccountButton");
    dom.memberCount = document.getElementById("memberCount");
    dom.membersList = document.getElementById("membersList");
    dom.groupHeader = document.getElementById("groupHeader");
    dom.messageList = document.getElementById("messageList");
    dom.editingBanner = document.getElementById("editingBanner");
    dom.editingText = document.getElementById("editingText");
    dom.cancelEditButton = document.getElementById("cancelEditButton");
    dom.uploadBanner = document.getElementById("uploadBanner");
    dom.recordingStatus = document.getElementById("recordingStatus");
    dom.pickerTray = document.getElementById("pickerTray");
    dom.emojiPanel = document.getElementById("emojiPanel");
    dom.stickerPanel = document.getElementById("stickerPanel");
    dom.emojiButton = document.getElementById("emojiButton");
    dom.stickerButton = document.getElementById("stickerButton");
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
        const values = formValues(dom.loginForm);
        const payload = await apiFetch("/api/auth/login", {
          method: "POST",
          body: {
            identifier: values.identifier,
            password: values.password
          }
        });
        dom.loginForm.reset();
        await handleAuthSuccess(payload);
      } catch (error) {
        setMessage(dom.loginMessage, error.message, "error");
      }
    });

    dom.registerForm.addEventListener("submit", async function (event) {
      event.preventDefault();
      clearMessage(dom.registerMessage);
      try {
        const values = formValues(dom.registerForm);
        validateRegistration(values);
        const payload = await apiFetch("/api/auth/register", {
          method: "POST",
          body: {
            displayName: values.displayName,
            username: values.username.toLowerCase(),
            email: values.email,
            password: values.password
          }
        });
        dom.registerForm.reset();
        await handleAuthSuccess(payload);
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

    dom.profileForm.addEventListener("submit", async function (event) {
      event.preventDefault();
      clearMessage(dom.profileMessage);
      try {
        const displayName = sanitizeLetters(dom.profileNameInput.value);
        if (!LETTERS_ONLY_REGEX.test(displayName)) {
          throw new Error("El nombre visible solo admite letras y espacios.");
        }
        const me = getMe();
        const updated = await apiFetch("/api/profile", {
          method: "PATCH",
          body: {
            displayName: displayName,
            bio: (dom.profileBioInput.value || "").trim(),
            theme: me && me.theme === "light" ? "light" : "dark"
          }
        });
        applySelfUpdate(updated);
        setMessage(dom.profileMessage, "Perfil guardado.", "success");
        showToast("Perfil actualizado.", "success");
        await refreshEverything();
      } catch (error) {
        setMessage(dom.profileMessage, error.message, "error");
      }
    });

    dom.deleteAccountButton.addEventListener("click", async function () {
      if (!window.confirm("Tu cuenta y tus mensajes se eliminaran. Quieres seguir?")) {
        return;
      }
      try {
        await apiFetch("/api/profile", { method: "DELETE" });
        clearSession(true);
        showToast("Tu cuenta fue eliminada.", "success");
      } catch (error) {
        showToast(error.message, "error");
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
      autoResizeComposer();
    });

    dom.emojiButton.addEventListener("click", function () {
      togglePicker();
    });

    dom.stickerButton.addEventListener("click", function () {
      togglePicker();
    });

    dom.emojiPanel.addEventListener("click", function (event) {
      const chip = event.target.closest("[data-emoji]");
      if (!chip) {
        return;
      }
      insertAtCursor(chip.getAttribute("data-emoji") || "");
    });

    dom.stickerPanel.addEventListener("click", async function (event) {
      const chip = event.target.closest("[data-sticker-code]");
      if (!chip) {
        return;
      }
      await sendSticker(chip.getAttribute("data-sticker-code"));
    });

    dom.messageList.addEventListener("click", async function (event) {
      const action = event.target.closest("[data-message-action]");
      if (!action) {
        return;
      }

      const messageId = Number(action.getAttribute("data-message-id"));
      const type = action.getAttribute("data-message-action");
      const message = state.conversation && state.conversation.messages.find(function (item) {
        return item.id === messageId;
      });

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
          autoResizeComposer();
          showToast("Mensaje eliminado.", "success");
          await refreshEverything();
        } catch (error) {
          showToast(error.message, "error");
        }
      }
    });

    dom.messageList.addEventListener("play", function (event) {
      const active = event.target;
      if (!active || active.tagName !== "AUDIO") {
        return;
      }
      dom.messageList.querySelectorAll("audio").forEach(function (player) {
        if (player !== active) {
          player.pause();
        }
      });
    }, true);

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

  function applyRestrictedInputRules() {
    document.querySelectorAll("[data-only='letters']").forEach(function (input) {
      input.addEventListener("input", function () {
        input.value = sanitizeLetters(input.value);
      });
    });

    document.querySelectorAll("[data-only='numbers']").forEach(function (input) {
      input.addEventListener("input", function () {
        input.value = String(input.value || "").replace(/[^\d]/g, "");
      });
    });
  }

  function renderStaticHints() {
    if (window.location.protocol === "file:") {
      dom.serverHint.textContent = "Modo archivo: deja corriendo start-server.ps1 para poder crear cuentas e iniciar sesion.";
      return;
    }

    dom.serverHint.textContent = "Servidor conectado. Tu cuenta se guardara en la base local.";
  }

  function formValues(form) {
    const data = new FormData(form);
    return Object.fromEntries(Array.from(data.entries()).map(function (entry) {
      return [entry[0], String(entry[1] || "").trim()];
    }));
  }

  function validateRegistration(values) {
    const displayName = sanitizeLetters(values.displayName || "");
    if (!LETTERS_ONLY_REGEX.test(displayName)) {
      throw new Error("El nombre solo admite letras y espacios.");
    }

    if (!USERNAME_REGEX.test((values.username || "").toLowerCase())) {
      throw new Error("El usuario debe empezar con letra y solo admite minusculas, numeros, punto, guion o guion bajo.");
    }

    if (!String(values.email || "").includes("@")) {
      throw new Error("Ingresa un correo valido.");
    }

    if (String(values.password || "").length < 8) {
      throw new Error("La contrasena debe tener al menos 8 caracteres.");
    }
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
    renderStickerPack(bootstrap && bootstrap.stickers ? bootstrap.stickers : []);
    render();
  }

  async function loadConversation() {
    if (!state.groupId || !state.token) {
      state.conversation = null;
      renderConversation();
      return;
    }

    state.conversation = await apiFetch("/api/conversations/" + state.groupId);
    renderConversation();
  }

  async function refreshEverything() {
    const bootstrap = await apiFetch("/api/bootstrap");
    applyBootstrap(bootstrap);
    await loadConversation();
  }

  async function handleAuthSuccess(payload) {
    state.token = payload.token;
    window.localStorage.setItem(TOKEN_KEY, state.token);
    state.editingMessageId = null;
    dom.messageInput.value = "";
    applyBootstrap(payload.bootstrap);
    await loadConversation();
    startPolling();
    showToast("Bienvenido a Rose Messenger.", "success");
  }

  async function sendTextMessage() {
    const text = (dom.messageInput.value || "").trim();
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
            type: "text",
            text: dom.messageInput.value,
            mediaUrl: null,
            durationSeconds: null,
            stickerCode: null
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

  async function sendSticker(stickerCode) {
    if (!state.groupId || !stickerCode) {
      return;
    }
    try {
      await apiFetch("/api/messages", {
        method: "POST",
        body: {
          conversationId: state.groupId,
          type: "sticker",
          text: "",
          mediaUrl: null,
          durationSeconds: null,
          stickerCode: stickerCode
        }
      });
      showToast("Sticker enviado.", "success");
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
          type: uploaded.type,
          text: uploaded.fileName,
          mediaUrl: uploaded.url,
          durationSeconds: null,
          stickerCode: null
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
      const nextTheme = me.theme === "light" ? "dark" : "light";
      const updated = await apiFetch("/api/profile", {
        method: "PATCH",
        body: {
          displayName: me.displayName,
          bio: me.bio || "",
          theme: nextTheme
        }
      });
      applySelfUpdate(updated);
      showToast("Tema actualizado.", "success");
      await refreshEverything();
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
      state.mediaStream.getTracks().forEach(function (track) {
        track.stop();
      });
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
          type: "audio",
          text: "Audio",
          mediaUrl: uploaded.url,
          durationSeconds: uploaded.durationSeconds,
          stickerCode: null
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
    renderComposerState();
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

    if (document.activeElement !== dom.profileNameInput) {
      dom.profileNameInput.value = me.displayName || "";
    }
    if (document.activeElement !== dom.profileBioInput) {
      dom.profileBioInput.value = me.bio || "";
    }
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
      dom.messageList.innerHTML = "<div class=\"empty-state\"><h3>El grupo esta listo</h3><p>Escribe el primer mensaje, manda una foto, audio, sticker o documento.</p></div>";
      renderComposerState();
      return;
    }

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
    renderComposerState();
  }

  function renderMessageBody(message, deleted) {
    if (deleted) {
      return "<div class=\"message-body\"><em>Mensaje eliminado</em></div>";
    }

    if (message.type === "audio") {
      return "<div class=\"message-body\"><audio class=\"audio-player\" controls src=\"" + escapeHtml(resolveMediaUrl(message.mediaUrl || "")) + "\"></audio></div>";
    }

    if (message.type === "image") {
      return "<div class=\"message-body\"><div>" + escapeHtml(message.text || "Imagen") + "</div><img src=\"" + escapeHtml(resolveMediaUrl(message.mediaUrl || "")) + "\" alt=\"imagen\"></div>";
    }

    if (message.type === "file") {
      return "<div class=\"message-body\"><div>" + escapeHtml(message.text || "Documento") + "</div><a class=\"message-link\" href=\"" + escapeHtml(resolveMediaUrl(message.mediaUrl || "")) + "\" target=\"_blank\" rel=\"noopener\">Abrir o descargar archivo</a></div>";
    }

    if (message.type === "sticker") {
      return "<div class=\"message-body sticker-body\"><img src=\"" + escapeHtml(resolveMediaUrl(message.mediaUrl || "")) + "\" alt=\"" + escapeHtml(message.text || "Sticker") + "\"></div>";
    }

    return "<div class=\"message-body\">" + escapeHtml(message.text || "").replace(/\n/g, "<br>") + "</div>";
  }

  function renderComposerState() {
    if (state.editingMessageId && state.conversation) {
      const message = state.conversation.messages.find(function (item) {
        return item.id === state.editingMessageId;
      });
      if (message) {
        dom.editingBanner.classList.remove("hidden");
        dom.editingText.textContent = truncate(message.text, 90);
        dom.sendButtonLabel.textContent = "Guardar";
      }
    } else {
      dom.editingBanner.classList.add("hidden");
      dom.editingText.textContent = "";
      dom.sendButtonLabel.textContent = "Enviar";
    }

    dom.pickerTray.classList.toggle("hidden", !state.pickerOpen);
    dom.emojiButton.classList.toggle("active", state.pickerOpen);
    dom.stickerButton.classList.toggle("active", state.pickerOpen);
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

  function renderEmojiPack() {
    dom.emojiPanel.innerHTML = EMOJI_PACK.map(function (emoji) {
      return "<button class=\"emoji-chip\" data-emoji=\"" + escapeHtml(emoji) + "\" type=\"button\">" + escapeHtml(emoji) + "</button>";
    }).join("");
  }

  function renderStickerPack(stickers) {
    dom.stickerPanel.innerHTML = (stickers || []).map(function (sticker) {
      return "<button class=\"sticker-chip\" data-sticker-code=\"" + escapeHtml(sticker.code) + "\" type=\"button\" title=\"" + escapeHtml(sticker.label) + "\"><img src=\"" + escapeHtml(resolveMediaUrl(sticker.url)) + "\" alt=\"" + escapeHtml(sticker.label) + "\"></button>";
    }).join("");
  }

  function togglePicker(forceOpen) {
    state.pickerOpen = typeof forceOpen === "boolean" ? forceOpen : !state.pickerOpen;
    renderComposerState();
  }

  function insertAtCursor(text) {
    const start = dom.messageInput.selectionStart || 0;
    const end = dom.messageInput.selectionEnd || 0;
    const current = dom.messageInput.value || "";
    dom.messageInput.value = current.slice(0, start) + text + current.slice(end);
    dom.messageInput.focus();
    const nextPosition = start + text.length;
    dom.messageInput.setSelectionRange(nextPosition, nextPosition);
    autoResizeComposer();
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
    state.pickerOpen = false;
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

    let response;
    try {
      response = await fetch(resolveApiUrl(url), {
        method: config.method || "GET",
        headers: headers,
        body: config.isFormData ? config.body : (config.body ? JSON.stringify(config.body) : undefined)
      });
    } catch (error) {
      throw new Error("No pude conectar con el servidor. Ejecuta start-server.ps1 y luego vuelve a intentar.");
    }

    const data = await response.json().catch(function () {
      return {};
    });

    if (!response.ok) {
      if (response.status === 401) {
        clearSession(true);
      }
      throw new Error(data.error || "Error en la solicitud.");
    }

    return data;
  }

  function resolveApiUrl(url) {
    return API_BASE ? API_BASE + url : url;
  }

  function resolveMediaUrl(url) {
    if (!url) {
      return "";
    }
    if (/^https?:\/\//i.test(url)) {
      return url;
    }
    return API_BASE ? API_BASE + url : url;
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
      return "<div class=\"" + className + "\"><img src=\"" + escapeHtml(resolveMediaUrl(entity.avatarUrl)) + "\" alt=\"avatar\"></div>";
    }
    return "<div class=\"" + className + "\">" + escapeHtml(initials) + "</div>";
  }

  function showToast(message, type) {
    const toast = document.createElement("div");
    toast.className = "toast" + (type ? " " + type : "");
    toast.textContent = message;
    dom.toastStack.appendChild(toast);
    window.setTimeout(function () {
      toast.remove();
    }, 3600);
  }

  function setMessage(node, text, type) {
    node.textContent = text || "";
    node.className = "form-message " + (type || "");
  }

  function clearMessage(node) {
    node.textContent = "";
    node.className = "form-message";
  }

  function sanitizeLetters(value) {
    return String(value || "")
      .replace(/[^\p{L}\s]/gu, "")
      .replace(/\s+/g, " ")
      .trimStart();
  }

  function firstLetters(value) {
    return String(value || "")
      .trim()
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map(function (part) {
        return part.charAt(0).toUpperCase();
      })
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
