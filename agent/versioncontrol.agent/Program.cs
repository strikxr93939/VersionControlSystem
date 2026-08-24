using VersionControl.Agent;
using VersionControl.Agent.Services;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    // Должно совпадать с именем службы в deploy/install-service.ps1 (New-Service -Name).
    options.ServiceName = "VersionControlAgent";
});

// ── HTTP client pointing at the API ───────────────────────────────────
builder.Services.AddHttpClient<ApiService>(client =>
{
    var baseUrl = builder.Configuration["Api:BaseUrl"];

    if (string.IsNullOrWhiteSpace(baseUrl))
    {
        baseUrl = "http://127.0.0.1:5186/";
        Console.WriteLine(
            "[WARN] Api:BaseUrl не задан в appsettings.json — используется localhost:5186. " +
            "Для работы в сети пропишите реальный IP сервера.");
    }
    else
    {
        Console.WriteLine($"[INFO] API BaseUrl: {baseUrl}");
    }

    if (!baseUrl.EndsWith('/'))
        baseUrl += '/';

    client.BaseAddress = new Uri(baseUrl);
    client.Timeout     = TimeSpan.FromSeconds(30);
})
.ConfigurePrimaryHttpMessageHandler(() =>
{
    return new HttpClientHandler
    {
        UseProxy = false,
        Proxy = null
    };
});

// ── Agent services ────────────────────────────────────────────────────
builder.Services.AddSingleton<ProcessScanner>();
builder.Services.AddSingleton<VersionDetector>();
builder.Services.AddSingleton<PolicyEvaluator>();
builder.Services.AddSingleton<VersionPolicyChecker>();
builder.Services.AddSingleton<TpoSyncService>();
builder.Services.AddSingleton<TpoTaskRunner>();

// ── Background workers ────────────────────────────────────────────────
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<HeartbeatService>();
builder.Services.AddHostedService<OfflineService>();

var host = builder.Build();
host.Run();