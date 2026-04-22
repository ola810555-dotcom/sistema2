using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 50 * 1024 * 1024;
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.WriteIndented = false;
});

builder.Services.AddSingleton<JsonDatabaseService>();

var app = builder.Build();
var rootPath = app.Environment.ContentRootPath;
var uploadRoot = Path.Combine(rootPath, "data", "uploads");
Directory.CreateDirectory(uploadRoot);

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadRoot),
    RequestPath = "/uploads"
});

app.MapGet("/", () => Results.File(Path.Combine(rootPath, "index.html"), "text/html; charset=utf-8"));
app.MapGet("/styles.css", () => Results.File(Path.Combine(rootPath, "styles.css"), "text/css; charset=utf-8"));
app.MapGet("/app.js", () => Results.File(Path.Combine(rootPath, "app.js"), "application/javascript; charset=utf-8"));

app.MapGet("/api/ping", () => Results.Ok(new
{
    ok = true,
    product = "Rose Messenger",
    utcNow = DateTime.UtcNow
}));

app.MapPost("/api/auth/register", async (RegisterRequest request, JsonDatabaseService db) =>
{
    var result = await db.RegisterAsync(request);
    return ToHttpResult(result);
});

app.MapPost("/api/auth/login", async (LoginRequest request, JsonDatabaseService db) =>
{
    var result = await db.LoginAsync(request);
    return ToHttpResult(result);
});

app.MapPost("/api/auth/logout", async (HttpContext http, JsonDatabaseService db) =>
{
    var token = ReadBearerToken(http);
    if (string.IsNullOrWhiteSpace(token))
    {
        return UnauthorizedResult();
    }

    await db.LogoutAsync(token);
    return Results.Ok(new { ok = true });
});

app.MapGet("/api/bootstrap", async (HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var payload = await db.GetBootstrapAsync(user.Id);
    return Results.Ok(payload);
});

app.MapGet("/api/conversations/{conversationId:long}", async (long conversationId, HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.GetConversationAsync(user.Id, conversationId);
    return ToHttpResult(result);
});

app.MapPost("/api/messages", async (CreateMessageRequest request, HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.CreateMessageAsync(user.Id, request);
    return ToHttpResult(result);
});

app.MapPatch("/api/messages/{messageId:long}", async (long messageId, UpdateMessageRequest request, HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.EditMessageAsync(user.Id, messageId, request);
    return ToHttpResult(result);
});

app.MapDelete("/api/messages/{messageId:long}", async (long messageId, HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.DeleteMessageAsync(user.Id, messageId);
    return ToHttpResult(result);
});

app.MapPatch("/api/profile", async (UpdateProfileRequest request, HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.UpdateProfileAsync(user.Id, request);
    return ToHttpResult(result);
});

app.MapPost("/api/profile/avatar", async (HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var form = await http.Request.ReadFormAsync();
    var file = form.Files["file"];
    if (file is null || file.Length == 0)
    {
        return Results.BadRequest(new { error = "Selecciona una imagen para la foto de perfil." });
    }

    var result = await db.SaveAvatarAsync(user.Id, file);
    return ToHttpResult(result);
});

app.MapPost("/api/media/audio", async (HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var form = await http.Request.ReadFormAsync();
    var file = form.Files["file"];
    if (file is null || file.Length == 0)
    {
        return Results.BadRequest(new { error = "No se recibio el audio." });
    }

    double.TryParse(form["durationSeconds"], out var durationSeconds);
    var result = await db.SaveAudioAsync(user.Id, file, durationSeconds);
    return ToHttpResult(result);
});

app.MapPost("/api/media/file", async (HttpContext http, JsonDatabaseService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var form = await http.Request.ReadFormAsync();
    var file = form.Files["file"];
    if (file is null || file.Length == 0)
    {
        return Results.BadRequest(new { error = "No se recibio el archivo." });
    }

    var result = await db.SaveMediaFileAsync(user.Id, file);
    return ToHttpResult(result);
});

app.MapFallback(() => Results.File(Path.Combine(rootPath, "index.html"), "text/html; charset=utf-8"));

app.Run();

static string? ReadBearerToken(HttpContext http)
{
    var raw = http.Request.Headers.Authorization.ToString();
    if (string.IsNullOrWhiteSpace(raw))
    {
        return null;
    }

    return raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        ? raw["Bearer ".Length..].Trim()
        : raw.Trim();
}

