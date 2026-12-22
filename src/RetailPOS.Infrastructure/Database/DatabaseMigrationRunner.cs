using System.Reflection;
using Dapper;

namespace RetailPOS.Infrastructure.Database;

public sealed class DatabaseMigrationRunner
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public DatabaseMigrationRunner(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<int> MigrateAsync(CancellationToken cancellationToken = default)
    {
        var scripts = LoadEmbeddedMigrations();
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await connection.ExecuteAsync(
            """
            CREATE TABLE IF NOT EXISTS DatabaseMigrations (
                Version TEXT PRIMARY KEY,
                Description TEXT NOT NULL,
                AppliedAtUtc TEXT NOT NULL
            );
            """).ConfigureAwait(false);

        var applied = (await connection.QueryAsync<string>("SELECT Version FROM DatabaseMigrations;").ConfigureAwait(false))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var count = 0;
        foreach (var (version, description, sql) in scripts)
        {
            if (applied.Contains(version))
                continue;

            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await connection.ExecuteAsync(sql, transaction: transaction).ConfigureAwait(false);
                await connection.ExecuteAsync(
                    "INSERT INTO DatabaseMigrations (Version, Description, AppliedAtUtc) VALUES (@Version, @Description, @AppliedAtUtc);",
                    new
                    {
                        Version = version,
                        Description = description,
                        AppliedAtUtc = DateTime.UtcNow.ToString("O")
                    },
                    transaction: transaction).ConfigureAwait(false);

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                count++;
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }

        return count;
    }

    private static List<(string Version, string Description, string Sql)> LoadEmbeddedMigrations()
    {
        var assembly = Assembly.GetExecutingAssembly();
        const string prefix = "RetailPOS.Infrastructure.Migrations.";

        var names = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        var result = new List<(string, string, string)>(names.Count);
        foreach (var name in names)
        {
            var fileName = name[prefix.Length..^4]; // strip prefix and .sql
            var underscoreIdx = fileName.IndexOf('_');
            var version = underscoreIdx > 0 ? fileName[..underscoreIdx] : fileName;
            var description = underscoreIdx > 0 ? fileName[(underscoreIdx + 1)..].Replace('_', ' ') : fileName;

            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Could not read migration resource: {name}");
            using var reader = new StreamReader(stream);
            result.Add((version, description, reader.ReadToEnd()));
        }

        return result;
    }
}
