[简体中文](README.md) · [English](README.en.md)

# DeskPet · 桌面伙伴

DeskPet puts an animated companion on your desktop. Pet it or pick a new outfit, start a chat or voice call, make an image, or open Work mode to get AI help with a local project.

[Download stable](https://github.com/Eason4869/deskpet/releases/latest) · [Browse development previews](https://github.com/Eason4869/deskpet/releases) · [Quick start](#quick-start) · [Changelog](CHANGELOG.en.md) · [Report an issue](https://github.com/Eason4869/deskpet/issues)

## Download and install

For your first installation, download the stable version from **GitHub Releases → Assets**. Published development builds are marked **Pre-release** in the release list. macOS packages are currently platform previews. Check the release notes and choose the package for your Mac's chip.

| System | What to download | How to open it |
| --- | --- | --- |
| Windows 10 / 11 x64 with .NET Framework 4.8 or later | **DeskPet-Windows-Setup-VERSION.exe**, or **DeskPet-Windows-VERSION.zip** for portable use | Run the installer for a per-user installation. For portable use, extract the full ZIP and start **桌面伙伴.exe**. |
| macOS 14 or later | Choose **arm64-preview** for Apple Silicon or **x86_64-preview** for Intel. DMG and ZIP are available. | Open the DMG or extract the ZIP, then drag **DeskPet.app** into Applications. Preview builds use an ad-hoc signature and have no Developer ID signature or Apple notarization. |

[Installation, upgrades, backups, and removal](docs/installation.md) · [Release file names and SHA256 checksums](docs/release-naming.md)

## Quick start

1. **Meet your companion.** Drag it to move it, click its head to pet it, or middle-click to open the action wheel. Everyday desktop interactions work offline.
2. **Pick a favorite.** DeskPet starts with E Bao. Other official companions download when you first select them, then work offline. Use the avatar menu in the main window to switch companions and the wardrobe to browse seasonal outfits.
3. **Connect a model and send a message.** Open **Settings → Setup Guide**. For an API service on Windows, go to **Model Settings → Chat → Add Provider**, enter the address, protocol, and API key, add a model from the list or by ID, then set it as current and save. Double-click the companion for Quick Chat, or use its right-click menu to open the main window. The [setup guide](docs/configuration-guide.md) covers subscription sign-ins and other protocols.
4. **Try Work mode.** On Windows, open **Work**, choose or create a project, add a local folder, and select a model with tool calling. Start in Plan mode if you want to outline the task, then check the selected folders and permissions before execution. [Workflows and permissions](docs/agent-workflows.md)

## Companions and appearance

| E Bao | Dafeiyu | Marfu | Xiaobei | Guga |
| :---: | :---: | :---: | :---: | :---: |
| <img src="previews/release-1.0.0/companion-e-bao.png" width="170" alt="E Bao"> | <img src="previews/release-1.0.0/companion-dafeiyu.png" width="170" alt="Dafeiyu"> | <img src="previews/release-1.0.0/companion-marfu.png" width="170" alt="Marfu"> | <img src="previews/release-1.0.0/companion-xiaobei.png" width="170" alt="Xiaobei"> | <img src="previews/release-1.0.0/companion-gugugaga.png" width="170" alt="Guga"> |

Each companion has its own personal chats, persona, voice preferences, and relationship history. Work projects and prompts are shared across companions. Each official companion has a default look and ten seasonal outfits. You can also import your own companion packs.

<details>
<summary>See the five companions in motion</summary>

| E Bao | Dafeiyu | Marfu | Xiaobei | Guga |
| :---: | :---: | :---: | :---: | :---: |
| <img src="previews/ebao-running.gif" width="130" alt="E Bao running"> | <img src="previews/dafeiyu-running.gif" width="130" alt="Dafeiyu running"> | <img src="previews/marfu-running.gif" width="130" alt="Marfu running"> | <img src="previews/xiaobei-running.gif" width="130" alt="Xiaobei running"> | <img src="previews/gugugaga-running.gif" width="130" alt="Guga running to the right"> |

</details>

### Theme and companion transitions

Select the sun or moon in the main chat window to change the theme, or select the monitor to follow your system. In **Settings → General → Appearance**, you can choose a flow, ripple, refraction, or zipper transition and adjust its sound separately.

![Several light and dark theme transitions in the Windows chat window](previews/release-1.0.8-dev.3/theme-switch.gif)

The GIF cycles through several effects for switching between the light and dark themes.

In companion settings, choose an avatar ripple, zipper opening, random transition, or turn the animation off. The companion home also shows your relationship progress and shared milestones.

![Avatar ripple and zipper transitions between companions in the Windows chat window](previews/release-1.0.7/companion-transition.gif)

[Daily interactions](docs/daily-use.md) · [Companion packs](docs/character-packs.md) · [Seasonal outfits](docs/holiday-outfits.md) · [Relationships and keepsakes](docs/companion-relationship/user-guide.md)

## Chat, models, and voice

- **Conversations.** Search, pin, archive, or move personal chats between projects. The composer supports Markdown and image or file attachments. By default, **Enter** sends and **Shift + Enter** adds a line.
- **Model settings.** Choose separate models for chat, speech recognition, text-to-speech, Live voice, and image generation. Chat supports OpenAI Chat Completions, Responses, Anthropic-compatible endpoints, and native Gemini. On the Windows 1.0.11 development branch you can also edit context limits, capabilities, voices, and image defaults per model. Available capabilities depend on the service and your account.
- **Voice and images.** Set up dictation, spoken replies, and Live voice separately. Browse, favorite, and filter generated images in the gallery. The Windows 1.0.11 development branch includes model defaults for size, quality, and reference image limits.

[Model and voice setup](docs/dialogue-setup.md) · [Image generation and gallery](docs/image-generation.md)

### On the 1.0.11 development branch

These features describe the current development branch. Each public Release lists what is available in its downloadable builds.

- **Authorization Center (Beta).** On Windows and macOS, open **Settings → Authorization Center** to sign in to and manage Codex, GitHub Copilot, Google Antigravity, or Grok Build. Reuse signed-in accounts from Model Settings, view usage or reset information when the service provides it, and reauthorize or disconnect accounts. Enter API keys in their provider connection settings. [Subscription setup](docs/codex-subscription.md)
- **DeepSeek Web (Windows only).** Sign in under **Settings → Authorization Center → DeepSeek Web**, then select it from the model menu in personal chat or Quick Chat. It supports text only. Messages go to DeepSeek's website, which may store the conversation. **Use the current companion persona** is on by default. The persona is sent with the first message or when it changes, and appears in the web conversation. You can turn it off on the same card. DeepSeek Harness subscription authorization is managed separately. [Setup guide](docs/configuration-guide.md)
- **Default personas and work instructions.** Default text follows the interface language until you edit it. Your custom text is preserved.

## Windows project workspace

![DeskPet Windows project workspace showing a project conversation and file preview](previews/release-1.0.0/workspace.png)

- **Manage files and folders.** Projects can have several folders and a designated primary folder. Conversations can use their own working folder. The workspace includes file previews, a browser, a PowerShell terminal, and Git change details.
- **Follow longer tasks.** The Work Summary shows plans, goals, sources, subagents, and file changes. Pause or resume a conversation goal, or reopen a side chat and recover its draft from the owning conversation.
- **Connect GitHub.** Open **Extensions → Apps → GitHub → Manage**. Authorize in the browser with Git Credential Manager, reuse a GitHub CLI login, or enter a fine-grained access token. After connecting, the work agent can request approval to create a repository, link a remote, commit selected files, push a branch, or open a pull request. New repositories default to private.
- **Extend the workspace.** Configure skills, MCP, and apps from **Extensions**, or install a plugin from a folder or ZIP. You can also ask the work agent to draft a plugin and review it before installation. Connect Gmail, QQ Mail, or NetEase Mail to search and read messages. Enabling sending still requires reviewing each outgoing email.

[Windows workspace, GitHub, and tool permissions](docs/agent-workflows.md) · [Plugin examples](examples/plugins/README.md)

## Scheduled tasks, messaging, and sync

| Feature | Where to start |
| --- | --- |
| **Scheduled tasks** | On Windows and macOS, start from a template, describe a task and time in chat, or fill out a form. |
| **Proactive greetings and desktop awareness** | Configure greetings, desktop observation, and image descriptions. [Desktop awareness guide](docs/proactive-desktop.md) |
| **Messaging channels** | Connect text chat on QQ, WeChat, Feishu, DingTalk, or WeCom. [Channel setup](docs/im-channels.md) |
| **Cloud settings sync** | Open **Settings → General → Data Management → Cloud Sync** and connect WebDAV or S3-compatible storage. After testing the connection, sync appearance, companion, and model settings manually or automatically. Chat history, files, credentials, and device permissions stay on each device. [Sync guide](docs/installation.md#跨设备同步配置) |
| **Interface language** | Choose from 13 interface languages in the avatar menu or under **Settings → General → Appearance**. |

## Build from source

The Windows build uses .NET Framework 4.8, System.Speech, Python, and Pillow. From the repository root, run in PowerShell.

~~~powershell
python -m pip install Pillow
.\Build.ps1 -Target App -OutputDirectory "$PWD\work\local-app"
~~~

Run **桌面伙伴.exe** from **work/local-app**. The Windows installer uses Inno Setup. Avalonia and the shared core use the .NET 10 SDK pinned in **desktop/global.json**.

[Development branch](https://github.com/Eason4869/deskpet/tree/dev) · [Development log](docs/development-log.en.md) · [macOS build and packaging](installer/macos/README.md)

## Author and licenses

DeskPet was created by **彧晟Eason**. The project's original application source code is licensed under the [MIT License](LICENSE). Companion artwork and animations, sounds, fonts, platform marks, and third-party dependencies are subject to their respective terms. See [asset sources](docs/sources.md) and [third-party notices](docs/third-party-notices.md) for attribution and licensing details.
