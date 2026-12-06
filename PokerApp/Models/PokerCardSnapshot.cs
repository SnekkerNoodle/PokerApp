namespace PokerApp.Models;

public sealed record PokerCardSnapshot(
    string Suit,
    int Value);

public sealed record PokerPrivateHandSnapshot(
    int Chips,
    List<PokerCardSnapshot> Hand,
    string? HandValue);
