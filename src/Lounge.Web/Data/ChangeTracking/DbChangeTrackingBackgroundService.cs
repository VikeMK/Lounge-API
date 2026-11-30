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
        while ((lastSynchronizationVersion = await InitializeAsync().ConfigureAwait(false)) == -1)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            lastSynchronizationVersion = await HandleChanges(lastSynchronizationVersion).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task<long> InitializeAsync()
    {
        try
        {
            using IServiceScope scope = _services.CreateScope();
            ApplicationDbContext context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            IChangeTracker changeTracker = scope.ServiceProvider.GetRequiredService<IChangeTracker>();
            var synchronizationVersion = await changeTracker.GetCurrentSynchronizationVersionAsync().ConfigureAwait(false);

            List<Bonus> bonuses = await context.Bonuses.AsNoTracking().ToListAsync().ConfigureAwait(false);
            List<Penalty> penalties = await context.Penalties.AsNoTracking().ToListAsync().ConfigureAwait(false);
            List<Placement> placements = await context.Placements.AsNoTracking().ToListAsync().ConfigureAwait(false);
            List<Player> players = await context.Players.AsNoTracking().ToListAsync().ConfigureAwait(false);
            List<PlayerGameRegistration> playerGameRegistrations = await context.PlayerGameRegistrations.AsNoTracking().ToListAsync().ConfigureAwait(false);
            List<PlayerSeasonData> playerSeasonData = await context.PlayerSeasonData.AsNoTracking().ToListAsync().ConfigureAwait(false);

            var tables = new List<Table>();
            var maxTableId = (await context.Tables.AnyAsync().ConfigureAwait(false))
                ? await context.Tables.Select(t => t.Id).MaxAsync().ConfigureAwait(false)
                : 0;

            for (int i = 0; i < maxTableId; i += 10000)
            {
                tables.AddRange(await context.Tables.Where(t => t.Id >= i && t.Id < (i + 10000)).AsNoTracking().ToListAsync().ConfigureAwait(false));
                await Task.Delay(10).ConfigureAwait(false);
            }

            var tableScores = new List<TableScore>();
            for (int i = 0; i < maxTableId; i += 2500)
            {
                tableScores.AddRange(await context.TableScores.Where(t => t.TableId >= i && t.TableId < (i + 2500)).AsNoTracking().ToListAsync().ConfigureAwait(false));
                await Task.Delay(10).ConfigureAwait(false);
            }

            List<NameChange> nameChanges = await context.NameChanges.AsNoTracking().ToListAsync().ConfigureAwait(false);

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

            synchronizationVersion = await changeTracker.GetCurrentSynchronizationVersionAsync().ConfigureAwait(false);
            if (synchronizationVersion == lastSynchronizationVersion)
            {
                return lastSynchronizationVersion;
            }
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

            List<BonusChange> bonuses = await changeTracker.GetBonusChangesAsync(lastSynchronizationVersion).ConfigureAwait(false);
            List<PenaltyChange> penalties = await changeTracker.GetPenaltyChangesAsync(lastSynchronizationVersion).ConfigureAwait(false);
            List<PlacementChange> placements = await changeTracker.GetPlacementChangesAsync(lastSynchronizationVersion).ConfigureAwait(false);
            List<PlayerChange> players = await changeTracker.GetPlayerChangesAsync(lastSynchronizationVersion).ConfigureAwait(false);
            List<PlayerGameRegistrationChange> playerGameRegistrations = await changeTracker.GetPlayerGameRegistrationChangesAsync(lastSynchronizationVersion - 100).ConfigureAwait(false);
            List<PlayerSeasonDataChange> playerSeasonData = await changeTracker.GetPlayerSeasonDataChangesAsync(lastSynchronizationVersion).ConfigureAwait(false);
            List<TableChange> tables = await changeTracker.GetTableChangesAsync(lastSynchronizationVersion).ConfigureAwait(false);
            List<TableScoreChange> tableScores = await changeTracker.GetTableScoreChangesAsync(lastSynchronizationVersion).ConfigureAwait(false);
            List<NameChangeChange> nameChanges = await changeTracker.GetNameChangeChangesAsync(lastSynchronizationVersion).ConfigureAwait(false);

            if (bonuses.Count != 0 || penalties.Count != 0 || placements.Count != 0 || players.Count != 0 || playerSeasonData.Count != 0 || tables.Count != 0 || tableScores.Count != 0)
            {
                _changeTrackingSubscriber.HandleChanges(bonuses, penalties, placements, players, playerGameRegistrations, playerSeasonData, tables, tableScores, nameChanges);
            }

            return synchronizationVersion;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception thrown when passing changes to subscribers");
            return lastSynchronizationVersion;
        }
    }
}
