<h1 align="center">Welcome to My News Feeder</h1>

<div align="center"><img width="256" height="256" alt="mynewsfeeder" src="https://github.com/user-attachments/assets/8a0d0642-4696-47bb-9a1a-643ee5fc4ac0" /></div>

<div align="center">My News Feeder is a lightweight RSS/Atom reader with an integrated browser and ad blocker.

Dive into your favorite feeds without distractions!</div>
<br/>
<br/>

<div align="center">

[![Release](https://img.shields.io/github/v/release/Morgoth01/my-news-feeder?style=for-the-badge)](https://github.com/Morgoth01/my-news-feeder/releases)
![License](https://img.shields.io/github/license/Morgoth01/my-news-feeder?style=for-the-badge)
![Last Commit](https://img.shields.io/github/last-commit/Morgoth01/my-news-feeder?style=for-the-badge)
![Issues](https://img.shields.io/github/issues/Morgoth01/my-news-feeder?style=for-the-badge)
![Stars](https://img.shields.io/github/stars/Morgoth01/my-news-feeder?style=for-the-badge)

</div>

Find the latest release and notes here:
**https://github.com/Morgoth01/my-news-feeder/releases**

Open My News Feeder as usual. If you see a message saying .NET is missing, install the **.NET 10 Desktop Runtime for Windows (x64)** from the [Microsoft download page](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), then open the app again.

The **.NET 10 SDK** is only needed if you want to build the app yourself from its source code.

## Note

Currently, the app only supports publicly accessible RSS/Atom feeds.

Feeds that require authentication or account login are not supported yet.

## User Guide
For the complete User Guide and detailed feature documentation, see the Wiki: [https://github.com/Morgoth01/My-News-Feeder/wiki](https://github.com/Morgoth01/my-news-feeder/wiki)

## App Screenshots
### Light-Mode
<img width="3840" height="2076" alt="ACp8jS8I8e" src="https://github.com/user-attachments/assets/01553a41-8b49-476b-a8f3-833d141bd242" />

### Dark-Mode
<img width="3840" height="2076" alt="JGfROd863w" src="https://github.com/user-attachments/assets/19a1f242-4bb1-4184-8a77-d1b0c562ea2c" />


## Application Libraries

| Library                    | Purpose                                    | License                          | Link                                                                 |
|----------------------------|--------------------------------------------|----------------------------------|----------------------------------------------------------------------|
| MaterialDesignInXamlToolkit| UI theme and controls for WPF              | MIT                              | https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit  |
| Microsoft.Web.WebView2     | Embedded Edge-based browser                | Microsoft Software License Terms | https://developer.microsoft.com/microsoft-edge/webview2/             |
| System.Text.Json           | JSON serialization/deserialization         | MIT                              | https://www.nuget.org/packages/System.Text.Json/                     |
| System.Drawing.Common      | Image/icon processing (notification assets)| MIT                              | https://www.nuget.org/packages/System.Drawing.Common                 |
| System.ServiceModel.Syndication | RSS/Atom syndication feed parsing     | MIT                              | https://www.nuget.org/packages/System.ServiceModel.Syndication       |
| Microsoft.Toolkit.Uwp.Notifications | Windows toast notification builder/helpers | MIT                     | https://www.nuget.org/packages/Microsoft.Toolkit.Uwp.Notifications   |
| HtmlAgilityPack            | HTML parsing                               | MIT                              | https://www.nuget.org/packages/HtmlAgilityPack                       |
| Microsoft.Extensions.Logging.Abstractions | Logging interfaces          | MIT                              | https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions |
| Microsoft.Data.Sqlite / SQLite | Local, searchable article history       | MIT / public domain              | https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/        |


## Ad Blocker Filter Lists

| Filter List                  | License                        | Description                                            |
|------------------------------|--------------------------------|--------------------------------------------------------|
| AdGuardBase.txt              | GPLv3                          | Core ad-blocking rules for banners and pop-ups         |
| EasyList.txt                 | GPLv3 / CC BY-SA 3.0           | Removes most ads on international websites             |
| EasyPrivacy.txt              | GPLv3 / CC BY-SA 3.0           | Blocks tracking scripts and web bugs                   |
| FanboysAnnoyances.txt        | CC BY 3.0                      | Hides overlays, cookie notices, and social widgets     |
| la–StevenBlackHosts.txt      | CC BY 3.0                      | DNS-level hosts file blocking ads, malware, trackers   |
| uBlockOriginFilters.txt      | GPLv3                          | Additional rules from the uBlock Origin community      |
