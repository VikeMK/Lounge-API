using Lounge.Web.Data.Entities;
using Lounge.Web.Data.Entities.ChangeTracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Lounge.Web.Data.ChangeTracking;

public class DbChangeTrackingBackgroundService : BackgroundService
{
    private readonly ILogger<DbChangeTrackingBackgroundService> _logger;
    private readonly IServiceProvider _services;
    private readonly IChangeTrackingSubscriber _changeTrackingSubscriber;
    private readonly IDbCache _dbCache;

    public DbChangeTrackingBackgroundService(
        ILogger<DbChangeTrackingBackgroundService> logger,
        IServiceProvider services,
        IChangeTrackingSubscriber dbCache,
        IDbCache dbCacheDataSource)
    {
        _logger = logger;
        _services = services;
        _changeTrackingSubscriber = dbCache;
        _dbCache = dbCacheDataSource;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        long lastSynchronizationVersion;
        while ((lastSynchronizationVersion = await InitializeAsync()) == -1)
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            lastSynchronizationVersion = await HandleChanges(lastSynchronizationVersion);
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private async Task<long> InitializeAsync()
    {
        try
        {
            using IServiceScope scope = _services.CreateScope();
            ApplicationDbContext context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            IChangeTracker changeTracker = scope.ServiceProvider.GetRequiredService<IChangeTracker>();
            var synchronizationVersion = await changeTracker.GetCurrentSynchronizationVersionAsync();

            List<Bonus> bonuses = await context.Bonuses.AsNoTracking().ToListAsync();
            List<Penalty> penalties = await context.Penalties.AsNoTracking().ToListAsync();
            List<Placement> placements = await context.Placements.AsNoTracking().ToListAsync();
            List<Player> players = await context.Players.AsNoTracking().ToListAsync();
            List<PlayerGameRegistration> playerGameRegistrations = await context.PlayerGameRegistrations.AsNoTracking().ToListAsync();
            List<PlayerSeasonData> playerSeasonData = await context.PlayerSeasonData.AsNoTracking().ToListAsync();

            var tables = new List<Table>();
            var maxTableId = (await context.Tables.AnyAsync())
                ? await context.Tables.Select(t => t.Id).MaxAsync()
                : 0;

            for (int i = 0; i < maxTableId; i += 10000)
            {
                tables.AddRange(await context.Tables.Where(t => t.Id >= i && t.Id < (i + 10000)).AsNoTracking().ToListAsync());
                await Task.Delay(10);
            }

            var tableScores = new List<TableScore>();
            for (int i = 0; i < maxTableId; i += 2500)
            {
                tableScores.AddRange(await context.TableScores.Where(t => t.TableId >= i && t.TableId < (i + 2500)).AsNoTracking().ToListAsync());
                await Task.Delay(10);
            }

            List<NameChange> nameChanges = await context.NameChanges.AsNoTracking().ToListAsync();

            _changeTrackingSubscriber.Initialize(bonuses, penalties, placements, players, playerGameRegistrations, playerSeasonData, tables, tableScores, nameChanges);

            return synchronizationVersion;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception thrown when initializing DbCache");
            return -1;
        }
    }

    private async Task<long> HandleChanges(long lastSynchronizationVersion)
    {
        long synchronizationVersion;
        try
        {
            using IServiceScope scope = _services.CreateScope();
            IChangeTracker changeTracker = scope.ServiceProvider.GetRequiredService<IChangeTracker>();

            synchronizationVersion = await changeTracker.GetCurrentSynchronizationVersionAsync();
            if (synchronizationVersion == lastSynchronizationVersion)
                return lastSynchronizationVersion;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception thrown when passing changes to subscribers");
            return lastSynchronizationVersion;
        }

        try
        {
            using IServiceScope scope = _services.CreateScope();
            IChangeTracker changeTracker = scope.ServiceProvider.GetRequiredService<IChangeTracker>();

            List<BonusChange> bonuses = await changeTracker.GetBonusChangesAsync(lastSynchronizationVersion);
            List<PenaltyChange> penalties = await changeTracker.GetPenaltyChangesAsync(lastSynchronizationVersion);
            List<PlacementChange> placements = await changeTracker.GetPlacementChangesAsync(lastSynchronizationVersion);
            List<PlayerChange> players = await changeTracker.GetPlayerChangesAsync(lastSynchronizationVersion);
            List<PlayerGameRegistrationChange> playerGameRegistrations = await changeTracker.GetPlayerGameRegistrationChangesAsync(lastSynchronizationVersion - 100);
            List<PlayerSeasonDataChange> playerSeasonData = await changeTracker.GetPlayerSeasonDataChangesAsync(lastSynchronizationVersion);
            List<TableChange> tables = await changeTracker.GetTableChangesAsync(lastSynchronizationVersion);
            List<TableScoreChange> tableScores = await changeTracker.GetTableScoreChangesAsync(lastSynchronizationVersion);
            List<NameChangeChange> nameChanges = await changeTracker.GetNameChangeChangesAsync(lastSynchronizationVersion);

            if (bonuses.Count != 0 || penalties.Count != 0 || placements.Count != 0 || players.Count != 0 || playerSeasonData.Count != 0 || tables.Count != 0 || tableScores.Count != 0)
                _changeTrackingSubscriber.HandleChanges(bonuses, penalties, placements, players, playerGameRegistrations, playerSeasonData, tables, tableScores, nameChanges);

            return synchronizationVersion;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception thrown when passing changes to subscribers");
            return lastSynchronizationVersion;
        }
    }
}
