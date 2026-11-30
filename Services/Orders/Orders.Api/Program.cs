using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Orders.Api.HealthChecks;
using Orders.Api.Middlewares;
using Orders.Bll.Interfaces;
using Orders.Bll.Mapping;
using Orders.Bll.Services;
using Orders.Dal.Interfaces;
using Orders.Dal.Repositories;
using Platform.ServiceDefaults.Authorization;

var builder = WebApplication.CreateBuilder(args);

// 1. ServiceDefaults: Serilog, OpenTelemetry, HealthChecks, Service Discovery, Resilience
builder.AddServiceDefaults();

// RabbitMQ messaging client
builder.AddRabbitMQClient("messaging");

// Health checks: Database (orders-db) & Redis (Degraded)
builder.Services.AddOrdersHealthChecks(builder.Configuration);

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

// 2. Database Connection String with Aspire and environment variable override support
var connectionString = builder.Configuration.GetConnectionString("OrdersDb")
    ?? builder.Configuration.GetConnectionString("orders-db")
    ?? builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'OrdersDb' is missing");

// 3. Dependency Injection: Scoped Unit of Work (one connection & transaction per HTTP request)
builder.Services.AddScoped<IUnitOfWork>(_ => new UnitOfWork(connectionString));

// 4. BLL Services & Metrics
builder.Services.AddSingleton<Orders.Api.Metrics.OrderMetrics>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<Orders.Api.IntegrationEvents.ProductPriceChangedHandler>();
builder.Services.AddScoped<Orders.Api.IntegrationEvents.ProductRenamedHandler>();
builder.Services.AddHostedService<Orders.Api.IntegrationEvents.CatalogEventsConsumer>();

// 5. AutoMapper Profiles
builder.Services.AddAutoMapper(cfg =>
{
    cfg.AddProfile<OrderMappingProfile>();
});

// 6. Controllers & JSON Configuration
builder.Services.AddControllers();

// JWT Bearer Authentication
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
    })
    .AddJwtBearer("IdentityServer", options =>
    {
        options.Authority = builder.Configuration["IdentityServer:Authority"] ?? "https://localhost:5005";
        options.Audience = "orders_api";
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    })
    .AddKeycloakJwtBearer(
        serviceName: "keycloak",
        realm: "DevRealmDrivers",
        authenticationScheme: "Keycloak",
        configureOptions: options =>
        {
            options.Audience = "orders-api";
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        });

static bool HasScope(Microsoft.AspNetCore.Authorization.AuthorizationHandlerContext ctx, string scope) =>
    ctx.User.FindAll("scope")
        .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Contains(scope, StringComparer.Ordinal);

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("orders.read", policy =>
    {
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, "IdentityServer");
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(ctx =>
            HasScope(ctx, "orders.read") ||
            HasScope(ctx, "orders_api") ||
            ctx.User.IsInRole("Admin") ||
            ctx.User.IsInRole("Manager") ||
            ctx.User.IsInRole("User"));
    });

    options.AddPolicy("orders.write", policy =>
    {
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, "IdentityServer", "Keycloak");
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(ctx =>
            HasScope(ctx, "orders.write") ||
            HasScope(ctx, "orders_api") ||
            ctx.User.IsInRole("Admin") ||
            ctx.User.IsInRole("Manager"));
    });
});
builder.Services.AddPermissionAuthorization();

// 7. Centralized ProblemDetails & Domain Exception Handler
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = ctx =>
    {
        ctx.ProblemDetails.Instance = $"{ctx.HttpContext.Request.Method} {ctx.HttpContext.Request.Path}";
        ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier;
    };
});
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});

// 8. Swagger / OpenAPI Documentation
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await Orders.Api.Data.OrdersDemoSeeder.SeedAsync(connectionString, app.Logger);
}

// ServiceDefaults Endpoints: HealthChecks (/health, /alive) та CorrelationId Middleware
app.MapDefaultEndpoints();

// Pipeline middleware configuration
app.UseExceptionHandler();
app.UseCors();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGrpcService<Orders.Api.Grpc.OrdersGrpcService>();
app.MapGrpcHealthChecksService();

app.Run();
