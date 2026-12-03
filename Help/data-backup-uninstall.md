# Data, Backup, Import/Export, and Uninstall

This topic covers how to move, restore, or remove your app data safely.

## Backup and migration

- Open **About → Open Data Folder** to find `settings.json`, `feeds.json`, and `history.db` in `%LOCALAPPDATA%\MyNewsFeeder`. The files stay in place when you update the app on the same Windows account.
- On the first start after upgrading, the app copies any missing JSON files it finds in its working folder or next to `MyNewsFeeder.exe`. Original files remain in place as a backup. If you extracted the new version to a different folder, you can copy the JSON files from your old folder into the data folder yourself.
- To back up or restore your data, close all running copies of the app first. Copy the JSON files and, if you want to keep Article History, `history.db` and its `history.db-wal` and `history.db-shm` files if present. Restore them to the data folder under the target account before opening the app.

## Import and export feeds

- Open `Manage Feeds`.
- Use `Import` / `Export` with:
  - `OPML` (best for moving feeds between different readers)
  - `JSON` (best for My News Feeder to My News Feeder migration)

## Uninstall (full cleanup)

1. Close app and tray icon.
2. Delete the app folder.
3. Optional cleanup:
   - `%LocalAppData%\MyNewsFeeder` (includes settings, feeds, and article history)
   - `%TEMP%\MyNewsFeeder`
   - Start menu shortcuts for My News Feeder

## Full documentation

- [See full documentation on GitHub Wiki](https://github.com/Morgoth01/my-news-feeder/wiki/My-News-Feeder-3.1.0#12-data-backup-and-migration)