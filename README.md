# CatFin 🐈

<img src="images/catfin.png" alt="CatFin" width="480">

[Русская версия](README.ru.md)

A plugin for Jellyfin 12 that posts new films and episodes to messengers: **Telegram,
Discord, Slack, Mattermost, Rocket.Chat, Matrix, Signal, Microsoft Teams, Google Chat**.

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
- you choose the libraries to post from;
- several destinations at once, each with its own queue: when a messenger is unavailable,
  its message is sent later and the others do not wait;
- messages in English or Russian; the settings page follows the language of Jellyfin and is
  in Russian or, for all other languages, in English.

## Installation

1. In Jellyfin open **Dashboard → Plugins → Manage Repositories** and add
   `https://raw.githubusercontent.com/pussycaat/CatFin/main/manifest.json`
2. Install **CatFin** from the catalog and restart Jellyfin.
3. Open **Dashboard → Plugins → CatFin**, add a destination, fill in its fields and press
   the first button of its card: it saves the settings and sends the latest item as a sample.

To install by hand, unpack the zip from the
[releases](https://github.com/pussycaat/CatFin/releases) into `plugins/CatFin_<version>`
in the Jellyfin configuration directory and restart the server.

## Messengers

| Messenger | What it needs | Poster |
|---|---|---|
| Telegram | a bot from [@BotFather](https://t.me/BotFather), administrator of the channel; chat ID | uploaded |
| Discord | a channel webhook | uploaded |
| Matrix | server, access token and room ID; the room must not be encrypted | uploaded |
| Signal | your own [signal-cli-rest-api](https://github.com/bbernhard/signal-cli-rest-api) | uploaded |
| Slack | an incoming webhook | by link |
| Mattermost, Rocket.Chat | an incoming webhook | by link |
| Microsoft Teams | a webhook of the Workflows app | by link |
| Google Chat | a webhook of a space, needs Google Workspace | by link |

"By link" means that the messenger downloads the poster from your Jellyfin. For that the
server address in the settings must be reachable from the internet (for Mattermost and
Rocket.Chat, from their server). CatFin serves posters at `/CatFin/Poster/<id>.jpeg`
without a login, as Jellyfin does with its own images.

So far only Telegram has been tried with the real service; the others were tested against a
stand-in server. If something does not work, please open an
[issue](https://github.com/pussycaat/CatFin/issues).

WhatsApp is not here: its official API lets a business write first only with a template
approved by Meta.

## How it works

A message is sent once no new episodes of the series have appeared for 15 minutes. An
item without metadata waits for up to an hour. Both times can be changed in the settings.

To post without waiting, press **Save and check now** at the bottom of the settings page. It
also tries again what could not be sent. Items without metadata still wait.

To post a film, a series or a season at any time, press the megaphone button on its page. Only
administrators see it. Every enabled destination gets the message, even if it was posted before.
Jellyfin has no place for such buttons, so the plugin adds a script to the web client as it is
served; no files are changed. Apps with an interface of their own do not show the button.

What has been posted is kept in `plugins/Jellyfin.Plugin.CatFin/state.json`. If you
delete the file, the plugin remembers the current library anew and posts nothing.

A message that could not be sent is tried again every five minutes for three days.

Jellyfin keeps tokens and webhook addresses in the plugin's settings file as plain text, as
it does for all plugins. CatFin never writes them to the log.

## Development

For testing, `./build.sh` runs the tests and builds `dist/catfin_<version>.zip` on your
machine. It needs only Docker.

Releases are built only by GitHub Actions. Change `<Version>` in the csproj, commit, and push
an annotated tag: `git tag -a v1.0.1.0 -m "What has changed"`.

## Made with AI

CatFin was made with [Claude](https://claude.com/claude-code), an AI by Anthropic: it wrote
the code, the tests and this text at the direction of the repository's owner.

## License

[GPL-3.0](LICENSE), like Jellyfin itself.
