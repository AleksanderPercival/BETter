using BETter.Api.Background;
using BETter.Api.Endpoints;
using BETter.Api.Hubs;
using BETter.Domain.Ports;
using BETter.Domain.Services;
using BETter.Infrastructure;
using BETter.Infrastructure.Live;
using BETter.Infrastructure.Persistence;
using BETter.Wallet.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Inside (Domain & Wallet) services
builder.Services.AddSingleton<ICouponCalculator>(_ => new CouponCalculator());
builder.Services.AddSingleton<IAntiCorrelationValidator, AntiCorrelationValidator>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IWalletService, WalletService>();
builder.Services.AddScoped<IWalletPort>(sp => sp.GetRequiredService<IWalletService>());

// Outside (SignalR + Live Background Service + Infrastructure)
builder.Services.AddSignalR();
builder.Services.AddSingleton<ILiveBettingBroadcaster, SignalRLiveBettingBroadcaster>();
builder.Services.AddBetterInfrastructure(builder.Configuration);
builder.Services.AddHostedService<LiveOfferBackgroundService>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendDev", policy =>
    {
        policy
            .WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

// Inicjalizacja schematu bazy danych (migracje Code-First dla PostgreSQL, EnsureCreated dla InMemory) i konta demo
using (var scope = app.Services.CreateScope())
{
    try
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<BetterDbContext>();
        if (dbContext.Database.IsRelational())
        {
            await dbContext.Database.MigrateAsync();
        }
        else
        {
            await dbContext.Database.EnsureCreatedAsync();
        }

        var walletProvisioner = scope.ServiceProvider.GetRequiredService<IPrototypeWalletProvisioner>();
        await walletProvisioner.EnsureWalletExistsAsync(PrototypeWalletProvisioner.DemoUserId);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(
            ex,
            "Database startup initialization skipped (verify PostgreSQL container via 'docker compose -f Backend/docker-compose.yml up -d').");
    }
}

app.UseCors("FrontendDev");

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    service = "BETter.Api",
    timestampUtc = DateTimeOffset.UtcNow
}));

app.MapHub<LiveBettingHub>(LiveBettingHub.HubPath);
app.MapPrototypeEndpoints();
app.MapSimulatorEndpoints();

app.Run();
