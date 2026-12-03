[简体中文](README.md) · [English](README.en.md)

# DeskPet · 桌面伙伴

A desktop companion for everyday interactions, conversations, and project work. The **1.0.11-dev.2** development preview rebuilds Windows model settings with five model categories, API services, shared subscription connections, and editable capabilities, voices, and image defaults. Stable **1.0.10** continues to offer cloud settings sync, Windows plugins, and projects with multiple working folders.

[Download the development preview](https://github.com/Eason4869/deskpet/releases/tag/v1.0.11-dev.2) · [Download the stable release](https://github.com/Eason4869/deskpet/releases/latest) · [Quick start](#quick-start) · [Changelog](CHANGELOG.en.md) · [Report an issue](https://github.com/Eason4869/deskpet/issues)

## Highlights

![Flow transition between light and dark in the Windows chat window](previews/release-1.0.8-dev.3/theme-switch.gif)

| Feature | Where to use it |
| --- | --- |
| **Windows model settings** | Choose an active model for each of five categories. Manage API services and shared subscription accounts, enter keys and proxies when adding a provider, add duplicate connections, and remove individual models or providers. |
| **Voices and image defaults** | Open a model row's “…” menu to edit context and capabilities, speech or Live voices, and image size, quality, and reference limits. |
| **Companion transitions** | Pick a companion from the main chat window's avatar menu. Once ready, an avatar ripple or a zipper reveal opens the new chat view. The partner settings offer Off, Avatar ripple, Zipper reveal, and Random. |
| **Light and dark themes** | Select the sun or moon for a direct switch, or the monitor to follow the system. Appearance offers Flow, Ripple, Refraction, Zipper, and Random. Switch back mid-animation to reverse it, or keep working while it plays. Theme sounds have their own switch and volume. |
| **Companion Home** | Cards rise into view, the relationship ring draws clockwise, and journey entries appear from oldest to newest. Reduced motion shows the final state immediately. |
| **Scheduled tasks** | Start from one of six illustrated templates, describe what to do and when in chat, or fill out a form. |
| **Windows workspace** | Jump to a task from the markers on the left. Reopen a side chat or review file changes, verification results, and deliverables in the work summary. |
| **Cloud settings sync** | Open **Settings → General → Data management → Cloud sync** to test a connection and automatically sync appearance, companion settings, and model choices across devices. |

## Download and install

| Platform | Requirements | Installation |
| --- | --- | --- |
| Windows | Windows 10 / 11 x64 and .NET Framework 4.8 or later | Get the installer or portable ZIP from the [release page](https://github.com/Eason4869/deskpet/releases/latest). Extract the entire portable ZIP before launching **桌面伙伴.exe**. |
| macOS preview | macOS 14 or later, Apple Silicon or Intel | Choose the DMG or ZIP for your processor. Preview bundles use ad-hoc signatures and have no Developer ID signature or notarization. |

The release includes source, companion packs, an authoring template, and SHA256 checksums. [Installation, updates, and backups](docs/installation.md)

## Quick start

1. **Meet your companion.** Drag it into position, click its head to pet it, or middle-click for the interaction wheel. These interactions run locally.
2. **Choose a companion.** E Bao's everyday animations ship with the app. Other official companions download on first selection and work offline once installed and verified. Seasonal outfits appear in the wardrobe.
3. **Configure a model and start chatting.** Open the setup guide. On Windows, you can also open **Model settings → Conversation models → Add provider**, enter the URL, protocol, and API key, fetch or manually add a model, make it current, and save. Double-click your companion for quick chat or open the main window from its context menu.
4. **Work with project files on Windows.** Switch to Work, bind a project folder, choose a model with tool calling, and review permissions. Plan mode lets you review the work before execution.

Chat supports OpenAI Chat Completions, Responses, Anthropic-compatible services, and native Gemini. On Windows, add Codex and authorize in your browser. GitHub Copilot, Google Antigravity, and Grok Build use their respective official CLIs, which must be installed and authorized first. Subscription connections appear in all five model categories, where you can try discovery or add model IDs manually. Actual access depends on the service and account permissions.

Dictation, spoken replies, image generation, and web search have separate settings. Live presets include Gemini, OpenAI, Qwen, Grok, and Doubao; check the actual model, voice, and account access after selecting a preset. Automatic reading volume is under **Companion → Proactive greetings**. [Setup guide](docs/configuration-guide.md) · [Models and voice](docs/dialogue-setup.md)

## Companions

| E Bao | Dafeiyu | Marfu | Xiaobei | Guga |
| :---: | :---: | :---: | :---: | :---: |
| <img src="previews/release-1.0.0/companion-e-bao.png" width="170" alt="E Bao"> | <img src="previews/release-1.0.0/companion-dafeiyu.png" width="170" alt="Dafeiyu"> | <img src="previews/release-1.0.0/companion-marfu.png" width="170" alt="Marfu"> | <img src="previews/release-1.0.0/companion-xiaobei.png" width="170" alt="Xiaobei"> | <img src="previews/release-1.0.0/companion-gugugaga.png" width="170" alt="Guga"> |

Each companion has its own personal chats, personality, voice preferences, and relationship history. Work projects and prompts are shared. Each official companion has a default look and ten seasonal outfits. You can import your own packs. [Daily interactions](docs/daily-use.md) · [Companion packs](docs/character-packs.md) · [Seasonal outfits](docs/holiday-outfits.md) · [Relationships and keepsakes](docs/companion-relationship/user-guide.md)

Windows settings let you adjust artwork opacity with a live preview in the lower-right corner. New configurations default to 50% for artwork opacity, theme transition volume, and operation sound volume.

Volume and companion-size sliders show their values as you drag and adapt to the active theme. Guga's desktop width and height are each 10% smaller at the selected companion size.

## Chat and project work

- **Chat and drafts.** Find, pin, archive, or move conversations between projects. The composer supports Markdown and image or file attachments. By default, **Enter** sends and **Shift + Enter** adds a line.
- **Work summary.** Windows shows Git changes, plans, goals, subagents, and sources. Closing a side-chat tab stops its pending requests. Reopen it from the owning conversation to recover the title, messages, and draft.
- **Workspace goals.** Pause, resume, edit, or delete a goal in the Windows Workspace pane. Its state is saved per conversation.
- **Working folders.** Windows projects can have multiple folders and a designated primary folder. Use **Working folder** in a conversation's menu to change its folder. In the project picker, use **Edit** to update a project's folders or the **No project** default.
- **Workspace tools.** The Windows workspace supports file previews, a browser, a PowerShell terminal, and change inspection. Each conversation keeps its own tool layout in the current window. [Workflows, permissions, and sandboxing](docs/agent-workflows.md)
- **Local scheduled tasks.** Create tasks on Windows and macOS. Both drafts and saved tasks can return to the template gallery.

Quick Chat on Windows expands into Full Chat, which remembers its size and maximized state and has a minimum size of 520 × 560 logical pixels. Dark Quick Chat has a clearer, continuous border.

### Plugins

On Windows, open **Extensions → Plugins** to install from a folder or ZIP or create a draft with AI. You can also describe the feature in a Work conversation and have the agent prepare a draft for review and installation. Try the bundled Peeking Companion plugin for an example of a composer decoration.

### GitHub access for the work agent

On Windows, open **Extensions → Apps → GitHub → Manage** and choose a connection method. Use Git Credential Manager for browser authorization, reuse a GitHub CLI login, or enter a fine-grained access token. You can start installing missing components from the connection dialog.

With workspace approval, the agent can create repositories, link a remote, commit selected files, push the current branch with `git_push`, and open a pull request. Repositories start private. A selected-file commit preserves other staged changes.

### Discover Skills and mailboxes

On Windows, open **Extensions → Skills → Add Skill → Browse in Discover**. Select a preset or custom GitHub repository, then refresh to search and preview skills. The optional HTTP proxy defaults to off and starts with `http://127.0.0.1:7890`.

Connect Gmail, QQ Mail, or NetEase Mail from **Extensions → Apps**. Gmail needs a Google desktop OAuth configuration with the Gmail API enabled. QQ Mail and NetEase Mail use client authorization codes. Work mode can search and read connected mailboxes. Enable sending for a mailbox to request an email, then review its recipients, message, and attachments before it goes out.

## Other features

| Feature | Guide |
| --- | --- |
| Image generation, gallery, favorites, filters, and trash | [Image generation](docs/image-generation.md) |
| Dictation, spoken replies, and Live voice | [Voice setup](docs/dialogue-setup.md) |
| Proactive greetings, desktop observation, and image descriptions | [Desktop awareness](docs/proactive-desktop.md) |
| Text chats on QQ, WeChat, Feishu, DingTalk, and WeCom | [Messaging channels](docs/im-channels.md) |
| Skills, MCP, web search, and usage statistics | [Agent workflows](docs/agent-workflows.md) |

DeskPet supports 13 interface languages. Change the language from the avatar menu or from Appearance in General settings.

Cloud sync offers connection options for Nextcloud, Nutstore, generic WebDAV, AWS S3, and Cloudflare R2. After the connection passes its test, connect each device to the same account and storage location for manual or automatic two-way sync. If settings conflict, choose the local or cloud value for each item. Chat history, files, credentials, and device permissions stay on each device.

In 1.0.11-dev.2, choose a provider when creating a connection and follow its field instructions. Open an existing connection to edit it directly.

## Build and develop

From the repository root, run these commands in Windows PowerShell. The build uses .NET Framework 4.8, System.Speech, Python, and Pillow.

~~~powershell
python -m pip install Pillow
.\Build.ps1 -Target App -OutputDirectory "$PWD\work\local-app"
~~~

Launch **桌面伙伴.exe** from **work/local-app**. The Windows installer uses Inno Setup. Avalonia and the shared core use the .NET 10 SDK pinned in **desktop/global.json**. [macOS bridge](desktop/DeskPet.Platform.Mac/README.md) · [Apple Silicon and Intel packaging](installer/macos/README.md)

[Development branch](https://github.com/Eason4869/deskpet/tree/dev) · [Development log](docs/development-log.md) · [Release file naming and verification](docs/release-naming.md)

## Author and licenses

Created by **彧晟Eason**. Artwork, platform marks, fonts, and dependencies have their own terms. [Sources](docs/sources.md) · [Third-party notices](docs/third-party-notices.md). Contact the author for permission to redistribute the whole project or use it commercially.
