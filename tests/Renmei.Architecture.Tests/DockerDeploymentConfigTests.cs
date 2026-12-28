using System.Text.RegularExpressions;

namespace Renmei.Architecture.Tests;

public sealed class DockerDeploymentConfigTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Renmei.Backend.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Không tìm thấy Renmei.Backend.slnx");
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public void Dockerfile_uses_net10_multi_stage_build_valid_copy_paths_non_root_user_and_healthcheck()
    {
        var root = RepoRoot();
        var dockerfilePath = Path.Combine(root, "Dockerfile");
        Assert.True(File.Exists(dockerfilePath), "Thiếu tệp Dockerfile tại thư mục gốc repository.");

        var content = File.ReadAllText(dockerfilePath);

        Assert.Contains("FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build", content, StringComparison.Ordinal);
        Assert.Contains("FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime", content, StringComparison.Ordinal);
        Assert.Contains("dotnet restore src/Renmei.WebApi/Renmei.WebApi.csproj", content, StringComparison.Ordinal);
        Assert.Contains("dotnet publish src/Renmei.WebApi/Renmei.WebApi.csproj", content, StringComparison.Ordinal);
        Assert.Contains("-c Release", content, StringComparison.Ordinal);
        Assert.Contains("ASPNETCORE_URLS=http://+:8080", content, StringComparison.Ordinal);
        Assert.Contains("EXPOSE 8080", content, StringComparison.Ordinal);
        Assert.Contains("USER $APP_UID", content, StringComparison.Ordinal);
        Assert.Contains("HEALTHCHECK", content, StringComparison.Ordinal);
        Assert.Contains("http://127.0.0.1:8080/health", content, StringComparison.Ordinal);
        Assert.Contains("ENTRYPOINT [\"dotnet\", \"Renmei.WebApi.dll\"]", content, StringComparison.Ordinal);

        // Xác thực mọi đường dẫn nguồn trong lệnh COPY (trừ --from=build) đều tồn tại thật trên đĩa
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("COPY ", StringComparison.Ordinal)
                || line.Contains("--from=", StringComparison.Ordinal))
            {
                continue;
            }

            var tokens = line["COPY ".Length..]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => !t.StartsWith("--", StringComparison.Ordinal))
                .ToArray();

            Assert.True(tokens.Length >= 2, $"Cú pháp lệnh COPY không hợp lệ: {line}");

            // Toàn bộ tham số trước đích cuối cùng là đường dẫn nguồn trong repository
            foreach (var sourceRel in tokens[..^1])
            {
                var normalized = sourceRel.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar);
                var fullPath = Path.Combine(root, normalized);
                Assert.True(
                    File.Exists(fullPath) || Directory.Exists(fullPath),
                    $"Đường dẫn nguồn '{sourceRel}' trong Dockerfile không tồn tại tại '{fullPath}'.");
            }
        }
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public void Dockerignore_excludes_git_build_outputs_tests_and_local_env_secrets()
    {
        var root = RepoRoot();
        var dockerignorePath = Path.Combine(root, ".dockerignore");
        Assert.True(File.Exists(dockerignorePath), "Thiếu tệp .dockerignore tại thư mục gốc repository.");

        var lines = File.ReadAllLines(dockerignorePath)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains(".git/", lines);
        Assert.Contains("**/bin/", lines);
        Assert.Contains("**/obj/", lines);
        Assert.Contains("tests/", lines);
        Assert.Contains(".env", lines);
        Assert.Contains("*.env", lines);
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public void DockerCompose_and_EnvExample_configure_sqlserver_and_api_with_healthchecks_volumes_and_valid_32_byte_jwt_key()
    {
        var root = RepoRoot();
        var composePath = Path.Combine(root, "docker-compose.yml");
        var envExamplePath = Path.Combine(root, ".env.example");

        Assert.True(File.Exists(composePath), "Thiếu tệp docker-compose.yml tại thư mục gốc repository.");
        Assert.True(File.Exists(envExamplePath), "Thiếu tệp .env.example tại thư mục gốc repository.");

        var compose = File.ReadAllText(composePath);
        var envExample = File.ReadAllText(envExamplePath);

        // 1. Dịch vụ SQL Server 2022 + persistent volume + healthcheck sqlcmd
        Assert.Contains("sqlserver:", compose, StringComparison.Ordinal);
        Assert.Contains("mcr.microsoft.com/mssql/server:2022-latest", compose, StringComparison.Ordinal);
        Assert.Contains("ACCEPT_EULA: \"Y\"", compose, StringComparison.Ordinal);
        Assert.Contains("renmei-sqlserver-data:/var/opt/mssql", compose, StringComparison.Ordinal);
        Assert.Contains("sqlcmd", compose, StringComparison.Ordinal);

        // 2. Dịch vụ API phụ thuộc sqlserver service_healthy + AutoMigrateOnStartup + /health healthcheck
        Assert.Contains("api:", compose, StringComparison.Ordinal);
        Assert.Contains("dockerfile: Dockerfile", compose, StringComparison.Ordinal);
        Assert.Contains("condition: service_healthy", compose, StringComparison.Ordinal);
        Assert.Contains("Server=sqlserver,1433;", compose, StringComparison.Ordinal);
        Assert.Contains("Database__AutoMigrateOnStartup:", compose, StringComparison.Ordinal);
        Assert.Contains("renmei-api-logs:/app/logs", compose, StringComparison.Ordinal);
        Assert.Contains("http://127.0.0.1:8080/health", compose, StringComparison.Ordinal);

        // 3. Khóa JWT mặc định phục vụ local Docker trong docker-compose.yml & .env.example phải giải mã Base64 >= 32 bytes (ADR-004)
        var composeKeyMatch = Regex.Match(compose, @"RENMEI_JWT_SIGNING_KEY:-(?<key>[A-Za-z0-9+/=]+)\}");
        Assert.True(composeKeyMatch.Success, "Không tìm thấy giá trị fallback Base64 cho RENMEI_JWT_SIGNING_KEY trong docker-compose.yml.");
        var composeKeyBytes = Convert.FromBase64String(composeKeyMatch.Groups["key"].Value);
        Assert.True(composeKeyBytes.Length >= 32, $"Khóa JWT mặc định trong docker-compose.yml chỉ dài {composeKeyBytes.Length} bytes (< 32 bytes).");

        var envKeyMatch = Regex.Match(envExample, @"^RENMEI_JWT_SIGNING_KEY=(?<key>[A-Za-z0-9+/=]+)\r?$", RegexOptions.Multiline);
        Assert.True(envKeyMatch.Success, "Không tìm thấy biến RENMEI_JWT_SIGNING_KEY hợp lệ trong .env.example.");
        var envKeyBytes = Convert.FromBase64String(envKeyMatch.Groups["key"].Value);
        Assert.True(envKeyBytes.Length >= 32, $"Khóa JWT mẫu trong .env.example chỉ dài {envKeyBytes.Length} bytes (< 32 bytes).");

        foreach (var requiredVar in new[]
                 {
                     "RENMEI_API_PORT=",
                     "RENMEI_SQL_PORT=",
                     "RENMEI_SQL_DATABASE=",
                     "RENMEI_SQL_SA_PASSWORD=",
                     "RENMEI_AUTO_MIGRATE=",
                     "RENMEI_JWT_ISSUER=",
                     "RENMEI_JWT_AUDIENCE=",
                     "RENMEI_JWT_SIGNING_KEY="
                 })
        {
            Assert.Contains(requiredVar, envExample, StringComparison.Ordinal);
        }
    }
}
