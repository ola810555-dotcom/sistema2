using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

sealed class MessengerService
{
    private const long MainConversationId = 1;
    private static readonly Regex DisplayNameRegex = new(@"^[\p{L} ]{2,80}$", RegexOptions.Compiled);
    private static readonly Regex UsernameRegex = new(@"^[a-z][a-z0-9._-]{2,23}$", RegexOptions.Compiled);
    private static readonly Regex EmailRegex = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _dbPath;
    private readonly string _uploadRoot;
    private readonly string _connectionString;
    private readonly List<StickerDto> _stickers =
    [
        new("heart-wave", "Corazon", "/stickers/heart-wave.svg"),
        new("spark-cat", "Gatito", "/stickers/spark-cat.svg"),
        new("wow-bunny", "Conejito", "/stickers/wow-bunny.svg"),
        new("rose-star", "Estrella", "/stickers/rose-star.svg"),
        new("love-note", "Carta", "/stickers/love-note.svg")
    ];

    public MessengerService(IHostEnvironment environment)
    {
        var dataRoot = Path.Combine(environment.ContentRootPath, "data");
        _dbPath = Path.Combine(dataRoot, "rose-messenger.db");
        _uploadRoot = Path.Combine(dataRoot, "uploads");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true
        }.ToString();

        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(_uploadRoot);
        Directory.CreateDirectory(Path.Combine(_uploadRoot, "avatars"));
        Directory.CreateDirectory(Path.Combine(_uploadRoot, "audio"));
        Directory.CreateDirectory(Path.Combine(_uploadRoot, "files"));

