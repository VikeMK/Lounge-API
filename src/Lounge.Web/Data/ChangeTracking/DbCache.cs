using Lounge.Web.Data.Entities;
using Lounge.Web.Data.Entities.ChangeTracking;
using Lounge.Web.Models.Enums;
using System.Collections.Generic;
using System.Linq;

namespace Lounge.Web.Data.ChangeTracking;

public class DbCache : IChangeTrackingSubscriber, IDbCache
{
    private readonly IDbCacheUpdateSubscriber[] _subscribers;

    private readonly Dictionary<int, Player> _players = [];
    private readonly Dictionary<RegistrationGameMode, Dictionary<int, PlayerGameRegistration>> _playerGameRegistrations = [];
    private readonly Dictionary<(GameMode Game, int Season), Dictionary<int, PlayerSeasonData>> _playerSeasonData = [];
    private readonly Dictionary<int, Table> _tables = [];
    private readonly Dictionary<int, Dictionary<int, TableScore>> _tableScores = [];
    private readonly Dictionary<int, Penalty> _penalties = [];
    private readonly Dictionary<int, Bonus> _bonuses = [];
    private readonly Dictionary<int, Placement> _placements = [];
    private readonly Dictionary<int, NameChange> _nameChanges = [];

    public DbCache(IEnumerable<IDbCacheUpdateSubscriber> subscribers)
    {
        _subscribers = subscribers.ToArray();
    }

    public IReadOnlyDictionary<int, Player> Players => _players;
    public IReadOnlyDictionary<RegistrationGameMode, Dictionary<int, PlayerGameRegistration>> PlayerGameRegistrations => _playerGameRegistrations;
    public IReadOnlyDictionary<(GameMode Game, int Season), Dictionary<int, PlayerSeasonData>> PlayerSeasonData => _playerSeasonData;
    public IReadOnlyDictionary<int, Table> Tables => _tables;
    public IReadOnlyDictionary<int, Dictionary<int, TableScore>> TableScores => _tableScores;
    public IReadOnlyDictionary<int, Penalty> Penalties => _penalties;
    public IReadOnlyDictionary<int, Bonus> Bonuses => _bonuses;
    public IReadOnlyDictionary<int, Placement> Placements => _placements;
    public IReadOnlyDictionary<int, NameChange> NameChanges => _nameChanges;

    public void Initialize(
        IEnumerable<Bonus> bonuses,
        IEnumerable<Penalty> penalties,
        IEnumerable<Placement> placements,
        IEnumerable<Player> players,
        IEnumerable<PlayerGameRegistration> playerGameRegistrations,
        IEnumerable<PlayerSeasonData> playerSeasonData,
        IEnumerable<Table> tables,
        IEnumerable<TableScore> tableScores,
        IEnumerable<NameChange> nameChanges)
    {
        foreach (Bonus bonus in bonuses)
        {
            _bonuses[bonus.Id] = bonus;
        }

        foreach (Placement placement in placements)
        {
            _placements[placement.Id] = placement;
        }

        foreach (Player player in players)
        {
            _players[player.Id] = player;
        }

        foreach (Table table in tables)
        {
            _tables[table.Id] = table;
        }

        foreach (TableScore tableScore in tableScores)
        {
            if (!_tableScores.TryGetValue(tableScore.TableId, out Dictionary<int, TableScore>? tableScoresDict))
            {
                tableScoresDict = [];
                _tableScores[tableScore.TableId] = tableScoresDict;
            }

            tableScoresDict[tableScore.PlayerId] = tableScore;
        }

        foreach (Penalty penalty in penalties)
        {
            _penalties[penalty.Id] = penalty;
        }

        _playerGameRegistrations[RegistrationGameMode.mk8dx] = [];
        _playerGameRegistrations[RegistrationGameMode.mkworld] = [];
        foreach (PlayerGameRegistration playerGameRegistration in playerGameRegistrations)
        {
            Dictionary<int, PlayerGameRegistration> registrations = _playerGameRegistrations[playerGameRegistration.Game];
            registrations[playerGameRegistration.PlayerId] = playerGameRegistration;
        }

        foreach (PlayerSeasonData playerSeasonDataEntry in playerSeasonData)
        {
            (GameMode Game, int Season) key = (playerSeasonDataEntry.Game, playerSeasonDataEntry.Season);
            if (!_playerSeasonData.TryGetValue(key, out Dictionary<int, PlayerSeasonData>? seasonData))
            {
                seasonData = [];
                _playerSeasonData[key] = seasonData;
            }

            seasonData[playerSeasonDataEntry.PlayerId] = playerSeasonDataEntry;
        }

        foreach (NameChange nameChange in nameChanges)
        {
            _nameChanges[nameChange.Id] = nameChange;
        }

        foreach (IDbCacheUpdateSubscriber subscriber in _subscribers)
        {
            subscriber.OnChange(this);
        }
    }

    public void HandleChanges(
        List<BonusChange> bonuses,
        List<PenaltyChange> penalties,
        List<PlacementChange> placements,
        List<PlayerChange> players,
        List<PlayerGameRegistrationChange> registrations,
        List<PlayerSeasonDataChange> playerSeasonData,
        List<TableChange> tables,
        List<TableScoreChange> tableScores,
        List<NameChangeChange> nameChanges)
    {
        foreach (BonusChange bonus in bonuses)
        {
            _bonuses[bonus.Id] = bonus.Entity!;
        }

        foreach (PlacementChange placement in placements)
        {
            _placements[placement.Id] = placement.Entity!;
        }

        foreach (PlayerChange player in players)
        {
            _players[player.Id] = player.Entity!;
        }

        foreach (TableChange table in tables)
        {
            _tables[table.Id] = table.Entity!;
        }

        foreach (TableScoreChange tableScore in tableScores)
        {
            if (!_tableScores.TryGetValue(tableScore.TableId, out Dictionary<int, TableScore>? tableScoresDict))
            {
                _tableScores[tableScore.TableId] = tableScoresDict = [];
            }

            tableScoresDict[tableScore.PlayerId] = tableScore.Entity!;
        }

        foreach (PenaltyChange penalty in penalties)
        {
            _penalties[penalty.Id] = penalty.Entity!;
        }

        foreach (PlayerGameRegistrationChange registration in registrations)
        {
            if (!_playerGameRegistrations.TryGetValue(registration.Game, out Dictionary<int, PlayerGameRegistration>? registrationsDict))
            {
                registrationsDict = [];
                _playerGameRegistrations[registration.Game] = registrationsDict;
            }
            registrationsDict[registration.PlayerId] = registration.Entity!;
        }

        foreach (PlayerSeasonDataChange playerSeasonDataEntry in playerSeasonData)
        {
            (GameMode Game, int Season) key = (playerSeasonDataEntry.Game, playerSeasonDataEntry.Season);
            if (!_playerSeasonData.TryGetValue(key, out Dictionary<int, PlayerSeasonData>? seasonData))
            {
                _playerSeasonData[key] = seasonData = [];
            }

            seasonData[playerSeasonDataEntry.PlayerId] = playerSeasonDataEntry.Entity!;
        }

        foreach (NameChangeChange nameChange in nameChanges)
        {
            _nameChanges[nameChange.Id] = nameChange.Entity!;
        }

        foreach (IDbCacheUpdateSubscriber subscriber in _subscribers)
        {
            subscriber.OnChange(this);
        }
    }
}

public interface IDbCacheUpdateSubscriber
{
    public void OnChange(IDbCache dbCache);
}
