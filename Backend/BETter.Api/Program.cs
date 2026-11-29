using BETter.Api.Endpoints;
using BETter.Domain.Services;
using BETter.Infrastructure;
using BETter.Infrastructure.External.Espn;
using BETter.Infrastructure.Persistence;
using BETter.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Inside (Domain) services
builder.Services.AddSingleton<ICouponCalculator>(_ => new CouponCalculator());
builder.Services.AddSingleton<IAntiCorrelationValidator, AntiCorrelationValidator>();

// Outside (Infrastructure): PostgreSQL (BetterDbContext), Repositories, IWalletPort adapter & ESPN HttpClient
builder.Services.AddBetterInfrastructure(builder.Configuration);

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

        var walletRepository = scope.ServiceProvider.GetRequiredService<WalletRepository>();
        await walletRepository.GetOrCreateByUserIdAsync(WalletRepository.DemoUserId);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(
            ex,
            "Database startup initialization skipped (verify PostgreSQL container via 'docker compose -f Backend/docker-compose.yml up -d').");
    }
}

// Nieblokujące wstępne dociągnięcie oferty z ESPN API w tle po otwarciu portu HTTP
app.Lifetime.ApplicationStarted.Register(() =>
{
    _ = Task.Run(async () =>
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var offerSynchronizer = scope.ServiceProvider.GetRequiredService<IOfferSynchronizer>();
            await offerSynchronizer.EnsureOfferReadyAsync(cancellationToken: app.Lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            // Normalne zatrzymanie aplikacji
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Background ESPN offer warm-up failed.");
        }
    });
});

app.UseCors("FrontendDev");

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    service = "BETter.Api",
    timestampUtc = DateTimeOffset.UtcNow
}));

app.MapPrototypeEndpoints();

app.Run();
