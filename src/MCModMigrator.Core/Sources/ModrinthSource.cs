using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MCModMigrator.Core.Sources;

/// <summary>
/// Modrinth API v2 适配器（唯一实现）。
/// 要点：
/// ① 必带 User-Agent，格式 <c>MCModMigrator/&lt;版本&gt; (联系邮箱)</c>，只报 HTTP 库名的会被官方重点封。
/// ② 限速 300 请求/分钟按 IP 计：读响应头 <c>X-Ratelimit-Remaining</c> / <c>X-Ratelimit-Reset</c>，
///    剩余 &lt;20 就按 Reset 睡一下，不做本地令牌桶猜数字。
/// ③ 收到 429 读 <c>Retry-After</c> 退避；5xx 与网络异常各重试 3 次。
/// ④ 文件以 sha1 作为标识，这是「用哈希反查而不是文件名匹配」的地基。
/// </summary>
public sealed class ModrinthSource : IModSource, IDisposable
{
    public const string BaseUrl = "https://api.modrinth.com/v2";
    public const string DefaultUserAgent = "MCModMigrator/1.0.1 (https://github.com/CSH215/MCModMigrator)";

    private const int ChunkSize = 100;
    private const int MaxAttempts = 3;

    /// <summary>单次 API 调用超时。不能用 HttpClient.Timeout（那个是全局的，下载大文件会误伤）。</summary>
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(100);

    /// <summary>单个文件下载超时。</summary>
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly ILogger<ModrinthSource> _logger;

    private int _remaining = 300;
    private double _resetSeconds;

