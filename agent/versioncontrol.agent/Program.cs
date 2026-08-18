using VersionControl.Agent;
using VersionControl.Agent.Services;

// ensure OfflineService is visible


var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "VersionControl Agent";
});

// ── HTTP client pointing at the API ───────────────────────────────────
builder.Services.AddHttpClient<ApiService>(client =>
{
    // БАГ #7 ИСПРАВЛЕН: явная проверка конфига с понятным сообщением об ошибке.
    // Раньше при неверном конфиге агент молча падал на localhost и не отправлял данные.
    var baseUrl = builder.Configuration["Api:BaseUrl"];

    if (string.IsNullOrWhiteSpace(baseUrl))
    {
        // Fallback для локального тестирования — логируем предупреждение
        baseUrl = "http://127.0.0.1:5186/";
        Console.WriteLine(
            "[WARN] Api:BaseUrl не задан в appsettings.json — используется localhost:5186. " +
            "Для работы в сети пропишите реальный IP сервера.");
    }
    else
    {
        Console.WriteLine($"[INFO] API BaseUrl: {baseUrl}");
    }

    // Гарантируем trailing slash — BaseAddress требует его для правильной работы
    if (!baseUrl.EndsWith('/'))
        baseUrl += '/';

    client.BaseAddress = new Uri(baseUrl);
    client.Timeout     = TimeSpan.FromSeconds(30);
})
.ConfigurePrimaryHttpMessageHandler(() =>
{
    // В Windows могут быть включены системные proxy'ы, и они ломают доступ к localhost.
    // Мы отключаем proxy для исходящих запросов из агента, т.к. BaseUrl в dev = localhost.
    // Для production можно снять/переопределить, но текущая цель — убрать Squid/503.

    return new HttpClientHandler
    {
        // force disable proxy even if environment / system proxy settings exist
        UseProxy = false,
        Proxy = null
    };
});

// ── Agent services ────────────────────────────────────────────────────
builder.Services.AddSingleton<ProcessScanner>();
builder.Services.AddSingleton<VersionDetector>();
builder.Services.AddSingleton<PolicyEvaluator>();
builder.Services.AddSingleton<VersionPolicyChecker>();
// TpoNameNormalizer — статический класс, используется напрямую без DI
builder.Services.AddSingleton<TpoSyncService>();
builder.Services.AddSingleton<TpoTaskRunner>();


// ── Background workers ────────────────────────────────────────────────
builder.Services.AddHostedService<Worker>();          // policy scan every 10 s
builder.Services.AddHostedService<HeartbeatService>(); // heartbeat every 30 s
builder.Services.AddHostedService<OfflineService>();   // send offline on sleep/hibernate (fallback service_stop)


var host = builder.Build();
host.Run();
