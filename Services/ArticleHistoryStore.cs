using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using Microsoft.Data.Sqlite;
using MyNewsFeeder.Models;

namespace MyNewsFeeder.Services
{
    internal sealed record HistoryFeed(string Url, string Name);
    internal sealed record ObservedArticle(string Key, string Title, string Description, string Link, DateTimeOffset? PublishedAt);
    internal sealed record HistoryHit(FeedItem Article, DateTime FirstSeen);
    internal sealed record HistoryPage(IReadOnlyList<HistoryHit> Hits, bool HasNextPage);

    internal sealed class ArticleHistoryStore
    {
        public const int PageSize = 50;
        private const int SchemaVersion = 1;
        private readonly string _databasePath;
        private readonly string _connectionString;
        private readonly object _schemaLock = new();
        private readonly SemaphoreSlim _writes = new(1, 1);
        private string _collectionId;
        private DateTimeOffset _lastPruneUtc;
        private int _lastRetentionDays;

        public ArticleHistoryStore(string databasePath = null)
        {
            _databasePath = databasePath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyNewsFeeder", "history.db");
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = _databasePath,
                DefaultTimeout = 5
            }.ToString();
        }

        public Task<string> GetCollectionIdAsync() => Task.Run(EnsureSchema);

        private string EnsureSchema()
        {
            lock (_schemaLock)
            {
                if (_collectionId != null && File.Exists(_databasePath))
                {
                    return _collectionId;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_databasePath)));
                using var connection = OpenConnection();
                using (var journal = Command(connection, null, "PRAGMA journal_mode = WAL;"))
                {
                    journal.ExecuteScalar();
                }
                using var transaction = connection.BeginTransaction();
                using var versionCommand = Command(connection, transaction, "PRAGMA user_version;");
                var version = (long)versionCommand.ExecuteScalar();
                if (version > SchemaVersion)
                {
                    throw new InvalidOperationException("This article history was created by a newer version of My News Feeder.");
                }

                if (version == 0)
                {
                    using var create = Command(connection, transaction, """
                        CREATE TABLE history_metadata (collection_id TEXT NOT NULL);
                        CREATE TABLE history_feeds (url TEXT PRIMARY KEY NOT NULL, name TEXT NOT NULL);
                        CREATE TABLE history_articles (
                            id INTEGER PRIMARY KEY,
                            feed_url TEXT NOT NULL,
                            article_key TEXT NOT NULL,
                            title TEXT NOT NULL,
                            description TEXT NOT NULL,
                            search_text TEXT NOT NULL,
                            link TEXT NOT NULL,
                            published_utc INTEGER,
                            first_seen_utc INTEGER NOT NULL,
                            in_latest_feed INTEGER NOT NULL,
                            expired INTEGER NOT NULL DEFAULT 0,
                            UNIQUE(feed_url, article_key)
                        );
                        CREATE INDEX history_by_first_seen ON history_articles(first_seen_utc);
                        CREATE VIRTUAL TABLE history_search USING fts5(title, search_text,
                            content='history_articles', content_rowid='id', tokenize='unicode61 remove_diacritics 2');
                        CREATE TRIGGER history_insert AFTER INSERT ON history_articles BEGIN
                            INSERT INTO history_search(rowid, title, search_text) VALUES (new.id, new.title, new.search_text);
                        END;
                        CREATE TRIGGER history_delete AFTER DELETE ON history_articles BEGIN
                            INSERT INTO history_search(history_search, rowid, title, search_text)
                            VALUES ('delete', old.id, old.title, old.search_text);
                        END;
                        CREATE TRIGGER history_update AFTER UPDATE OF title, search_text ON history_articles
                            WHEN old.title <> new.title OR old.search_text <> new.search_text BEGIN
                            INSERT INTO history_search(history_search, rowid, title, search_text)
                            VALUES ('delete', old.id, old.title, old.search_text);
                            INSERT INTO history_search(rowid, title, search_text) VALUES (new.id, new.title, new.search_text);
                        END;
                        INSERT INTO history_metadata(collection_id) VALUES ($id);
                        PRAGMA user_version = 1;
                        """);
                    create.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
                    create.ExecuteNonQuery();
                }

