using System.Reflection;
using System.Text;
using HandilyCommerce.Api.Admin;
using HandilyCommerce.Api.Auth;
using HandilyCommerce.Api.Courses;
using HandilyCommerce.Api.Observability;
using HandilyCommerce.Api.OpenApi;
using HandilyCommerce.Api.Options;
using HandilyCommerce.Api.RateLimiting;
using HandilyCommerce.Api.Versioning;
using HandilyCommerce.Application.DependencyInjection;
using HandilyCommerce.Domain.ApiVersion;
using HandilyCommerce.Domain.Changelog;
using HandilyCommerce.Domain.Courses;
using HandilyCommerce.Domain.Leads;
using HandilyCommerce.Domain.Products;
using HandilyCommerce.Domain.Ping;
using HandilyCommerce.Infrastructure.DependencyInjection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Structured logs: console always; Grafana Cloud Loki only when GrafanaLoki__* env vars are set.
// SelfLog → stderr so sink delivery errors (401/404 from Loki) appear in Render logs instead of failing silently.
LoggingSetup.EnableSelfLog(Console.Error);
var lokiEnabled = false;
builder.Host.UseSerilog((context, _, logger) =>
    lokiEnabled = LoggingSetup.Configure(
        logger,
        context.Configuration,
        context.HostingEnvironment.EnvironmentName,
        ProductVersionReader.FromAssembly(Assembly.GetExecutingAssembly())));

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] = GlobalExceptionHandler.GetTraceId(context.HttpContext));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Render (and similar hosts) inject PORT; bind explicitly when present.
// ListenAnyIP avoids a literal http:// URL (Sonar S5332); TLS ends at the edge.
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port) && int.TryParse(port, out var portNumber))
{
    builder.WebHost.ConfigureKestrel(options => options.ListenAnyIP(portNumber));
}

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
builder.Services.AddHttpContextAccessor();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Render / reverse proxies: trust forwarded headers from the edge.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy
            .WithOrigins(
                "https://junioeusebio.github.io",
                "https://handily-commerce-backend.onrender.com",
                "http://localhost:4200",
                "https://localhost:4200")
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
            .WithHeaders("Authorization", "Content-Type", "Accept", SessionCookie.CsrfHeader)
            .AllowCredentials()
            // Lets the admin FE read the download name of GET leads/export (cross-origin).
            .WithExposedHeaders("Content-Disposition");
    });
});

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecurityTransformer>();
    options.AddOperationTransformer<BearerSecurityTransformer>();
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        var api = context.ApplicationServices
            .GetRequiredService<IOptions<ApiOptions>>()
            .Value;
        var httpContext = context.ApplicationServices
            .GetRequiredService<IHttpContextAccessor>()
            .HttpContext;

        document.Info ??= new OpenApiInfo();
        document.Info.Title = api.Title;
        document.Info.Version = api.Version;

        var publicUrl = OpenApiPublicUrl.Resolve(
            api.PublicBaseUrl,
            httpContext?.Request.Scheme,
            httpContext?.Request.Host);

        if (!string.IsNullOrWhiteSpace(publicUrl))
        {
            document.Servers = [new OpenApiServer { Url = publicUrl }];
        }
        else if (document.Servers is { Count: > 0 })
        {
            foreach (var server in document.Servers)
            {
                if (!string.IsNullOrWhiteSpace(server.Url))
                {
                    server.Url = OpenApiPublicUrl.EnsureHttpsForOnRender(server.Url);
                }
            }
        }

        return Task.CompletedTask;
    });
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddJwtAuth(builder.Configuration);
builder.Services.AddIpRateLimiting(builder.Configuration);

var app = builder.Build();

// Development: apply EF migrations when a connection string is configured (Supabase via user-secrets / env).
if (app.Environment.IsDevelopment())
{
    var connectionString = app.Configuration.GetConnectionString("Default");
    if (!string.IsNullOrWhiteSpace(connectionString))
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HandilyCommerce.Infrastructure.Persistence.HandilyCommerceDbContext>();
        await db.Database.MigrateAsync();
    }
}

var apiOptions = app.Services.GetRequiredService<IOptions<ApiOptions>>().Value;
var healthPath = apiOptions.Path("health");
var pingPath = apiOptions.Path("ping");
var apiVersionPath = apiOptions.Path("apiVersion");
var changelogPath = apiOptions.Path("changelog");
var productsPath = apiOptions.Path("products");
var coursesPath = apiOptions.Path("courses");
var leadsPath = apiOptions.Path("leads");
var authPath = apiOptions.Path("auth");
var adminPath = apiOptions.Path("admin");

if (app.Logger.IsEnabled(LogLevel.Information))
{
    app.Logger.LogInformation("Grafana Loki log sink {LokiSink}", lokiEnabled ? "enabled" : "disabled");
}

