[![Stars](https://img.shields.io/github/stars/LOVAHE/BBDownT)](https://github.com/LOVAHE/BBDownT)  [![Last commit](https://img.shields.io/github/last-commit/LOVAHE/BBDownT)](https://github.com/LOVAHE/BBDownT/commits)  [![Release](https://img.shields.io/github/release/LOVAHE/BBDownT)](https://github.com/LOVAHE/BBDownT/releases)  [![License](https://img.shields.io/github/license/LOVAHE/BBDownT)](https://github.com/LOVAHE/BBDownT)  [![Build Latest](https://github.com/LOVAHE/BBDownT/actions/workflows/build_latest.yml/badge.svg)](https://github.com/LOVAHE/BBDownT/actions/workflows/build_latest.yml)  [![CodeQL](https://github.com/LOVAHE/BBDownT/actions/workflows/codeql.yml/badge.svg?branch=v2)](https://github.com/LOVAHE/BBDownT/actions/workflows/codeql.yml)  [![group](https://img.shields.io/badge/Telegram-@BBDownT-2CA5E0?style=flat-square&logo=telegram&logoColor=white)](https://t.me/BBDownT)

<p align="center"><img src="assets/logo.svg" width="96" alt="BBDownT"></p>

[简体中文](README.md) | English

# BBDownT
A Bilibili downloader for the terminal, with an interactive interface and a full command line.

BBDownT continues [BBDown](https://github.com/nilaoda/BBDown). From here on, the project name, commands and docs all use `BBDownT`.

> This project is for personal learning, research and non-commercial use only. You are responsible for complying with applicable laws, copyright law in particular. The developers accept no liability for copyright disputes or other legal consequences arising from its use. Only download content you are authorized to use.

# Features
- [x] Interactive interface: paste a link, then pick parts, quality and audio track
- [x] Bangumi (Web | TV | App)
- [x] Courses (Web)
- [x] Regular videos (Web | TV | App)
- [x] Collections, lists, favorites and uploader spaces
- [x] Multi-part videos, downloaded automatically
- [x] Pick specific parts
- [x] Pick a specific quality
- [x] Subtitles, converted to SRT
- [x] Muxes video, audio, subtitles and chapters into one file `(with ffmpeg or mp4box)`
- [x] Video, audio or subtitles on their own
- [x] QR code login
- [x] Multi-threaded downloads, with audio and video downloaded at the same time
- [x] aria2c as an optional downloader
- [x] AVC / HEVC / AV1
- [x] 8K, HDR, HDR Vivid, Dolby Vision and Dolby Atmos
- [x] Custom file names
- [x] Automatic cookie refresh
- [x] SponsorBlock: skip or cut sponsor segments
- [x] English and Chinese interface

# TODO
- [ ] More customization options

# Download
Releases: https://github.com/LOVAHE/BBDownT/releases

Latest builds: https://github.com/LOVAHE/BBDownT/actions/workflows/build_latest.yml

# Quick start
Download the build for your system from [Releases](https://github.com/LOVAHE/BBDownT/releases), extract it and run:
```
BBDownT
```

Run without arguments to open the interactive interface: paste a video link or BV ID, press Enter, then pick parts, quality and audio track. Run with a link or options to use the command line instead; see [Command-line options](#command-line-options).

Update to the latest version:
```
BBDownT --update
```
If you renamed the program, use the new name, e.g. `bbd --update`. Stable builds update to the latest stable release; beta builds update to later betas of the same version.

BBDownT is also published as a [.NET tool](https://www.nuget.org/packages/BBDownT/). If you have the .NET SDK installed:
```
dotnet tool install --global BBDownT
```

To update it:
```
dotnet tool update --global BBDownT
```

# Requirements
Muxing needs an external program:

* Regular videos: [ffmpeg](https://www.gyan.dev/ffmpeg/builds/) or [mp4box](https://gpac.io/downloads/)
* Dolby Vision: ffmpeg 5.0 or later, or a recent mp4box

# Demo
![1](https://user-images.githubusercontent.com/20772925/88686407-a2001480-d129-11ea-8aac-97a0c71af115.gif)

When the download finishes, the MP4 file is in the current directory:

![2](https://user-images.githubusercontent.com/20772925/88478901-5e1cdc00-cf7e-11ea-97c1-154b9226564e.png)

# Guide

<details>
<summary>Interactive interface</summary>

---

Run `BBDownT` without arguments to open the interactive interface. It does not open when output is redirected or when not running in a terminal.

1. Paste a video link or BV ID and press Enter.
2. Multi-part videos, collections and favorites list every item first: Space toggles, `A` selects all or none, typing a number jumps to it, `S` searches titles, Enter continues.
3. Pick the quality, then the audio track. The item marked "Recommended" follows the quality and codec priorities in your config file.
4. While downloading, each item shows its progress and time remaining. `Ctrl+C` stops.

Type `/` to open the command menu, and `Tab` or `→` to complete a command. Press `?` for keyboard shortcuts.

| Command | Action |
| --- | --- |
| `/settings` | Settings |
| `/login` | Log in with a web account |
| `/logintv` | Log in with a TV account |
| `/quit` | Quit |

Changes made in Settings are saved to the config file (by default `BBDownT.config` next to the program), which the command line reads too.

</details>

<details>
<summary>Interface language</summary>

---

BBDownT follows your system language: Chinese on Chinese systems, English everywhere else. To choose explicitly, use `--ui-lang`:
```
BBDownT --ui-lang en "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

`auto` follows the system, `zh` is Chinese and `en` is English. You can also put it in the config file, or change it under Interface in the interactive `/settings`.

The API server (`serve`) uses Chinese by default so that the messages it returns to API clients stay the same. It switches to English only when you pass `--ui-lang en`.

</details>

<details>
<summary>Common commands</summary>

---

Download a video:
```
BBDownT "https://www.bilibili.com/video/BV1qt4y1X7TW"
```
Download through the TV API (videos from large uploaders are usually free of watermarks there):
```
BBDownT -tv "https://www.bilibili.com/video/BV1qt4y1X7TW"
```
Long part lists are collapsed by default. To show every part:
```
BBDownT --show-all "https://www.bilibili.com/video/BV1At41167aj"
```
Three ways to pick parts:
* One part: 10
```
BBDownT "https://www.bilibili.com/video/BV1At41167aj?p=10"
BBDownT -p 10 "https://www.bilibili.com/video/BV1At41167aj"
```
* Several parts: 1,2,10
```
BBDownT -p 1,2,10 "https://www.bilibili.com/video/BV1At41167aj"
```
* A range: 1-10
```
BBDownT -p 1-10 "https://www.bilibili.com/video/BV1At41167aj"
```
Download a whole bangumi season:
```
BBDownT -p ALL "https://www.bilibili.com/bangumi/play/ss33073"
```

</details>

<details>
<summary>Web and TV login</summary>

---

Log in with a web account by scanning a QR code:
```
BBDownT login
```
Then follow the prompts. Login also saves the `ac_time_value` used to refresh cookies, so later runs refresh your local cookie automatically when needed.

Log in with a TV (云视听小电视) account by scanning a QR code:
```
BBDownT logintv
```
Then follow the prompts.

Pass a web cookie manually:
```
BBDownT -c "SESSDATA=******" "https://www.bilibili.com/video/BV1qt4y1X7TW"
```
For a manual cookie to refresh automatically, include `bili_jct` and `ac_time_value` too. If a `BBDownT.data` created by an older version lacks `ac_time_value`, run `BBDownT login` once more.

Pass a TV token manually:
```
BBDownT -tv -token "******" "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

</details>

<details>
<summary>App login</summary>

---

> The `access_token` from a TV login also works for the App API. Copy `BBDownTTV.data` to `BBDownTApp.data` and BBDownT picks it up automatically.

BBDownT can't obtain App credentials by itself yet; capturing the app's network traffic is the recommended way.

Look for the `authorization` request header. Its value looks like `identify_v1 5227************1`, where `5227************1` is the token (access_key).

Pass it with `-token`, or save it to `BBDownTApp.data` so it is read automatically.

```
BBDownT -app -token "******" "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

</details>

<details>
<summary>Config file</summary>

---

BBDownT can read options from a config file so you don't have to type them every time.

Without `--config-file`, it reads `BBDownT.config` next to the program; with it, it reads the file you name.

Server mode has its own config file, `BBDownT.Server.config`, also next to the program. Options not set there come from `BBDownT.config`.

A normal start reads only BBDownT's own config file. It never detects or migrates BBDown's config, login files or download archive on its own.

A typical config file:
```config
# BBDownT config file
# Lines starting with # are ignored
# Every other non-empty line is read in order; an option's value goes on the next line

# Set the output file name format
--file-pattern
<videoTitle>[<dfn>]

--multi-file-pattern
<videoTitle>/[P<pageNumberWithZero>]<pageTitle>[<dfn>]

# Wait 2 seconds between parts
--delay-per-page
2

# Download danmaku
--download-danmaku
```

</details>

<details>
<summary>Custom file names</summary>

---

You can choose how output files are named.

| Placeholder | Meaning |
| ---- | ---- |
| `<videoTitle>` | Video title |
| `<pageNumber>` | Part number |
| `<pageNumberWithZero>` | Part number, zero-padded |
| `<pageNumberWithZero:N>` | Part number, padded to at least N digits (1–10) |
| `<pageTitle>` | Part title |
| `<bvid>` | BV ID |
| `<aid>` | aid |
| `<cid>` | cid |
| `<dfn>` | Quality name |
| `<res>` | Resolution |
| `<fps>` | Frame rate |
| `<videoCodecs>` | Video codec |
| `<videoBandwidth>` | Video bitrate |
| `<audioCodecs>` | Audio codec |
| `<audioBandwidth>` | Audio bitrate |
| `<ownerName>` | Uploader name (empty for bangumi) |
| `<ownerMid>` | Uploader mid (empty for bangumi) |
| `<publishDate>` | Publish time (yyyy-MM-dd_HH-mm-ss) |
| `<apiType>` | API type (TV/APP/INTL/WEB) |

</details>

<details>
<summary>Subtitles</summary>

Videos on the main site use the new subtitle API, and encoded subtitle URLs are resolved automatically. There is no fallback to the old player, video detail or gRPC subtitle APIs. The international site keeps its own subtitle API.

---

List available subtitles and what your filters select, without downloading:
```
BBDownT -info --sub-only "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

Download Chinese and English subtitles, preferring regular (CC) subtitles and keeping AI ones only where no CC exists:
```
BBDownT --sub-only --subtitle-language zh,en --ai-subtitle-policy prefer-human "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

`--subtitle-language` takes a comma-separated, case-insensitive list. `zh` and `en` match the whole language family, such as `ai-zh` or `en-US`; codes with a hyphen, such as `zh-Hans` or `ai-zh`, match only that language. Without it, every language is kept.

`--ai-subtitle-policy` accepts:

| Value | Meaning |
| --- | --- |
| `exclude` | Leave out AI subtitles |
| `include` | Include AI subtitles |
| `prefer-human` | Skip AI subtitles when the same language family has regular (CC) ones; otherwise keep them |
| `only` | Only AI subtitles |

Without a policy, `--skip-ai` applies, which skips AI subtitles by default. An explicit policy takes precedence. Both options can go in the config file.

Choose subtitles by hand, with AI subtitles among the candidates:
```
BBDownT --sub-only -ia --skip-ai false "https://www.bilibili.com/video/BV1qt4y1X7TW"
```
Then enter subtitle numbers starting from 1: a comma-separated list, a range, `ALL` or `NONE`. Press Enter to keep every candidate; invalid input asks again. With `-info` the list is only shown, with no prompt.

`-p`, file name patterns and `--skip-subtitle` work as usual, and you are told when no subtitle matches. When a language has several subtitles, a track tag is added to the file name so they don't overwrite each other.

*Note: languages are filtered first and the AI policy is applied after, so `zh-Hans` never falls back to `ai-zh`. Regular (CC) is the platform's label and doesn't guarantee human review. Subtitles of unknown origin are kept under `prefer-human`, but never replace AI subtitles.*

</details>

<details>
<summary>Dubbing language</summary>

See the current and available dubbing languages of a video. The list follows the stream list. The default version is marked `[default]` and shown in green; AI versions are marked `[AI]`, and an explicitly chosen version is also marked `[current]`:

```bash
BBDownT -info "BVxxxx"
```

If the list includes `en-US`, you can choose that version, or save only its audio:

```bash
BBDownT --audio-language en-US "BVxxxx"
BBDownT --audio-language en-US --audio-only "BVxxxx"
```

- Use the codes from that video's `-info` list; `en-US` above is only an example. Choose one code at a time. Codes are case-insensitive but must match exactly: `en` does not match `en-US`.
- Without it, the API's default version is used. For the original audio, choose the code of the original version in the list. This uses dubbing that already exists on the platform; it doesn't translate or generate audio.
- Only DASH streams in the default WEB mode are supported. It can't be combined with `-tv`, `-app`, `-intl`, `--sub-only`, `--cover-only` or `--danmaku-only`.
- If the language isn't found, or the API doesn't confirm it returned that version, BBDownT stops with an error instead of silently falling back to the default. After choosing, the whole set of stream URLs is fetched again, and the video itself may change with the platform's translated version.
- An explicit choice adds a suffix to the output and to the main temporary files, e.g. `video.audio-en-us.mp4` or `video.audio-en-us.m4a`, so versions don't get mixed up.
- With `--save-archives-to-file`, an explicitly chosen version neither reads nor writes the default version's archive. In normal mux mode, the suffixed output file decides whether it was already downloaded; `--skip-mux` keeps the usual raw-stream flow.
- `--language` still only sets the audio track's language tag in the container, e.g. `--language eng`. Subtitles are still chosen by `--subtitle-language` and the AI subtitle policy, and don't change with the dubbing.
- These options can go in the config file too. `-ia` still picks stream specs; the dubbing language is set with `--audio-language`.

</details>

<details>
<summary>SponsorBlock (skip sponsor segments)</summary>

---

BBDownT can look up sponsor reads, interaction reminders and other segments from a server compatible with [BilibiliSponsorBlock](https://github.com/hanydd/BilibiliSponsorBlock), then mark them as chapters or cut them out. No server address is built in; set your own:
```
BBDownT --sponsor-server "https://your-server" --sponsor-action cut "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

`--sponsor-action` sets what happens when segments are found:

| Value | Meaning |
| --- | --- |
| `ask` | Ask every time. Interactive interface only, and its default |
| `chapter` | Mark segments as chapters |
| `cut` | Cut segments out |
| `none` | Do nothing. The command-line default |

`--sponsor-categories` sets which segment types to handle, comma-separated. The default is `sponsor,selfpromo,interaction`:

| Type | Meaning |
| --- | --- |
| `sponsor` | Sponsor |
| `selfpromo` | Self-promotion |
| `interaction` | Interaction reminder (like, coin, favorite) |
| `intro` | Intro |
| `outro` | Outro |
| `preview` | Preview or recap |
| `filler` | Filler or tangent |
| `music_offtopic` | Non-music section |
| `padding` | Padding |

These options can also go in the config file, or be set in the interactive `/settings`. Cutting needs ffmpeg, with ffprobe in the same directory.

</details>

<details>
<summary>Download all uploads from a space</summary>

---

Pass an uploader's space URL to export the URLs of all their uploads:
```
BBDownT "https://space.bilibili.com/123456"
```
The URLs are saved to a text file in the working directory, named after the uploader (`<uploader>的投稿视频.txt`).

To download them as well, add `--download-all`:
```
BBDownT --download-all "https://space.bilibili.com/123456"
```
The full URL list is saved first, then the videos are downloaded one by one.

By default BBDownT waits 10 seconds after each video. To change the wait:
```
BBDownT --download-all --delay-per-video 15 "https://space.bilibili.com/123456"
```
Set `--delay-per-video` to `0` for no wait. Between parts of a multi-part video, `--delay-per-page` still applies.

Other options work too, e.g. audio only, saved to a chosen directory:
```
BBDownT --download-all --audio-only --work-dir "./downloads" "https://space.bilibili.com/123456"
```

If a video fails, BBDownT waits the same interval and moves on, then reports how many failed at the end. The command exits with a failure status if any did.

*Note: only the text file created in this run is read; passing an existing text file isn't supported yet. With `--only-show-info`, only the URL list is exported.*

</details>

<details>
<summary>API server</summary>

Start the server on a custom address and port:

```shell
BBDownT serve -l http://0.0.0.0:12450
```

The API server doesn't do HTTPS itself. If you need it, put a reverse proxy such as nginx in front.

See [json-api-doc2.md](./json-api-doc2.md) for the API.

</details>

# Command-line options
```
Description:
  BBDownT is a free, fast and easy Bilibili downloader.

Usage:
  BBDownT <url> [command] [options]

Arguments:
  <url>  Video URL, or an av|bv|BV|ep|ss ID

Options:
  -tv, --use-tv-api                                            Use the TV API
  -app, --use-app-api                                          Use the app API
  -intl, --use-intl-api                                        Use the international (Bstation) API for Southeast Asian videos
  --use-mp4box                                                 Mux with MP4Box
  -e, --encoding-priority <encoding-priority>                  Video and audio codec priority, comma-separated, e.g. "hevc,av1,avc,flac,eac3,m4a"; with -q, whichever option comes first takes precedence
  -q, --dfn-priority <dfn-priority>                            Quality priority, comma-separated, e.g. "8K, 1080P+, HDR, Dolby Vision" (Chinese names also work); with -e, whichever option comes first takes precedence
  -info, --only-show-info                                      Show stream and subtitle info without downloading; with --sub-only, list subtitles only
  --show-all                                                   Show all part titles
  -aria2, --use-aria2c                                         Download with aria2c (bring your own binary)
  -ia, --interactive                                           Pick streams and subtitles interactively; multiple subtitles can be selected
  -hs, --hide-streams                                          Don't list all available streams
  -mt, --multi-thread                                          Download with multiple threads (on by default)
  --simply-mux                                                 Mux without description, author and other metadata
  --video-only                                                 Download video only; with --audio-only, save both main streams separately without muxing (fails if the source doesn't support it)
  --audio-only                                                 Download audio only; with --video-only, save both main streams separately without muxing (fails if the source doesn't support it)
  --danmaku-only                                               Download danmaku only
  --sub-only                                                   Download subtitles only
  --cover-only                                                 Download the cover only
  --skip-mux                                                   Skip muxing
  --skip-subtitle                                              Skip subtitles
  --skip-cover                                                 Skip the cover
  --force-http                                                 Force HTTP instead of HTTPS for audio and video (on by default for mainland, off for international)
  -dd, --download-danmaku                                      Download danmaku
  -ddf, --download-danmaku-formats <download-danmaku-formats>  Danmaku formats to download, comma-separated: xml/ass; default: "xml,ass"
  --skip-ai                                                    Skip AI subtitles (on by default)
  --subtitle-language <subtitle-language>                      Filter subtitle languages, comma-separated; zh/en match a language family, zh-Hans/ai-zh match exactly
  --ai-subtitle-policy <ai-subtitle-policy>                    AI subtitle policy: exclude/include/prefer-human/only; overrides --skip-ai when set
  --sponsor-server <sponsor-server>                            SponsorBlock-compatible server URL; when set, sponsor and similar segments are looked up
  --sponsor-action <sponsor-action>                            What to do with found segments: ask (prompt each time, interactive UI only), chapter (write as chapters), cut (remove them), none (leave them); defaults to ask in the interactive UI and none on the command line
  --sponsor-categories <sponsor-categories>                    Segment categories to handle, comma-separated; default sponsor,selfpromo,interaction; available: sponsor,selfpromo,interaction,intro,outro,preview,filler,music_offtopic,padding
  --video-ascending                                            Sort video ascending (smallest first)
  --audio-ascending                                            Sort audio ascending (smallest first)
  --allow-pcdn                                                 Don't replace PCDN hosts; use only when neither the default nor --upos-host works
  -F, --file-pattern <file-pattern>                            Custom file name for single-part videos, using built-in variables:
  
                                                               <videoTitle>: video title
                                                               <pageNumber>: part number
                                                               <pageNumberWithZero>: part number, zero-padded to the digits of the part count
                                                               <pageNumberWithZero:N>: part number, padded to at least N digits (1-10)
                                                               <pageTitle>: part title
                                                               <bvid>: BV ID
                                                               <aid>: aid
                                                               <cid>: cid
                                                               <dfn>: quality
                                                               <res>: resolution
                                                               <fps>: frame rate
                                                               <videoCodecs>: video codec
                                                               <videoBandwidth>: video bitrate
                                                               <audioCodecs>: audio codec
                                                               <audioBandwidth>: audio bitrate
                                                               <ownerName>: uploader name
                                                               <ownerMid>: uploader mid
                                                               <publishDate>: publish time of the favorites, bangumi or collection
                                                               <videoDate>: video publish time (same as <publishDate> for multi-part videos)
                                                               <apiType>: API type (TV/APP/INTL/WEB)
  
                                                               Default: <videoTitle>
  -M, --multi-file-pattern <multi-file-pattern>                Custom file name for multi-part videos, using built-in variables:
  
                                                               Default: <videoTitle>/[P<pageNumberWithZero:2>]<pageTitle>
  --mtime                                                      Set the modification time of saved files to the video's publish time
  -p, --select-page <select-page>                              Select parts or a range of parts: (-p 8, -p 1,2, -p 3-5, -p ALL, -p LAST or -p 3,5,LATEST)
  --language <language>                                        Audio language code for muxing, e.g. chi, jpn
  --audio-language <audio-language>                            Pick a dubbing language by its exact code from -info; default WEB/DASH mode only; adds a language suffix to output files
  -ua, --user-agent <user-agent>                               Set the user agent; signed-in sessions default to the saved browser profile, anonymous ones to a random user agent
  -c, --cookie <cookie>                                        Cookie string for downloading premium content via the web API
  -token, --access-token <access-token>                        access_token for downloading premium content via the TV/app API
  --aria2c-args <aria2c-args>                                  Extra aria2c arguments (defaults include "-x16 -s16 -j16 -k 5M"; mind the quoting)
  --work-dir <work-dir>                                        Set the working directory
  --ffmpeg-path <ffmpeg-path>                                  Path to ffmpeg
  --mp4box-path <mp4box-path>                                  Path to MP4Box
  --aria2c-path <aria2c-path>                                  Path to aria2c
  --upos-host <upos-host>                                      Custom upos server
  --force-replace-host                                         Force replacing the download server host (on by default)
  --save-archives-to-file                                      Record results per video and part so finished parts are skipped next time
  --delay-per-page <delay-per-page>                            Delay between parts of a collection, in seconds (no delay by default)
  --download-all                                               Export the uploader's uploads to a TXT list, then download every item on it
  --delay-per-video <delay-per-video>                          Delay between videos in batch downloads, in seconds (default 10, 0 for none)
  --host <host>                                                BiliPlus host (needs access_token, not cookie; the parse server gets access to most of your account!)
  --ep-host <ep-host>                                          BiliPlus EP host (proxies api.bilibili.com/pgc/view/web/season; most parse servers don't support it)
  --tv-host <tv-host>                                          Custom TV API host (proxies api.snm0516.aisee.tv)
  --area <area>                                                (hk|tw|th) BiliPlus area, required with BiliPlus
  --config-file <config-file>                                  Read this BBDownT config file (default: BBDownT.config)
  --debug                                                      Print debug logs
  --ui-lang <ui-lang>                                          Interface language: auto (follow system), zh, en
  --update                                                     Update the standalone executable to the latest version (betas can update to later betas of the same version); use on its own
  --migrate                                                    Migrate the legacy BBDown config, login files and download archive in the program folder
  --api-token <api-token>                                      Server API tokens, comma-separated; generated automatically if not set
  -?, -h, --help                                               Show help
  --version                                                    Show version

Commands:
  login      Sign in to the web API by scanning a QR code in the Bilibili app
  logintv    Sign in to the TV API by scanning a QR code in the Bilibili app
  loginintl  Sign in to Bilibili international (Bstation); scans a QR code in the Bstation app by default
  serve      Run in server mode
```

# Migrating from BBDown

If you use BBDown and want to move to BBDownT, there's no need to set everything up again: one command migrates it all.

Put BBDownT in your old BBDown directory and run:

```bash
BBDownT --migrate
```

`--migrate` must be used on its own, without a video URL or other options. It migrates these files in the program's directory:

| Old file | New file |
| --- | --- |
| `BBDown.config` | `BBDownT.config` |
| `BBDown.data` | `BBDownT.data` |
| `BBDownTV.data` | `BBDownTTV.data` |
| `BBDownApp.data` | `BBDownTApp.data` |
| `BBDown.archives` | `BBDownT.archives` |

Files that already exist at the destination are skipped, never overwritten. After a successful migration, each old file is renamed with a `.migrated-<timestamp>` suffix as a backup. If anything goes wrong, the command exits with a non-zero status.

With `--save-archives-to-file`, new records use `aid:cid`, so each part is archived on its own. Old aid records are kept: one is reused only when the original video's part list confirms that aid has a single part. For multi-part videos, or when the part count is unknown, each part is checked individually, and an old record is never taken to mean all parts are done. Selecting a single part doesn't change how the original video's part count is judged.

# Contributors

* [heipa24](https://github.com/heipa24): bangumi DRM errors ([#23](https://github.com/LOVAHE/BBDownT/pull/23)), empty chapter titles ([#26](https://github.com/LOVAHE/BBDownT/pull/26)), retrying after network drops ([#28](https://github.com/LOVAHE/BBDownT/pull/28))

# Acknowledgements

* https://github.com/nilaoda/BBDown
* https://github.com/bggRGjQaUbCoE/PiliPlus
* https://github.com/Shane32/QRCoder
* https://github.com/icsharpcode/SharpZipLib
* https://github.com/protocolbuffers/protobuf
* https://github.com/grpc/grpc
* https://github.com/dotnet/command-line-api
* https://github.com/spectreconsole/spectre.console
* https://github.com/FFmpeg/FFmpeg
* https://github.com/gpac/gpac
* https://github.com/aria2/aria2