        EnsureSchema();
    }

    public async Task<ServiceResult<AuthPayloadDto>> RegisterAsync(RegisterRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            CleanExpiredSessions(connection);

            var displayName = CleanName(request.DisplayName);
            var username = CleanUsername(request.Username);
            var email = CleanText(request.Email).ToLowerInvariant();
            var password = request.Password?.Trim() ?? string.Empty;

            if (!DisplayNameRegex.IsMatch(displayName))
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("El nombre solo admite letras y espacios.");
            }

            if (!UsernameRegex.IsMatch(username))
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("El usuario debe empezar con letra y solo admite minusculas, numeros, punto, guion o guion bajo.");
            }

            if (!EmailRegex.IsMatch(email))
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("Ingresa un correo valido.");
            }

            if (password.Length < 8)
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("La contrasena debe tener al menos 8 caracteres.");
            }

            if (CountBy(connection, "SELECT COUNT(*) FROM users WHERE username = $value;", username) > 0)
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("Ese usuario ya existe.");
            }

            if (CountBy(connection, "SELECT COUNT(*) FROM users WHERE email = $value;", email) > 0)
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("Ese correo ya existe.");
            }

            var now = UtcNowText();
            var accountCode = BuildAccountCode(username);
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO users (account_code, display_name, username, email, password_hash, bio, avatar_url, theme, provider, created_at, updated_at)
                    VALUES ($accountCode, $displayName, $username, $email, $passwordHash, $bio, '', 'dark', 'local', $now, $now);
                    """;
                command.Parameters.AddWithValue("$accountCode", accountCode);
                command.Parameters.AddWithValue("$displayName", displayName);
                command.Parameters.AddWithValue("$username", username);
                command.Parameters.AddWithValue("$email", email);
                command.Parameters.AddWithValue("$passwordHash", HashPassword(password));
                command.Parameters.AddWithValue("$bio", "Lista para conversar en Rose Messenger.");
                command.Parameters.AddWithValue("$now", now);
                command.ExecuteNonQuery();
            }

            var userId = GetScalarLong(connection, "SELECT last_insert_rowid();");
            EnsureMainMembership(connection, userId);
            var token = CreateSession(connection, userId);
            var payload = BuildAuthPayload(connection, userId, token);
            return ServiceResult<AuthPayloadDto>.Ok(payload);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<AuthPayloadDto>> LoginAsync(LoginRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            CleanExpiredSessions(connection);

            var identifier = CleanText(request.Identifier).ToLowerInvariant();
            var password = request.Password?.Trim() ?? string.Empty;

            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT id, password_hash
                FROM users
                WHERE username = $identifier OR email = $identifier
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$identifier", identifier);

            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return ServiceResult<AuthPayloadDto>.Unauthorized("Correo, usuario o contrasena incorrectos.");
            }

            var userId = reader.GetInt64(0);
            var passwordHash = reader.GetString(1);
            if (!string.Equals(passwordHash, HashPassword(password), StringComparison.Ordinal))
            {
                return ServiceResult<AuthPayloadDto>.Unauthorized("Correo, usuario o contrasena incorrectos.");
            }

            var token = CreateSession(connection, userId);
            var payload = BuildAuthPayload(connection, userId, token);
            return ServiceResult<AuthPayloadDto>.Ok(payload);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task LogoutAsync(string token)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM sessions WHERE token = $token;";
            command.Parameters.AddWithValue("$token", token);
            command.ExecuteNonQuery();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AuthenticatedUser?> GetUserFromTokenAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            CleanExpiredSessions(connection);

            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT u.id, u.username
                FROM sessions s
                INNER JOIN users u ON u.id = s.user_id
                WHERE s.token = $token AND s.expires_at > $now
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$token", token);
            command.Parameters.AddWithValue("$now", UtcNowText());

            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            return new AuthenticatedUser(reader.GetInt64(0), reader.GetString(1));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<BootstrapDto>> GetBootstrapAsync(long userId)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            if (!IsGroupMember(connection, userId))
            {
                return ServiceResult<BootstrapDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            return ServiceResult<BootstrapDto>.Ok(BuildBootstrap(connection, userId));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<ConversationDetailDto>> GetConversationAsync(long userId, long conversationId)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            if (conversationId != MainConversationId || !IsGroupMember(connection, userId))
            {
                return ServiceResult<ConversationDetailDto>.NotFound("No encontramos esa conversacion.");
            }

            return ServiceResult<ConversationDetailDto>.Ok(BuildConversationDetail(connection, userId));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<ConversationDetailDto>> CreateMessageAsync(long userId, CreateMessageRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            if (!IsGroupMember(connection, userId))
            {
                return ServiceResult<ConversationDetailDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var type = string.IsNullOrWhiteSpace(request.Type) ? "text" : request.Type.Trim().ToLowerInvariant();
            if (type != "text" && type != "audio" && type != "image" && type != "file" && type != "sticker")
            {
                return ServiceResult<ConversationDetailDto>.BadRequest("Tipo de mensaje no soportado.");
            }

            var text = type == "text" ? CleanMessage(request.Text) : CleanText(request.Text);
            var mediaUrl = NormalizeMediaUrl(request.MediaUrl);
            var stickerCode = CleanText(request.StickerCode);

            if (type == "text" && text.Length == 0)
            {
                return ServiceResult<ConversationDetailDto>.BadRequest("Escribe un mensaje antes de enviarlo.");
            }

            if (type == "audio" && string.IsNullOrWhiteSpace(mediaUrl))
            {
                return ServiceResult<ConversationDetailDto>.BadRequest("No se recibio el audio.");
            }

            if ((type == "image" || type == "file") && string.IsNullOrWhiteSpace(mediaUrl))
            {
                return ServiceResult<ConversationDetailDto>.BadRequest("No se recibio el archivo.");
            }

            if (type == "sticker")
            {
                var sticker = _stickers.FirstOrDefault(candidate => candidate.Code == stickerCode);
                if (sticker is null)
                {
                    return ServiceResult<ConversationDetailDto>.BadRequest("Ese sticker no existe.");
                }

                text = sticker.Label;
                mediaUrl = sticker.Url;
            }

            var now = UtcNowText();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO messages (conversation_id, sender_id, type, text, media_url, duration_seconds, sticker_code, created_at, updated_at)
                    VALUES ($conversationId, $senderId, $type, $text, $mediaUrl, $durationSeconds, $stickerCode, $now, $now);
                    """;
                command.Parameters.AddWithValue("$conversationId", MainConversationId);
                command.Parameters.AddWithValue("$senderId", userId);
                command.Parameters.AddWithValue("$type", type);
                command.Parameters.AddWithValue("$text", string.IsNullOrWhiteSpace(text) ? BuildDefaultText(type) : text);
                command.Parameters.AddWithValue("$mediaUrl", (object?)mediaUrl ?? DBNull.Value);
                command.Parameters.AddWithValue("$durationSeconds", (object?)request.DurationSeconds ?? DBNull.Value);
                command.Parameters.AddWithValue("$stickerCode", string.IsNullOrWhiteSpace(stickerCode) ? DBNull.Value : stickerCode);
                command.Parameters.AddWithValue("$now", now);
                command.ExecuteNonQuery();
            }

            TouchConversation(connection);
            return ServiceResult<ConversationDetailDto>.Created(BuildConversationDetail(connection, userId));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<MessageDto>> EditMessageAsync(long userId, long messageId, UpdateMessageRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            var existing = FindMessage(connection, messageId);
            if (existing is null)
            {
                return ServiceResult<MessageDto>.NotFound("No encontramos el mensaje.");
            }

            if (existing.SenderId != userId || existing.Type != "text" || existing.DeletedAt is not null)
            {
                return ServiceResult<MessageDto>.Forbidden("Solo puedes editar tus mensajes de texto activos.");
            }

            var text = CleanMessage(request.Text);
            if (text.Length == 0)
            {
                return ServiceResult<MessageDto>.BadRequest("Escribe el nuevo mensaje.");
            }

            var now = UtcNowText();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    UPDATE messages
                    SET text = $text,
                        edited_at = $now,
                        updated_at = $now
                    WHERE id = $id;
                    """;
                command.Parameters.AddWithValue("$text", text);
                command.Parameters.AddWithValue("$now", now);
                command.Parameters.AddWithValue("$id", messageId);
                command.ExecuteNonQuery();
            }

            TouchConversation(connection);
            return ServiceResult<MessageDto>.Ok(GetMessageDto(connection, messageId, userId)!);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<MessageDto>> DeleteMessageAsync(long userId, long messageId)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            var existing = FindMessage(connection, messageId);
            if (existing is null)
            {
                return ServiceResult<MessageDto>.NotFound("No encontramos el mensaje.");
            }

            if (existing.SenderId != userId || existing.DeletedAt is not null)
            {
                return ServiceResult<MessageDto>.Forbidden("Solo puedes borrar tus propios mensajes activos.");
            }

            var now = UtcNowText();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    UPDATE messages
                    SET text = 'Mensaje eliminado',
                        media_url = NULL,
                        duration_seconds = NULL,
                        sticker_code = NULL,
                        deleted_at = $now,
                        edited_at = NULL,
                        updated_at = $now
                    WHERE id = $id;
                    """;
                command.Parameters.AddWithValue("$now", now);
                command.Parameters.AddWithValue("$id", messageId);
                command.ExecuteNonQuery();
            }

            TouchConversation(connection);
            return ServiceResult<MessageDto>.Ok(GetMessageDto(connection, messageId, userId)!);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<SelfUserDto>> UpdateProfileAsync(long userId, UpdateProfileRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            var user = LoadUser(connection, userId);
            if (user is null)
            {
                return ServiceResult<SelfUserDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var displayName = CleanName(request.DisplayName);
            var bio = CleanText(request.Bio);
            var theme = CleanText(request.Theme).ToLowerInvariant();

            if (!DisplayNameRegex.IsMatch(displayName))
            {
                return ServiceResult<SelfUserDto>.BadRequest("El nombre solo admite letras y espacios.");
            }

            if (theme != "dark" && theme != "light")
            {
                return ServiceResult<SelfUserDto>.BadRequest("El tema debe ser dark o light.");
            }

            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    UPDATE users
                    SET display_name = $displayName,
                        bio = $bio,
                        theme = $theme,
                        updated_at = $updatedAt
                    WHERE id = $id;
                    """;
                command.Parameters.AddWithValue("$displayName", displayName);
                command.Parameters.AddWithValue("$bio", bio.Length > 160 ? bio[..160] : bio);
                command.Parameters.AddWithValue("$theme", theme);
                command.Parameters.AddWithValue("$updatedAt", UtcNowText());
                command.Parameters.AddWithValue("$id", userId);
                command.ExecuteNonQuery();
            }

            return ServiceResult<SelfUserDto>.Ok(LoadSelfUser(connection, userId)!);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<SimpleStatusDto>> DeleteProfileAsync(long userId)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            if (LoadUser(connection, userId) is null)
            {
                return ServiceResult<SimpleStatusDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM users WHERE id = $id;";
                command.Parameters.AddWithValue("$id", userId);
                command.ExecuteNonQuery();
            }

            TouchConversation(connection);
            return ServiceResult<SimpleStatusDto>.Ok(new SimpleStatusDto(true, "Tu cuenta fue eliminada."));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<SelfUserDto>> SaveAvatarAsync(long userId, IFormFile file)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            if (LoadUser(connection, userId) is null)
            {
                return ServiceResult<SelfUserDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var extension = NormalizeExtension(file.FileName, ".png");
            if (!new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg" }.Contains(extension))
            {
                return ServiceResult<SelfUserDto>.BadRequest("Formato de imagen no soportado.");
            }

            var relativePath = Path.Combine("avatars", $"{userId}_{Guid.NewGuid():N}{extension}");
            var absolutePath = Path.Combine(_uploadRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);
            using (var stream = File.Create(absolutePath))
            {
                file.CopyTo(stream);
            }

            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    UPDATE users
                    SET avatar_url = $avatarUrl,
                        updated_at = $updatedAt
                    WHERE id = $id;
                    """;
                command.Parameters.AddWithValue("$avatarUrl", NormalizePublicUrl(relativePath));
                command.Parameters.AddWithValue("$updatedAt", UtcNowText());
                command.Parameters.AddWithValue("$id", userId);
                command.ExecuteNonQuery();
            }

            return ServiceResult<SelfUserDto>.Ok(LoadSelfUser(connection, userId)!);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<AudioUploadDto>> SaveAudioAsync(long userId, IFormFile file, double durationSeconds)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            if (LoadUser(connection, userId) is null)
            {
                return ServiceResult<AudioUploadDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var extension = NormalizeExtension(file.FileName, ".webm");
            if (!new[] { ".webm", ".ogg", ".wav", ".mp3", ".m4a" }.Contains(extension))
            {
                extension = ".webm";
            }

            var relativePath = Path.Combine("audio", $"{userId}_{Guid.NewGuid():N}{extension}");
            var absolutePath = Path.Combine(_uploadRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);
            using (var stream = File.Create(absolutePath))
            {
                file.CopyTo(stream);
            }

            return ServiceResult<AudioUploadDto>.Ok(new AudioUploadDto(
                NormalizePublicUrl(relativePath),
                durationSeconds > 0 ? durationSeconds : 1));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ServiceResult<MediaUploadDto>> SaveMediaFileAsync(long userId, IFormFile file)
    {
        await _gate.WaitAsync();
        try
        {
            using var connection = OpenConnection();
            if (LoadUser(connection, userId) is null)
            {
                return ServiceResult<MediaUploadDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var extension = NormalizeExtension(file.FileName, ".bin");
            var imageExtensions = new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".svg" };
            var type = imageExtensions.Contains(extension) ? "image" : "file";

            var relativePath = Path.Combine("files", $"{userId}_{Guid.NewGuid():N}{extension}");
            var absolutePath = Path.Combine(_uploadRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);
            using (var stream = File.Create(absolutePath))
            {
                file.CopyTo(stream);
            }

            return ServiceResult<MediaUploadDto>.Ok(new MediaUploadDto(
                NormalizePublicUrl(relativePath),
                Path.GetFileName(file.FileName),
                type));
        }
        finally
        {
            _gate.Release();
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void EnsureSchema()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;

            CREATE TABLE IF NOT EXISTS users (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                account_code TEXT NOT NULL UNIQUE,
                display_name TEXT NOT NULL,
                username TEXT NOT NULL UNIQUE,
                email TEXT NOT NULL UNIQUE,
                password_hash TEXT NOT NULL,
                bio TEXT NOT NULL DEFAULT '',
                avatar_url TEXT NOT NULL DEFAULT '',
                theme TEXT NOT NULL DEFAULT 'dark',
                provider TEXT NOT NULL DEFAULT 'local',
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS sessions (
                token TEXT PRIMARY KEY,
                user_id INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                expires_at TEXT NOT NULL,
                FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS conversations (
                id INTEGER PRIMARY KEY,
                type TEXT NOT NULL,
                title TEXT NOT NULL,
                description TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS conversation_members (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                conversation_id INTEGER NOT NULL,
                user_id INTEGER NOT NULL,
                role TEXT NOT NULL DEFAULT 'member',
                joined_at TEXT NOT NULL,
                UNIQUE (conversation_id, user_id),
                FOREIGN KEY (conversation_id) REFERENCES conversations(id) ON DELETE CASCADE,
                FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS messages (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                conversation_id INTEGER NOT NULL,
                sender_id INTEGER NOT NULL,
                type TEXT NOT NULL,
                text TEXT NOT NULL,
                media_url TEXT NULL,
                duration_seconds REAL NULL,
                sticker_code TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                edited_at TEXT NULL,
                deleted_at TEXT NULL,
                FOREIGN KEY (conversation_id) REFERENCES conversations(id) ON DELETE CASCADE,
                FOREIGN KEY (sender_id) REFERENCES users(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_sessions_user ON sessions(user_id);
            CREATE INDEX IF NOT EXISTS idx_messages_conversation ON messages(conversation_id, created_at);
            CREATE INDEX IF NOT EXISTS idx_members_conversation ON conversation_members(conversation_id, user_id);
            """;
        command.ExecuteNonQuery();

        using var groupCommand = connection.CreateCommand();
        groupCommand.CommandText = """
            INSERT OR IGNORE INTO conversations (id, type, title, description, created_at, updated_at)
            VALUES ($id, 'group', 'Rose Messenger', 'Grupo principal con archivos, emojis, audios y stickers.', $now, $now);
            """;
        groupCommand.Parameters.AddWithValue("$id", MainConversationId);
        groupCommand.Parameters.AddWithValue("$now", UtcNowText());
        groupCommand.ExecuteNonQuery();
    }

    private void EnsureMainMembership(SqliteConnection connection, long userId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO conversation_members (conversation_id, user_id, role, joined_at)
            VALUES ($conversationId, $userId, 'member', $joinedAt);
            """;
        command.Parameters.AddWithValue("$conversationId", MainConversationId);
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$joinedAt", UtcNowText());
        command.ExecuteNonQuery();
    }

    private AuthPayloadDto BuildAuthPayload(SqliteConnection connection, long userId, string token)
    {
        return new AuthPayloadDto(token, BuildBootstrap(connection, userId));
    }

    private BootstrapDto BuildBootstrap(SqliteConnection connection, long userId)
    {
        var me = LoadSelfUser(connection, userId)!;
        var contacts = LoadContacts(connection, userId);
        var summary = BuildConversationSummary(connection, userId);
        var messageCount = GetScalarLong(connection, "SELECT COUNT(*) FROM messages WHERE conversation_id = $conversationId;", ("$conversationId", MainConversationId));

        return new BootstrapDto(
            me,
            contacts,
            [summary],
            new DashboardDto(1, (int)messageCount, contacts.Count, "Rose Messenger"),
            _stickers);
    }

    private ConversationSummaryDto BuildConversationSummary(SqliteConnection connection, long userId)
    {
        var lastMessage = LoadLastMessagePreview(connection);
        var messageCount = GetScalarLong(connection, "SELECT COUNT(*) FROM messages WHERE conversation_id = $conversationId;", ("$conversationId", MainConversationId));
        var updatedAt = ReadConversationUpdatedAt(connection);

        return new ConversationSummaryDto(
            MainConversationId,
            BuildGroupContact(connection, lastMessage),
            lastMessage,
            updatedAt,
            (int)messageCount);
    }

    private ConversationDetailDto BuildConversationDetail(SqliteConnection connection, long viewerId)
    {
        var messages = new List<MessageDto>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT
                    m.id,
                    m.conversation_id,
                    m.sender_id,
                    u.display_name,
                    u.avatar_url,
                    m.type,
                    m.text,
                    m.media_url,
                    m.duration_seconds,
                    m.sticker_code,
                    m.created_at,
                    m.edited_at,
                    m.deleted_at
                FROM messages m
                INNER JOIN users u ON u.id = m.sender_id
                WHERE m.conversation_id = $conversationId
                ORDER BY m.created_at ASC, m.id ASC;
                """;
            command.Parameters.AddWithValue("$conversationId", MainConversationId);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var senderId = reader.GetInt64(2);
                var type = reader.GetString(5);
                var deletedAt = ReadNullableDateTime(reader, 12);
                messages.Add(new MessageDto(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    senderId,
                    reader.GetString(3),
                    reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                    false,
                    type,
                    reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetDouble(8),
                    ParseDate(reader.GetString(10)),
                    ReadNullableDateTime(reader, 11),
                    deletedAt,
                    senderId == viewerId && type == "text" && deletedAt is null,
                    senderId == viewerId && deletedAt is null,
                    reader.IsDBNull(9) ? null : reader.GetString(9)));
            }
        }

        return new ConversationDetailDto(
            MainConversationId,
            BuildGroupContact(connection, LoadLastMessagePreview(connection)),
            messages,
            ReadConversationUpdatedAt(connection));
    }

    private ContactDto BuildGroupContact(SqliteConnection connection, MessagePreviewDto? lastMessage)
    {
        var memberCount = GetScalarLong(connection, "SELECT COUNT(*) FROM conversation_members WHERE conversation_id = $conversationId;", ("$conversationId", MainConversationId));
        return new ContactDto(
            MainConversationId,
            "Rose Messenger",
            "grupo",
            "Chat principal con mensajes, archivos, emojis, stickers y notas de voz.",
            string.Empty,
            false,
            MainConversationId,
            lastMessage?.Content ?? "Grupo listo para conversar.",
            lastMessage?.CreatedAt,
            $"{memberCount} en el grupo");
    }

    private List<ContactDto> LoadContacts(SqliteConnection connection, long viewerId)
    {
        var items = new List<ContactDto>();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                u.id,
                u.display_name,
                u.username,
                u.bio,
                u.avatar_url,
                CASE
                    WHEN EXISTS (
                        SELECT 1 FROM sessions s
                        WHERE s.user_id = u.id AND s.expires_at > $now
                    ) THEN 1 ELSE 0
                END AS online
            FROM users u
            INNER JOIN conversation_members cm ON cm.user_id = u.id
            WHERE cm.conversation_id = $conversationId AND u.id <> $viewerId
            ORDER BY online DESC, u.display_name ASC;
            """;
        command.Parameters.AddWithValue("$now", UtcNowText());
        command.Parameters.AddWithValue("$conversationId", MainConversationId);
        command.Parameters.AddWithValue("$viewerId", viewerId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var online = reader.GetInt64(5) == 1;
            items.Add(new ContactDto(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                false,
                MainConversationId,
                "Disponible en el grupo.",
                null,
                online ? "Conectado" : "Sin conexion"));
        }

        return items;
    }

    private SelfUserDto? LoadSelfUser(SqliteConnection connection, long userId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, display_name, username, email, bio, avatar_url, theme, account_code
            FROM users
            WHERE id = $id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", userId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new SelfUserDto(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
            reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
            reader.IsDBNull(6) ? "dark" : reader.GetString(6),
            reader.GetString(7));
    }

    private UserLookup? LoadUser(SqliteConnection connection, long userId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, username FROM users WHERE id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", userId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new UserLookup(reader.GetInt64(0), reader.GetString(1));
    }

    private MessagePreviewDto? LoadLastMessagePreview(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT m.type, m.text, m.created_at, m.sender_id, u.display_name, m.deleted_at
            FROM messages m
            INNER JOIN users u ON u.id = m.sender_id
            WHERE m.conversation_id = $conversationId
            ORDER BY m.created_at DESC, m.id DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$conversationId", MainConversationId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var type = reader.GetString(0);
        var text = reader.GetString(1);
        var deletedAt = ReadNullableDateTime(reader, 5);

        return new MessagePreviewDto(
            type,
            deletedAt is null ? BuildPreviewText(type, text) : "Mensaje eliminado",
            ParseDate(reader.GetString(2)),
            reader.GetInt64(3),
            reader.GetString(4));
    }

    private MessageDto? GetMessageDto(SqliteConnection connection, long messageId, long viewerId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                m.id,
                m.conversation_id,
                m.sender_id,
                u.display_name,
                u.avatar_url,
                m.type,
                m.text,
                m.media_url,
                m.duration_seconds,
                m.sticker_code,
                m.created_at,
                m.edited_at,
                m.deleted_at
            FROM messages m
            INNER JOIN users u ON u.id = m.sender_id
            WHERE m.id = $id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", messageId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var senderId = reader.GetInt64(2);
        var type = reader.GetString(5);
        var deletedAt = ReadNullableDateTime(reader, 12);

        return new MessageDto(
            reader.GetInt64(0),
            reader.GetInt64(1),
            senderId,
            reader.GetString(3),
            reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
            false,
            type,
            reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetDouble(8),
            ParseDate(reader.GetString(10)),
            ReadNullableDateTime(reader, 11),
            deletedAt,
            senderId == viewerId && type == "text" && deletedAt is null,
            senderId == viewerId && deletedAt is null,
            reader.IsDBNull(9) ? null : reader.GetString(9));
    }

    private MessageLookup? FindMessage(SqliteConnection connection, long messageId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, sender_id, type, deleted_at
            FROM messages
            WHERE id = $id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", messageId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new MessageLookup(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetString(2),
            ReadNullableDateTime(reader, 3));
    }

    private bool IsGroupMember(SqliteConnection connection, long userId)
    {
        return GetScalarLong(connection,
            "SELECT COUNT(*) FROM conversation_members WHERE conversation_id = $conversationId AND user_id = $userId;",
            ("$conversationId", MainConversationId),
            ("$userId", userId)) > 0;
    }

    private string CreateSession(SqliteConnection connection, long userId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.CommandText = "DELETE FROM sessions WHERE user_id = $userId;";
            deleteCommand.Parameters.AddWithValue("$userId", userId);
            deleteCommand.ExecuteNonQuery();
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO sessions (token, user_id, created_at, expires_at)
                VALUES ($token, $userId, $createdAt, $expiresAt);
                """;
            command.Parameters.AddWithValue("$token", token);
            command.Parameters.AddWithValue("$userId", userId);
            command.Parameters.AddWithValue("$createdAt", UtcNowText());
            command.Parameters.AddWithValue("$expiresAt", DateTime.UtcNow.AddDays(30).ToString("O"));
            command.ExecuteNonQuery();
        }

        return token;
    }

    private void CleanExpiredSessions(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM sessions WHERE expires_at <= $now;";
        command.Parameters.AddWithValue("$now", UtcNowText());
        command.ExecuteNonQuery();
    }

    private void TouchConversation(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE conversations SET updated_at = $updatedAt WHERE id = $id;";
        command.Parameters.AddWithValue("$updatedAt", UtcNowText());
        command.Parameters.AddWithValue("$id", MainConversationId);
        command.ExecuteNonQuery();
    }

    private DateTime ReadConversationUpdatedAt(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT updated_at FROM conversations WHERE id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", MainConversationId);
        var raw = command.ExecuteScalar()?.ToString();
        return ParseDate(raw);
    }

    private long CountBy(SqliteConnection connection, string sql, string value)
    {
        return GetScalarLong(connection, sql, ("$value", value));
    }

    private long GetScalarLong(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value ?? DBNull.Value);
        }

        var result = command.ExecuteScalar();
        return result is null || result is DBNull ? 0 : Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static string BuildAccountCode(string username)
    {
        return $"{username}-{Guid.NewGuid():N}"[..Math.Min(username.Length + 7, username.Length + 7)];
    }

    private static string BuildDefaultText(string type)
    {
        return type switch
        {
            "audio" => "Nota de voz",
            "image" => "Imagen",
            "file" => "Archivo",
            "sticker" => "Sticker",
            _ => string.Empty
        };
    }

    private static string BuildPreviewText(string type, string text)
    {
        return type switch
        {
            "audio" => "Nota de voz",
            "image" => "Imagen",
            "file" => "Archivo",
            "sticker" => "Sticker",
            _ => text
        };
    }

    private static string CleanText(string? value)
    {
        return Regex.Replace((value ?? string.Empty).Trim(), @"\s+", " ");
    }

    private static string CleanName(string? value)
    {
        return Regex.Replace((value ?? string.Empty).Trim(), @"\s+", " ");
    }

    private static string CleanUsername(string? value)
    {
        return CleanText(value).Replace(" ", string.Empty).ToLowerInvariant();
    }

    private static string CleanMessage(string? value)
    {
        return (value ?? string.Empty).Replace("\r\n", "\n").Trim();
    }

    private static string HashPassword(string password)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string NormalizeExtension(string fileName, string fallback)
    {
        var extension = Path.GetExtension(fileName ?? string.Empty).Trim().ToLowerInvariant();
        return string.IsNullOrWhiteSpace(extension) ? fallback : extension;
    }

    private static string NormalizePublicUrl(string relativePath)
    {
        return "/uploads/" + relativePath.Replace("\\", "/").TrimStart('/');
    }

    private static string? NormalizeMediaUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("/stickers/", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return trimmed.StartsWith("/", StringComparison.Ordinal) ? trimmed : "/" + trimmed;
    }

    private static string UtcNowText()
    {
        return DateTime.UtcNow.ToString("O");
    }

    private static DateTime ParseDate(string? raw)
    {
        return DateTime.TryParse(raw, null, DateTimeStyles.RoundtripKind, out var value)
            ? value
            : DateTime.UtcNow;
    }

    private static DateTime? ReadNullableDateTime(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : ParseDate(reader.GetString(ordinal));
    }
}

sealed record AuthenticatedUser(long Id, string Username);
sealed record UserLookup(long Id, string Username);
sealed record MessageLookup(long Id, long SenderId, string Type, DateTime? DeletedAt);

sealed record RegisterRequest(string DisplayName, string Username, string Email, string Password);
sealed record LoginRequest(string Identifier, string Password);
sealed record CreateMessageRequest(long? ConversationId, string Type, string? Text, string? MediaUrl, double? DurationSeconds, string? StickerCode);
sealed record UpdateMessageRequest(string Text);
sealed record UpdateProfileRequest(string DisplayName, string Bio, string Theme);

sealed record AuthPayloadDto(string Token, BootstrapDto Bootstrap);
sealed record BootstrapDto(SelfUserDto Me, List<ContactDto> Contacts, List<ConversationSummaryDto> Conversations, DashboardDto Dashboard, List<StickerDto> Stickers);
sealed record DashboardDto(int ConversationCount, int MessageCount, int HumanContactCount, string GroupName);
sealed record SelfUserDto(long Id, string DisplayName, string Username, string Email, string Bio, string AvatarUrl, string Theme, string AccountCode);
sealed record ContactDto(long Id, string DisplayName, string Username, string Bio, string AvatarUrl, bool IsBot, long? ConversationId, string Preview, DateTime? LastMessageAt, string StatusLabel);
sealed record ConversationSummaryDto(long Id, ContactDto Contact, MessagePreviewDto? LastMessage, DateTime UpdatedAt, int MessageCount);
sealed record MessagePreviewDto(string Type, string Content, DateTime CreatedAt, long SenderId, string SenderName);
sealed record ConversationDetailDto(long Id, ContactDto Contact, List<MessageDto> Messages, DateTime UpdatedAt);
sealed record MessageDto(long Id, long ConversationId, long SenderId, string SenderName, string SenderAvatarUrl, bool SenderIsBot, string Type, string Text, string? MediaUrl, double? DurationSeconds, DateTime CreatedAt, DateTime? EditedAt, DateTime? DeletedAt, bool CanEdit, bool CanDelete, string? StickerCode);
sealed record AudioUploadDto(string Url, double DurationSeconds);
sealed record MediaUploadDto(string Url, string FileName, string Type);
sealed record StickerDto(string Code, string Label, string Url);
sealed record SimpleStatusDto(bool Ok, string Message);

sealed class ServiceResult<T>
{
    public bool Success { get; init; }
    public int StatusCode { get; init; }
    public string? Error { get; init; }
    public T? Data { get; init; }

    public static ServiceResult<T> Ok(T data) => new() { Success = true, StatusCode = StatusCodes.Status200OK, Data = data };
    public static ServiceResult<T> Created(T data) => new() { Success = true, StatusCode = StatusCodes.Status201Created, Data = data };
    public static ServiceResult<T> BadRequest(string error) => new() { Success = false, StatusCode = StatusCodes.Status400BadRequest, Error = error };
    public static ServiceResult<T> Unauthorized(string error) => new() { Success = false, StatusCode = StatusCodes.Status401Unauthorized, Error = error };
    public static ServiceResult<T> Forbidden(string error) => new() { Success = false, StatusCode = StatusCodes.Status403Forbidden, Error = error };
    public static ServiceResult<T> NotFound(string error) => new() { Success = false, StatusCode = StatusCodes.Status404NotFound, Error = error };
}
