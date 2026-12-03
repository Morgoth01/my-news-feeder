using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using MyNewsFeeder.Models;

namespace MyNewsFeeder.Services
{
    public class SettingsService
    {
        private const string SettingsFileName = "settings.json";
        private const string FeedsFileName = "feeds.json";
        private const string MigrationMarker = ".profile-migrated-v1";
        internal static readonly string DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyNewsFeeder");
        private static readonly string SettingsPath = Path.Combine(DataDirectory, SettingsFileName);
        private static readonly string FeedsPath = Path.Combine(DataDirectory, FeedsFileName);
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };
        private const int MaxWriteRetries = 3;
        private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);

        public AppSettings LoadSettings()
        {
            if (File.Exists(SettingsPath))
            {
                using var stream = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return JsonSerializer.Deserialize<AppSettings>(stream) ?? new AppSettings();
            }
            return new AppSettings();
        }

        public void SaveSettings(AppSettings settings)
        {
            SaveToFile(SettingsPath, settings);
        }

        public List<Feed> LoadFeeds()
        {
            if (File.Exists(FeedsPath))
            {
                using var stream = new FileStream(FeedsPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return JsonSerializer.Deserialize<List<Feed>>(stream) ?? new List<Feed>();
            }
            return new List<Feed>();
        }

        public void SaveFeeds(List<Feed> feeds)
        {
            SaveToFile(FeedsPath, feeds ?? new List<Feed>());
        }

        internal static bool MigrateLegacyProfile(string dataDirectory, params string[] legacyDirectories)
        {
            Directory.CreateDirectory(dataDirectory);
            var marker = Path.Combine(dataDirectory, MigrationMarker);
            if (File.Exists(marker)) return false;

            var copied = false;
            foreach (var fileName in new[] { SettingsFileName, FeedsFileName })
            {
                var destination = Path.Combine(dataDirectory, fileName);
                if (File.Exists(destination)) continue;

                var source = legacyDirectories.Select(directory => Path.Combine(directory, fileName)).FirstOrDefault(File.Exists);
                if (source == null) continue;

                var temporary = NewTemporaryPath(destination);
                try
                {
                    using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        input.CopyTo(output);
                    }
                    File.Move(temporary, destination, overwrite: false);
                    copied = true;
                }
                catch (IOException) when (File.Exists(destination))
                {
                    // Another instance already populated this file.
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new IOException($"Could not copy '{source}' to '{destination}'. {ex.Message}", ex);
                }
                finally
                {
                    DeleteTemporaryFile(temporary);
                }
            }

            try
            {
                using var stream = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            }
            catch (IOException) when (File.Exists(marker)) { }
            return copied;
        }

        private static void SaveToFile<T>(string path, T value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            for (int attempt = 0; attempt < MaxWriteRetries; attempt++)
            {
                var tempPath = NewTemporaryPath(path);
                try
                {
                    using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        JsonSerializer.Serialize(stream, value, JsonOptions);
                    }

                    File.Move(tempPath, path, overwrite: true);
                    return;
                }
                catch (IOException) when (attempt < MaxWriteRetries - 1)
                {
                    Thread.Sleep(RetryDelay);
                }
                finally
                {
                    DeleteTemporaryFile(tempPath);
                }
            }
        }

        private static string NewTemporaryPath(string path) => path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        private static void DeleteTemporaryFile(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}