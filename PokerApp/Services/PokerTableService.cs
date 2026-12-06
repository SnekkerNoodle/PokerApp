using PokerApp.Models;

namespace PokerApp.Services;

public sealed class PokerTableService(PokerLogic pokerLogic)
{
    private readonly object sync = new();
    private readonly Dictionary<string, Dictionary<string, TablePlayer>> playersByTable = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> tableByConnection = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> hostByTable = new(StringComparer.Ordinal);

    public enum PokerAction
    {
        Fold,
        Check,
        Call,
        Bet,
        Raise
    }

    public sealed record StartGameResult(
        string TableId,
        Dictionary<string, PokerPrivateHandSnapshot> PrivateHands,
        PokerGameSnapshot GameSnapshot);

    public sealed record PlayerScore(string UserId, int FinalScore);

    public sealed record GameUpdateResult(
        string TableId,
        PokerGameSnapshot Snapshot,
        IReadOnlyList<PlayerScore> Scores,
        Dictionary<string, string?> PrivateHandValues);

    public sealed record LeaveResult(
        string TableId,
        PokerTableSnapshot Snapshot,
        PokerGameSnapshot? GameSnapshot,
        string? HostConnectionId,
        IReadOnlyList<PlayerScore> Scores,
        Dictionary<string, string?> PrivateHandValues);

    private sealed class TablePlayer(string name, string userId)
    {
        public string Name { get; } = name;
        public string UserId { get; } = userId;
        public int Chips { get; set; }
        public int Bet { get; set; }
        public bool Folded { get; set; }
        public bool Acted { get; set; }
        public bool ScoreSubmitted { get; set; }
        public PokerCardSnapshot[] Hand { get; set; } = [];
    }

    private sealed class TableGame
    {
        public string? CurrentPlayerConnectionId { get; set; }
        public List<(string suit, int value)> Deck { get; set; } = [];
        public List<PokerCardSnapshot> CommunityCards { get; } = [];
        public int Pot { get; set; }
        public int CurrentBet { get; set; }
        public PokerGameStage Stage { get; set; } = PokerGameStage.PreFlop;
        public bool HandComplete { get; set; }
        public bool GameComplete { get; set; }
        public string Status { get; set; } = "";
    }

    private readonly Dictionary<string, TableGame> gamesByTable = new(StringComparer.Ordinal);

