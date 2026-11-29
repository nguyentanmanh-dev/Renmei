using System.Text.Json;
using Importer.Models;

namespace Importer.Sources;

public static class ContentSourceLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class RawSourceDto
    {
        public string? Id { get; init; }
        public string? Name { get; init; }
        public string? Usage { get; init; }
        public string? License { get; init; }
        public string? LicenseUrl { get; init; }
        public string? AttributionText { get; init; }
        public string? LicenseCheckedAt { get; init; }
        public string? Url { get; init; }
    }

    public static IReadOnlyList<ContentSource> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Nội dung sổ nguồn dữ liệu trống.");
        }

        var rawItems = JsonSerializer.Deserialize<List<RawSourceDto>>(json, JsonOptions)
            ?? throw new InvalidDataException("Không thể đọc danh sách nguồn dữ liệu JSON.");

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ContentSource>(rawItems.Count);

        foreach (var item in rawItems)
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                throw new InvalidDataException($"Nguồn dữ liệu '{item.Name ?? "(không tên)"}' bị thiếu trường 'id'.");
            }

            var id = item.Id.Trim();
            if (!seenIds.Add(id))
            {
                throw new InvalidDataException($"Mã nguồn '{id}' bị trùng trong sổ nguồn dữ liệu.");
            }

            result.Add(new ContentSource(
                Id: id,
                Name: item.Name?.Trim() ?? string.Empty,
                Usage: item.Usage?.Trim() ?? string.Empty,
                License: item.License?.Trim() ?? string.Empty,
                LicenseUrl: item.LicenseUrl?.Trim() ?? string.Empty,
                AttributionText: item.AttributionText?.Trim() ?? string.Empty,
                LicenseCheckedAt: item.LicenseCheckedAt?.Trim() ?? string.Empty,
                Url: item.Url?.Trim() ?? string.Empty));
        }

        return result;
    }

    public static async Task<IReadOnlyList<ContentSource>> LoadFromFileAsync(string path, CancellationToken ct = default)
    {
        var json = await File.ReadAllTextAsync(path, ct);
        return Parse(json);
    }
}
