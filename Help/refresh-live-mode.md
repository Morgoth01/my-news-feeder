# Refresh and Live Mode

Use `Refresh` for manual updates, or enable `Auto Refresh` for periodic updates.

## Live Refresh

Live mode checks feeds in shorter intervals (60s / 30s / 10s).

- 60s is recommended for most setups.
- 30s is more aggressive.
- 10s (`may increase load or trigger timeouts/rate limits.`)

## Background Behavior

On startup, My News Feeder shows the results of the last successful load when a local copy is available. You can read those articles while feeds refresh in the background.

If a publisher reports that its feed is unchanged, the app reuses the local copy. If a feed is temporarily unavailable, the last successfully loaded articles stay visible.

## Full documentation

- [See full documentation on GitHub Wiki](https://github.com/Morgoth01/my-news-feeder/wiki/My-News-Feeder-3.1.0#6-refresh-modes)