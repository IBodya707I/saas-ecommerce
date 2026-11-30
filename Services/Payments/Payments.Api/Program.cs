using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Platform.ServiceDefaults.Authorization;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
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
    })
    .AddJwtBearer("IdentityServer", options =>
    {
        options.Authority = builder.Configuration["IdentityServer:Authority"] ?? "https://localhost:5005";
        options.Audience = "payments_api";
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    })
    .AddKeycloakJwtBearer(
        serviceName: "keycloak",
        realm: "DevRealmDrivers",
        authenticationScheme: "Keycloak",
        configureOptions: options =>
        {
            options.Audience = "payments-api";
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        });

static bool HasScope(Microsoft.AspNetCore.Authorization.AuthorizationHandlerContext ctx, string scope) =>
    ctx.User.FindAll("scope")
        .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Contains(scope, StringComparer.Ordinal);

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("payments.access", policy =>
    {
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, "IdentityServer", "Keycloak");
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(ctx =>
            HasScope(ctx, "payments_api") ||
            ctx.User.IsInRole("Admin"));
    });
});
builder.Services.AddPermissionAuthorization();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
