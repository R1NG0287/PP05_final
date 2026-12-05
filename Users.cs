using MySqlConnector;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

public record UserInput(string Login, string Password, string FullName, string Role, bool Blocked);
public record LoginInput(string Login, string Password, int[] Pieces);
public record LoginResult(bool Success, string Message, int? UserId = null, string? Role = null);

public static class Users
{
    public const string Wrong = "Вы ввели неверный логин или пароль. Пожалуйста проверьте ещё раз введенные данные";
    public const string Blocked = "Вы заблокированы. Обратитесь к администратору";

    public static string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100000, HashAlgorithmName.SHA256, 32);
        return $"100000:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string value)
    {
        var v = value.Split(':');
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(v[1]), int.Parse(v[0]), HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(actual, Convert.FromBase64String(v[2]));
    }

    public static string Normalize(string login) => login.Trim().ToLowerInvariant();

    static void Validate(UserInput u, bool passwordRequired)
    {
        if (!Regex.IsMatch(Normalize(u.Login), "^[a-z0-9_-]{4,64}$"))
            throw new ArgumentException("Логин: 4–64 латинских буквы, цифры, _ или -.");
        if ((passwordRequired || u.Password.Length > 0) && u.Password.Length < 8)
            throw new ArgumentException("Пароль: не менее 8 символов.");
        if (string.IsNullOrWhiteSpace(u.FullName) || u.FullName.Length > 160)
            throw new ArgumentException("Заполнить имя (до 160 символов).");
        if (u.Role is not ("Administrator" or "User"))
            throw new ArgumentException("Неизвестная роль.");
    }

    public static int Add(MySqlConnection c, UserInput u)
    {
        Validate(u, true);
        string normLogin = Normalize(u.Login);

        using var cmd = Database.Cmd(c, "INSERT INTO users(login, password_hash, full_name, role, blocked) VALUES(@l, @h, @n, @r, @b)",
            ("@l", normLogin), ("@h", Hash(u.Password)), ("@n", u.FullName.Trim()), ("@r", u.Role), ("@b", u.Blocked));

        cmd.ExecuteNonQuery();
        return (int)cmd.LastInsertedId;
    }

    public static void Edit(MySqlConnection c, int id, UserInput u)
    {
        Validate(u, false);
        string normLogin = Normalize(u.Login);

        if (string.IsNullOrEmpty(u.Password))
        {
            Database.Exec(c, "UPDATE users SET login=@l, full_name=@n, role=@r, blocked=@b, failed_attempts=IF(@b=0, 0, failed_attempts) WHERE id=@id",
                ("@l", normLogin), ("@n", u.FullName.Trim()), ("@r", u.Role), ("@b", u.Blocked), ("@id", id));
        }
        else
        {
            Database.Exec(c, "UPDATE users SET login=@l, full_name=@n, role=@r, blocked=@b, password_hash=@h, failed_attempts=IF(@b=0, 0, failed_attempts) WHERE id=@id",
                ("@l", normLogin), ("@n", u.FullName.Trim()), ("@r", u.Role), ("@b", u.Blocked), ("@h", Hash(u.Password)), ("@id", id));
        }
    }

    public static LoginResult Login(MySqlConnection c, LoginInput u, bool puzzleOk)
    {
        // Если поля пустые, счетчик НЕ увеличиваем
        if (string.IsNullOrWhiteSpace(u.Login) || string.IsNullOrWhiteSpace(u.Password))
            return new LoginResult(false, Wrong);

        string normLogin = Normalize(u.Login);
        var rows = Database.Rows(c, "SELECT id, password_hash, blocked, failed_attempts, role FROM users WHERE login = @l", ("@l", normLogin));

        if (rows.Count == 0) return new LoginResult(false, Wrong);

        var user = rows[0];
        int id = Convert.ToInt32(user["id"]);

        if (Convert.ToBoolean(user["blocked"])) return new LoginResult(false, Blocked);

        bool passOk = Verify(u.Password, Convert.ToString(user["password_hash"])!);
        int failed = Convert.ToInt32(user["failed_attempts"]);

        if (passOk && puzzleOk)
        {
            Database.Exec(c, "UPDATE users SET failed_attempts = 0 WHERE id = @id", ("@id", id));
            return new LoginResult(true, "Успешный вход", id, Convert.ToString(user["role"]));
        }

        failed++;
        if (failed >= 3)
        {
            Database.Exec(c, "UPDATE users SET failed_attempts = @f, blocked = TRUE WHERE id = @id", ("@f", failed), ("@id", id));
            return new LoginResult(false, Blocked);
        }

        Database.Exec(c, "UPDATE users SET failed_attempts = @f WHERE id = @id", ("@f", failed), ("@id", id));
        return new LoginResult(false, Wrong);
    }
}