using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using VersionControl.Api.Hubs;
using VersionControl.Api.Services;
using VersionControl.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// ── DbContext ──────────────────────────────────────────────────────────
var dbPath = Path.Combine(Directory.GetCurrentDirectory(), "app.db");

builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseSqlite($"Data Source={dbPath}");
    options.EnableDetailedErrors();
    options.ConfigureWarnings(w =>
        w.Ignore(RelationalEventId.PendingModelChangesWarning));
});

// ── Controllers ────────────────────────────────────────────────────────
builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy =
            System.Text.Json.JsonNamingPolicy.CamelCase;
        // Входящий JSON тоже читаем без учёта регистра — HeartbeatRequest и др.
        o.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
    });

// ── Swagger ────────────────────────────────────────────────────────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title       = "VersionControl API",
        Version     = "v1",
        Description = "Software Version Control & Monitoring System"
    });
});

// ── SignalR ────────────────────────────────────────────────────────────
builder.Services.AddSignalR();

// ── CORS ───────────────────────────────────────────────────────────────
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy
            .SetIsOriginAllowed(_ => true)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials();
    });
});

// ── Background services ────────────────────────────────────────────────
builder.Services.AddHostedService<ComputerOfflineDetector>();

var app = builder.Build();

// ── Миграции БД ───────────────────────────────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    // EF применяет все миграции из __EFMigrationsHistory.
    // Если миграция уже применена — пропускает её, не падает.
    db.Database.Migrate();

    // TpoSyncReports не в EF-модели — создаём вручную (IF NOT EXISTS безопасен)
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS TpoSyncReports (
            Id           TEXT    NOT NULL PRIMARY KEY,
            ComputerName TEXT    NOT NULL DEFAULT '',
            Workshop     TEXT    NOT NULL DEFAULT '',
            TaskType     TEXT    NOT NULL DEFAULT '',
            Success      INTEGER NOT NULL DEFAULT 0,
            Copied       INTEGER NOT NULL DEFAULT 0,
            Moved        INTEGER NOT NULL DEFAULT 0,
            Removed      INTEGER NOT NULL DEFAULT 0,
            Errors       INTEGER NOT NULL DEFAULT 0,
            Log          TEXT    NOT NULL DEFAULT '',
            Timestamp    TEXT    NOT NULL
        );");

    db.Database.ExecuteSqlRaw(@"
        CREATE INDEX IF NOT EXISTS IX_TpoSyncReports_ComputerName_Timestamp
        ON TpoSyncReports (ComputerName, Timestamp DESC);");

    // УБРАН блок ALTER TABLE PolicyPattern — он конфликтовал с миграцией
    // 20260529000001_AddPolicyPatternAndHeartbeat, которая уже добавляет эту колонку.
    // Если колонка есть — Migrate() видит запись в __EFMigrationsHistory и не трогает её.
    // Двойной ALTER вызывал ошибку и переводил API в 503.

    app.Logger.LogInformation("Database ready. Path: {path}", dbPath);
}

// ── Pipeline ───────────────────────────────────────────────────────────
app.UseCors("AllowAll");

// Диагностика ошибок/503
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = 500;
        var ex = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
        app.Logger.LogError(ex, "Unhandled exception (request: {method} {path})",
            context.Request.Method, context.Request.Path.Value);

        context.Response.ContentType = "text/plain";
        await context.Response.WriteAsync(ex?.ToString() ?? "Unknown error");
    });
});

// Логирование ответов по статус-кодам (в т.ч. 503)
app.UseStatusCodePages(async statusCtx =>
{
    var resp = statusCtx.HttpContext.Response;
    // Важно: в UseStatusCodePages часто Response ещё не отправлен,
    // поэтому просто логируем и не трогаем тело.
    app.Logger.LogWarning(
        "StatusCodePages: {statusCode} for {method} {path}",
        resp.StatusCode,
        statusCtx.HttpContext.Request.Method,
        statusCtx.HttpContext.Request.Path.Value);

    await Task.CompletedTask;
});


app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "VersionControl API v1");
    c.RoutePrefix = "swagger";
});

app.UseRouting();
app.MapControllers();
app.MapHub<MonitoringHub>("/hubs/monitoring");

// Explicitly allow SignalR negotiate / websockets through CORS policy
// (defensive; shouldn't hurt even with AllowAll)
app.UseCors("AllowAll");

app.MapGet("/", () => Results.Ok(new
{
    Status = "Running",
    Time   = DateTime.UtcNow,
    Docs   = "/swagger"
}));

app.Run();

