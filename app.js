(function () {
  const urlParams = new URLSearchParams(window.location.search);
  const smokeMode = urlParams.get("smoke");
  const STORE_KEY = smokeMode ? "neontalk_store_test_v1" : "neontalk_store_v1";
  const SESSION_KEY = smokeMode ? "neontalk_session_test_v1" : "neontalk_session_v1";
  const PREFS_KEY = smokeMode ? "neontalk_prefs_test_v1" : "neontalk_prefs_v1";
  const memoryStorage = {};
  const palettePool = [
    { a: "#14f1a7", b: "#32b5ff" },
    { a: "#32b5ff", b: "#ff5fa8" },
    { a: "#ff8f4d", b: "#ff5fa8" },
    { a: "#8efb41", b: "#32b5ff" },
    { a: "#ffd86a", b: "#ff7a7a" }
  ];
  const botBlueprints = [
    {
      id: "pulse-bot",
      displayName: "Pulse Bot",
      username: "pulsebot",
      email: "pulse@neontalk.local",
      bio: "Te da bienvenida y te responde rapido para probar el chat.",
      accentA: "#14f1a7",
      accentB: "#32b5ff"
    },
    {
      id: "luna-visual",
      displayName: "Luna Visual",
      username: "lunavisual",
      email: "luna@neontalk.local",
      bio: "Sugiere ideas visuales y colores intensos para la interfaz.",
      accentA: "#32b5ff",
      accentB: "#ff5fa8"
    },
    {
      id: "guard-fix",
      displayName: "Guard Fix",
      username: "guardfix",
      email: "guard@neontalk.local",
      bio: "No deja pasar errores y te recuerda revisar los datos.",
      accentA: "#ff8f4d",
      accentB: "#ff5fa8"
    }
  ];

  let localAvailable = true;
  let queuedBootError = "";
  let store = null;
  let prefs = null;
  let audioContext = null;
  const state = {
    authMode: "login",
    activeContactId: null,
    search: "",
    sessionUserId: null,
    typingContactId: null,
    replyTimers: {}
  };
  const dom = {};

  document.addEventListener("DOMContentLoaded", init);
  window.addEventListener("error", function (event) {
    if (event && event.message) {
      showToast("Error detectado: " + event.message, "error");
    }
  });
  window.addEventListener("unhandledrejection", function (event) {
    const reason = event && event.reason && event.reason.message ? event.reason.message : "Promesa rechazada.";
    showToast("Error detectado: " + reason, "error");
  });

  function init() {
    cacheDom();
    bindEvents();
    hydrateState();
    applyMotionPreference();
    render();

    if (queuedBootError) {
      showToast(queuedBootError, "error");
    }

    if (!localAvailable) {
      showToast("El navegador bloqueo el guardado local. Se usara memoria temporal.", "error");
    }

    if (smokeMode) {
      setTimeout(function () {
        runSmoke(smokeMode);
      }, 120);
    }
  }

  function cacheDom() {
    dom.authScreen = document.getElementById("authScreen");
    dom.chatScreen = document.getElementById("chatScreen");
    dom.loginTabButton = document.getElementById("loginTabButton");
    dom.registerTabButton = document.getElementById("registerTabButton");
    dom.loginForm = document.getElementById("loginForm");
    dom.registerForm = document.getElementById("registerForm");
    dom.loginMessage = document.getElementById("loginMessage");
    dom.registerMessage = document.getElementById("registerMessage");
    dom.facebookDemoButton = document.getElementById("facebookDemoButton");
    dom.currentUserCard = document.getElementById("currentUserCard");
    dom.soundToggleButton = document.getElementById("soundToggleButton");
    dom.logoutButton = document.getElementById("logoutButton");
    dom.contactSearch = document.getElementById("contactSearch");
    dom.startChatButton = document.getElementById("startChatButton");
    dom.contactList = document.getElementById("contactList");
    dom.emptyState = document.getElementById("emptyState");
    dom.conversationView = document.getElementById("conversationView");
    dom.chatHeader = document.getElementById("chatHeader");
    dom.messageList = document.getElementById("messageList");
    dom.typingIndicator = document.getElementById("typingIndicator");
    dom.composerForm = document.getElementById("composerForm");
    dom.messageInput = document.getElementById("messageInput");
    dom.imageActionButton = document.getElementById("imageActionButton");
    dom.emojiActionButton = document.getElementById("emojiActionButton");
    dom.detailCard = document.getElementById("detailCard");
    dom.motionToggleButton = document.getElementById("motionToggleButton");
    dom.toastStack = document.getElementById("toastStack");
    dom.modalBackdrop = document.getElementById("modalBackdrop");
    dom.modalTitle = document.getElementById("modalTitle");
    dom.modalBody = document.getElementById("modalBody");
    dom.modalCloseButton = document.getElementById("modalCloseButton");
    dom.smokeResults = document.getElementById("smokeResults");
  }

  function bindEvents() {
    dom.loginTabButton.addEventListener("click", function () {
      setAuthMode("login");
    });

    dom.registerTabButton.addEventListener("click", function () {
      setAuthMode("register");
    });

    dom.loginForm.addEventListener("submit", function (event) {
      event.preventDefault();
      clearFormMessage(dom.loginMessage);
      try {
        const formData = new FormData(dom.loginForm);
        loginLocalUser(String(formData.get("identifier") || ""), String(formData.get("password") || ""));
        dom.loginForm.reset();
        render();
        showToast("Sesion iniciada.", "success");
      } catch (error) {
        setFormMessage(dom.loginMessage, error.message, "error");
      }
    });

    dom.registerForm.addEventListener("submit", function (event) {
      event.preventDefault();
      clearFormMessage(dom.registerMessage);
      try {
        const formData = new FormData(dom.registerForm);
        registerLocalUser({
          displayName: String(formData.get("displayName") || ""),
          username: String(formData.get("username") || ""),
          email: String(formData.get("email") || ""),
          password: String(formData.get("password") || ""),
          confirm: String(formData.get("confirm") || "")
        });
        dom.registerForm.reset();
        render();
        showToast("Cuenta creada y lista para usar.", "success");
      } catch (error) {
        setFormMessage(dom.registerMessage, error.message, "error");
      }
    });

    dom.facebookDemoButton.addEventListener("click", function () {
      openFacebookModal();
    });

    dom.contactSearch.addEventListener("input", function () {
      state.search = dom.contactSearch.value.trim().toLowerCase();
      renderContacts();
    });

    dom.contactList.addEventListener("click", function (event) {
      const button = event.target.closest("[data-contact-id]");
      if (!button) {
        return;
      }
      state.activeContactId = button.getAttribute("data-contact-id");
      render();
    });

    dom.soundToggleButton.addEventListener("click", function () {
      prefs.soundEnabled = !prefs.soundEnabled;
      savePrefs();
      renderSoundButton();
      showToast(prefs.soundEnabled ? "Sonido activado." : "Sonido silenciado.", "success");
    });

    dom.motionToggleButton.addEventListener("click", function () {
      prefs.motionEnabled = !prefs.motionEnabled;
      savePrefs();
      applyMotionPreference();
      renderDetailCard();
      showToast(prefs.motionEnabled ? "Movimiento activado." : "Movimiento desactivado.", "success");
    });

    dom.logoutButton.addEventListener("click", function () {
      logoutUser(false);
    });

    dom.startChatButton.addEventListener("click", function () {
      openContactPicker();
    });

    dom.composerForm.addEventListener("submit", function (event) {
      event.preventDefault();
      try {
        sendMessage(dom.messageInput.value);
      } catch (error) {
        showToast(error.message, "error");
      }
    });

    dom.messageInput.addEventListener("keydown", function (event) {
      if (event.key === "Enter" && !event.shiftKey) {
        event.preventDefault();
        dom.composerForm.requestSubmit();
      }
    });

    dom.composerForm.addEventListener("click", function (event) {
      const chip = event.target.closest("[data-quick]");
      if (!chip) {
        return;
      }
      insertInComposer(chip.getAttribute("data-quick") || "");
    });

    dom.imageActionButton.addEventListener("click", function () {
      insertInComposer("[imagen de referencia]");
    });

    dom.emojiActionButton.addEventListener("click", function () {
      insertInComposer("✨");
    });

    dom.modalCloseButton.addEventListener("click", closeModal);
    dom.modalBackdrop.addEventListener("click", function (event) {
      if (event.target === dom.modalBackdrop) {
        closeModal();
      }
    });

    dom.modalBody.addEventListener("submit", function (event) {
      if (event.target && event.target.id === "facebookModalForm") {
        event.preventDefault();
        const formData = new FormData(event.target);
        try {
          loginFacebookUser({
            displayName: String(formData.get("displayName") || ""),
            email: String(formData.get("email") || "")
          });
          closeModal();
          render();
          showToast("Acceso social listo.", "success");
        } catch (error) {
          const messageNode = dom.modalBody.querySelector("[data-modal-message]");
          if (messageNode) {
            setFormMessage(messageNode, error.message, "error");
          }
        }
      }
    });

    dom.modalBody.addEventListener("click", function (event) {
      const picker = event.target.closest("[data-picker-contact]");
      if (!picker) {
        return;
      }
      state.activeContactId = picker.getAttribute("data-picker-contact");
      closeModal();
      render();
    });

    window.addEventListener("storage", function (event) {
      if (![STORE_KEY, SESSION_KEY, PREFS_KEY].includes(event.key)) {
        return;
      }
      hydrateState();
      applyMotionPreference();
      render();
    });
  }

  function hydrateState() {
    store = loadStore();
    prefs = loadPrefs();
    state.sessionUserId = loadSessionUserId();

    if (state.sessionUserId && !findUserById(state.sessionUserId)) {
      state.sessionUserId = null;
      saveSession();
    }

    state.activeContactId = state.sessionUserId ? chooseDefaultContact(state.sessionUserId) : null;
  }

  function loadStore() {
    const raw = storageGet(STORE_KEY);
    if (!raw) {
      const fresh = createBaseStore();
      storageSet(STORE_KEY, JSON.stringify(fresh));
      return fresh;
    }

    try {
      const parsed = JSON.parse(raw);
      if (!parsed || !Array.isArray(parsed.users) || typeof parsed.conversations !== "object") {
        throw new Error("estructura invalida");
      }
      return ensureDecor(ensureSystemUsers(parsed));
    } catch (error) {
      queuedBootError = "Los datos guardados estaban corruptos y se reiniciaron.";
      const fresh = createBaseStore();
      storageSet(STORE_KEY, JSON.stringify(fresh));
      return fresh;
    }
  }

  function loadPrefs() {
    const raw = storageGet(PREFS_KEY);
    if (!raw) {
      const defaults = { soundEnabled: true, motionEnabled: true };
      storageSet(PREFS_KEY, JSON.stringify(defaults));
      return defaults;
    }

    try {
      const parsed = JSON.parse(raw);
      return {
        soundEnabled: parsed.soundEnabled !== false,
        motionEnabled: parsed.motionEnabled !== false
      };
    } catch (error) {
      return { soundEnabled: true, motionEnabled: true };
    }
  }

  function loadSessionUserId() {
    return storageGet(SESSION_KEY) || null;
  }

  function createBaseStore() {
    return ensureDecor({
      users: botBlueprints.map(function (bot) {
        return {
          id: bot.id,
          displayName: bot.displayName,
          username: bot.username,
          email: bot.email,
          passwordHash: "",
          provider: "system",
          system: true,
          bio: bot.bio,
          accentA: bot.accentA,
          accentB: bot.accentB,
          createdAt: nowIso()
        };
      }),
      conversations: {}
    });
  }

  function ensureSystemUsers(data) {
    const users = Array.isArray(data.users) ? data.users.slice() : [];
    botBlueprints.forEach(function (bot) {
      if (!users.some(function (user) { return user.id === bot.id; })) {
        users.push({
          id: bot.id,
          displayName: bot.displayName,
          username: bot.username,
          email: bot.email,
          passwordHash: "",
          provider: "system",
          system: true,
          bio: bot.bio,
          accentA: bot.accentA,
          accentB: bot.accentB,
          createdAt: nowIso()
        });
      }
    });

    return {
      users: users,
      conversations: typeof data.conversations === "object" && data.conversations ? data.conversations : {}
    };
  }

  function ensureDecor(data) {
    data.users = data.users.map(function (user) {
      if (user.accentA && user.accentB) {
        return user;
      }
      const palette = palettePool[Math.abs(hashValue(user.email || user.username || user.displayName)) % palettePool.length];
      user.accentA = palette.a;
      user.accentB = palette.b;
      return user;
    });
    return data;
  }

  function storageGet(key) {
    try {
      return window.localStorage.getItem(key);
    } catch (error) {
      localAvailable = false;
      return Object.prototype.hasOwnProperty.call(memoryStorage, key) ? memoryStorage[key] : null;
    }
  }

  function storageSet(key, value) {
    try {
      window.localStorage.setItem(key, value);
    } catch (error) {
      localAvailable = false;
      memoryStorage[key] = value;
    }
  }

  function storageRemove(key) {
    try {
      window.localStorage.removeItem(key);
    } catch (error) {
      localAvailable = false;
      delete memoryStorage[key];
    }
  }

  function saveStore() {
    storageSet(STORE_KEY, JSON.stringify(store));
  }

  function savePrefs() {
    storageSet(PREFS_KEY, JSON.stringify(prefs));
  }

  function saveSession() {
    if (state.sessionUserId) {
      storageSet(SESSION_KEY, state.sessionUserId);
    } else {
      storageRemove(SESSION_KEY);
    }
  }

  function setAuthMode(mode) {
    state.authMode = mode;
    clearFormMessage(dom.loginMessage);
    clearFormMessage(dom.registerMessage);
    renderAuthMode();
  }

  function registerLocalUser(payload, options) {
    const config = options || {};
    const displayName = cleanText(payload.displayName);
    const username = normalizeUsername(payload.username);
    const email = normalizeEmail(payload.email);
    const password = String(payload.password || "");
    const confirm = String(payload.confirm || "");

    if (displayName.length < 2) {
      throw new Error("Pon un nombre visible valido.");
    }
    if (!/^[a-z0-9._-]{3,18}$/.test(username)) {
      throw new Error("El usuario debe tener 3 a 18 caracteres en minuscula.");
    }
    if (!/^\S+@\S+\.\S+$/.test(email)) {
      throw new Error("Ingresa un correo valido.");
    }
    if (password.length < 8 || !/[a-z]/i.test(password) || !/\d/.test(password)) {
      throw new Error("La contrasena debe tener al menos 8 caracteres y un numero.");
    }
    if (password !== confirm) {
      throw new Error("Las contrasenas no coinciden.");
    }
    if (store.users.some(function (user) { return user.email === email; })) {
      throw new Error("Ese correo ya existe.");
    }
    if (store.users.some(function (user) { return user.username === username; })) {
      throw new Error("Ese usuario ya existe.");
    }

    const palette = palettePool[Math.abs(hashValue(email + "|" + username)) % palettePool.length];
    const user = {
      id: createId("usr"),
      displayName: displayName,
      username: username,
      email: email,
      passwordHash: hashPassword(password),
      provider: "local",
      system: false,
      bio: "Cuenta local lista para conversar.",
      accentA: palette.a,
      accentB: palette.b,
      createdAt: nowIso()
    };

    store.users.push(user);
    seedWelcomeMessages(user.id);
    saveStore();

    if (config.autoLogin !== false) {
      state.sessionUserId = user.id;
      saveSession();
      state.activeContactId = "pulse-bot";
    }

    return user;
  }

  function loginLocalUser(identifier, password) {
    const normalizedIdentifier = cleanText(identifier).toLowerCase();
    const candidate = store.users.find(function (user) {
      return user.email === normalizedIdentifier || user.username === normalizedIdentifier;
    });

    if (!candidate || candidate.system) {
      throw new Error("No existe una cuenta con esos datos.");
    }
    if (candidate.provider === "facebook-demo") {
      throw new Error("Esta cuenta usa el boton azul de Facebook.");
    }
    if (candidate.passwordHash !== hashPassword(password)) {
      throw new Error("Contrasena incorrecta.");
    }

    state.sessionUserId = candidate.id;
    saveSession();
    state.activeContactId = chooseDefaultContact(candidate.id);
    return candidate;
  }

  function loginFacebookUser(payload) {
    const displayName = cleanText(payload.displayName);
    const email = normalizeEmail(payload.email);

    if (displayName.length < 2) {
      throw new Error("Escribe un nombre para este acceso social.");
    }
    if (!/^\S+@\S+\.\S+$/.test(email)) {
      throw new Error("Ingresa un correo valido.");
    }

    const existing = store.users.find(function (user) { return user.email === email; });
    if (existing) {
      if (existing.provider === "local") {
        throw new Error("Ese correo ya usa login normal con contrasena.");
      }
      if (existing.system) {
        throw new Error("Ese perfil demo no se puede abrir asi.");
      }
      state.sessionUserId = existing.id;
      saveSession();
      state.activeContactId = chooseDefaultContact(existing.id);
      return existing;
    }

    const baseUsername = buildUniqueUsername(displayName);
    const user = registerLocalUser({
      displayName: displayName,
      username: baseUsername,
      email: email,
      password: "FbDemo1234",
      confirm: "FbDemo1234"
    }, { autoLogin: false });
    user.provider = "facebook-demo";
    user.passwordHash = "";
    user.bio = "Ingreso social local inspirado en Facebook.";
    saveStore();
    state.sessionUserId = user.id;
    saveSession();
    state.activeContactId = chooseDefaultContact(user.id);
    return user;
  }

  function logoutUser(silent) {
    Object.keys(state.replyTimers).forEach(function (key) {
      clearTimeout(state.replyTimers[key]);
    });
    state.replyTimers = {};
    state.typingContactId = null;
    state.sessionUserId = null;
    state.activeContactId = null;
    saveSession();
    render();
    if (!silent) {
      showToast("Sesion cerrada.", "success");
    }
  }

  function seedWelcomeMessages(userId) {
    seedConversation(userId, "pulse-bot", [
      "Bienvenido. Tu cuenta ya tiene historial y esta lista para probar colores, sonido y chat.",
      "Escribe algo y te respondo para que veas el flujo."
    ]);
    seedConversation(userId, "luna-visual", [
      "Si quieres una interfaz mas viva, ya deje tonos intensos, brillo y movimiento."
    ]);
    seedConversation(userId, "guard-fix", [
      "Si algo falla, aqui veras el error en pantalla. Nada queda escondido."
    ]);
  }

  function seedConversation(userId, botId, texts) {
    const conversation = getConversationBetween(userId, botId, true);
    if (conversation.messages.length > 0) {
      return;
    }

    texts.forEach(function (text, index) {
      conversation.messages.push({
        id: createId("msg"),
        senderId: botId,
        text: text,
        createdAt: new Date(Date.now() - (texts.length - index) * 60000).toISOString()
      });
    });
  }

  function getConversationBetween(firstId, secondId, createIfMissing) {
    const id = conversationId(firstId, secondId);
    if (!store.conversations[id] && createIfMissing) {
      store.conversations[id] = {
        id: id,
        participants: [firstId, secondId].sort(),
        messages: []
      };
    }
    return store.conversations[id] || null;
  }

  function conversationId(firstId, secondId) {
    return [firstId, secondId].sort().join("__");
  }

  function chooseDefaultContact(userId) {
    const contacts = getContactsFor(userId);
    if (!contacts.length) {
      return null;
    }
    if (state.activeContactId && contacts.some(function (contact) { return contact.id === state.activeContactId; })) {
      return state.activeContactId;
    }
    return contacts[0].id;
  }

  function getContactsFor(userId) {
    return store.users
      .filter(function (user) { return user.id !== userId; })
      .sort(function (left, right) {
        const rightTime = getLastMessageTime(userId, right.id);
        const leftTime = getLastMessageTime(userId, left.id);
        if (rightTime !== leftTime) {
          return rightTime - leftTime;
        }
        return left.displayName.localeCompare(right.displayName);
      });
  }

  function getLastMessageTime(userId, contactId) {
    const conversation = getConversationBetween(userId, contactId, false);
    if (!conversation || !conversation.messages.length) {
      return 0;
    }
    return new Date(conversation.messages[conversation.messages.length - 1].createdAt).getTime();
  }

  function sendMessage(rawText) {
    const sender = getCurrentUser();
    const contact = findUserById(state.activeContactId);
    const text = cleanMessage(rawText);

    if (!sender) {
      throw new Error("Primero inicia sesion.");
    }
    if (!contact) {
      throw new Error("Selecciona un chat.");
    }
    if (!text) {
      throw new Error("Escribe un mensaje antes de enviarlo.");
    }

    const conversation = getConversationBetween(sender.id, contact.id, true);
    conversation.messages.push({
      id: createId("msg"),
      senderId: sender.id,
      text: text,
      createdAt: nowIso()
    });
    saveStore();
    dom.messageInput.value = "";
    playTone("send");

    if (contact.system) {
      scheduleBotReply(contact.id, text, sender.id);
    } else {
      showToast("Mensaje guardado para esta cuenta.", "success");
    }

    render();
  }

  function scheduleBotReply(botId, sourceText, userId) {
    clearTimeout(state.replyTimers[botId]);
    state.typingContactId = botId;
    renderConversation();

    state.replyTimers[botId] = setTimeout(function () {
      const conversation = getConversationBetween(botId, userId, true);
      const user = findUserById(userId);
      conversation.messages.push({
        id: createId("msg"),
        senderId: botId,
        text: buildBotReply(botId, sourceText, user),
        createdAt: nowIso()
      });
      state.typingContactId = null;
      saveStore();
      render();
      playTone("receive");
    }, 900 + Math.floor(Math.random() * 900));
  }

  function buildBotReply(botId, sourceText, user) {
    const firstName = user ? user.displayName.split(" ")[0] : "amigo";
    const lower = cleanText(sourceText).toLowerCase();

    if (/error|falla|bug/.test(lower)) {
      return "No lo dejo pasar. Revisa usuario, correo y contrasena, y si falla te lo muestro en rojo.";
    }
    if (/hola|buenas/.test(lower)) {
      return "Hola " + firstName + ". Ya puedes chatear y guardar historial sin backend.";
    }
    if (/diseno|color|anim/.test(lower)) {
      return botId === "luna-visual"
        ? "Ya tienes una mezcla neon con modo oscuro, brillo y movimiento suave."
        : "Puedo seguir el ritmo. Las burbujas ya usan colores fuertes y entradas animadas.";
    }
    if (/cuenta|login|facebook/.test(lower)) {
      return "Puedes entrar con cuenta normal o con el boton azul de acceso social demo.";
    }

    if (botId === "guard-fix") {
      return "Todo lo importante queda validado. Si algo sale mal, se muestra en formulario y en aviso flotante.";
    }
    if (botId === "luna-visual") {
      return "Si quieres mas estilo, prueba los chips rapidos y las acciones con emoji o imagen.";
    }
    return "Mensaje recibido. Tu historial ya quedo guardado en esta conversacion.";
  }

  function render() {
    const currentUser = getCurrentUser();
    dom.authScreen.classList.toggle("hidden", Boolean(currentUser));
    dom.chatScreen.classList.toggle("hidden", !currentUser);
    renderAuthMode();
    renderSoundButton();
    renderCurrentUser();
    renderContacts();
    renderConversation();
    renderDetailCard();
  }

  function renderAuthMode() {
    const loginActive = state.authMode === "login";
    dom.loginTabButton.classList.toggle("active", loginActive);
    dom.registerTabButton.classList.toggle("active", !loginActive);
    dom.loginForm.classList.toggle("hidden", !loginActive);
    dom.registerForm.classList.toggle("hidden", loginActive);
  }

  function renderCurrentUser() {
    const currentUser = getCurrentUser();
    if (!currentUser) {
      dom.currentUserCard.innerHTML = "";
      return;
    }

    dom.currentUserCard.innerHTML = avatarHtml(currentUser, "small") +
      "<div><div class=\"user-name\">" + escapeHtml(currentUser.displayName) + "</div>" +
      "<div class=\"user-handle\">@" + escapeHtml(currentUser.username) + "</div></div>";
  }

  function renderContacts() {
    const currentUser = getCurrentUser();
    if (!currentUser) {
      dom.contactList.innerHTML = "";
      return;
    }

    const contacts = getContactsFor(currentUser.id).filter(function (contact) {
      if (!state.search) {
        return true;
      }
      const haystack = (contact.displayName + " " + contact.username + " " + contact.email).toLowerCase();
      return haystack.includes(state.search);
    });

    if (!contacts.length) {
      dom.contactList.innerHTML = "<div class=\"tag-chip\">No hay coincidencias.</div>";
      return;
    }

    dom.contactList.innerHTML = contacts.map(function (contact) {
      const conversation = getConversationBetween(currentUser.id, contact.id, false);
      const lastMessage = conversation && conversation.messages.length ? conversation.messages[conversation.messages.length - 1] : null;
      const preview = lastMessage
        ? (lastMessage.senderId === currentUser.id ? "Tu: " : "") + lastMessage.text
        : (contact.system ? contact.bio : "Listo para iniciar chat.");
      const timeLabel = lastMessage ? formatPreviewTime(lastMessage.createdAt) : "nuevo";
      const tag = contact.system ? "demo" : "cuenta";

      return "<button class=\"contact-card " + (state.activeContactId === contact.id ? "active" : "") + "\" data-contact-id=\"" + contact.id + "\" type=\"button\">" +
        avatarHtml(contact, "small") +
        "<div class=\"contact-copy\"><div class=\"contact-top\"><span class=\"contact-name\">" + escapeHtml(contact.displayName) + "</span><span class=\"time-tag\">" + escapeHtml(timeLabel) + "</span></div>" +
        "<div class=\"contact-snippet\">" + escapeHtml(preview) + "</div></div>" +
        "<span class=\"tag-chip\">" + tag + "</span></button>";
    }).join("");
  }

  function renderConversation() {
    const currentUser = getCurrentUser();
    const contact = findUserById(state.activeContactId);
    if (!currentUser || !contact) {
      dom.emptyState.classList.remove("hidden");
      dom.conversationView.classList.add("hidden");
      return;
    }

    const conversation = getConversationBetween(currentUser.id, contact.id, true);
    dom.emptyState.classList.add("hidden");
    dom.conversationView.classList.remove("hidden");
    dom.chatHeader.innerHTML = avatarHtml(contact, "small") +
      "<div><div class=\"chat-title\">" + escapeHtml(contact.displayName) + "</div>" +
      "<div class=\"chat-subtitle\">" + escapeHtml(contact.system ? contact.bio : "Cuenta local lista para mensajes.") + "</div></div>";

    if (!conversation.messages.length) {
      dom.messageList.innerHTML = "<div class=\"day-separator\">Todavia no hay mensajes</div>";
    } else {
      let currentDay = "";
      dom.messageList.innerHTML = conversation.messages.map(function (message) {
        const sender = findUserById(message.senderId);
        const day = formatDay(message.createdAt);
        let separator = "";
        if (day !== currentDay) {
          currentDay = day;
          separator = "<div class=\"day-separator\">" + escapeHtml(day) + "</div>";
        }
        const rowClass = message.senderId === currentUser.id ? "self" : "other";
        return separator + "<div class=\"message-row " + rowClass + "\">" +
          avatarHtml(sender, "small message-avatar") +
          "<div class=\"bubble\" style=\"" + bubbleStyle(sender) + "\"><div class=\"message-meta\"><span class=\"message-author\">" +
          escapeHtml(message.senderId === currentUser.id ? "Tu" : sender.displayName) +
          "</span><span class=\"time-tag\">" + escapeHtml(formatClock(message.createdAt)) + "</span></div>" +
          "<div>" + formatMessageText(message.text) + "</div></div></div>";
      }).join("");
    }

    dom.typingIndicator.classList.toggle("hidden", state.typingContactId !== contact.id);
    dom.messageInput.placeholder = "Escribe a " + contact.displayName + "...";

    requestAnimationFrame(function () {
      dom.messageList.scrollTop = dom.messageList.scrollHeight;
    });
  }

  function renderDetailCard() {
    const currentUser = getCurrentUser();
    const contact = findUserById(state.activeContactId);

    if (!currentUser) {
      dom.detailCard.innerHTML = "";
      return;
    }

    if (!contact) {
      dom.detailCard.innerHTML = "<div class=\"detail-hero\">" + avatarHtml(currentUser, "large") +
        "<div><h3>" + escapeHtml(currentUser.displayName) + "</h3><div class=\"user-handle\">@" + escapeHtml(currentUser.username) + "</div></div></div>" +
        "<div class=\"detail-lines\">Tu cuenta esta lista. Selecciona un chat o crea otra cuenta para probar mensajes entre usuarios.</div>";
      dom.motionToggleButton.textContent = "Movimiento: " + (prefs.motionEnabled ? "activo" : "apagado");
      return;
    }

    const conversation = getConversationBetween(currentUser.id, contact.id, true);
    dom.detailCard.innerHTML = "<div class=\"detail-hero\">" + avatarHtml(contact, "large") +
      "<div><h3>" + escapeHtml(contact.displayName) + "</h3><div class=\"user-handle\">@" + escapeHtml(contact.username) + "</div></div></div>" +
      "<div class=\"detail-lines\">" + escapeHtml(contact.bio || "Cuenta lista para conversar.") + "</div>" +
      "<div class=\"detail-grid\">" +
      "<div class=\"mini-stat\"><strong>" + conversation.messages.length + "</strong><div class=\"time-tag\">mensajes</div></div>" +
      "<div class=\"mini-stat\"><strong>" + escapeHtml(contact.system ? "demo" : "real") + "</strong><div class=\"time-tag\">tipo</div></div>" +
      "</div>";
    dom.motionToggleButton.textContent = "Movimiento: " + (prefs.motionEnabled ? "activo" : "apagado");
  }

  function renderSoundButton() {
    const useNode = dom.soundToggleButton.querySelector("use");
    useNode.setAttribute("href", prefs && prefs.soundEnabled ? "#icon-volume" : "#icon-volume-off");
  }

  function openFacebookModal() {
    dom.modalTitle.textContent = "Acceso social tipo Facebook";
    dom.modalBody.innerHTML =
      "<p class=\"modal-copy\">Este acceso crea o abre una cuenta local de demo con estilo social. Si el correo ya usa contrasena normal, te lo avisamos.</p>" +
      "<form id=\"facebookModalForm\" class=\"modal-form\">" +
      "<div class=\"field\"><label for=\"fbName\">Nombre visible</label><input id=\"fbName\" name=\"displayName\" type=\"text\" placeholder=\"Tu nombre\"></div>" +
      "<div class=\"field\"><label for=\"fbEmail\">Correo</label><input id=\"fbEmail\" name=\"email\" type=\"email\" placeholder=\"ejemplo@correo.com\"></div>" +
      "<p class=\"form-message\" data-modal-message></p>" +
      "<button class=\"facebook-button\" type=\"submit\">Entrar con Facebook</button>" +
      "</form>";
    dom.modalBackdrop.classList.remove("hidden");
  }

  function openContactPicker() {
    const currentUser = getCurrentUser();
    if (!currentUser) {
      showToast("Primero inicia sesion.", "error");
      return;
    }

    const contacts = getContactsFor(currentUser.id);
    dom.modalTitle.textContent = "Selecciona una cuenta";
    dom.modalBody.innerHTML = "<p class=\"modal-copy\">Tambien puedes crear otra cuenta desde registro y luego volver a entrar con ella.</p>" +
      "<div class=\"picker-list\">" +
      contacts.map(function (contact) {
        return "<button class=\"picker-button\" type=\"button\" data-picker-contact=\"" + contact.id + "\">" +
          avatarHtml(contact, "small") +
          "<div><div class=\"user-name\">" + escapeHtml(contact.displayName) + "</div><div class=\"user-handle\">@" +
          escapeHtml(contact.username) + "</div></div></button>";
      }).join("") +
      "</div>";
    dom.modalBackdrop.classList.remove("hidden");
  }

  function closeModal() {
    dom.modalBackdrop.classList.add("hidden");
    dom.modalBody.innerHTML = "";
  }

  function insertInComposer(text) {
    const current = dom.messageInput.value.trim();
    dom.messageInput.value = current ? current + " " + text : text;
    dom.messageInput.focus();
  }

  function getCurrentUser() {
    return findUserById(state.sessionUserId);
  }

  function findUserById(userId) {
    return store.users.find(function (user) { return user.id === userId; }) || null;
  }

  function applyMotionPreference() {
    document.body.classList.toggle("motion-off", !prefs.motionEnabled);
  }

  function avatarHtml(user, extraClass) {
    if (!user) {
      return "";
    }
    const className = extraClass ? "avatar " + extraClass : "avatar";
    return "<div class=\"" + className + "\" style=\"--avatar-a:" + user.accentA + ";--avatar-b:" + user.accentB + "\">" + escapeHtml(initialsOf(user.displayName)) + "</div>";
  }

  function bubbleStyle(user) {
    if (!user) {
      return "";
    }
    return "--bubble-a:" + user.accentA + ";--bubble-b:" + user.accentB + ";";
  }

  function initialsOf(name) {
    return cleanText(name)
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map(function (part) { return part.charAt(0).toUpperCase(); })
      .join("") || "NA";
  }

  function cleanText(value) {
    return String(value || "").trim();
  }

  function cleanMessage(value) {
    return cleanText(value).slice(0, 420);
  }

  function normalizeEmail(value) {
    return cleanText(value).toLowerCase();
  }

  function normalizeUsername(value) {
    return cleanText(value).toLowerCase().replace(/[^a-z0-9._-]/g, "");
  }

  function buildUniqueUsername(seed) {
    const base = normalizeUsername(seed.replace(/\s+/g, ".")) || "social.user";
    let candidate = base.slice(0, 16);
    let index = 1;
    while (store.users.some(function (user) { return user.username === candidate; })) {
      candidate = (base.slice(0, 12) + index).slice(0, 18);
      index += 1;
    }
    return candidate;
  }

  function hashPassword(value) {
    return String(hashValue("pw|" + value));
  }

  function hashValue(value) {
    let hash = 7;
    for (let index = 0; index < value.length; index += 1) {
      hash = (hash * 31 + value.charCodeAt(index)) >>> 0;
    }
    return hash;
  }

  function createId(prefix) {
    return prefix + "_" + Math.random().toString(36).slice(2, 10);
  }

  function nowIso() {
    return new Date().toISOString();
  }

  function formatPreviewTime(value) {
    const date = new Date(value);
    const now = new Date();
    if (date.toDateString() === now.toDateString()) {
      return formatClock(value);
    }
    return date.toLocaleDateString("es-GT", { month: "short", day: "numeric" });
  }

  function formatClock(value) {
    return new Date(value).toLocaleTimeString("es-GT", {
      hour: "2-digit",
      minute: "2-digit"
    });
  }

  function formatDay(value) {
    return new Date(value).toLocaleDateString("es-GT", {
      weekday: "short",
      month: "short",
      day: "numeric"
    });
  }

  function formatMessageText(value) {
    return escapeHtml(value).replace(/\n/g, "<br>");
  }

  function escapeHtml(value) {
    return String(value || "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function setFormMessage(node, message, type) {
    node.textContent = message || "";
    node.className = "form-message " + (type || "");
  }

  function clearFormMessage(node) {
    node.textContent = "";
    node.className = "form-message";
  }

  function showToast(message, type) {
    const toast = document.createElement("div");
    toast.className = "toast" + (type ? " " + type : "");
    toast.textContent = message;
    dom.toastStack.appendChild(toast);
    setTimeout(function () {
      toast.remove();
    }, 4200);
  }

  function playTone(kind) {
    if (!prefs || !prefs.soundEnabled || smokeMode) {
      return;
    }

    try {
      if (!audioContext) {
        audioContext = new (window.AudioContext || window.webkitAudioContext)();
      }
      if (audioContext.state === "suspended") {
        audioContext.resume();
      }

      const start = audioContext.currentTime;
      const gain = audioContext.createGain();
      gain.connect(audioContext.destination);
      gain.gain.setValueAtTime(0.0001, start);
      gain.gain.exponentialRampToValueAtTime(0.08, start + 0.02);
      gain.gain.exponentialRampToValueAtTime(0.0001, start + 0.22);

      const oscillator = audioContext.createOscillator();
      oscillator.type = kind === "receive" ? "triangle" : "sine";
      oscillator.frequency.setValueAtTime(kind === "receive" ? 720 : 540, start);
      oscillator.connect(gain);
      oscillator.start(start);
      oscillator.stop(start + 0.24);
    } catch (error) {
      return;
    }
  }

  async function runSmoke(mode) {
    dom.smokeResults.classList.remove("hidden");
    clearTestStorage();
    hydrateState();
    render();

    try {
      const steps = [];

      if (mode === "auth") {
        registerLocalUser({
          displayName: "Luz QA",
          username: "luzqa",
          email: "luz@qa.test",
          password: "Clave1234",
          confirm: "Clave1234"
        }, { autoLogin: false });
        steps.push(markStep("registro", true));

        loginLocalUser("luzqa", "Clave1234");
        steps.push(markStep("login", Boolean(getCurrentUser())));

        state.activeContactId = "pulse-bot";
        sendMessage("Hola bot de prueba");
        await wait(1900);

        const conversation = getConversationBetween("pulse-bot", state.sessionUserId, false);
        steps.push(markStep("historial", Boolean(conversation && conversation.messages.length >= 3)));
        render();
        dom.smokeResults.textContent = summarizeSmoke("auth", steps);
        return;
      }

      if (mode === "handoff") {
        const userA = registerLocalUser({
          displayName: "Cuenta A",
          username: "cuentaa",
          email: "cuentaa@qa.test",
          password: "Clave1234",
          confirm: "Clave1234"
        }, { autoLogin: false });

        const userB = registerLocalUser({
          displayName: "Cuenta B",
          username: "cuentab",
          email: "cuentab@qa.test",
          password: "Clave1234",
          confirm: "Clave1234"
        }, { autoLogin: false });

        loginLocalUser("cuentaa", "Clave1234");
        state.activeContactId = userB.id;
        sendMessage("Mensaje entre cuentas");
        logoutUser(true);
        loginLocalUser("cuentab", "Clave1234");
        state.activeContactId = userA.id;

        const conversation = getConversationBetween(userA.id, userB.id, false);
        steps.push(markStep("traspaso", Boolean(conversation && conversation.messages.some(function (message) {
          return message.text === "Mensaje entre cuentas";
        }))));

        let invalidDetected = false;
        try {
          loginLocalUser("cuentab", "mal");
        } catch (error) {
          invalidDetected = /incorrecta|existe|boton azul/i.test(error.message);
        }
        steps.push(markStep("error visible", invalidDetected));
        render();
        dom.smokeResults.textContent = summarizeSmoke("handoff", steps);
        return;
      }

      dom.smokeResults.textContent = "SMOKE_FAIL\nModo de prueba no reconocido.";
    } catch (error) {
      dom.smokeResults.textContent = "SMOKE_FAIL\n" + error.message;
    }
  }

  function markStep(name, pass) {
    return { name: name, pass: pass };
  }

  function summarizeSmoke(mode, steps) {
    const failed = steps.find(function (step) { return !step.pass; });
    return (failed ? "SMOKE_FAIL " : "SMOKE_OK ") + mode + "\n" +
      steps.map(function (step) {
        return "- " + step.name + ": " + (step.pass ? "OK" : "FAIL");
      }).join("\n");
  }

  function clearTestStorage() {
    storageRemove(STORE_KEY);
    storageRemove(SESSION_KEY);
    storageRemove(PREFS_KEY);
    Object.keys(memoryStorage).forEach(function (key) {
      delete memoryStorage[key];
    });
  }

  function wait(ms) {
    return new Promise(function (resolve) {
      setTimeout(resolve, ms);
    });
  }
})();
