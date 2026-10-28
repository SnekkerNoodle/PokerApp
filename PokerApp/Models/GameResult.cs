using Microsoft.AspNetCore.Identity;

namespace PokerApp.Models;

public sealed class GameResult
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public IdentityUser User { get; set; } = null!;
    public int FinalScore { get; set; }
}