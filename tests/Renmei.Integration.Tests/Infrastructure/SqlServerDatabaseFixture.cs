using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Infrastructure.Persistence;
using Testcontainers.MsSql;

namespace Renmei.Integration.Tests.Infrastructure;

public enum SqlServerProvisionMode
{
    ExternalConnection,
    DockerContainer,
    WindowsLocalDb
}

[CollectionDefinition(CollectionName, DisableParallelization = true)]
public sealed class SqlServerIntegrationCollection : ICollectionFixture<SqlServerDatabaseFixture>
{
    public const string CollectionName = "SqlServerIntegration";
}

public sealed class SqlServerDatabaseFixture : IAsyncLifetime
{
    public const string ExternalConnectionEnvVar = "RENMEI_TEST_SQLSERVER_CONNECTION";
    public const string RequireContainerEnvVar = "RENMEI_REQUIRE_SQL_CONTAINER";
    public const string SqlServerContainerImage = "mcr.microsoft.com/mssql/server:2022-latest";

    private MsSqlContainer? _msSqlContainer;
    private string? _adminMasterConnectionString;
    private string? _databaseName;
    private string? _localDbMdfPath;
    private string? _localDbLdfPath;

    private string? _prevConnEnv;
    private string? _prevJwtIssuerEnv;
    private string? _prevJwtAudienceEnv;
    private string? _prevJwtSigningKeyEnv;

    public string ConnectionString { get; private set; } = string.Empty;

    public string JwtSigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public SqlServerProvisionMode ProvisionMode { get; private set; }

    public RenmeiWebApplicationFactory Factory { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        _databaseName = $"RenmeiIntTest_{Guid.NewGuid():N}"[..26];

        var externalConn = Environment.GetEnvironmentVariable(ExternalConnectionEnvVar);
        var requireContainer = IsTruthy(Environment.GetEnvironmentVariable(RequireContainerEnvVar));

        if (!string.IsNullOrWhiteSpace(externalConn))
        {
            ProvisionMode = SqlServerProvisionMode.ExternalConnection;
            await ProvisionOnServerAsync(externalConn.Trim(), _databaseName, useTempFiles: false);
        }
        else if (requireContainer || IsDockerDaemonLikelyAvailable())
        {
            try
            {
                await StartDockerSqlContainerAsync(_databaseName);
                ProvisionMode = SqlServerProvisionMode.DockerContainer;
            }
            catch when (!requireContainer && OperatingSystem.IsWindows())
            {
                if (_msSqlContainer is not null)
                {
                    await _msSqlContainer.DisposeAsync();
                    _msSqlContainer = null;
                }

                ProvisionMode = SqlServerProvisionMode.WindowsLocalDb;
                await ProvisionWindowsLocalDbAsync(_databaseName);
            }
        }
        else if (OperatingSystem.IsWindows())
        {
            ProvisionMode = SqlServerProvisionMode.WindowsLocalDb;
            await ProvisionWindowsLocalDbAsync(_databaseName);
        }
        else
        {
            throw new InvalidOperationException(
                $"No SQL Server container daemon or '{ExternalConnectionEnvVar}' connection string is available to run SQL Server integration tests.");
        }

        // Gắn biến môi trường cấu hình nền trước khi khởi chạy Program.cs qua WebApplicationFactory<Program>
        _prevConnEnv = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        _prevJwtIssuerEnv = Environment.GetEnvironmentVariable("Jwt__Issuer");
        _prevJwtAudienceEnv = Environment.GetEnvironmentVariable("Jwt__Audience");
        _prevJwtSigningKeyEnv = Environment.GetEnvironmentVariable("Jwt__SigningKey");

        Environment.SetEnvironmentVariable("ConnectionStrings__Default", ConnectionString);
        Environment.SetEnvironmentVariable("Jwt__Issuer", RenmeiWebApplicationFactory.TestJwtIssuer);
        Environment.SetEnvironmentVariable("Jwt__Audience", RenmeiWebApplicationFactory.TestJwtAudience);
        Environment.SetEnvironmentVariable("Jwt__SigningKey", JwtSigningKey);

        Factory = new RenmeiWebApplicationFactory(this);

        // Áp dụng toàn bộ EF Core Migrations thật lên SQL Server trước khi kích hoạt HTTP host
        var dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;

        await using (var migrationDb = new ApplicationDbContext(dbOptions))
        {
            Assert.True(migrationDb.Database.IsSqlServer());
            Assert.True(migrationDb.Database.IsRelational());
            await migrationDb.Database.MigrateAsync();
        }

        // Khởi động pipeline WebApplicationFactory<Program> (bao gồm IDataSeeder)
        using var warmupClient = Factory.CreateClient();
        var healthResp = await warmupClient.GetAsync("/health");
        healthResp.EnsureSuccessStatusCode();
    }

