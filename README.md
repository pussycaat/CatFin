# CatFin 🐈

[Русская версия](README.ru.md)

A plugin for Jellyfin 12 that posts new films and episodes to Telegram.

```
📺 New episodes
Wednesday
Season 2: episodes 1–8

Smart, sarcastic and a little dead inside, Wednesday Addams…

Open in Jellyfin
```

- poster, description and a link to Jellyfin;
- episodes of a series that arrive together come as **one message**, not eight;
- what was in the library before the plugin is not posted;
- a renamed folder or a replaced file is not news;
- when Telegram is unavailable, the message is sent later;
- messages in English or Russian, topics in groups are supported.

The settings page is in Russian for now.

## Installation

1. In Jellyfin open **Dashboard → Plugins → Manage Repositories** and add
   `https://raw.githubusercontent.com/pussycaat/CatFin/main/manifest.json`
2. Install **CatFin** from the catalog and restart Jellyfin.
3. Create a bot with [@BotFather](https://t.me/BotFather) and add it to your channel as
   an administrator who may post messages.
4. Open **Dashboard → Plugins → CatFin**, enter the bot token and the chat ID, and press
   the last button: it saves the settings and posts the latest item as a sample.

To install by hand, unpack the zip from the
[releases](https://github.com/pussycaat/CatFin/releases) into `plugins/CatFin_<version>`
in the Jellyfin configuration directory and restart the server.

## How it works

A message is sent once no new episodes of the series have appeared for 15 minutes. An
item without metadata waits for up to an hour. Both times can be changed in the settings.

What has been posted is kept in `plugins/Jellyfin.Plugin.CatFin/state.json`. If you
delete the file, the plugin remembers the current library anew and posts nothing.

Jellyfin keeps the bot token in the plugin's settings file as plain text, as it does for
all plugins. CatFin never writes it to the log.

## Development

`./build.sh` runs the tests and builds `dist/catfin_<version>.zip`. It needs only Docker.

To release, change `<Version>` in the csproj, commit, and push an annotated tag:
`git tag -a v1.0.1.0 -m "What has changed"`.

## License

[GPL-3.0](LICENSE), like Jellyfin itself.
