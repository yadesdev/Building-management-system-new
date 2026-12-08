using System.Security.Cryptography;
using System.Text;
using BuildingManagementSystem.Persistence;

namespace BuildingManagementSystem.Services;

public sealed class AuthenticationService(BuildingDatabase database)
{
    private const int Iterations = 310_000;

    public bool HasAdministrator => database.HasAdministrator();

    public void CreateAdministrator(string username, string password)
    {
        username = username.Trim();
        if (username.Length < 3)
            throw new ArgumentException("Username must contain at least 3 characters.");
        if (password.Length < 10)
            throw new ArgumentException("Password must contain at least 10 characters.");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        if (!database.CreateAdministrator(username, salt, hash))
            throw new InvalidOperationException("An administrator account already exists.");
    }

    public bool SignIn(string username, string password)
    {
        var credentials = database.GetCredentials(username.Trim());
        if (credentials is null)
            return false;
        var candidate = Rfc2898DeriveBytes.Pbkdf2(password, credentials.Value.Salt, Iterations,
            HashAlgorithmName.SHA256, credentials.Value.Hash.Length);
        return CryptographicOperations.FixedTimeEquals(candidate, credentials.Value.Hash);
    }
}
