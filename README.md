# Visor

**English** · [Русский](README.ru.md)

An island in your MacBook notch. It shows what your AI coding agents are doing, plays music with synced lyrics, runs timers, keeps your calendar and clipboard close, and can keep your Mac awake with the lid closed. Free and open source. English and Russian interface (follows your system language). macOS 15 or later; there is also a Windows 10/11 version, also in English and Russian.

![Agents tab: a permission request and plan limits](docs/screenshots/en-agents.png)

## Download

| Device | File | One command |
|---|---|---|
| Mac (macOS 15+) | [Visor.dmg](../../releases/latest/download/Visor.dmg) | `curl -fsSL https://raw.githubusercontent.com/beks0928/visor/main/scripts/install.sh \| bash` in Terminal |
| Windows 10/11, regular laptop or PC | [Visor-Windows-x64.exe](../../releases/latest/download/Visor-Windows-x64.exe) | `irm https://raw.githubusercontent.com/beks0928/visor/main/windows/scripts/install.ps1 \| iex` in PowerShell |
| Windows on ARM (Snapdragon) | [Visor-Windows-arm64.exe](../../releases/latest/download/Visor-Windows-arm64.exe) | same command, it detects the architecture |

Both versions live in this repo: Mac at the root (`Sources`, SwiftUI), Windows in [`windows`](windows) (.NET 10 + WPF). Windows laptops have no notch, so the eye and the pill sit at the top center of the screen instead: see [windows/README.md](windows/README.md). The rest of this file is about the Mac.

**Updates.** Once a day Visor checks for a new version. If there is one, the pill says so and Settings → General gets an Update button: it runs the same install command, and Visor closes, updates and reopens. Nothing is downloaded until you press it.

## Features

![Collapsed island: an agent is working, a timer is running](docs/screenshots/en-island-closed.png)

![Time tab: Pomodoro](docs/screenshots/en-pomodoro.png)

- **Agents.** Live status of Claude Code, Codex, Gemini CLI and Qwen Code in the notch. Permission requests and questions arrive in the island and you answer them right there. Plan limits, event sounds, jump to the agent's terminal window. Any other agent with hooks can be connected by hand.
- **Player.** Spotify and Apple Music: artwork, seeking, likes, playlists, lyrics with the current line highlighted. A song playing on your phone shows up on the Mac.
- **Awake.** Your Mac stays awake with the lid closed until you say stop: timer, battery floor, Low Power Mode, freezing other apps, switching to your iPhone hotspot when Wi-Fi drops.
- **Plans and time.** Calendar (Google, iCloud, Exchange, .ics subscriptions), tasks, timer, stopwatch, Pomodoro, world clocks.
- **Chat.** 10 models with your own keys: Claude, Gemini, OpenAI, DeepSeek, Qwen, Mistral, Groq, Grok, OpenRouter, Kimi.
- **Everything else.** Clipboard history and snippets, a shelf for files and screenshots, a one-line calculator with currency rates, voice dictation (Russian), a Dev panel (CPU, ports, GitHub PRs, Vercel deploys).
- **Trackpad edges.** Hold ⌘ and slide a finger along the trackpad: the right edge changes the volume, the left one changes the brightness, and the island shows the level. Pick another key or swap the edges if you like. Off until you turn the module on with the + button.
- Right-click the island to hide the eye or the pill, swap their sides, and pick what they show.

## Install

You need a Mac with macOS 15 or later. A notch is nice, but the island works without one. You can also grab the collapsed island with the mouse and drag it off the notch: it snaps to the nearest screen edge (the edge lights up and pulls it in), stands vertically on the left and right edges, and right-click → “Back to the notch” returns it.

### One command (recommended)

```bash
curl -fsSL https://raw.githubusercontent.com/beks0928/visor/main/scripts/install.sh | bash
```

The script downloads the latest version, checks its checksum, puts Visor in Applications and launches it. The file comes through `curl`, so macOS doesn't show the "can't verify the developer" warning.

### From `Visor.dmg`

1. Download `Visor.dmg` from the [releases page](../../releases), open it and drag Visor to Applications.
2. Open Visor. Releases are not notarized yet, so macOS warns that Apple could not verify the app. Close that window without moving the app to the Trash.
3. Go to System Settings → Privacy & Security, scroll down, click Open Anyway and confirm. You only need to do this once.

Instead of steps 2 and 3, you can remove the quarantine flag:

