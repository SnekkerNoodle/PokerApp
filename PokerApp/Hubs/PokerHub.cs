using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PokerApp.Data;
using PokerApp.Models;
using PokerApp.Services;

namespace PokerApp.Hubs
{
    [Authorize]
    public class PokerHub(
        PokerTableService tables,
        IDbContextFactory<AppDbContext> dbContextFactory,
        ILogger<PokerHub> logger) : Hub
    {
        public async Task JoinTable(string tableId)
        {
            if (string.IsNullOrWhiteSpace(tableId))
                throw new HubException("Az asztalazonosító megadása kötelező.");

            tableId = tableId.Trim().ToLowerInvariant();

            if (tableId.Length is < 1 or > 32)
                throw new HubException("Az asztalazonosító 1 és 32 karakter közötti lehet.");

            var userId = Context.UserIdentifier;
            if (string.IsNullOrWhiteSpace(userId))
                throw new HubException("Jelentkezz be az online asztalhoz való csatlakozáshoz.");

            var playerName = Context.User?.Identity?.Name;
            if (string.IsNullOrWhiteSpace(playerName))
                throw new HubException("A fiók felhasználóneve nem érhető el.");

            PokerTableSnapshot snapshot;
            try
            {
                snapshot = tables.Join(tableId, Context.ConnectionId, playerName, userId);
            }
            catch (InvalidOperationException exception)
            {
                throw new HubException(exception.Message);
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, tableId);
            await Clients.Group(tableId).SendAsync("TableUpdated", snapshot);
            await Clients.Caller.SendAsync(
                "HostStatusChanged",
                tables.IsRoomHost(Context.ConnectionId));
            await BroadcastOpenRooms();
        }

        public Task<IReadOnlyList<PokerTableSnapshot>> GetOpenRooms() =>
            Task.FromResult(tables.GetOpenRooms());

        public Task LeaveTable() => LeaveConnection(Context.ConnectionId, notifyCaller: true);

        private async Task LeaveConnection(string connectionId, bool notifyCaller)
        {
            var departure = tables.Leave(connectionId);
            if (departure is not { } result)
            {
                if (notifyCaller)
                    await Clients.Caller.SendAsync("TableLeft");
                return;
            }

            await Groups.RemoveFromGroupAsync(connectionId, result.TableId);
            await Clients.Group(result.TableId).SendAsync("TableUpdated", result.Snapshot);
            if (result.GameSnapshot is not null)
                await Clients.Group(result.TableId).SendAsync("GameUpdated", result.GameSnapshot);
            await SendPrivateHandValues(result.PrivateHandValues);
            if (result.HostConnectionId is not null)
            {
                await Clients.Client(result.HostConnectionId)
                    .SendAsync("HostStatusChanged", true);
            }
            await BroadcastOpenRooms();

            try
            {
                await SaveScores(result.Scores);
                if (result.GameSnapshot?.GameComplete == true)
                    await Clients.Group(result.TableId).SendAsync("ScoresSaved");
            }
            catch (DbUpdateException saveException)
            {
                logger.LogError(
                    saveException,
                    "Could not save poker scores while a player left table {TableId}.",
                    result.TableId);
                if (result.GameSnapshot?.GameComplete == true)
                {
                    await Clients.Group(result.TableId)
                        .SendAsync("ScoreSaveFailed", "A végső pontszámok mentése nem sikerült.");
                }
                if (notifyCaller)
                {
                    await Clients.Client(connectionId)
                        .SendAsync("ScoreSaveFailed", "A pontszámod mentése nem sikerült.");
                }
            }

            if (notifyCaller)
                await Clients.Client(connectionId).SendAsync("TableLeft");
        }

        public async Task SubmitAction(string action)
        {
            if (!Enum.TryParse<PokerTableService.PokerAction>(action, true, out var parsedAction))
                throw new HubException("Érvénytelen pókerakció.");

            PokerTableService.GameUpdateResult submission;
            try
            {
                submission = tables.SubmitAction(Context.ConnectionId, parsedAction);
            }
            catch (InvalidOperationException exception)
            {
                throw new HubException(exception.Message);
            }

            await Clients.Group(submission.TableId).SendAsync("GameUpdated", submission.Snapshot);
            await SendPrivateHandValues(submission.PrivateHandValues);
            try
            {
                await SaveScores(submission.Scores);
                if (submission.Snapshot.GameComplete)
                    await Clients.Group(submission.TableId).SendAsync("ScoresSaved");
            }
            catch (DbUpdateException exception)
            {
                logger.LogError(exception, "Could not save poker scores for table {TableId}.", submission.TableId);
                await Clients.Group(submission.TableId)
                    .SendAsync("ScoreSaveFailed", "A végső pontszámok mentése nem sikerült.");
                throw new HubException("A játékállapot frissült, de a pontszámok mentése nem sikerült.");
            }
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            await LeaveConnection(Context.ConnectionId, notifyCaller: false);
            await base.OnDisconnectedAsync(exception);
        }

        public async Task StartGame()
        {
            PokerTableService.StartGameResult gameState;
            try
            {
                gameState = tables.StartGame(Context.ConnectionId);
            }
            catch (InvalidOperationException exception)
            {
                throw new HubException(exception.Message);
            }

            await Clients.Group(gameState.TableId)
                .SendAsync("GameUpdated", gameState.GameSnapshot);

            foreach (var (playerConnectionId, hand) in gameState.PrivateHands)
            {
                await Clients.Client(playerConnectionId).SendAsync("PrivateHandDealt", hand);
            }
            await BroadcastOpenRooms();
        }

        public async Task ContinueGame()
        {
            PokerTableService.StartGameResult gameState;
            try
            {
                gameState = tables.ContinueGame(Context.ConnectionId);
            }
            catch (InvalidOperationException exception)
            {
                throw new HubException(exception.Message);
            }

            await Clients.Group(gameState.TableId)
                .SendAsync("GameUpdated", gameState.GameSnapshot);

            foreach (var (playerConnectionId, hand) in gameState.PrivateHands)
            {
                await Clients.Client(playerConnectionId).SendAsync("PrivateHandDealt", hand);
            }
        }

        private async Task SendPrivateHandValues(Dictionary<string, string?> handValues)
        {
            foreach (var (playerConnectionId, handValue) in handValues)
            {
                await Clients.Client(playerConnectionId).SendAsync("PrivateHandValueUpdated", handValue);
            }
        }

        private Task BroadcastOpenRooms() =>
            Clients.All.SendAsync("OpenRoomsUpdated", tables.GetOpenRooms());

        private async Task SaveScores(IReadOnlyCollection<PokerTableService.PlayerScore> scores)
        {
            if (scores.Count == 0)
                return;

            await using var db = await dbContextFactory.CreateDbContextAsync();
            db.GameResults.AddRange(scores.Select(score => new GameResult
            {
                UserId = score.UserId,
                FinalScore = score.FinalScore
            }));
            await db.SaveChangesAsync();
        }
    }
}