                using var identity = Command(connection, transaction, "SELECT collection_id FROM history_metadata;");
                var collectionId = (string)identity.ExecuteScalar();
                transaction.Commit();
                return _collectionId = collectionId;
            }
        }

        public async Task RecordFeedAsync(string feedUrl, string feedName, IReadOnlyList<ObservedArticle> articles)
        {
            await _writes.WaitAsync().ConfigureAwait(false);
            try
            {
                await Task.Run(() => RecordFeed(feedUrl, feedName, articles)).ConfigureAwait(false);
            }
            finally
            {
                _writes.Release();
            }
        }

        private void RecordFeed(string feedUrl, string feedName, IReadOnlyList<ObservedArticle> articles)
        {
            EnsureSchema();
            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();
            using (var start = Command(connection, transaction, """
                INSERT INTO history_feeds(url, name) VALUES ($url, $name)
                    ON CONFLICT(url) DO UPDATE SET name = excluded.name WHERE name <> excluded.name;
                UPDATE history_articles SET in_latest_feed = 0 WHERE feed_url = $url AND in_latest_feed = 1;
                """))
            {
                start.Parameters.AddWithValue("$url", feedUrl);
                start.Parameters.AddWithValue("$name", string.IsNullOrWhiteSpace(feedName) ? feedUrl : feedName);
                start.ExecuteNonQuery();
            }

            using var write = Command(connection, transaction, """
                INSERT INTO history_articles(feed_url, article_key, title, description, search_text, link,
                    published_utc, first_seen_utc, in_latest_feed)
                    VALUES ($url, $key, $title, $description, $search, $link, $published, $seen, 1)
                ON CONFLICT(feed_url, article_key) DO UPDATE SET
                    title = CASE WHEN expired = 0 THEN excluded.title ELSE title END,
                    description = CASE WHEN expired = 0 THEN excluded.description ELSE description END,
                    search_text = CASE WHEN expired = 0 THEN excluded.search_text ELSE search_text END,
                    link = CASE WHEN expired = 0 THEN excluded.link ELSE link END,
                    published_utc = CASE WHEN expired = 0 THEN excluded.published_utc ELSE published_utc END,
                    in_latest_feed = 1;
                """);
            write.Parameters.AddWithValue("$url", feedUrl);
            write.Parameters.AddWithValue("$seen", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var key = write.Parameters.Add("$key", SqliteType.Text);
            var title = write.Parameters.Add("$title", SqliteType.Text);
            var description = write.Parameters.Add("$description", SqliteType.Text);
            var search = write.Parameters.Add("$search", SqliteType.Text);
            var link = write.Parameters.Add("$link", SqliteType.Text);
            var published = write.Parameters.Add("$published", SqliteType.Integer);
            write.Prepare();
            foreach (var article in articles)
            {
                key.Value = article.Key;
                title.Value = article.Title;
                description.Value = article.Description;
                search.Value = ToPlainText(article.Description);
                link.Value = article.Link;
                published.Value = (object)article.PublishedAt?.ToUnixTimeSeconds() ?? DBNull.Value;
                write.ExecuteNonQuery();
            }

            using var forget = Command(connection, transaction,
                "DELETE FROM history_articles WHERE feed_url = $url AND expired = 1 AND in_latest_feed = 0;");
            forget.Parameters.AddWithValue("$url", feedUrl);
            forget.ExecuteNonQuery();
            transaction.Commit();
        }

        public async Task PruneAsync(int retentionDays)
        {
            if (retentionDays <= 0 || !File.Exists(_databasePath))
            {
                return;
            }

            await _writes.WaitAsync().ConfigureAwait(false);
            try
            {
                var now = DateTimeOffset.UtcNow;
                if (_lastRetentionDays == retentionDays && now - _lastPruneUtc < TimeSpan.FromHours(12))
                {
                    return;
                }

                await Task.Run(() =>
                {
                    EnsureSchema();
                    using var connection = OpenConnection();
                    using var transaction = connection.BeginTransaction();
                    // Keep only the identity of expired articles still in the feed so they cannot be re-added on refresh.
                    using var prune = Command(connection, transaction, """
                        DELETE FROM history_articles WHERE first_seen_utc < $cutoff AND in_latest_feed = 0;
                        UPDATE history_articles SET title = '', description = '', search_text = '', link = '',
                            published_utc = NULL, expired = 1
                            WHERE first_seen_utc < $cutoff AND expired = 0;
                        DELETE FROM history_feeds WHERE NOT EXISTS (
                            SELECT 1 FROM history_articles WHERE feed_url = history_feeds.url);
                        """);
                    prune.Parameters.AddWithValue("$cutoff", now.AddDays(-retentionDays).ToUnixTimeSeconds());
                    prune.ExecuteNonQuery();
                    transaction.Commit();
                }).ConfigureAwait(false);
                _lastPruneUtc = now;
                _lastRetentionDays = retentionDays;
            }
            finally
            {
                _writes.Release();
            }
        }

        public Task<IReadOnlyList<HistoryFeed>> GetFeedsAsync(CancellationToken ct) => Task.Run<IReadOnlyList<HistoryFeed>>(() =>
        {
            if (!File.Exists(_databasePath)) return Array.Empty<HistoryFeed>();
            EnsureSchema();
            using var connection = OpenConnection();
            using var select = Command(connection, null, """
                SELECT url, name FROM history_feeds WHERE EXISTS (
                    SELECT 1 FROM history_articles WHERE feed_url = url AND expired = 0)
                ORDER BY name COLLATE NOCASE, url;
                """);
            using var rows = select.ExecuteReader();
            var feeds = new List<HistoryFeed>();
            while (rows.Read())
            {
                ct.ThrowIfCancellationRequested();
                feeds.Add(new HistoryFeed(rows.GetString(0), rows.GetString(1)));
            }
            return feeds;
        }, ct);

        public Task<HistoryPage> SearchAsync(string query, string feedUrl, DateTime? from, DateTime? to, long offset,
            CancellationToken ct) => Task.Run(() =>
        {
            if (!File.Exists(_databasePath)) return new HistoryPage(Array.Empty<HistoryHit>(), false);
            EnsureSchema();
            using var connection = OpenConnection();
            var terms = Regex.Matches(query ?? string.Empty, @"[\p{L}\p{M}\p{N}]+").Select(m => $"\"{m.Value}\"").Take(20).ToArray();
            var useSearch = terms.Length > 0;
            var source = useSearch
                ? "history_search JOIN history_articles a ON a.id = history_search.rowid"
                : "history_articles a";
            using var select = Command(connection, null, $"""
                SELECT a.title, a.description, a.link, a.published_utc, a.first_seen_utc, f.name, a.feed_url
                FROM {source} JOIN history_feeds f ON f.url = a.feed_url
                WHERE a.expired = 0 {(useSearch ? "AND history_search MATCH $terms" : "")}
                  AND ($feed IS NULL OR a.feed_url = $feed)
                  AND ($from IS NULL OR a.first_seen_utc >= $from)
                  AND ($to IS NULL OR a.first_seen_utc < $to)
                ORDER BY {(useSearch ? "history_search.rank, " : "")}a.first_seen_utc DESC, a.id DESC
                LIMIT $limit OFFSET $offset;
                """);
            if (useSearch) select.Parameters.AddWithValue("$terms", string.Join(" AND ", terms));
            select.Parameters.AddWithValue("$feed", (object)feedUrl ?? DBNull.Value);
            select.Parameters.AddWithValue("$from", (object)(from.HasValue ? LocalDateToUtc(from.Value.Date) : (long?)null) ?? DBNull.Value);
            select.Parameters.AddWithValue("$to", (object)(to.HasValue && to.Value.Date != DateTime.MaxValue.Date
                ? LocalDateToUtc(to.Value.Date.AddDays(1)) : (long?)null) ?? DBNull.Value);
            select.Parameters.AddWithValue("$limit", PageSize + 1);
            select.Parameters.AddWithValue("$offset", offset);
            using var rows = select.ExecuteReader();
            var hits = new List<HistoryHit>(PageSize);
            while (rows.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (hits.Count == PageSize) return new HistoryPage(hits, true);
                var firstSeen = DateTimeOffset.FromUnixTimeSeconds(rows.GetInt64(4)).LocalDateTime;
                hits.Add(new HistoryHit(new FeedItem
                {
                    Title = rows.GetString(0),
                    Description = rows.GetString(1),
                    Link = rows.GetString(2),
                    PublicationDate = rows.IsDBNull(3) ? firstSeen : DateTimeOffset.FromUnixTimeSeconds(rows.GetInt64(3)).LocalDateTime,
                    FeedName = rows.GetString(5),
                    FeedUrl = rows.GetString(6)
                }, firstSeen));
            }
            return new HistoryPage(hits, false);
        }, ct);

        private static long LocalDateToUtc(DateTime date) => new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Local)).ToUnixTimeSeconds();

        private SqliteConnection OpenConnection()
        {
            var connection = new SqliteConnection(_connectionString);
            connection.Open();
            return connection;
        }

        private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction transaction, string sql)
        {
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            return command;
        }

        private static string ToPlainText(string html)
        {
            var document = new HtmlDocument();
            document.LoadHtml(html);
            var ignored = document.DocumentNode.SelectNodes("//script|//style|//noscript");
            if (ignored != null)
            {
                foreach (var node in ignored) node.Remove();
            }
            return HtmlEntity.DeEntitize(string.Join(" ", document.DocumentNode.Descendants()
                .Where(node => node.NodeType == HtmlNodeType.Text).Select(node => node.InnerText)));
        }
    }
}