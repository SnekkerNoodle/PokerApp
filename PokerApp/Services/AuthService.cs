namespace PokerApp.Services;
public class AuthService
{
    private static readonly Dictionary<string, string> _users = new(StringComparer.OrdinalIgnoreCase)
    {
        { "admin", "password123" },
        { "alice", "hunter2"    },
        { "bob",   "letmein"    }
    };

    public bool IsAuthenticated { get; private set; } = false;

    public string? Username { get; private set; } = null;

    public string? ErrorMessage { get; private set; } = null;

    public bool Login(string username, string password)
    {
        ErrorMessage = null;

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            ErrorMessage = "Felhasználónév és jelszó is kell.";
            return false;
        }

        if (_users.TryGetValue(username.Trim(), out var storedPassword)
            && storedPassword == password)
        {
            IsAuthenticated = true;
            Username = username.Trim();
            return true;
        }

        ErrorMessage = "Név vagy jelszó nem megfelelő.";
        return false;
    }

    /*public void Logout()
    {
        IsAuthenticated = false;
        Username = null;
        ErrorMessage = null;
    }*/
}