    public async Task ResetDatabaseStateAsync(DateTimeOffset? resetClockUtc = null)
    {
        if (resetClockUtc.HasValue)
        {
            Factory.Clock.SetUtcNow(resetClockUtc.Value);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        const string cleanupSql = """
            DELETE FROM [PlacementAttemptAnswers];
            DELETE FROM [PlacementAttempts];
            DELETE FROM [DailyQueues];
            DELETE FROM [ReviewLogs];
            DELETE FROM [UserKanjiProgress];
            DELETE FROM [KanjiRevisions];
            DELETE FROM [ExampleWords];
            DELETE FROM [KanjiMeanings];
            DELETE FROM [KanjiReadings];
            DELETE FROM [Kanji];
            DELETE FROM [ImportBatches];
            DELETE FROM [ContentSources] WHERE [Id] > 6;
            DELETE FROM [AuditLogs];
            DELETE FROM [UserStreaks];
            DELETE FROM [UserTokens];
            DELETE FROM [RefreshTokens];
            DELETE FROM [UserRoles];
            DELETE FROM [Users];
            """;

        await db.Database.ExecuteSqlRawAsync(cleanupSql);
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        Environment.SetEnvironmentVariable("ConnectionStrings__Default", _prevConnEnv);
        Environment.SetEnvironmentVariable("Jwt__Issuer", _prevJwtIssuerEnv);
        Environment.SetEnvironmentVariable("Jwt__Audience", _prevJwtAudienceEnv);
        Environment.SetEnvironmentVariable("Jwt__SigningKey", _prevJwtSigningKeyEnv);

        SqlConnection.ClearAllPools();

        if (_msSqlContainer is not null)
        {
            await _msSqlContainer.DisposeAsync();
            return;
        }

        if (!string.IsNullOrWhiteSpace(_adminMasterConnectionString) && !string.IsNullOrWhiteSpace(_databaseName))
        {
            try
            {
                await using var conn = new SqlConnection(_adminMasterConnectionString);
                await conn.OpenAsync();

                var dropSql = $"""
                    IF DB_ID(N'{_databaseName}') IS NOT NULL
                    BEGIN
                        ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                        DROP DATABASE [{_databaseName}];
                    END
                    """;

                await using var cmd = new SqlCommand(dropSql, conn);
                await cmd.ExecuteNonQueryAsync();
            }
            catch
            {
                /* Bỏ qua lỗi dọn dẹp tạm khi phiên LocalDB/Server đã đóng */
            }
        }

        TryDeleteFile(_localDbMdfPath);
        TryDeleteFile(_localDbLdfPath);
    }

    private async Task StartDockerSqlContainerAsync(string databaseName)
    {
        _msSqlContainer = new MsSqlBuilder(SqlServerContainerImage)
            .Build();

        await _msSqlContainer.StartAsync();
        await ProvisionOnServerAsync(_msSqlContainer.GetConnectionString(), databaseName, useTempFiles: false);
    }

    private Task ProvisionWindowsLocalDbAsync(string databaseName)
    {
        const string localDbMaster =
            "Server=(localdb)\\MSSQLLocalDB;Database=master;Integrated Security=true;MultipleActiveResultSets=true;TrustServerCertificate=true;Connection Timeout=30";

        return ProvisionOnServerAsync(localDbMaster, databaseName, useTempFiles: true);
    }

    private async Task ProvisionOnServerAsync(string baseConnectionString, string databaseName, bool useTempFiles)
    {
        var masterBuilder = new SqlConnectionStringBuilder(baseConnectionString)
        {
            InitialCatalog = "master",
            TrustServerCertificate = true,
            MultipleActiveResultSets = true
        };

        _adminMasterConnectionString = masterBuilder.ConnectionString;

        await using (var conn = new SqlConnection(_adminMasterConnectionString))
        {
            await conn.OpenAsync();

            string createSql;
            if (useTempFiles)
            {
                var tempDir = Path.GetTempPath();
                _localDbMdfPath = Path.Combine(tempDir, $"{databaseName}.mdf");
                _localDbLdfPath = Path.Combine(tempDir, $"{databaseName}_log.ldf");
                var escapedMdf = _localDbMdfPath.Replace("'", "''", StringComparison.Ordinal);
                var escapedLdf = _localDbLdfPath.Replace("'", "''", StringComparison.Ordinal);

                createSql = $"""
                    CREATE DATABASE [{databaseName}]
                    ON PRIMARY (NAME = N'{databaseName}', FILENAME = N'{escapedMdf}')
                    LOG ON (NAME = N'{databaseName}_log', FILENAME = N'{escapedLdf}');
                    """;
            }
            else
            {
                createSql = $"CREATE DATABASE [{databaseName}];";
            }

            await using var cmd = new SqlCommand(createSql, conn);
            await cmd.ExecuteNonQueryAsync();
        }

        var dbBuilder = new SqlConnectionStringBuilder(masterBuilder.ConnectionString)
        {
            InitialCatalog = databaseName
        };

        ConnectionString = dbBuilder.ConnectionString;
    }

    private static bool IsDockerDaemonLikelyAvailable()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOCKER_HOST")))
        {
            return true;
        }

        if (OperatingSystem.IsWindows())
        {
            return File.Exists(@"\\.\pipe\docker_engine");
        }

        return File.Exists("/var/run/docker.sock");
    }

    private static bool IsTruthy(string? raw)
        => string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
           || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase);

    private static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            /* Bỏ qua nếu tệp đã được SQL Server xóa cùng DROP DATABASE */
        }
    }
}
