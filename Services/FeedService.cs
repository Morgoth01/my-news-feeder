using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.ServiceModel.Syndication;
using System.Threading.Tasks;
using System.Xml;
using MyNewsFeeder.Models;
using System.Net.Sockets;
using System.Collections.Generic;
using System;
using System.Threading;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MyNewsFeeder.Services
{
    public class FeedService
    {
        private readonly HttpClient _httpClient;
        private readonly List<string> _lastBlockedFeeds = new List<string>();
        private readonly string _cacheDirectory = Path.Combine(SettingsService.DataDirectory, "FeedCache", "Profile");
        private readonly string[] _legacyCacheDirectories = new[] { Environment.CurrentDirectory, AppContext.BaseDirectory }
            .Select(directory => Path.Combine(SettingsService.DataDirectory, "FeedCache",
                CacheKey(Path.GetFullPath("feeds.json", directory))))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        private static readonly string[] AllowedSchemes =
        {
            Uri.UriSchemeHttps
        };
        private const int MaxConcurrentFeedRequests = 12;

        private sealed class FeedFetchResult
        {
            public int Index { get; init; }
            public List<FeedItem> Items { get; init; } = new List<FeedItem>();
            public string BlockedFeedName { get; init; }
        }

        private sealed record CachedFeed(string Options, string ETag, DateTimeOffset? LastModified, List<FeedItem> Items, string HistoryCollectionId = null);

        internal ArticleHistoryStore History { get; set; }

        public IReadOnlyList<string> LastBlockedFeeds => _lastBlockedFeeds.AsReadOnly();

        public FeedService()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 10,
                CheckCertificateRevocationList = true,
                AutomaticDecompression = DecompressionMethods.GZip
                    | DecompressionMethods.Deflate
                    | DecompressionMethods.Brotli
            };

            _httpClient = new HttpClient(handler, disposeHandler: true);
            _httpClient.Timeout = TimeSpan.FromSeconds(12);
            var version = System.Reflection.Assembly
            .GetEntryAssembly()?
            .GetName()?
            .Version?
            .ToString() ?? "1.0";
            _httpClient.DefaultRequestHeaders
                       .UserAgent.ParseAdd($"MyNewsFeeder/{version}");
        }

        public async Task<string> TryDetectFeedTitleAsync(string url)
        {
            try
            {
                if (!TryNormalizeFeedUrl(url, out var normalizedUrl))
                {
                    return null;
                }

                using var response = await _httpClient.GetAsync(normalizedUrl).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                using var stream = await OpenDecodedFeedStreamAsync(response.Content).ConfigureAwait(false);
                using var xmlReader = XmlReader.Create(stream);
                var syndicationFeed = SyndicationFeed.Load(xmlReader);
                var title = syndicationFeed?.Title?.Text;
                return string.IsNullOrWhiteSpace(title) ? null : title.Trim();
            }
            catch
            {
                return null;
            }
        }

        public async Task<List<FeedItem>> FetchArticlesAsync(
            IReadOnlyList<Feed> feeds, string keywordFilter, Func<Feed, int> getMaxItems,
            IReadOnlyCollection<string> advertisementKeywords = null, bool cachedOnly = false)
        {
            var articles = new List<FeedItem>();
            _lastBlockedFeeds.Clear();
            var normalizedAdvertisementKeywords = NormalizeAdvertisementKeywords(advertisementKeywords);
            var hasAdvertisementKeywords = normalizedAdvertisementKeywords.Count > 0;
            var enabledFeeds = (feeds ?? new List<Feed>())
                .Where(f => f?.IsEnabled == true)
                .ToList();

            if (enabledFeeds.Count == 0)
            {
                return articles;
            }

            var concurrency = Math.Min(MaxConcurrentFeedRequests, enabledFeeds.Count);
            var history = cachedOnly ? null : History;
            var historyId = await GetHistoryCollectionIdAsync(history).ConfigureAwait(false);
            using var semaphore = new SemaphoreSlim(Math.Max(1, concurrency));
            var tasks = enabledFeeds
                .Select((feed, index) => FetchFeedWithConcurrencyAsync(
                    index,
                    feed,
                    keywordFilter,
                    getMaxItems(feed),
                    hasAdvertisementKeywords,
                    normalizedAdvertisementKeywords,
                    semaphore,
                    cachedOnly,
                    history,
                    historyId))
                .ToList();

            var results = await Task.WhenAll(tasks).ConfigureAwait(false);

            foreach (var result in results.OrderBy(r => r.Index))
            {
                if (!string.IsNullOrWhiteSpace(result.BlockedFeedName))
                {
                    _lastBlockedFeeds.Add(result.BlockedFeedName);
                }

                articles.AddRange(result.Items);
            }

            return articles;
        }

        public async Task<List<FeedItem>> FetchArticlesForFeedAsync(
            Feed feed,
            string keywordFilter,
            int maxItems,
            IReadOnlyCollection<string> advertisementKeywords = null)
        {
            if (feed == null)
            {
                return new List<FeedItem>();
            }

            _lastBlockedFeeds.Clear();
            var normalizedAdvertisementKeywords = NormalizeAdvertisementKeywords(advertisementKeywords);
            var hasAdvertisementKeywords = normalizedAdvertisementKeywords.Count > 0;
            var history = History;
            var historyId = await GetHistoryCollectionIdAsync(history).ConfigureAwait(false);

            var result = await FetchSingleFeedAsync(
                0,
                feed,
                keywordFilter,
                Math.Min(maxItems, feed.MaxArticlesPerFeed ?? maxItems),
                hasAdvertisementKeywords,
                normalizedAdvertisementKeywords,
                history: history,
                historyId: historyId).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(result.BlockedFeedName))
            {
                _lastBlockedFeeds.Add(result.BlockedFeedName);
            }

            return result.Items ?? new List<FeedItem>();
        }

        private async Task<FeedFetchResult> FetchFeedWithConcurrencyAsync(
            int index,
            Feed feed,
            string keywordFilter,
            int maxItems,
            bool hasAdvertisementKeywords,
            IReadOnlyList<string> normalizedAdvertisementKeywords,
            SemaphoreSlim semaphore,
            bool cachedOnly,
            ArticleHistoryStore history,
            string historyId)
        {
            await semaphore.WaitAsync().ConfigureAwait(false);
            try
            {
                return await FetchSingleFeedAsync(
                    index,
                    feed,
                    keywordFilter,
                    maxItems,
                    hasAdvertisementKeywords,
                    normalizedAdvertisementKeywords,
                    useCache: true,
                    cachedOnly: cachedOnly,
                    history: history,
                    historyId: historyId).ConfigureAwait(false);
            }
            finally
            {
                semaphore.Release();
            }
        }

        private async Task<FeedFetchResult> FetchSingleFeedAsync(
            int index,
            Feed feed,
            string keywordFilter,
            int maxItems,
            bool hasAdvertisementKeywords,
            IReadOnlyList<string> normalizedAdvertisementKeywords,
            bool useCache = false,
            bool cachedOnly = false,
            ArticleHistoryStore history = null,
            string historyId = null)
        {
            if (!TryNormalizeFeedUrl(feed.Url, out var normalizedUrl))
            {
                if (cachedOnly)
                {
                    return new FeedFetchResult { Index = index };
                }

                return new FeedFetchResult
                {
                    Index = index,
                    BlockedFeedName = feed.Name,
                    Items = new List<FeedItem>
                    {
                        new FeedItem
                        {
                            FeedName = feed.Name,
                            FeedUrl = feed.Url,
                            Title = "[BLOCKED] Feed URL rejected by security policy",
                            Description = string.Empty,
                            Link = string.Empty,
                            PublicationDate = DateTime.MinValue
                        }
                    }
                };
            }

            var cachePath = useCache ? Path.Combine(_cacheDirectory,
                CacheKey(normalizedUrl) + (string.IsNullOrEmpty(keywordFilter) ? ".json" : ".filtered.json")) : null;
            var options = useCache ? JsonSerializer.Serialize(new { keywordFilter = keywordFilter ?? string.Empty, maxItems, normalizedAdvertisementKeywords }) : null;
            var cached = useCache ? await ReadCacheAsync(cachePath, options).ConfigureAwait(false) : null;
            var usedLegacyCache = false;
            if (useCache && cached == null && !File.Exists(cachePath))
            {
                foreach (var directory in _legacyCacheDirectories)
                {
                    cached = await ReadCacheAsync(Path.Combine(directory, Path.GetFileName(cachePath)), options).ConfigureAwait(false);
                    if (cached == null) continue;
                    usedLegacyCache = true;
                    break;
                }
            }
            if (cached?.Items != null)
            {
                foreach (var item in cached.Items)
                {
                    item.FeedName = feed.Name;
                    item.FeedUrl = feed.Url;
                }
            }

            if (cachedOnly)
            {
                return new FeedFetchResult { Index = index, Items = cached?.Items ?? new List<FeedItem>() };
            }

            try
            {
                using var timeout = new CancellationTokenSource(_httpClient.Timeout);
                using var request = new HttpRequestMessage(HttpMethod.Get, normalizedUrl);
                if (cached != null && (historyId == null || cached.HistoryCollectionId == historyId))
                {
                    if (EntityTagHeaderValue.TryParse(cached.ETag, out var etag))
                    {
                        request.Headers.IfNoneMatch.Add(etag);
                    }
                    request.Headers.IfModifiedSince = cached.LastModified;
                }

                using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotModified && cached?.Items != null)
                {
                    if (usedLegacyCache) await WriteCacheAsync(cachePath, cached).ConfigureAwait(false);
                    return new FeedFetchResult { Index = index, Items = cached.Items };
                }
                response.EnsureSuccessStatusCode();

                using var stream = await OpenDecodedFeedStreamAsync(response.Content, timeout.Token).ConfigureAwait(false);
                using var xmlReader = XmlReader.Create(stream);
                var syndicationFeed = SyndicationFeed.Load(xmlReader);

                var feedItems = new List<FeedItem>();

                // Pull extra items when ad filtering is enabled to still fill the requested count.
                var maxFetch = hasAdvertisementKeywords ? maxItems * 4 : maxItems;
                var observed = historyId == null ? null : new List<ObservedArticle>();
                var displayCandidates = 0;
                foreach (var item in syndicationFeed.Items)
                {
                    var eligibleForDisplay = feedItems.Count < maxItems && displayCandidates < maxFetch &&
                        (string.IsNullOrEmpty(keywordFilter) ||
                         (item.Title?.Text?.Contains(keywordFilter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                         (item.Summary?.Text?.Contains(keywordFilter, StringComparison.OrdinalIgnoreCase) ?? false));
                    if (eligibleForDisplay) displayCandidates++;
                    if (!eligibleForDisplay && observed == null)
                    {
                        if (feedItems.Count >= maxItems || displayCandidates >= maxFetch) break;
                        continue;
                    }

                    var feedItem = new FeedItem
                    {
                        FeedName = feed.Name,
                        FeedUrl = feed.Url,
                        Title = item.Title?.Text ?? string.Empty,
                        Description = item.Summary?.Text ?? string.Empty,
                        Link = item.Links.FirstOrDefault()?.Uri?.ToString() ?? string.Empty,
                        PublicationDate = item.PublishDate.DateTime
                    };

                    if (hasAdvertisementKeywords && IsAdvertisement(feedItem, item, normalizedAdvertisementKeywords))
                    {
                        continue;
                    }

                    if (observed != null)
                    {
                        var published = item.PublishDate == DateTimeOffset.MinValue ? (DateTimeOffset?)null : item.PublishDate;
                        var identity = !string.IsNullOrWhiteSpace(item.Id) ? "id:" + item.Id.Trim()
                            : !string.IsNullOrWhiteSpace(feedItem.Link) ? "url:" + feedItem.Link.Trim()
                            : $"title:{feedItem.Title}\n{published?.ToUnixTimeSeconds()}\n{feedItem.Description}";
                        observed.Add(new ObservedArticle(CacheKey(identity), feedItem.Title, feedItem.Description, feedItem.Link, published));
                    }
                    if (eligibleForDisplay) feedItems.Add(feedItem);
                }

                var recordedHistoryId = await TryRecordHistoryAsync(history, historyId, normalizedUrl, feed.Name, observed).ConfigureAwait(false);

                if (useCache)
                {
                    await WriteCacheAsync(cachePath, new CachedFeed(options, response.Headers.ETag?.ToString(),
                        response.Content.Headers.LastModified, feedItems, recordedHistoryId)).ConfigureAwait(false);
                }

                return new FeedFetchResult
                {
                    Index = index,
                    Items = feedItems
                };
            }
            catch (Exception ex)
            {
                var items = cached?.Items ?? new List<FeedItem>();
                items.Add(new FeedItem
                {
                    FeedName = feed.Name,
                    FeedUrl = feed.Url,
                    Title = $"[ERROR] {ex.Message}",
                    Description = string.Empty,
                    Link = string.Empty,
                    PublicationDate = DateTime.MinValue
                });
                return new FeedFetchResult { Index = index, Items = items };
            }
        }

        private static string CacheKey(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        private static async Task<string> GetHistoryCollectionIdAsync(ArticleHistoryStore history)
        {
            if (history == null) return null;
            try { return await history.GetCollectionIdAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not open article history: {0}", ex.Message);
                return null;
            }
        }

        private static async Task<string> TryRecordHistoryAsync(ArticleHistoryStore history, string id,
            string feedUrl, string feedName, List<ObservedArticle> articles)
        {
            if (id == null) return null;
            try
            {
                await history.RecordFeedAsync(feedUrl, feedName, articles).ConfigureAwait(false);
                return id;
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not write article history: {0}", ex.Message);
                return null;
            }
        }

        private static async Task<CachedFeed> ReadCacheAsync(string path, string options)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, useAsync: true);
                var cached = await JsonSerializer.DeserializeAsync<CachedFeed>(stream).ConfigureAwait(false);
                return cached?.Items != null && cached.Options == options && cached.Items.All(item => item != null) ? cached : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        private static async Task WriteCacheAsync(string path, CachedFeed cached)
        {
            var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(stream, cached).ConfigureAwait(false);
                }
                File.Move(temporaryPath, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                try { File.Delete(temporaryPath); }
                catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException) { }
            }
        }

        private static async Task<Stream> OpenDecodedFeedStreamAsync(HttpContent content, CancellationToken cancellationToken = default)
        {
            var bytes = await content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var stream = new MemoryStream(bytes, writable: false);

            if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
            {
                return new GZipStream(stream, CompressionMode.Decompress);
            }

            if (LooksLikeZlibDeflate(bytes))
            {
                return new ZLibStream(stream, CompressionMode.Decompress);
            }

            return stream;
        }

        private static bool LooksLikeZlibDeflate(byte[] bytes)
        {
            if (bytes.Length < 2)
            {
                return false;
            }

            var compressionMethod = bytes[0] & 0x0F;
            if (compressionMethod != 8)
            {
                return false;
            }

            var header = (bytes[0] << 8) + bytes[1];
            return header % 31 == 0;
        }

        private static IReadOnlyList<string> NormalizeAdvertisementKeywords(IReadOnlyCollection<string> keywords)
        {
            if (keywords == null || keywords.Count == 0)
            {
                return Array.Empty<string>();
            }

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var keyword in keywords)
            {
                if (string.IsNullOrWhiteSpace(keyword))
                {
                    continue;
                }

                var trimmed = keyword.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                if (seen.Add(trimmed))
                {
                    result.Add(trimmed);
                }
            }

            return result;
        }

        private static bool IsAdvertisement(FeedItem feedItem, SyndicationItem syndicationItem, IReadOnlyList<string> keywords)
        {
            if (keywords == null || keywords.Count == 0)
            {
                return false;
            }

            var searchTargets = new List<string>();

            if (!string.IsNullOrWhiteSpace(feedItem?.Title))
            {
                searchTargets.Add(feedItem.Title);
            }

            if (!string.IsNullOrWhiteSpace(feedItem?.Description))
            {
                searchTargets.Add(feedItem.Description);
                var decoded = WebUtility.HtmlDecode(feedItem.Description);
                if (!string.IsNullOrWhiteSpace(decoded))
                {
                    searchTargets.Add(decoded);
                }
            }

            if (!string.IsNullOrWhiteSpace(feedItem?.Link))
            {
                searchTargets.Add(feedItem.Link);
            }

            if (!string.IsNullOrWhiteSpace(feedItem?.FeedName))
            {
                searchTargets.Add(feedItem.FeedName);
            }

            if (syndicationItem != null)
            {
                foreach (var category in syndicationItem.Categories ?? Enumerable.Empty<SyndicationCategory>())
                {
                    if (!string.IsNullOrWhiteSpace(category?.Name))
                    {
                        searchTargets.Add(category.Name);
                    }
                }

                if (syndicationItem.Content is TextSyndicationContent textContent && !string.IsNullOrWhiteSpace(textContent.Text))
                {
                    searchTargets.Add(textContent.Text);
                    var decodedContent = WebUtility.HtmlDecode(textContent.Text);
                    if (!string.IsNullOrWhiteSpace(decodedContent))
                    {
                        searchTargets.Add(decodedContent);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(feedItem?.Link) && Uri.TryCreate(feedItem.Link, UriKind.Absolute, out var uri))
            {
                if (!string.IsNullOrWhiteSpace(uri.Host))
                {
                    searchTargets.Add(uri.Host);
                }
            }

            foreach (var target in searchTargets)
            {
                foreach (var keyword in keywords)
                {
                    if (target.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public void Dispose()
        {
            _httpClient?.Dispose();
        }

        public static bool TryNormalizeFeedUrl(string url, out string normalizedUrl)
        {
            normalizedUrl = string.Empty;

            if (!TryGetAllowedUri(url, out var allowedUri))
            {
                return false;
            }

            normalizedUrl = allowedUri.AbsoluteUri;
            return true;
        }

        public static List<Feed> NormalizeAndFilterFeeds(IEnumerable<Feed> feeds)
        {
            var result = new List<Feed>();
            if (feeds == null)
            {
                return result;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var feed in feeds)
            {
                if (feed == null)
                {
                    continue;
                }

                if (!TryNormalizeFeedUrl(feed.Url, out var normalizedUrl))
                {
                    continue;
                }

                if (!seen.Add(normalizedUrl))
                {
                    continue;
                }

                feed.Url = normalizedUrl;
                result.Add(feed);
            }

            return result;
        }

        private static bool TryGetAllowedUri(string url, out Uri uri)
        {
            uri = null;

            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var candidate))
            {
                return false;
            }

            if (!AllowedSchemes.Contains(candidate.Scheme, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            if (IsBlockedHost(candidate.Host))
            {
                return false;
            }

            uri = candidate;
            return true;
        }

        private static bool IsBlockedHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                return true;
            }

            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (IPAddress.TryParse(host, out var ip))
            {
                if (IPAddress.IsLoopback(ip))
                {
                    return true;
                }

                if (ip.AddressFamily == AddressFamily.InterNetwork)
                {
                    var bytes = ip.GetAddressBytes();
                    // 10.0.0.0/8
                    if (bytes[0] == 10)
                        return true;
                    // 172.16.0.0 - 172.31.255.255
                    if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                        return true;
                    // 192.168.0.0/16
                    if (bytes[0] == 192 && bytes[1] == 168)
                        return true;
                }
            }

            return false;
        }
    }
}