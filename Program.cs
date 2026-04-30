using System.Text.Json;
using System.Text.Json.Serialization;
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
});

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddSingleton<MessengerService>();

var app = builder.Build();
var rootPath = app.Environment.ContentRootPath;
var uploadRoot = Path.Combine(rootPath, "data", "uploads");
var stickerRoot = Path.Combine(rootPath, "stickers");

Directory.CreateDirectory(uploadRoot);
EnsureStickerPack(stickerRoot);

app.UseCors();

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadRoot),
    RequestPath = "/uploads"
});

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(stickerRoot),
    RequestPath = "/stickers",
    ServeUnknownFileTypes = true,
    DefaultContentType = "image/svg+xml"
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

app.MapPost("/api/auth/register", async (RegisterRequest request, MessengerService db) =>
{
    var result = await db.RegisterAsync(request);
    return ToHttpResult(result);
});

app.MapPost("/api/auth/login", async (LoginRequest request, MessengerService db) =>
{
    var result = await db.LoginAsync(request);
    return ToHttpResult(result);
});

app.MapPost("/api/auth/logout", async (HttpContext http, MessengerService db) =>
{
    var token = ReadBearerToken(http);
    if (string.IsNullOrWhiteSpace(token))
    {
        return UnauthorizedResult();
    }

    await db.LogoutAsync(token);
    return Results.Ok(new { ok = true });
});

app.MapGet("/api/bootstrap", async (HttpContext http, MessengerService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.GetBootstrapAsync(user.Id);
    return ToHttpResult(result);
});

app.MapGet("/api/conversations/{conversationId:long}", async (long conversationId, HttpContext http, MessengerService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.GetConversationAsync(user.Id, conversationId);
    return ToHttpResult(result);
});

app.MapPost("/api/messages", async (CreateMessageRequest request, HttpContext http, MessengerService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.CreateMessageAsync(user.Id, request);
    return ToHttpResult(result);
});

app.MapPatch("/api/messages/{messageId:long}", async (long messageId, UpdateMessageRequest request, HttpContext http, MessengerService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.EditMessageAsync(user.Id, messageId, request);
    return ToHttpResult(result);
});

app.MapDelete("/api/messages/{messageId:long}", async (long messageId, HttpContext http, MessengerService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.DeleteMessageAsync(user.Id, messageId);
    return ToHttpResult(result);
});

app.MapPatch("/api/profile", async (UpdateProfileRequest request, HttpContext http, MessengerService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.UpdateProfileAsync(user.Id, request);
    return ToHttpResult(result);
});

app.MapDelete("/api/profile", async (HttpContext http, MessengerService db) =>
{
    var user = await db.GetUserFromTokenAsync(ReadBearerToken(http));
    if (user is null)
    {
        return UnauthorizedResult();
    }

    var result = await db.DeleteProfileAsync(user.Id);
    return ToHttpResult(result);
});

app.MapPost("/api/profile/avatar", async (HttpContext http, MessengerService db) =>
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

app.MapPost("/api/media/audio", async (HttpContext http, MessengerService db) =>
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

app.MapPost("/api/media/file", async (HttpContext http, MessengerService db) =>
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

static void EnsureStickerPack(string stickerRoot)
{
    Directory.CreateDirectory(stickerRoot);

    var stickers = new Dictionary<string, string>
    {
        ["heart-wave.svg"] = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 220 220">
              <defs>
                <linearGradient id="g" x1="0" y1="0" x2="1" y2="1">
                  <stop offset="0%" stop-color="#ff6bae"/>
                  <stop offset="100%" stop-color="#ffc1dc"/>
                </linearGradient>
              </defs>
              <rect width="220" height="220" rx="48" fill="#2a1634"/>
              <path d="M110 172 61 124C31 94 42 51 82 48c15-1 23 8 28 16 5-8 13-17 28-16 40 3 51 46 21 76l-49 48Z" fill="url(#g)"/>
              <path d="M150 150c10-6 17-15 20-24" fill="none" stroke="#fff4fb" stroke-linecap="round" stroke-width="10"/>
            </svg>
            """,
        ["spark-cat.svg"] = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 220 220">
              <rect width="220" height="220" rx="48" fill="#311a3d"/>
              <circle cx="110" cy="118" r="58" fill="#ffd1e6"/>
              <path d="M66 90 82 52l28 28M154 90l-16-38-28 28" fill="#ff8ec5"/>
              <circle cx="91" cy="116" r="8" fill="#331528"/>
              <circle cx="129" cy="116" r="8" fill="#331528"/>
              <path d="M95 140c8 9 22 9 30 0" fill="none" stroke="#331528" stroke-linecap="round" stroke-width="8"/>
              <path d="m179 55 6 14 14 6-14 6-6 14-6-14-14-6 14-6z" fill="#ffe87d"/>
            </svg>
            """,
        ["wow-bunny.svg"] = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 220 220">
              <rect width="220" height="220" rx="48" fill="#27142f"/>
              <ellipse cx="82" cy="67" rx="18" ry="34" fill="#ffb7da"/>
              <ellipse cx="138" cy="67" rx="18" ry="34" fill="#ffb7da"/>
              <circle cx="110" cy="126" r="56" fill="#fff1f8"/>
              <circle cx="92" cy="118" r="7" fill="#2d1121"/>
              <circle cx="128" cy="118" r="7" fill="#2d1121"/>
              <ellipse cx="110" cy="146" rx="18" ry="14" fill="#ff7ab7"/>
              <circle cx="59" cy="84" r="7" fill="#ffe87d"/>
              <circle cx="163" cy="92" r="9" fill="#ffe87d"/>
            </svg>
            """,
        ["rose-star.svg"] = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 220 220">
              <rect width="220" height="220" rx="48" fill="#2e1838"/>
              <path d="m110 34 19 46 50 4-38 32 12 49-43-26-43 26 12-49-38-32 50-4z" fill="#ffd66d"/>
              <circle cx="90" cy="106" r="8" fill="#3a1830"/>
              <circle cx="130" cy="106" r="8" fill="#3a1830"/>
              <path d="M93 130c9 9 25 9 34 0" fill="none" stroke="#3a1830" stroke-linecap="round" stroke-width="8"/>
            </svg>
            """,
        ["love-note.svg"] = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 220 220">
              <rect width="220" height="220" rx="48" fill="#2b1835"/>
              <rect x="48" y="64" width="124" height="92" rx="22" fill="#fff1f8"/>
              <path d="m48 86 62 42 62-42" fill="none" stroke="#ff7ab7" stroke-linecap="round" stroke-linejoin="round" stroke-width="10"/>
              <path d="M117 55c8-13 28-13 36 0 7 11 1 25-12 36l-24 20-24-20c-13-11-19-25-12-36 8-13 28-13 36 0Z" fill="#ff5ea8"/>
            </svg>
            """
    };

    foreach (var sticker in stickers)
    {
        var fullPath = Path.Combine(stickerRoot, sticker.Key);
        if (!File.Exists(fullPath))
        {
            File.WriteAllText(fullPath, sticker.Value);
        }
    }
}
