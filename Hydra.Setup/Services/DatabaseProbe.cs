using System.Net;
using Npgsql;

namespace Hydra.Setup.Services;

public sealed class DatabaseProbe
{
    private static Check Error(string text) => new("PostgreSQL", text, false);

    public async Task<Check> TestAsync(string? host, string? port, string? database,
        string? username, string? password, bool createIfMissing = false, CancellationToken cancellation = default)
    {
        host = host?.Trim();
        if (string.IsNullOrEmpty(host) || host.Length > 253 ||
            Uri.CheckHostName(host) == UriHostNameType.Unknown)
            return Error("Enter one hostname or IP address without a port.");
        if (!int.TryParse(port, out var number) || number is < 1 or > 65535)
            return Error("Enter a port between 1 and 65535.");
        if (string.IsNullOrWhiteSpace(database) || string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrEmpty(password))
            return Error("Enter the database name, username and password.");

        var local = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var settings = new NpgsqlConnectionStringBuilder
            {
                Host = host, Port = number, Database = database, Username = username, Password = password,
                Pooling = false, Timeout = 5, CommandTimeout = 5, Enlist = false,
                SslMode = local ? SslMode.Prefer : SslMode.VerifyFull
            };
            await using var connection = new NpgsqlConnection(settings.ConnectionString);
            try
            {
                await connection.OpenAsync(deadline.Token);
            }
            catch (PostgresException ex) when (ex.SqlState == "3D000" && createIfMissing)
            {
                settings.Database = "postgres";
                await using var admin = new NpgsqlConnection(settings.ConnectionString);
                try
                {
                    await admin.OpenAsync(deadline.Token);
                    await using var permission = new NpgsqlCommand(
                        "SELECT (rolcreatedb OR rolsuper) AND NOT pg_is_in_recovery() " +
                        "AND current_setting('transaction_read_only') = 'off' " +
                        "FROM pg_catalog.pg_roles WHERE rolname = current_user", admin);
                    return await permission.ExecuteScalarAsync(deadline.Token) is true
                        ? new Check("PostgreSQL", "Database not found. This account has permission to create it during installation. Nothing was created.", true)
                        : Error("Database not found. Use an account with CREATEDB on a writable server or choose an existing empty database.");
                }
                catch (PostgresException)
                {
                    return Error("Cannot verify creation privileges. Check access to the postgres maintenance database.");
                }
            }
            await using var query = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_%')",
                connection);
            var hasTables = (bool)(await query.ExecuteScalarAsync(deadline.Token))!;
            return hasTables
                ? Error("Connected. This database contains user tables. Choose an empty database for a new shop.")
                : new Check("PostgreSQL", "Connected. No user tables found. No changes were made.", true);
        }
        catch (PostgresException ex) when (ex.SqlState is "28P01" or "28000")
        {
            return Error("Access denied. Check the username, password and PostgreSQL access rules.");
        }
        catch (PostgresException ex) when (ex.SqlState == "3D000")
        {
            return Error("Database not found. Choose an existing database or enable creation during installation.");
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            return Error("Connection timed out. Check the host and port.");
        }
        catch (Exception ex) when (ex is NpgsqlException or ArgumentException or IOException or System.Net.Sockets.SocketException)
        {
            return Error("Connection failed. Check PostgreSQL availability, network access and TLS settings.");
        }
    }
}
