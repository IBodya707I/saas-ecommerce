using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Platform.ServiceDefaults;
using Yarp.ReverseProxy;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var jwtSection = builder.Configuration.GetSection("JwtSettings");
var issuer = jwtSection["Issuer"] ?? throw new InvalidOperationException("JwtSettings:Issuer is missing.");
var audience = jwtSection["Audience"] ?? throw new InvalidOperationException("JwtSettings:Audience is missing.");
var secretKey = jwtSection["SecretKey"] ?? throw new InvalidOperationException("JwtSettings:SecretKey is missing.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();

app.Use(async (context, next) =>
{
    var sw = Stopwatch.StartNew();
    await next();

    string? route = null;
    try
    {
        route = context.GetReverseProxyFeature()?.Route?.Config?.RouteId;
    }
    catch (InvalidOperationException)
    {
    }

    if (route != null)
    {
        app.Logger.LogInformation(
            "{Method} {Path} -> route {Route}: {StatusCode} in {Elapsed} ms",
            context.Request.Method,
            context.Request.Path,
            route,
            context.Response.StatusCode,
            sw.ElapsedMilliseconds);
    }
});

app.UseAuthentication();
app.UseAuthorization();

app.MapReverseProxy();

app.MapDefaultEndpoints();

app.Run();
