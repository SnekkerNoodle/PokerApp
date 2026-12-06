namespace PokerApp.Models;

public enum PokerGameStage
{
    PreFlop,
    Flop,
    Turn,
    River,
    Showdown
}

public sealed record PokerPlayerGameSnapshot(
    string Name,
    int Chips,
    int Bet,
    bool Folded,
    string? HandValue,
    int? FinalScore);

public sealed record PokerGameSnapshot(
    string? CurrentPlayerName,
    int Pot,
    int CurrentBet,
    PokerGameStage Stage,
    bool HandComplete,
    bool GameComplete,
    string Status,
    IReadOnlyList<PokerCardSnapshot> CommunityCards,
    IReadOnlyList<PokerPlayerGameSnapshot> Players);