static IResult UnauthorizedResult()
{
    return Results.Json(new { error = "Necesitas iniciar sesion." }, statusCode: StatusCodes.Status401Unauthorized);
}

static IResult ToHttpResult<T>(ServiceResult<T> result)
{
    if (result.Success && result.Data is not null)
    {
        return Results.Json(result.Data, statusCode: result.StatusCode);
    }

    return Results.Json(new { error = result.Error ?? "Ocurrio un error." }, statusCode: result.StatusCode);
}

sealed class JsonDatabaseService
{
    private static readonly Regex UsernameRegex = new("^[a-z0-9._-]{3,18}$", RegexOptions.Compiled);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _dbPath;
    private readonly string _uploadRoot;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private AppDatabase _db;

    public JsonDatabaseService(IHostEnvironment environment)
    {
        var dataRoot = Path.Combine(environment.ContentRootPath, "data");
        _uploadRoot = Path.Combine(dataRoot, "uploads");
        _dbPath = Path.Combine(dataRoot, "auralia-db.json");

        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(_uploadRoot);
        Directory.CreateDirectory(Path.Combine(_uploadRoot, "avatars"));
        Directory.CreateDirectory(Path.Combine(_uploadRoot, "audio"));
        Directory.CreateDirectory(Path.Combine(_uploadRoot, "files"));
        Directory.CreateDirectory(Path.Combine(_uploadRoot, "system"));

        EnsureSystemAvatar();
        _db = LoadDatabase();
        EnsureSeedData();
        SaveUnsafe();
    }

