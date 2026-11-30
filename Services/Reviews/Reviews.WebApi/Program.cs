using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Reviews.Application;
using Reviews.Application.Common.Mappings;
using Reviews.Infrastructure;
using Reviews.Infrastructure.Seeding;
using Reviews.WebApi.HealthChecks;
using Reviews.WebApi.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// 1. ServiceDefaults: Serilog, OpenTelemetry, HealthChecks, Service Discovery, Resilience
builder.AddServiceDefaults();

// RabbitMQ messaging client
builder.AddRabbitMQClient("messaging");

// Health checks: Database (reviews-db) & Redis (Degraded)
builder.Services.AddReviewsHealthChecks(builder.Configuration);

// Configure Kestrel to support HTTP/1.1 (REST) and HTTP/2 (gRPC)
builder.WebHost.ConfigureKestrel(options =>
{
    options.ConfigureEndpointDefaults(listenOptions =>
    {
        listenOptions.Protocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http1AndHttp2;
    });
});

builder.Services.AddGrpc(options =>
{
    options.Interceptors.Add<Platform.ServiceDefaults.Grpc.LoggingInterceptor>();
});
builder.Services.AddGrpcHealthChecks();

builder.AddRedisDistributedCache("redis",
    configureSettings: settings => settings.DisableHealthChecks = true,
    configureOptions: options =>
    {
        options.ConnectTimeout = 1000;
        options.AbortOnConnectFail = false;
    });
builder.Services.AddMemoryCache(options =>
{
    options.SizeLimit = 10_000;
    options.CompactionPercentage = 0.05;
});

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSingleton<Reviews.Infrastructure.Persistence.IProcessedEventsStore, Reviews.Infrastructure.Persistence.MongoProcessedEventsStore>();
builder.Services.AddScoped<Reviews.WebApi.IntegrationEvents.ProductRenamedHandler>();
builder.Services.AddHostedService<Reviews.WebApi.IntegrationEvents.CatalogEventsConsumer>();

builder.Services.AddAutoMapper(cfg =>
{
    cfg.AddMaps(typeof(ReviewProfile).Assembly);
});

builder.Services.AddControllers();

var jwtSection = builder.Configuration.GetSection("JwtSettings");
var jwtIssuer = jwtSection["Issuer"] ?? "saas-ecommerce-auth";
var jwtAudience = jwtSection["Audience"] ?? "saas-ecommerce-clients";
var jwtSecretKey = jwtSection["SecretKey"] ?? "dev-super-secret-jwt-signing-key-change-in-production-min-32-chars!";

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecretKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// ServiceDefaults Endpoints: HealthChecks (/health, /alive) та CorrelationId Middleware
app.MapDefaultEndpoints();

using (var scope = app.Services.CreateScope())
{
    try
    {
        var seeder = scope.ServiceProvider.GetRequiredService<IDataSeeder>();
        await seeder.SeedAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Seeding was skipped or deferred (MongoDB might not be running yet).");
    }
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGrpcService<Reviews.WebApi.Grpc.ReviewsGrpcService>();
app.MapGrpcHealthChecksService();

app.Run();