    public ModrinthSource(string? userAgent = null, HttpClient? httpClient = null, ILogger<ModrinthSource>? logger = null)
    {
        UserAgent = NormalizeUserAgent(userAgent);
        _logger = logger ?? NullLogger<ModrinthSource>.Instance;

        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                ConnectTimeout = TimeSpan.FromSeconds(15),
            };
            // 超时全部用每次操作的 CancellationTokenSource 控制，避免大文件下载被全局 Timeout 掐断
            _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            _ownsHttpClient = true;
        }
    }

    public string DisplayName => "Modrinth";

    public string UserAgent { get; }

    public async Task<IReadOnlyCollection<string>> GetGameVersionsAsync(CancellationToken cancellationToken = default)
    {
        using var document = await SendJsonAsync(
            () => CreateRequest(HttpMethod.Get, "/tag/game_version"),
            "拉取游戏版本列表",
            cancellationToken).ConfigureAwait(false);

        var versions = new List<string>();
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in document.RootElement.EnumerateArray())
            {
                var version = GetString(element, "version");
                if (!string.IsNullOrWhiteSpace(version))
                {
                    versions.Add(version!);
                }
            }
        }

        return versions;
    }

    public async Task<IReadOnlyDictionary<string, RemoteVersion>> MatchHashesForTargetAsync(
        IReadOnlyCollection<string> sha1Hashes,
        string loader,
        string gameVersion,
        bool releaseOnly = true,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, RemoteVersion>(StringComparer.OrdinalIgnoreCase);

        foreach (var chunk in Chunk(sha1Hashes))
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var document = await SendJsonAsync(
                () =>
                {
                    var request = CreateRequest(HttpMethod.Post, "/version_files/update");
                    request.Content = BuildJsonContent(writer =>
                    {
                        writer.WriteStartObject();
                        writer.WriteStartArray("hashes");
                        foreach (var hash in chunk)
                        {
                            writer.WriteStringValue(hash);
                        }

                        writer.WriteEndArray();
                        writer.WriteString("algorithm", "sha1");
                        if (!string.IsNullOrWhiteSpace(loader))
                        {
                            writer.WriteStartArray("loaders");
                            writer.WriteStringValue(loader);
                            writer.WriteEndArray();
                        }

                        if (!string.IsNullOrWhiteSpace(gameVersion))
                        {
                            writer.WriteStartArray("game_versions");
                            writer.WriteStringValue(gameVersion);
                            writer.WriteEndArray();
                        }

                        if (releaseOnly)
                        {
                            writer.WriteStartArray("version_types");
                            writer.WriteStringValue("release");
                            writer.WriteEndArray();
                        }

                        writer.WriteEndObject();
                    });
                    return request;
                },
                "匹配目标版本",
                cancellationToken).ConfigureAwait(false);

            MergeVersionMap(document.RootElement, result);
        }

        _logger.LogInformation("一步匹配：{Total} 个哈希，命中 {Hit}", sha1Hashes.Count, result.Count);
        return result;
    }

    public async Task<IReadOnlyDictionary<string, RemoteVersion>> LookupHashesAsync(
        IReadOnlyCollection<string> sha1Hashes,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, RemoteVersion>(StringComparer.OrdinalIgnoreCase);

        foreach (var chunk in Chunk(sha1Hashes))
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var document = await SendJsonAsync(
                () =>
                {
                    var request = CreateRequest(HttpMethod.Post, "/version_files");
                    request.Content = BuildJsonContent(writer =>
                    {
                        writer.WriteStartObject();
                        writer.WriteStartArray("hashes");
                        foreach (var hash in chunk)
                        {
                            writer.WriteStringValue(hash);
                        }

                        writer.WriteEndArray();
                        writer.WriteString("algorithm", "sha1");
                        writer.WriteEndObject();
                    });
                    return request;
                },
                "反查哈希",
                cancellationToken).ConfigureAwait(false);

            MergeVersionMap(document.RootElement, result);
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<string, RemoteProject>> GetProjectsAsync(
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, RemoteProject>(StringComparer.Ordinal);

        foreach (var chunk in Chunk(projectIds))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var idsJson = JsonSerializer.Serialize(chunk);
            var query = "?ids=" + Uri.EscapeDataString(idsJson);

            using var document = await SendJsonAsync(
                () => CreateRequest(HttpMethod.Get, "/projects" + query),
                "拉取项目信息",
                cancellationToken).ConfigureAwait(false);

            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var element in document.RootElement.EnumerateArray())
            {
                var id = GetString(element, "id");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                result[id!] = new RemoteProject
                {
                    Id = id!,
                    Slug = GetString(element, "slug"),
                    Title = GetString(element, "title"),
                    Description = GetString(element, "description"),
                    IconUrl = GetString(element, "icon_url"),
                    Loaders = GetStringArray(element, "loaders"),
                    ClientSide = GetString(element, "client_side"),
                    ServerSide = GetString(element, "server_side"),
                };
            }
        }

        return result;
    }

    public async Task<RemoteVersion?> GetVersionAsync(string versionId, CancellationToken cancellationToken = default)
    {
        using var document = await SendJsonAsync(
            () => CreateRequest(HttpMethod.Get, "/version/" + Uri.EscapeDataString(versionId)),
            "拉取版本信息",
            cancellationToken,
            allowNotFound: true).ConfigureAwait(false);

        return document.RootElement.ValueKind == JsonValueKind.Object
            ? ParseVersion(document.RootElement)
            : null;
    }

    public async Task<IReadOnlyList<RemoteVersion>> GetProjectVersionsAsync(
        string projectId,
        string? loader,
        string? gameVersion,
        CancellationToken cancellationToken = default)
    {
        var query = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(loader))
        {
            query.Append(query.Length == 0 ? '?' : '&')
                .Append("loaders=").Append(Uri.EscapeDataString(JsonSerializer.Serialize(new[] { loader })));
        }

        if (!string.IsNullOrWhiteSpace(gameVersion))
        {
            query.Append(query.Length == 0 ? '?' : '&')
                .Append("game_versions=").Append(Uri.EscapeDataString(JsonSerializer.Serialize(new[] { gameVersion })));
        }

        using var document = await SendJsonAsync(
            () => CreateRequest(HttpMethod.Get, "/project/" + Uri.EscapeDataString(projectId) + "/version" + query),
            "拉取项目版本列表",
            cancellationToken,
            allowNotFound: true).ConfigureAwait(false);

        var versions = new List<RemoteVersion>();
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in document.RootElement.EnumerateArray())
            {
                versions.Add(ParseVersion(element));
            }
        }

        return versions;
    }

    public async Task DownloadFileAsync(RemoteFile file, string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        Exception? lastError = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(DownloadTimeout);

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);

                using var response = await _http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    throw new ModSourceException($"下载 {file.FileName} 失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
                }

                await using var target = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await response.Content.CopyToAsync(target, timeoutSource.Token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // 用户主动取消，直接抛出去
                throw;
            }
            catch (OperationCanceledException ex)
            {
                // 不是用户取消 → 是我们自己的超时
                lastError = new TimeoutException($"下载超时（{DownloadTimeout.TotalMinutes:0} 分钟）", ex);
                if (attempt < MaxAttempts)
                {
                    _logger.LogWarning("下载 {File} 超时，第 {Attempt} 次重试", file.FileName, attempt);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or ModSourceException)
            {
                lastError = ex;
                if (attempt < MaxAttempts)
                {
                    _logger.LogWarning(ex, "下载 {File} 第 {Attempt} 次失败，准备重试", file.FileName, attempt);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        throw new ModSourceException($"下载 {file.FileName} 失败（已重试 {MaxAttempts} 次）：{lastError?.Message}", lastError!);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    private static string NormalizeUserAgent(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return DefaultUserAgent;
        }

        var value = userAgent.Trim();
        return value.Contains("MCModMigrator", StringComparison.OrdinalIgnoreCase)
            ? value
            : $"MCModMigrator/1.0.1 ({value})";
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string pathAndQuery)
    {
        var request = new HttpRequestMessage(method, BaseUrl + pathAndQuery);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        return request;
    }

    private static HttpContent BuildJsonContent(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            write(writer);
        }

        var content = new ByteArrayContent(stream.ToArray());
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8",
        };
        return content;
    }

    private async Task<JsonDocument> SendJsonAsync(
        Func<HttpRequestMessage> requestFactory,
        string operation,
        CancellationToken cancellationToken,
        bool allowNotFound = false)
    {
        Exception? lastError = null;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ThrottleAsync(cancellationToken).ConfigureAwait(false);

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(ApiTimeout);
            var token = timeoutSource.Token;

            HttpResponseMessage? response = null;
            try
            {
                using var request = requestFactory();
                response = await _http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false);

                UpdateRateLimit(response);

                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    return await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    if (allowNotFound)
                    {
                        return JsonDocument.Parse("null");
                    }

                    throw new ModSourceException($"{operation}失败：目标在 Modrinth 上不存在（404）");
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                {
                    var delay = GetRetryDelay(response, attempt);
                    _logger.LogWarning("{Operation} 返回 HTTP {Status}，{Delay} 秒后重试（第 {Attempt} 次）", operation, (int)response.StatusCode, delay.TotalSeconds, attempt);
                    if (attempt < MaxAttempts)
                    {
                        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    throw new ModSourceException($"{operation}失败：Modrinth 返回 HTTP {(int)response.StatusCode}（已重试 {MaxAttempts} 次）");
                }

                var body = await SafeReadBodyAsync(response, token).ConfigureAwait(false);
                throw new ModSourceException($"{operation}失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}{Environment.NewLine}{body}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                // HttpClient.Timeout 是无限，所以走到这里只可能是我们自己的 ApiTimeout
                lastError = new TimeoutException($"{operation}超时（{ApiTimeout.TotalSeconds:0} 秒）", ex);
                if (attempt < MaxAttempts)
                {
                    _logger.LogWarning("{Operation} 超时，准备重试", operation);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), cancellationToken).ConfigureAwait(false);
                    continue;
                }
            }
            catch (ModSourceException)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                lastError = ex;
                if (attempt < MaxAttempts)
                {
                    var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                    _logger.LogWarning(ex, "{Operation} 网络异常，{Delay} 秒后重试", operation, delay.TotalSeconds);
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    continue;
                }
            }
            finally
            {
                response?.Dispose();
            }
        }

        throw new ModSourceException($"{operation}失败（已重试 {MaxAttempts} 次）：{lastError?.Message}", lastError!);
    }

    /// <summary>剩余额度低于 20 就按官方给的 Reset 秒数睡一下。</summary>
    private async Task ThrottleAsync(CancellationToken cancellationToken)
    {
        if (_remaining >= 20 || _resetSeconds <= 0)
        {
            return;
        }

        var delay = TimeSpan.FromSeconds(Math.Clamp(_resetSeconds + 0.5, 0.5, 60));
        _logger.LogInformation("Modrinth 配额剩余 {Remaining}，按 X-Ratelimit-Reset 暂停 {Seconds:0.0} 秒", _remaining, delay.TotalSeconds);
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        _remaining = 300;
        _resetSeconds = 0;
    }

    private void UpdateRateLimit(HttpResponseMessage response)
    {
        if (TryGetHeader(response, "X-Ratelimit-Remaining", out var remaining) &&
            int.TryParse(remaining, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRemaining))
        {
            _remaining = parsedRemaining;
        }

        if (TryGetHeader(response, "X-Ratelimit-Reset", out var reset) &&
            double.TryParse(reset, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedReset))
        {
            _resetSeconds = parsedReset;
        }
    }

    private static bool TryGetHeader(HttpResponseMessage response, string name, out string value)
    {
        if (response.Headers.TryGetValues(name, out var values))
        {
            value = values.FirstOrDefault() ?? string.Empty;
            return value.Length > 0;
        }

        if (response.Content.Headers.TryGetValues(name, out var contentValues))
        {
            value = contentValues.FirstOrDefault() ?? string.Empty;
            return value.Length > 0;
        }

        value = string.Empty;
        return false;
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : delta;
        }

        return TimeSpan.FromSeconds(Math.Pow(2, attempt));
    }

    private static async Task<string> SafeReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return body.Length > 500 ? body[..500] + "…" : body;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static IEnumerable<List<T>> Chunk<T>(IReadOnlyCollection<T> source)
    {
        var buffer = new List<T>(ChunkSize);
        foreach (var item in source)
        {
            buffer.Add(item);
            if (buffer.Count == ChunkSize)
            {
                yield return buffer;
                buffer = new List<T>(ChunkSize);
            }
        }

        if (buffer.Count > 0)
        {
            yield return buffer;
        }
    }

    private static void MergeVersionMap(JsonElement root, Dictionary<string, RemoteVersion> target)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var version = ParseVersion(property.Value);
            target[property.Name] = version;
        }
    }

    private static RemoteVersion ParseVersion(JsonElement element)
    {
        var files = new List<RemoteFile>();
        if (element.TryGetProperty("files", out var filesElement) && filesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var fileElement in filesElement.EnumerateArray())
            {
                var url = GetString(fileElement, "url");
                var fileName = GetString(fileElement, "filename");
                if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(fileName))
                {
                    continue;
                }

                string? sha1 = null;
                string? sha512 = null;
                if (fileElement.TryGetProperty("hashes", out var hashes) && hashes.ValueKind == JsonValueKind.Object)
                {
                    sha1 = GetString(hashes, "sha1");
                    sha512 = GetString(hashes, "sha512");
                }

                var isPrimary = fileElement.TryGetProperty("primary", out var primaryElement) && primaryElement.ValueKind == JsonValueKind.True;

                files.Add(new RemoteFile
                {
                    Url = url!,
                    FileName = fileName!,
                    Sha1 = sha1,
                    Sha512 = sha512,
                    Size = fileElement.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var size) ? size : 0,
                    IsPrimary = isPrimary,
                });
            }
        }

        var dependencies = new List<RemoteDependency>();
        if (element.TryGetProperty("dependencies", out var dependenciesElement) && dependenciesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var dependencyElement in dependenciesElement.EnumerateArray())
            {
                dependencies.Add(new RemoteDependency
                {
                    VersionId = GetString(dependencyElement, "version_id"),
                    ProjectId = GetString(dependencyElement, "project_id"),
                    Type = ParseDependencyType(GetString(dependencyElement, "dependency_type")),
                });
            }
        }

        DateTimeOffset? publishedAt = null;
        if (element.TryGetProperty("date_published", out var dateElement) &&
            dateElement.ValueKind == JsonValueKind.String &&
            dateElement.TryGetDateTimeOffset(out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        return new RemoteVersion
        {
            Id = GetString(element, "id") ?? string.Empty,
            ProjectId = GetString(element, "project_id") ?? string.Empty,
            Name = GetString(element, "name"),
            VersionNumber = GetString(element, "version_number"),
            VersionType = GetString(element, "version_type"),
            PublishedAt = publishedAt,
            GameVersions = GetStringArray(element, "game_versions"),
            Loaders = GetStringArray(element, "loaders"),
            Files = files,
            Dependencies = dependencies,
        };
    }

    private static DependencyType ParseDependencyType(string? value) => value switch
    {
        "required" => DependencyType.Required,
        "optional" => DependencyType.Optional,
        "incompatible" => DependencyType.Incompatible,
        "embedded" => DependencyType.Embedded,
        _ => DependencyType.Unknown,
    };

    private static string? GetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = property.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static IReadOnlyList<string> GetStringArray(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var values = new List<string>();
        foreach (var item in property.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } value)
            {
                values.Add(value);
            }
        }

        return values;
    }
}