    public async Task<ServiceResult<AuthPayloadDto>> RegisterAsync(RegisterRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            CleanExpiredSessionsUnsafe();

            var displayName = CleanText(request.DisplayName);
            var username = CleanText(request.Username).ToLowerInvariant();
            var email = CleanText(request.Email).ToLowerInvariant();
            var password = request.Password?.Trim() ?? string.Empty;

            if (displayName.Length < 2)
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("Escribe un nombre visible valido.");
            }
            if (!UsernameRegex.IsMatch(username))
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("El usuario debe tener de 3 a 18 caracteres y solo minusculas, numeros, punto, guion o guion bajo.");
            }
            if (!email.Contains('@') || !email.Contains('.'))
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("Ingresa un correo valido.");
            }
            if (password.Length < 8)
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("La contrasena debe tener al menos 8 caracteres.");
            }
            if (_db.Users.Any(user => user.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("Ese usuario ya existe.");
            }
            if (_db.Users.Any(user => user.Email.Equals(email, StringComparison.OrdinalIgnoreCase)))
            {
                return ServiceResult<AuthPayloadDto>.BadRequest("Ese correo ya existe.");
            }

            var user = new UserRecord
            {
                Id = _db.NextUserId++,
                AccountCode = BuildAccountCode(username),
                DisplayName = displayName,
                Username = username,
                Email = email,
                PasswordHash = HashPassword(password),
                Bio = "Cuenta lista para conversar en el grupo principal.",
                AvatarUrl = null,
                Theme = "dark",
                IsBot = false,
                Provider = "local",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _db.Users.Add(user);
            EnsureCommunityGroupUnsafe(user);

            var token = CreateSessionUnsafe(user.Id);
            SaveUnsafe();
            return ServiceResult<AuthPayloadDto>.Ok(BuildAuthPayloadUnsafe(user, token));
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
            CleanExpiredSessionsUnsafe();

            var identifier = CleanText(request.Identifier).ToLowerInvariant();
            var password = request.Password?.Trim() ?? string.Empty;
            var user = _db.Users.FirstOrDefault(candidate =>
                !candidate.IsBot &&
                (candidate.Username.Equals(identifier, StringComparison.OrdinalIgnoreCase) ||
                 candidate.Email.Equals(identifier, StringComparison.OrdinalIgnoreCase)));

            if (user is null || user.PasswordHash != HashPassword(password))
            {
                return ServiceResult<AuthPayloadDto>.Unauthorized("Correo, usuario o contrasena incorrectos.");
            }

            var token = CreateSessionUnsafe(user.Id);
            SaveUnsafe();
            return ServiceResult<AuthPayloadDto>.Ok(BuildAuthPayloadUnsafe(user, token));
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
            _db.Sessions.RemoveAll(session => session.Token == token);
            SaveUnsafe();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<UserRecord?> GetUserFromTokenAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        await _gate.WaitAsync();
        try
        {
            CleanExpiredSessionsUnsafe();
            var session = _db.Sessions.FirstOrDefault(candidate => candidate.Token == token);
            if (session is null)
            {
                return null;
            }

            return _db.Users.FirstOrDefault(user => user.Id == session.UserId);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<BootstrapDto> GetBootstrapAsync(long userId)
    {
        await _gate.WaitAsync();
        try
        {
            return BuildBootstrapUnsafe(userId);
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
            var conversation = _db.Conversations.FirstOrDefault(candidate => candidate.Id == conversationId);
            if (conversation is null || !conversation.ParticipantIds.Contains(userId))
            {
                return ServiceResult<ConversationDetailDto>.NotFound("No encontramos esa conversacion.");
            }

            var detail = BuildConversationDetailUnsafe(userId, conversation);
            return ServiceResult<ConversationDetailDto>.Ok(detail);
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
            var sender = GetUserUnsafe(userId);
            if (sender is null)
            {
                return ServiceResult<ConversationDetailDto>.Unauthorized("Tu sesion ya no es valida.");
            }
            var type = string.IsNullOrWhiteSpace(request.Type) ? "text" : request.Type.Trim().ToLowerInvariant();
            if (type != "text" && type != "audio" && type != "image" && type != "file")
            {
                return ServiceResult<ConversationDetailDto>.BadRequest("Tipo de mensaje no soportado.");
            }

            ConversationRecord? conversation = null;
            if (request.ConversationId.HasValue)
            {
                conversation = _db.Conversations.FirstOrDefault(candidate => candidate.Id == request.ConversationId.Value);
                if (conversation is null || !conversation.ParticipantIds.Contains(userId))
                {
                    return ServiceResult<ConversationDetailDto>.NotFound("La conversacion no existe.");
                }
            }
            else if (request.ContactId.HasValue)
            {
                var contact = GetUserUnsafe(request.ContactId.Value);
                if (contact is null)
                {
                    return ServiceResult<ConversationDetailDto>.NotFound("No encontramos ese contacto.");
                }

                conversation = EnsureDirectConversationUnsafe(userId, contact.Id);
            }

            if (conversation is null)
            {
                return ServiceResult<ConversationDetailDto>.BadRequest("Hace falta la conversacion o el contacto.");
            }

            if (type == "text")
            {
                var text = CleanText(request.Text);
                if (text.Length == 0)
                {
                    return ServiceResult<ConversationDetailDto>.BadRequest("Escribe un mensaje antes de enviarlo.");
                }

                AddMessageUnsafe(conversation.Id, userId, "text", text, null, null);
            }
            else if (type == "audio")
            {
                if (string.IsNullOrWhiteSpace(request.MediaUrl))
                {
                    return ServiceResult<ConversationDetailDto>.BadRequest("No se recibio el audio para la nota de voz.");
                }

                AddMessageUnsafe(conversation.Id, userId, "audio", "Nota de voz", request.MediaUrl, request.DurationSeconds);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(request.MediaUrl))
                {
                    return ServiceResult<ConversationDetailDto>.BadRequest("No se recibio el archivo.");
                }

                var label = CleanText(request.Text);
                AddMessageUnsafe(conversation.Id, userId, type, string.IsNullOrWhiteSpace(label) ? "Archivo" : label, request.MediaUrl, null);
            }

            conversation.UpdatedAt = DateTime.UtcNow;
            SaveUnsafe();

            var detail = BuildConversationDetailUnsafe(userId, conversation);

            return ServiceResult<ConversationDetailDto>.Created(detail);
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
            var message = _db.Messages.FirstOrDefault(candidate => candidate.Id == messageId);
            if (message is null)
            {
                return ServiceResult<MessageDto>.NotFound("No encontramos el mensaje.");
            }
            if (message.SenderId != userId || message.Type != "text" || message.DeletedAt is not null)
            {
                return ServiceResult<MessageDto>.Forbidden("Solo puedes editar tus mensajes de texto activos.");
            }

            var text = CleanText(request.Text);
            if (text.Length == 0)
            {
                return ServiceResult<MessageDto>.BadRequest("Escribe el nuevo mensaje.");
            }

            message.Text = text;
            message.EditedAt = DateTime.UtcNow;
            message.UpdatedAt = DateTime.UtcNow;

            var conversation = _db.Conversations.First(candidate => candidate.Id == message.ConversationId);
            conversation.UpdatedAt = DateTime.UtcNow;
            SaveUnsafe();

            return ServiceResult<MessageDto>.Ok(ToMessageDto(message, userId));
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
            var message = _db.Messages.FirstOrDefault(candidate => candidate.Id == messageId);
            if (message is null)
            {
                return ServiceResult<MessageDto>.NotFound("No encontramos el mensaje.");
            }
            if (message.SenderId != userId || message.DeletedAt is not null)
            {
                return ServiceResult<MessageDto>.Forbidden("Solo puedes borrar tus propios mensajes activos.");
            }

            message.Text = "Mensaje eliminado";
            message.DeletedAt = DateTime.UtcNow;
            message.EditedAt = null;
            message.UpdatedAt = DateTime.UtcNow;

            var conversation = _db.Conversations.First(candidate => candidate.Id == message.ConversationId);
            conversation.UpdatedAt = DateTime.UtcNow;
            SaveUnsafe();

            return ServiceResult<MessageDto>.Ok(ToMessageDto(message, userId));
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
            var user = GetUserUnsafe(userId);
            if (user is null)
            {
                return ServiceResult<SelfUserDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var displayName = CleanText(request.DisplayName);
            var bio = CleanText(request.Bio);
            var theme = CleanText(request.Theme).ToLowerInvariant();

            if (displayName.Length < 2)
            {
                return ServiceResult<SelfUserDto>.BadRequest("El nombre visible debe tener al menos 2 caracteres.");
            }
            if (theme != "dark" && theme != "light")
            {
                return ServiceResult<SelfUserDto>.BadRequest("El tema debe ser dark o light.");
            }

            user.DisplayName = displayName;
            user.Bio = bio.Length > 180 ? bio[..180] : bio;
            user.Theme = theme;
            user.UpdatedAt = DateTime.UtcNow;
            SaveUnsafe();

            return ServiceResult<SelfUserDto>.Ok(ToSelfDto(user));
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
            var user = GetUserUnsafe(userId);
            if (user is null)
            {
                return ServiceResult<SelfUserDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var extension = NormalizeExtension(file.FileName, ".png");
            if (!new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg" }.Contains(extension))
            {
                return ServiceResult<SelfUserDto>.BadRequest("Formato de imagen no soportado.");
            }

            var relativePath = Path.Combine("avatars", $"{user.Id}_{Guid.NewGuid():N}{extension}");
            var absolutePath = Path.Combine(_uploadRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);

            await using (var stream = File.Create(absolutePath))
            {
                await file.CopyToAsync(stream);
            }

            user.AvatarUrl = "/" + relativePath.Replace("\\", "/");
            user.UpdatedAt = DateTime.UtcNow;
            SaveUnsafe();
            return ServiceResult<SelfUserDto>.Ok(ToSelfDto(user));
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
            var user = GetUserUnsafe(userId);
            if (user is null)
            {
                return ServiceResult<AudioUploadDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var extension = NormalizeExtension(file.FileName, ".webm");
            if (!new[] { ".webm", ".ogg", ".wav", ".mp3", ".m4a" }.Contains(extension))
            {
                extension = ".webm";
            }

            var relativePath = Path.Combine("audio", $"{user.Id}_{Guid.NewGuid():N}{extension}");
            var absolutePath = Path.Combine(_uploadRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);

            await using (var stream = File.Create(absolutePath))
            {
                await file.CopyToAsync(stream);
            }

            return ServiceResult<AudioUploadDto>.Ok(new AudioUploadDto(
                "/" + relativePath.Replace("\\", "/"),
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
            var user = GetUserUnsafe(userId);
            if (user is null)
            {
                return ServiceResult<MediaUploadDto>.Unauthorized("Tu sesion ya no es valida.");
            }

            var extension = NormalizeExtension(file.FileName, ".bin");
            var imageExtensions = new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp" };
            var type = imageExtensions.Contains(extension) ? "image" : "file";

            var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(file.FileName) ? $"archivo{extension}" : file.FileName);
            var relativePath = Path.Combine("files", $"{user.Id}_{Guid.NewGuid():N}{extension}");
            var absolutePath = Path.Combine(_uploadRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);

            await using (var stream = File.Create(absolutePath))
            {
                await file.CopyToAsync(stream);
            }

            return ServiceResult<MediaUploadDto>.Ok(new MediaUploadDto(
                "/" + relativePath.Replace("\\", "/"),
                safeName,
                type));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ScheduleBotReplyAsync(long conversationId, long userId, string prompt)
    {
        await Task.Delay(1100);
        await _gate.WaitAsync();
        try
        {
            var user = GetUserUnsafe(userId);
            var bot = GetMetaBotUnsafe();
            var conversation = _db.Conversations.FirstOrDefault(candidate => candidate.Id == conversationId);
            if (user is null || conversation is null)
            {
                return;
            }

            var reply = BuildMetaReply(prompt, user.DisplayName);
            AddMessageUnsafe(conversation.Id, bot.Id, "text", reply, null, null);
            conversation.UpdatedAt = DateTime.UtcNow;
            SaveUnsafe();
        }
        finally
        {
            _gate.Release();
        }
    }

    private AuthPayloadDto BuildAuthPayloadUnsafe(UserRecord user, string token)
    {
        return new AuthPayloadDto(token, BuildBootstrapUnsafe(user.Id));
    }

    private BootstrapDto BuildBootstrapUnsafe(long userId)
    {
        var user = GetUserUnsafe(userId)!;
        var community = EnsureCommunityGroupUnsafe(user);
        var contacts = _db.Users
            .Where(candidate => candidate.Id != userId && !candidate.IsBot)
            .OrderByDescending(candidate => candidate.IsBot || IsUserOnlineUnsafe(candidate.Id))
            .ThenBy(candidate => candidate.DisplayName)
            .Select(candidate => ToContactDto(candidate, userId))
            .ToList();

        var conversations = new List<ConversationSummaryDto> { BuildConversationSummaryUnsafe(userId, community) };
        var totalMessages = _db.Messages.Count(message =>
        {
            var conversation = _db.Conversations.FirstOrDefault(candidate => candidate.Id == message.ConversationId);
            return conversation is not null && conversation.ParticipantIds.Contains(userId);
        });

        return new BootstrapDto(
            ToSelfDto(user),
            contacts,
            conversations,
            new DashboardDto(
                conversations.Count,
                totalMessages,
                contacts.Count,
                false,
                community.Title ?? "Comunidad"));
    }

    private ConversationDetailDto BuildConversationDetailUnsafe(long userId, ConversationRecord conversation)
    {
        var contact = BuildConversationIdentityUnsafe(userId, conversation);
        var messages = _db.Messages
            .Where(message => message.ConversationId == conversation.Id)
            .OrderBy(message => message.CreatedAt)
            .Select(message => ToMessageDto(message, userId))
            .ToList();

        return new ConversationDetailDto(
            conversation.Id,
            contact,
            messages,
            conversation.UpdatedAt);
    }

    private List<ConversationSummaryDto> GetConversationSummariesUnsafe(long userId)
    {
        return _db.Conversations
            .Where(conversation => conversation.ParticipantIds.Contains(userId))
            .OrderByDescending(conversation => conversation.UpdatedAt)
            .Select(conversation => BuildConversationSummaryUnsafe(userId, conversation))
            .ToList();
    }

    private ConversationSummaryDto BuildConversationSummaryUnsafe(long userId, ConversationRecord conversation)
    {
        var lastMessage = _db.Messages
            .Where(message => message.ConversationId == conversation.Id)
            .OrderByDescending(message => message.CreatedAt)
            .FirstOrDefault();

        return new ConversationSummaryDto(
            conversation.Id,
            BuildConversationIdentityUnsafe(userId, conversation),
            lastMessage is null ? null : ToMessagePreviewDto(lastMessage),
            conversation.UpdatedAt,
            _db.Messages.Count(message => message.ConversationId == conversation.Id));
    }

    private ContactDto BuildConversationIdentityUnsafe(long userId, ConversationRecord conversation)
    {
        if (conversation.Type == "group")
        {
            return new ContactDto(
                conversation.Id,
                string.IsNullOrWhiteSpace(conversation.Title) ? "Grupo" : conversation.Title!,
                "grupo",
                "Chat grupal compartido para todos los usuarios conectados.",
                "",
                false,
                conversation.Id,
                "Grupo activo",
                conversation.UpdatedAt,
                "Grupo");
        }

        var contactId = conversation.ParticipantIds.First(id => id != userId);
        var contact = GetUserUnsafe(contactId)!;
        return ToContactDto(contact, userId);
    }

    private ContactDto ToContactDto(UserRecord user, long viewerId)
    {
        var conversation = _db.Conversations
            .Where(candidate => candidate.ParticipantIds.Contains(viewerId) && candidate.ParticipantIds.Contains(user.Id))
            .OrderByDescending(candidate => candidate.UpdatedAt)
            .FirstOrDefault();
        var lastMessage = conversation is null
            ? null
            : _db.Messages.Where(message => message.ConversationId == conversation.Id).OrderByDescending(message => message.CreatedAt).FirstOrDefault();

        return new ContactDto(
            user.Id,
            user.DisplayName,
            user.Username,
            user.Bio,
            NormalizePublicUrl(user.AvatarUrl),
            user.IsBot,
            conversation?.Id,
            lastMessage is null ? (user.IsBot ? "Asistente listo para ayudarte." : "Disponible en el grupo.") : BuildPreviewText(lastMessage),
            lastMessage?.CreatedAt,
            user.IsBot ? "IA lista" : (IsUserOnlineUnsafe(user.Id) ? "Conectado ahora" : "Sin conexion"));
    }

    private SelfUserDto ToSelfDto(UserRecord user)
    {
        return new SelfUserDto(
            user.Id,
            user.DisplayName,
            user.Username,
            user.Email,
            user.Bio,
            NormalizePublicUrl(user.AvatarUrl),
            user.Theme,
            user.AccountCode);
    }

    private MessageDto ToMessageDto(MessageRecord message, long viewerId)
    {
        var sender = GetUserUnsafe(message.SenderId)!;
        return new MessageDto(
            message.Id,
            message.ConversationId,
            sender.Id,
            sender.DisplayName,
            NormalizePublicUrl(sender.AvatarUrl),
            sender.IsBot,
            message.Type,
            message.Text,
            NormalizePublicUrl(message.MediaUrl),
            message.DurationSeconds,
            message.CreatedAt,
            message.EditedAt,
            message.DeletedAt,
            sender.Id == viewerId && message.Type == "text" && message.DeletedAt is null,
            sender.Id == viewerId && message.DeletedAt is null);
    }

    private MessagePreviewDto ToMessagePreviewDto(MessageRecord message)
    {
        var sender = GetUserUnsafe(message.SenderId)!;
        return new MessagePreviewDto(
            message.Type,
            BuildPreviewText(message),
            message.CreatedAt,
            sender.Id,
            sender.DisplayName);
    }

    private string BuildPreviewText(MessageRecord message)
    {
        if (message.DeletedAt is not null)
        {
            return "Mensaje eliminado";
        }

        return message.Type == "audio" ? "Nota de voz" : message.Text;
    }

    private long AddMessageUnsafe(long conversationId, long senderId, string type, string text, string? mediaUrl, double? durationSeconds)
    {
        var now = DateTime.UtcNow;
        var message = new MessageRecord
        {
            Id = _db.NextMessageId++,
            ConversationId = conversationId,
            SenderId = senderId,
            Type = type,
            Text = text,
            MediaUrl = mediaUrl,
            DurationSeconds = durationSeconds,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Messages.Add(message);
        return message.Id;
    }

    private ConversationRecord EnsureCommunityGroupUnsafe(UserRecord user)
    {
        var group = _db.Conversations.FirstOrDefault(candidate => candidate.Type == "group");
        if (group is null)
        {
            group = new ConversationRecord
            {
                Id = _db.NextConversationId++,
                Type = "group",
                Title = "Rose Messenger",
                ParticipantIds = [],
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _db.Conversations.Add(group);
        }

        foreach (var memberId in _db.Users.Where(candidate => !candidate.IsBot).Select(candidate => candidate.Id))
        {
            if (!group.ParticipantIds.Contains(memberId))
            {
                group.ParticipantIds.Add(memberId);
            }
        }

        if (!_db.Messages.Any(message => message.ConversationId == group.Id))
        {
            AddMessageUnsafe(group.Id, user.Id, "text", "Bienvenidos al grupo principal. Aqui pueden escribir, editar, borrar, mandar audios, fotos y documentos.", null, null);
        }

        group.UpdatedAt = DateTime.UtcNow;
        return group;
    }

    private ConversationRecord EnsureDirectConversationUnsafe(long firstUserId, long secondUserId)
    {
        var participantIds = new[] { firstUserId, secondUserId }.OrderBy(value => value).ToArray();
        var existing = _db.Conversations.FirstOrDefault(candidate =>
            candidate.Type == "direct" &&
            candidate.ParticipantIds.Count == 2 &&
            candidate.ParticipantIds.OrderBy(value => value).SequenceEqual(participantIds));

        if (existing is not null)
        {
            return existing;
        }

        var conversation = new ConversationRecord
        {
            Id = _db.NextConversationId++,
            Type = "direct",
            ParticipantIds = participantIds.ToList(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.Conversations.Add(conversation);
        return conversation;
    }

    private string CreateSessionUnsafe(long userId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        _db.Sessions.RemoveAll(session => session.UserId == userId);
        _db.Sessions.Add(new SessionRecord
        {
            Token = token,
            UserId = userId,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(30)
        });

        return token;
    }

    private void CleanExpiredSessionsUnsafe()
    {
        _db.Sessions.RemoveAll(session => session.ExpiresAt <= DateTime.UtcNow);
    }

    private UserRecord? GetUserUnsafe(long userId)
    {
        return _db.Users.FirstOrDefault(user => user.Id == userId);
    }

    private UserRecord GetMetaBotUnsafe()
    {
        return _db.Users.First(user => user.IsBot);
    }

    private bool IsUserOnlineUnsafe(long userId)
    {
        return _db.Sessions.Any(session => session.UserId == userId && session.ExpiresAt > DateTime.UtcNow);
    }

    private void EnsureSeedData()
    {
        if (_db.Conversations.Any(conversation => conversation.Type == "group"))
        {
            return;
        }

        _db.Conversations.Add(new ConversationRecord
        {
            Id = _db.NextConversationId++,
            Type = "group",
            Title = "Rose Messenger",
            ParticipantIds = [],
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
    }

    private string BuildMetaReply(string prompt, string displayName)
    {
        var lower = CleanText(prompt).ToLowerInvariant();
        var firstName = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "amigo";

        if (lower.Contains("voz") || lower.Contains("audio") || lower.Contains("nota"))
        {
            return $"Listo {firstName}, ya puedes grabar notas de voz desde el boton del microfono y escucharlas desde cualquier dispositivo en tu red.";
        }
        if (lower.Contains("oscuro") || lower.Contains("claro") || lower.Contains("tema"))
        {
            return "El modo oscuro y el claro se cambian desde Configuracion. El tema se guarda para tu cuenta y vuelve cuando inicias sesion.";
        }
        if (lower.Contains("foto") || lower.Contains("perfil") || lower.Contains("avatar"))
        {
            return "Sube tu foto desde Configuracion y se vera en conversaciones, inicio y lista de contactos.";
        }
        if (lower.Contains("diseno") || lower.Contains("ui") || lower.Contains("color"))
        {
            return "Te deje una interfaz mas limpia, con pantallas separadas de Inicio, Conversaciones y Configuracion para que se sienta como app completa.";
        }
        if (lower.Contains("ip") || lower.Contains("red"))
        {
            return "Abre la app con la IP del servidor en tu navegador y los otros usuarios de tu misma red veran los mensajes al refrescar automatico.";
        }

        return $"Mensaje recibido, {firstName}. Estoy funcionando como asistente local y te ayudo con conversaciones, perfil, voz, tema y uso por IP.";
    }

    private AppDatabase LoadDatabase()
    {
        if (!File.Exists(_dbPath))
        {
            return new AppDatabase();
        }

        try
        {
            var raw = File.ReadAllText(_dbPath);
            var parsed = JsonSerializer.Deserialize<AppDatabase>(raw, _jsonOptions);
            return parsed ?? new AppDatabase();
        }
        catch
        {
            return new AppDatabase();
        }
    }

    private void SaveUnsafe()
    {
        var json = JsonSerializer.Serialize(_db, _jsonOptions);
        File.WriteAllText(_dbPath, json, Encoding.UTF8);
    }

    private string NormalizePublicUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }
        if (value.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }
        if (value.StartsWith("/", StringComparison.OrdinalIgnoreCase))
        {
            return "/uploads" + value;
        }

        return "/uploads/" + value.TrimStart('/');
    }

    private void EnsureSystemAvatar()
    {
        var systemDir = Path.Combine(_uploadRoot, "system");
        Directory.CreateDirectory(systemDir);
        var avatarPath = Path.Combine(systemDir, "meta-ia.svg");
        if (File.Exists(avatarPath))
        {
            return;
        }

        var svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 200">
              <defs>
                <linearGradient id="g" x1="0%" y1="0%" x2="100%" y2="100%">
                  <stop offset="0%" stop-color="#0ed7b5"/>
                  <stop offset="100%" stop-color="#1a7dff"/>
                </linearGradient>
              </defs>
              <rect width="200" height="200" rx="52" fill="#08131e"/>
              <circle cx="100" cy="100" r="70" fill="url(#g)" opacity="0.95"/>
              <path d="M63 124V76h20l17 26l17-26h20v48h-16V99l-16 24h-10L79 99v25Z" fill="#041018"/>
            </svg>
            """;

        File.WriteAllText(avatarPath, svg, Encoding.UTF8);
    }

    private static string BuildAccountCode(string username)
    {
        return username.Length <= 30 ? username : username[..30];
    }

    private static string NormalizeExtension(string fileName, string fallback)
    {
        var extension = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(extension))
        {
            return fallback;
        }

        return extension.Trim().ToLowerInvariant();
    }

    private static string HashPassword(string password)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string CleanText(string? value)
    {
        return (value ?? string.Empty).Trim();
    }
}

sealed class AppDatabase
{
    public long NextUserId { get; set; } = 1;
    public long NextConversationId { get; set; } = 1;
    public long NextMessageId { get; set; } = 1;
    public List<UserRecord> Users { get; set; } = [];
    public List<ConversationRecord> Conversations { get; set; } = [];
    public List<MessageRecord> Messages { get; set; } = [];
    public List<SessionRecord> Sessions { get; set; } = [];
}

sealed class UserRecord
{
    public long Id { get; set; }
    public string AccountCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Bio { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public string Theme { get; set; } = "dark";
    public bool IsBot { get; set; }
    public string Provider { get; set; } = "local";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

sealed class ConversationRecord
{
    public long Id { get; set; }
    public string Type { get; set; } = "direct";
    public string? Title { get; set; }
    public List<long> ParticipantIds { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

sealed class MessageRecord
{
    public long Id { get; set; }
    public long ConversationId { get; set; }
    public long SenderId { get; set; }
    public string Type { get; set; } = "text";
    public string Text { get; set; } = string.Empty;
    public string? MediaUrl { get; set; }
    public double? DurationSeconds { get; set; }
    public DateTime? EditedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

sealed class SessionRecord
{
    public string Token { get; set; } = string.Empty;
    public long UserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

sealed record RegisterRequest(string DisplayName, string Username, string Email, string Password);
sealed record LoginRequest(string Identifier, string Password);
sealed record CreateMessageRequest(long? ConversationId, long? ContactId, string Type, string? Text, string? MediaUrl, double? DurationSeconds);
sealed record UpdateMessageRequest(string Text);
sealed record UpdateProfileRequest(string DisplayName, string Bio, string Theme);

sealed record AuthPayloadDto(string Token, BootstrapDto Bootstrap);
sealed record BootstrapDto(SelfUserDto Me, List<ContactDto> Contacts, List<ConversationSummaryDto> Conversations, DashboardDto Dashboard);
sealed record DashboardDto(int ConversationCount, int MessageCount, int HumanContactCount, bool MetaAiReady, string MetaAiName);
sealed record SelfUserDto(long Id, string DisplayName, string Username, string Email, string Bio, string AvatarUrl, string Theme, string AccountCode);
sealed record ContactDto(long Id, string DisplayName, string Username, string Bio, string AvatarUrl, bool IsBot, long? ConversationId, string Preview, DateTime? LastMessageAt, string StatusLabel);
sealed record ConversationSummaryDto(long Id, ContactDto Contact, MessagePreviewDto? LastMessage, DateTime UpdatedAt, int MessageCount);
sealed record MessagePreviewDto(string Type, string Content, DateTime CreatedAt, long SenderId, string SenderName);
sealed record ConversationDetailDto(long Id, ContactDto Contact, List<MessageDto> Messages, DateTime UpdatedAt);
sealed record MessageDto(long Id, long ConversationId, long SenderId, string SenderName, string SenderAvatarUrl, bool SenderIsBot, string Type, string Text, string? MediaUrl, double? DurationSeconds, DateTime CreatedAt, DateTime? EditedAt, DateTime? DeletedAt, bool CanEdit, bool CanDelete);
sealed record AudioUploadDto(string Url, double DurationSeconds);
sealed record MediaUploadDto(string Url, string FileName, string Type);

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
