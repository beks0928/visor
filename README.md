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
2. Releases are not notarized yet. If macOS refuses to open the app ("can't verify the developer"), right-click it, choose Open and confirm. Or remove the quarantine flag once:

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

- Currency rates: open.er-api.com, once an hour.
- Translation: Google Translate (unofficial endpoint), only the text in the translate field.
- Artwork and artist photos: Deezer, with the track and artist name. Lyrics: lrclib.net.
- Spotify: your account, through your Client ID.
- Chat: the provider of the model you picked, with your key.
- GitHub and Vercel: only with your tokens and only when the module is on.

Keys and tokens are stored in the macOS Keychain and are only sent to their own service.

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
