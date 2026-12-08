namespace EnviroMapper.Contracts;

public static class ConnectionUrls
{
    /// <summary>
    /// Turns a <c>postgresql://user:password@host:port/database</c> URL (how TELEMETRY_DB_URL is
    /// given, infra/terraform/secrets.tf) into an Npgsql connection string. A value that is already a
    /// connection string (<c>Host=...;</c>) is returned as it is.
    /// </summary>
    public static string ToNpgsqlConnectionString(string value)
    {
        if (!value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            && !value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);
        var parts = new List<string>
        {
            $"Host={uri.Host}",
            $"Port={(uri.Port > 0 ? uri.Port : 5432)}",
            $"Database={Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'))}",
            $"Username={Uri.UnescapeDataString(userInfo[0])}",
        };
        if (userInfo.Length == 2)
        {
            parts.Add($"Password={Quote(Uri.UnescapeDataString(userInfo[1]))}");
        }
        return string.Join(';', parts);
    }

    // Npgsql connection strings quote values with ; or quotes in them.
    private static string Quote(string value) =>
        value.IndexOfAny([';', '\'', '"', '=']) < 0 ? value : "'" + value.Replace("'", "''") + "'";
}
