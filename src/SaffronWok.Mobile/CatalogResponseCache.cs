using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SaffronWok.Mobile;

internal sealed class CatalogResponseCache(HttpClient api, string? directory)
{
    private const int MaxEntries = 64;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim gate = new(1);
    private static readonly TimeSpan OfflineLifetime = TimeSpan.FromHours(24);

    public async Task<T?> GetAsync<T>(string path, CancellationToken cancellation) where T : class
    {
        await gate.WaitAsync(cancellation);
        try
        {
            var file = directory is null ? null : Path.Combine(directory,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(new Uri(api.BaseAddress!, path).AbsoluteUri))) + ".json");
            var cached = await ReadAsync<T>(file, cancellation);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                if (cached?.EntityTag is { } tag && EntityTagHeaderValue.TryParse(tag, out var validator))
                    request.Headers.IfNoneMatch.Add(validator);

                using var response = await api.SendAsync(request, cancellation);
                if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
                {
                    await SaveAsync(file, cached with { CheckedAt = DateTimeOffset.UtcNow }, cancellation);
                    return cached.Value;
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    Delete(file);
                    return null;
                }

                response.EnsureSuccessStatusCode();
                await using var body = await response.Content.ReadAsStreamAsync(cancellation);
                var result = await JsonSerializer.DeserializeAsync<T>(body, Json, cancellation) ??
                    throw new JsonException("The catalog returned an empty response.");
                await SaveAsync(file, new Cached<T>(result, response.Headers.ETag?.ToString(), DateTimeOffset.UtcNow), cancellation);
                return result;
            }
            catch (Exception exception) when (!cancellation.IsCancellationRequested &&
                cached is not null && DateTimeOffset.UtcNow - cached.CheckedAt <= OfflineLifetime &&
                (exception is HttpRequestException { StatusCode: null or >= HttpStatusCode.InternalServerError } ||
                 exception is OperationCanceledException or JsonException))
            {
                return cached.Value;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<Cached<T>?> ReadAsync<T>(string? file, CancellationToken cancellation)
    {
        if (file is null)
            return null;

        try
        {
            await using var stream = File.OpenRead(file);
            return await JsonSerializer.DeserializeAsync<Cached<T>>(stream, Json, cancellation);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static async Task SaveAsync<T>(string? file, Cached<T> data, CancellationToken cancellation)
    {
        if (file is null)
            return;

        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await using (var stream = File.Create(temporary))
                await JsonSerializer.SerializeAsync(stream, data, Json, cancellation);
            File.Move(temporary, file, overwrite: true);
            foreach (var old in new DirectoryInfo(Path.GetDirectoryName(file)!).EnumerateFiles("*.json")
                .OrderByDescending(entry => entry.LastWriteTimeUtc).Skip(MaxEntries))
                Delete(old.FullName);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Catalog browsing still works when the operating system clears or denies the cache.
        }
        finally
        {
            Delete(temporary);
        }
    }

    private static void Delete(string? file)
    {
        if (file is null)
            return;
        try { File.Delete(file); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private sealed record Cached<T>(T Value, string? EntityTag, DateTimeOffset CheckedAt);
}