    public PokerTableSnapshot Join(string tableId, string connectionId, string playerName, string userId)
    {
        lock (sync)
        {
            if (tableByConnection.TryGetValue(connectionId, out var currentTable)
                && currentTable != tableId)
            {
                throw new InvalidOperationException("Ez a kapcsolat már egy másik asztalhoz csatlakozott.");
            }

            if (!playersByTable.TryGetValue(tableId, out var players))
            {
                players = new Dictionary<string, TablePlayer>(StringComparer.Ordinal);
                playersByTable.Add(tableId, players);
            }

            if (players.ContainsKey(connectionId))
                return CreateSnapshot(tableId, players);

            if (gamesByTable.ContainsKey(tableId))
                throw new InvalidOperationException("A játék már folyamatban van ezen az asztalon.");

            if (players.Values.Any(player =>
                string.Equals(player.Name, playerName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("Ez a játékosnév már foglalt ezen az asztalon.");
            }

            players.Add(connectionId, new TablePlayer(playerName, userId));
            tableByConnection[connectionId] = tableId;
            hostByTable.TryAdd(tableId, connectionId);

            return CreateSnapshot(tableId, players);
        }
    }

    public bool IsRoomHost(string connectionId)
    {
        lock (sync)
        {
            return tableByConnection.TryGetValue(connectionId, out var tableId)
                && hostByTable.TryGetValue(tableId, out var hostConnectionId)
                && hostConnectionId == connectionId;
        }
    }

    public IReadOnlyList<PokerTableSnapshot> GetOpenRooms()
    {
        lock (sync)
        {
            return playersByTable
                .Where(table => table.Value.Count > 0 && !gamesByTable.ContainsKey(table.Key))
                .Select(table => CreateSnapshot(table.Key, table.Value))
                .OrderBy(table => table.TableId, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public LeaveResult? Leave(string connectionId)
    {
        lock (sync)
        {
            if (!tableByConnection.Remove(connectionId, out var tableId)
                || !playersByTable.TryGetValue(tableId, out var players))
            {
                return null;
            }

            PokerGameSnapshot? gameSnapshot = null;
            var scores = new List<PlayerScore>();
            Dictionary<string, string?> privateHandValues = [];
            if (gamesByTable.TryGetValue(tableId, out var game))
            {
                var player = players[connectionId];
                if (!game.HandComplete)
                {
                    AddScore(scores, player, -100);
                    game.Pot += player.Chips;
                    player.Chips = 0;
                    var wasCurrentPlayer = game.CurrentPlayerConnectionId == connectionId;
                    var turnOrder = players.Keys.ToList();
                    player.Folded = true;
                    player.Acted = true;
                    game.Status = $"{player.Name} távozott, és bedobta a lapjait.";

                    if (wasCurrentPlayer)
                        AdvanceGame(players, game, connectionId, turnOrder);
                    else
                        CompleteIfOnePlayerRemains(players, game);
                }
                else
                {
                    AddScore(scores, player, player.Chips - 500);
                }
            }

            players.Remove(connectionId);
            var wasHost = hostByTable.TryGetValue(tableId, out var currentHost)
                && currentHost == connectionId;
            string? hostConnectionId = null;

            if (players.Count == 0)
            {
                playersByTable.Remove(tableId);
                gamesByTable.Remove(tableId);
                hostByTable.Remove(tableId);
            }
            else
            {
                if (wasHost)
                    hostByTable[tableId] = players.Keys.First();

                hostConnectionId = hostByTable[tableId];
                if (gamesByTable.TryGetValue(tableId, out var updatedGame))
                {
                    scores.AddRange(CompleteGameIfNeeded(players, updatedGame));
                    gameSnapshot = CreateGameSnapshot(players, updatedGame);
                    privateHandValues = CreatePrivateHandValues(players, updatedGame);
                }
            }

            return new LeaveResult(
                tableId,
                CreateSnapshot(tableId, players),
                gameSnapshot,
                hostConnectionId,
                scores,
                privateHandValues);
        }
    }

    public StartGameResult StartGame(string connectionId)
    {
        lock (sync)
        {
            if (!tableByConnection.TryGetValue(connectionId, out var tableId)
                || !playersByTable.TryGetValue(tableId, out var players))
            {
                throw new InvalidOperationException("Csatlakozz egy asztalhoz a játék indítása előtt.");
            }

            EnsureRoomHost(tableId, connectionId);

            if (players.Count < 2)
                throw new InvalidOperationException("Legalább két játékos szükséges.");

            if (gamesByTable.ContainsKey(tableId))
                throw new InvalidOperationException("A játék már elindult ezen az asztalon.");

            var game = new TableGame();
            var result = DealNextHand(tableId, players, game, resetChips: true);
            gamesByTable.Add(tableId, game);
            return result;
        }
    }

    public StartGameResult ContinueGame(string connectionId)
    {
        lock (sync)
        {
            if (!tableByConnection.TryGetValue(connectionId, out var tableId)
                || !playersByTable.TryGetValue(tableId, out var players)
                || !gamesByTable.TryGetValue(tableId, out var game))
            {
                throw new InvalidOperationException("Indítsd el a játékot a folytatás előtt.");
            }

            EnsureRoomHost(tableId, connectionId);

            if (!game.HandComplete)
                throw new InvalidOperationException("A jelenlegi leosztás még nem ért véget.");
            if (game.GameComplete)
                throw new InvalidOperationException("A játék már véget ért.");

            return DealNextHand(tableId, players, game, resetChips: false);
        }
    }

    private StartGameResult DealNextHand(
        string tableId,
        Dictionary<string, TablePlayer> players,
        TableGame game,
        bool resetChips)
    {
        var playersInHand = players.Values
            .Where(player => resetChips || player.Chips >= 50)
            .ToList();
        if (playersInHand.Count < 2)
            throw new InvalidOperationException("Legalább két játékosnak legalább 50 zsetonnal kell rendelkeznie a leosztás indításához.");

        var deck = PokerLogic.GenerateDeck();
        if (playersInHand.Count > (deck.Count - 5) / 2)
            throw new InvalidOperationException("Túl sok játékos van ehhez a paklihoz.");

        pokerLogic.Shuffle(deck);
        foreach (var player in players.Values)
        {
            if (resetChips)
                player.Chips = 500;

            player.Bet = 0;
            player.Acted = false;
            player.Folded = player.Chips < 50;
            player.Hand = player.Folded
                ? []
                : pokerLogic.DealHand(2, deck)
                    .Select(card => new PokerCardSnapshot(card.suit, card.value))
                    .ToArray();
        }

        var firstPlayer = players.First(player => !player.Value.Folded);
        game.CurrentPlayerConnectionId = firstPlayer.Key;
        game.Deck = deck;
        game.CommunityCards.Clear();
        game.Pot = 0;
        game.CurrentBet = 0;
        game.Stage = PokerGameStage.PreFlop;
        game.HandComplete = false;
        game.Status = $"Preflop; {firstPlayer.Value.Name} következik.";

        var privateHands = players
            .Where(player => !player.Value.Folded)
            .ToDictionary(
                player => player.Key,
                player => new PokerPrivateHandSnapshot(
                    player.Value.Chips,
                    player.Value.Hand.ToList(),
                    GetHandValue(player.Value, game)),
                StringComparer.Ordinal);

        return new StartGameResult(tableId, privateHands, CreateGameSnapshot(players, game));
    }

    private void EnsureRoomHost(string tableId, string connectionId)
    {
        if (!hostByTable.TryGetValue(tableId, out var hostConnectionId)
            || hostConnectionId != connectionId)
        {
            throw new InvalidOperationException("Csak a szoba házigazdája indíthat leosztást.");
        }
    }

    public GameUpdateResult SubmitAction(string connectionId, PokerAction action)
    {
        lock (sync)
        {
            if (!tableByConnection.TryGetValue(connectionId, out var tableId)
                || !playersByTable.TryGetValue(tableId, out var players)
                || !gamesByTable.TryGetValue(tableId, out var game)
                || !players.TryGetValue(connectionId, out var player))
            {
                throw new InvalidOperationException("Indítsd el a játékot, mielőtt akciót választasz.");
            }

            if (game.HandComplete)
                throw new InvalidOperationException("A leosztás már véget ért.");

            if (game.CurrentPlayerConnectionId != connectionId)
                throw new InvalidOperationException("Most nem te vagy soron.");

            const int betAmount = 50;
            var amountToCall = game.CurrentBet - player.Bet;

            switch (action)
            {
                case PokerAction.Check when amountToCall == 0:
                    player.Acted = true;
                    game.Status = $"{player.Name} checkelt.";
                    break;
                case PokerAction.Fold:
                    player.Folded = true;
                    player.Acted = true;
                    game.Status = $"{player.Name} bedobta a lapjait.";
                    break;
                case PokerAction.Call when amountToCall > 0 && player.Chips >= amountToCall:
                    Contribute(player, amountToCall, game);
                    player.Acted = true;
                    game.Status = $"{player.Name} megadta a tétet ({amountToCall} zseton).";
                    break;
                case PokerAction.Bet when game.CurrentBet == 0 && player.Chips >= betAmount:
                    Contribute(player, betAmount, game);
                    game.CurrentBet = player.Bet;
                    ResetActedPlayers(players);
                    player.Acted = true;
                    game.Status = $"{player.Name} {betAmount} zsetont tett fel.";
                    break;
                case PokerAction.Raise when game.CurrentBet > 0 && player.Chips >= amountToCall + betAmount:
                    var raiseTotal = amountToCall + betAmount;
                    Contribute(player, raiseTotal, game);
                    game.CurrentBet = player.Bet;
                    ResetActedPlayers(players);
                    player.Acted = true;
                    game.Status = $"{player.Name} {betAmount} zsetonnal emelt.";
                    break;
                default:
                    throw new InvalidOperationException(
                        $"A {GetActionName(action)} akció jelenleg nem használható.");
            }

            AdvanceGame(players, game, connectionId, players.Keys.ToList());
            var scores = CompleteGameIfNeeded(players, game);
            return new GameUpdateResult(
                tableId,
                CreateGameSnapshot(players, game),
                scores,
                CreatePrivateHandValues(players, game));
        }
    }

    private static void Contribute(TablePlayer player, int amount, TableGame game)
    {
        player.Chips -= amount;
        player.Bet += amount;
        game.Pot += amount;
    }

    private static void ResetActedPlayers(Dictionary<string, TablePlayer> players)
    {
        foreach (var player in players.Values)
            player.Acted = false;
    }

    private void AdvanceGame(
        Dictionary<string, TablePlayer> players,
        TableGame game,
        string actedConnectionId,
        List<string> turnOrder)
    {
        if (CompleteIfOnePlayerRemains(players, game))
            return;

        var activePlayers = players.Values.Where(player => !player.Folded).ToList();
        if (activePlayers.All(player => player.Acted && player.Bet == game.CurrentBet))
        {
            AdvanceStage(players, game);
            return;
        }

        var actedIndex = turnOrder.IndexOf(actedConnectionId);
        for (var offset = 1; offset <= turnOrder.Count; offset++)
        {
            var nextConnectionId = turnOrder[(actedIndex + offset) % turnOrder.Count];
            if (players.TryGetValue(nextConnectionId, out var nextPlayer)
                && !nextPlayer.Folded
                && !nextPlayer.Acted)
            {
                game.CurrentPlayerConnectionId = nextConnectionId;
                game.Status += $" {nextPlayer.Name} következik.";
                return;
            }
        }

        AdvanceStage(players, game);
    }

    private void AdvanceStage(Dictionary<string, TablePlayer> players, TableGame game)
    {
        switch (game.Stage)
        {
            case PokerGameStage.PreFlop:
                game.Stage = PokerGameStage.Flop;
                DealCommunityCards(game, 3);
                break;
            case PokerGameStage.Flop:
                game.Stage = PokerGameStage.Turn;
                DealCommunityCards(game, 1);
                break;
            case PokerGameStage.Turn:
                game.Stage = PokerGameStage.River;
                DealCommunityCards(game, 1);
                break;
            case PokerGameStage.River:
                FinishShowdown(players, game);
                return;
        }

        foreach (var player in players.Values)
        {
            player.Bet = 0;
            player.Acted = false;
        }

        game.CurrentBet = 0;
        var firstActivePlayer = players.FirstOrDefault(player => !player.Value.Folded);
        if (firstActivePlayer.Value is null)
        {
            game.CurrentPlayerConnectionId = null;
            game.HandComplete = true;
            game.Status = "A leosztás véget ért, nem maradt játékban lévő játékos.";
            return;
        }

        game.CurrentPlayerConnectionId = firstActivePlayer.Key;
        game.Status = $"{PokerLogic.DescribeStage(game.Stage)}; {firstActivePlayer.Value.Name} következik.";
    }

    private void DealCommunityCards(TableGame game, int count)
    {
        var cards = pokerLogic.DealHand(count, game.Deck)
            .Select(card => new PokerCardSnapshot(card.suit, card.value));
        game.CommunityCards.AddRange(cards);
    }

    private void FinishShowdown(Dictionary<string, TablePlayer> players, TableGame game)
    {
        var activePlayers = players
            .Where(player => !player.Value.Folded)
            .Select(player => new
            {
                player.Value,
                Score = pokerLogic.EvaluateHand(player.Value.Hand, game.CommunityCards)
            })
            .ToList();

        if (activePlayers.Count == 0)
        {
            game.HandComplete = true;
            game.CurrentPlayerConnectionId = null;
            game.Status = "A leosztás véget ért, nem maradt játékban lévő játékos.";
            return;
        }

        var winningScore = activePlayers.Max(player => player.Score);
        var winners = activePlayers
            .Where(player => player.Score.CompareTo(winningScore) == 0)
            .ToList();
        var share = game.Pot / winners.Count;
        var remainder = game.Pot % winners.Count;
        foreach (var winner in winners)
        {
            winner.Value.Chips += share + (remainder > 0 ? 1 : 0);
            if (remainder > 0)
                remainder--;
        }

        game.Pot = 0;
        game.Stage = PokerGameStage.Showdown;
        game.HandComplete = true;
        game.CurrentPlayerConnectionId = null;
        var handName = PokerLogic.DescribeHand(winningScore);
        game.Status = winners.Count == 1
            ? $"Showdown: {winners[0].Value.Name} nyert {handName} kézzel."
            : $"Showdown: döntetlen ({handName}).";
    }

    private bool CompleteIfOnePlayerRemains(
        Dictionary<string, TablePlayer> players,
        TableGame game)
    {
        var activePlayers = players.Values.Where(player => !player.Folded).ToList();
        if (activePlayers.Count == 0)
        {
            game.Pot = 0;
            game.CurrentPlayerConnectionId = null;
            game.HandComplete = true;
            game.Status = "A leosztás véget ért, nem maradt játékban lévő játékos.";
            return true;
        }

        if (activePlayers.Count != 1)
            return false;

        var winner = activePlayers[0];
        winner.Chips += game.Pot;
        game.Pot = 0;
        game.CurrentPlayerConnectionId = null;
        game.HandComplete = true;
        game.Status = $"{winner.Name} nyert; mindenki más bedobta a lapjait.";
        return true;
    }

    private IReadOnlyList<PlayerScore> CompleteGameIfNeeded(
        Dictionary<string, TablePlayer> players,
        TableGame game)
    {
        if (!game.HandComplete
            || game.GameComplete
            || players.Values.Count(player => player.Chips >= 50) >= 2)
        {
            return [];
        }

        game.GameComplete = true;
        game.Status += " A játék véget ért.";
        var scores = new List<PlayerScore>();
        foreach (var player in players.Values)
            AddScore(scores, player, player.Chips - 500);

        return scores;
    }

    private static void AddScore(List<PlayerScore> scores, TablePlayer player, int finalScore)
    {
        if (player.ScoreSubmitted)
            return;

        scores.Add(new PlayerScore(player.UserId, finalScore));
        player.ScoreSubmitted = true;
    }

    private static string GetActionName(PokerAction action) =>
        action switch
        {
            PokerAction.Check => "check",
            PokerAction.Fold => "dobás",
            PokerAction.Call => "hívás",
            PokerAction.Bet => "tét",
            PokerAction.Raise => "emelés",
            _ => "ismeretlen"
        };

    private Dictionary<string, string?> CreatePrivateHandValues(
        Dictionary<string, TablePlayer> players,
        TableGame game) =>
        players.ToDictionary(
            player => player.Key,
            player => GetHandValue(player.Value, game),
            StringComparer.Ordinal);

    private string? GetHandValue(TablePlayer player, TableGame game)
    {
        if (player.Folded || game.CommunityCards.Count < 3)
            return null;

        return PokerLogic.DescribeHand(pokerLogic.EvaluateHand(player.Hand, game.CommunityCards));
    }

    private PokerGameSnapshot CreateGameSnapshot(
        Dictionary<string, TablePlayer> players,
        TableGame game)
    {
        var currentPlayerName = game.CurrentPlayerConnectionId is not null
            && players.TryGetValue(game.CurrentPlayerConnectionId, out var currentPlayer)
                ? currentPlayer.Name
                : null;

        return new PokerGameSnapshot(
            currentPlayerName,
            game.Pot,
            game.CurrentBet,
            game.Stage,
            game.HandComplete,
            game.GameComplete,
            game.Status,
            game.CommunityCards.ToArray(),
            players.Values
                .Select(player => new PokerPlayerGameSnapshot(
                    player.Name,
                    player.Chips,
                    player.Bet,
                    player.Folded,
                    game.HandComplete ? GetHandValue(player, game) : null,
                    game.GameComplete ? player.Chips - 500 : null))
                .ToArray());
    }

    private static PokerTableSnapshot CreateSnapshot(string tableId, Dictionary<string, TablePlayer> players) =>
        new()
        {
            TableId = tableId,
            Players = players.Values
                .Select(player => player.Name)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray()
        };

}