```bash
xattr -dr com.apple.quarantine /Applications/Visor.app
```

### Build it yourself

```bash
brew install xcodegen
git clone https://github.com/beks0928/visor.git && cd visor
scripts/install-local.sh
```

The script builds the app, installs it to Applications and launches it. Signing details are at the top of `scripts/install-local.sh` and `scripts/release.sh`.

### Uninstall

```bash
scripts/uninstall.sh
```

Removes the app, its data, the Awake helper and the sudoers rule. Agent hooks are disconnected with the button in Settings → Agents.

## First launch

Visor does nothing without your permission and doesn't start at login on its own. Turn that on in Settings → General → Launch at login. Open the island by hovering, clicking, or pressing Option+Space (you can change the shortcut).

### Spotify

Likes, playlists and the song on your phone go through the Spotify Web API and need **your own Client ID** (as with any open-source app):

1. Create an app at [developer.spotify.com/dashboard](https://developer.spotify.com/dashboard). Set the Redirect URI to `http://127.0.0.1:8888/callback`.
2. In Visor, open Media → Music (the Spotify search section) and paste the Client ID and Client Secret.
3. Press Sign in to Spotify and accept every item on the consent screen.

Since February 2026 Spotify requires Premium for the owner of a developer-mode app and limits the number of users. That's enough for one person. When something fails, Visor shows the reason on screen, and the requests (without tokens) are logged to `~/Library/Application Support/Visor/spotify.log`.

### Agents

Settings → Agents → Connect next to the agent you use. Before writing, Visor shows exactly what will change and makes a backup of the settings file. Other hooks are left alone. The Agents tab shows three chosen agents; the rest are in settings, along with a ready-made hook command for any other agent.

### Awake (lid closed)

Works like Insomnia: `pmset -a disablesleep`. It needs a sudoers rule that allows four `pmset` commands without a password (`disablesleep 1|0` and `lowpowermode 1|0`). The "Allow without password" button in Settings → Awake installs it after one macOS password prompt. The rule is checked with `visudo` before it's written. If Insomnia is already installed, its rule works too.

A closed Mac under load gets warm: keep it on a hard surface, not in a bag.

## Permissions

| Access | Why | When it asks |
|---|---|---|
| Calendar | Plans and your next meeting | Allow access button on the Plans tab |
| Microphone and speech recognition | Dictation | The microphone button |
| Automation | Track info and controls for Music and Spotify, browser tabs | Media tab |
| Location | Only so macOS shows Wi-Fi network names for the hotspot. Visor never reads where you are | Allow button in Awake |
| Administrator password | The sudoers rule for Awake | Allow without password button in Awake |
| Desktop folder | Screenshots on the shelf | Your first screenshot |

## What goes over the network

Everything else stays on your Mac. No analytics, no accounts.

- Updates: api.github.com, at launch and once a day.
- Currency rates: open.er-api.com, once an hour while the Tools tab is open. The one-month chart: cdn.jsdelivr.net, with currency-api.pages.dev as a fallback.
- Translation: Google Translate (unofficial endpoint), only the text in the translate field.
- Artwork and artist photos: Deezer, or iTunes if Deezer has none. The track and artist name are sent. Search for Apple Music also goes through iTunes.
- Lyrics: lrclib.net. The title, artist, album and track length are sent.
- The icon of the music site that is playing: Google, only the service's address, such as `soundcloud.com`.
- Spotify: your account, through your Client ID.
- Spotify, Yandex Music, YouTube Music and SoundCloud inside the Visor window: the site itself opens, as in a browser.
- Chat: the provider of the model you picked, with your key.
- GitHub and Vercel: only with your tokens and only when the module is on.
- Claude limits: api.anthropic.com, every 5 minutes and only if you turn them on. For Codex limits, Visor asks Codex itself if it's installed.
- Telegram: only if you connect your own bot. The project name, the text of the permission request (which can include a command) and the agent's result are sent.
- Dictation: speech is recognized on your Mac. If macOS can't do that for your language, Apple processes the audio.

Keys and tokens are stored in the macOS Keychain and are only sent to their own service.

## Security

Visor is not notarized, so Apple hasn't checked it. macOS warns about an image downloaded in a browser; the one-command install skips that warning because the file comes through `curl`. Below is what the app reads and changes, how to check it and how to remove it.

### What Visor reads and changes

- **Agent logs** (`~/.claude/projects`, `~/.claude/sessions`, `~/.codex/sessions`): the source of status, token usage and results. The number of changed files and lines comes from `git diff` in the project folder. All of this is read only.
- **Agent settings** (`~/.claude/settings.json` and the same files for Codex, Gemini CLI and Qwen Code): Visor adds its hooks when you press Connect and backs up the file first. After that, Allow on the island gives the agent the same permission as answering in the terminal.
- **The Claude Code sign-in in your Keychain**: only if you turn on Claude limits, which are off by default. Visor reads the token, doesn't change it and sends it only to api.anthropic.com.
- **Clipboard**: the last 40 items stay in memory and disappear when you quit. Pinned items and snippets are saved to disk. Visor skips anything a password manager marks as secret. A password copied without that mark does end up in the history.
- **Browser tabs**: Visor reads the addresses and titles of all open tabs to find music and video. They stay in memory: nothing is written to disk or sent anywhere. On a music site's page Visor runs its own script (to get the song or like it) if you allowed JavaScript from Apple Events in the browser.
- **Administrator rights**: one rule in `/etc/sudoers.d/visor-lid` for four `pmset` commands, only when you press the button in Awake. Any program running under your account can then run those four commands without a password.

Visor doesn't ask for Accessibility, Screen Recording or Full Disk Access. Notes, plans, chat history, listening history and shelf files are plain, unencrypted files in `~/Library/Application Support/Visor`.

### How to check

Read the installer before running it:

```bash
curl -fsSL https://raw.githubusercontent.com/beks0928/visor/main/scripts/install.sh | less
```

Check the signature of the installed app:

```bash
codesign --verify --strict /Applications/Visor.app && codesign -d -r- /Applications/Visor.app
```

The output should contain `certificate leaf = H"eb317ce47f5a1665aa5e5d728b25dd489d523ce7"`. That means the build is signed with the same certificate as every release since 0.1.20. It says nothing about whether the code is safe.

`SHA256SUMS` sits in the same release as the archive, so it only helps against a damaged download. The most reliable way is to read the code and [build Visor yourself](#build-it-yourself), which needs Xcode.

### How to remove everything

First disconnect the hooks in Settings → Agents and take what you need off the shelf: screenshots move there from the desktop and are deleted along with Visor. Then run:

```bash
curl -fsSL https://raw.githubusercontent.com/beks0928/visor/main/scripts/uninstall.sh | bash
```

What's left to delete by hand: your keys in the Keychain (service `com.beksultan.visor`) and music site sign-ins, which are `~/Library/HTTPStorages/com.beksultan.visor.binarycookies` and the folder `~/Library/WebKit/com.beksultan.visor`. If you installed the `visor` terminal command, delete the link `~/.local/bin/visor` too.

## Feedback and bugs

Found a bug or want something added? [Open an issue](../../issues/new/choose): there are two forms, Bug and Idea. Your Visor version is in Settings → General. A clear description and a screenshot help a lot.

## Building a release

```bash
scripts/signing-setup.sh
```

Run once: it creates a permanent self-signed certificate, "Visor Release", in its own keychain outside the repository. Releases signed with it keep the same app identity from version to version, so after an update macOS keeps the granted permissions (Calendars, Automation). The keychain still asks again after each update: it remembers every build by its hash unless the app is signed with an Apple Developer ID. Without the certificate, `VISOR_SIGN_IDENTITY=- scripts/release.sh` signs ad hoc, and every build is a new app for macOS.

```bash
scripts/release.sh
```

Builds `Visor.zip`, `Visor.dmg` and `SHA256SUMS` in `build/release` without notarization. Attach these three files to the GitHub release: `install.sh` reads exactly them. The Windows build goes on the same release: `windows/scripts/release.sh` (needs the .NET 10 SDK, works on a Mac too) builds `Visor-Windows-x64.zip`, `Visor-Windows-arm64.zip` and `SHA256SUMS-windows` in `build/release-windows` with the same version from `project.yml`. With an Apple Developer account, `VISOR_SIGN_IDENTITY="Developer ID Application: Name (TEAMID)" scripts/release.sh` signs and notarizes the image, so a dmg downloaded in a browser opens without warnings too.

## License

MIT, see [LICENSE](LICENSE). The trackpad module uses parts of [EdgePad](https://github.com/forkiron/EdgePad) (MIT), see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
