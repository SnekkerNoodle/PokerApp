namespace PokerApp.Models;

public sealed class PokerTableSnapshot
{
    public string TableId { get; init; } = "";
    public IReadOnlyList<string> Players { get; init; } = [];
}