if (lokiEnabled)
{
    var lokiOptions = GrafanaLokiOptions.FromConfiguration(app.Configuration);
    var lokiSummary = lokiOptions.SafeSummary();
    app.Logger.LogInformation("Grafana Loki target: {LokiTarget}", lokiSummary);
    foreach (var warning in lokiOptions.ConfigurationWarnings())
    {
        app.Logger.LogWarning("Grafana Loki config: {LokiWarning}", warning);
    }
}

// Request summary (method, path without query, status, elapsed) — outermost so it sees the final status.
app.UseSerilogRequestLogging(options =>
    options.GetLevel = (context, _, exception) => LoggingSetup.RequestLevel(context, exception, healthPath));
app.UseExceptionHandler();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    // TLS terminates at the edge on Render; redirect only locally.
    app.UseHttpsRedirection();
}

// CORS before Map* so GitHub Pages (and local Angular) can call the API.
app.UseCors();

// Rate limit: only endpoints with RequireRateLimiting (POST leads, auth/login, auth/refresh). After forwarded headers → real client IP.
app.UseRateLimiter();

// Bearer JWT: only endpoints with RequireAuthorization() are protected; the rest stay public.
app.UseAuthentication();
app.UseAuthorization();

// OpenAPI + Scalar UI available in all environments (needed for Render demo).
app.MapOpenApi();
app.MapScalarApiReference(options =>
{
    options.WithTitle("Handily Commerce API");
});

app.MapHealthChecks(healthPath, new HealthCheckOptions
{
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";

        var service = report.Entries
            .SelectMany(e => e.Value.Data)
            .FirstOrDefault(kv => kv.Key == "service")
            .Value?
            .ToString()
            ?? "handily-commerce-backend";

        await context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            service
        });
    }
});

app.MapGet(pingPath, (IOptions<ApiOptions> options, IPingPort pingPort) =>
    Results.Json(pingPort.GetPing(options.Value.Version)));

app.MapGet(apiVersionPath, (IOptions<ApiOptions> options, IApiVersionPort apiVersionPort) =>
{
    var productVersion = ProductVersionReader.FromAssembly(Assembly.GetExecutingAssembly());
    return Results.Json(apiVersionPort.GetApiVersion(productVersion, options.Value.Version));
});

app.MapGet(changelogPath, (IChangelogPort changelogPort) =>
    Results.Json(changelogPort.GetEntries()));

app.MapGet(productsPath, (IProductPort productPort) =>
    Results.Json(productPort.GetProducts()));

app.MapGet(coursesPath, (ICoursePort coursePort) =>
    Results.Json(coursePort.GetCourses(), CourseJson.SerializerOptions));

// "Fale conosco" leads → Postgres (Leads). 400 ValidationProblem on invalid input, 201 with id on success.
app.MapPost(leadsPath, (CreateLeadCommand command, ILeadPort leadPort) =>
    {
        var result = leadPort.Create(command);
        return result.IsSuccess
            ? Results.Created((string?)null, new { id = result.Lead!.Id })
            : Results.ValidationProblem(result.Errors.ToDictionary());
    })
    .WithName("CreateLead")
    .WithSummary("Registra um contato (lead) do Fale conosco (nome, e-mail, telefone BR, município)")
    .Accepts<CreateLeadCommand>("application/json")
    .Produces(StatusCodes.Status201Created)
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status429TooManyRequests)
    .RequireRateLimiting(LeadRateLimiting.PolicyName);

// Admin CSV export of leads (bearer only, same guard as GET admin/leads). UTF-8 with BOM for Excel.
app.MapGet($"{leadsPath}/export", (string? status, ILeadExportPort leadExportPort) =>
    {
        var result = leadExportPort.Export(status);
        if (!result.IsSuccess)
        {
            return Results.ValidationProblem(result.Errors.ToDictionary());
        }

        var export = result.Value!;
        byte[] csv = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(export.Csv)];
        return Results.File(csv, "text/csv; charset=utf-8", export.FileName);
    })
    .RequireAuthorization()
    .WithTags("Admin")
    .WithName("ExportLeadsCsv")
    .WithSummary("Exporta os leads em CSV (mais novos primeiro; filtro opcional por status)")
    .Produces(StatusCodes.Status200OK, contentType: "text/csv")
    .ProducesValidationProblem()
    .ProducesProblem(StatusCodes.Status401Unauthorized);

// Auth stub (C1): admin from Auth__* env; GET auth/me proves the bearer guard.
app.MapAuthEndpoints(authPath);

// Admin area (bearer only): leads, catalog management and dashboard summary.
app.MapAdminEndpoints(adminPath);

try
{
    await app.RunAsync();
}
finally
{
    // Flush buffered Loki batches on shutdown (Render restarts / spin-down).
    await Log.CloseAndFlushAsync();
}
