# Changelog

[简体中文](CHANGELOG.md) | [English](CHANGELOG.en.md)

## 1.0.16-dev.2 · Windows preview

- **Automatic computer control.** Added **Tools → Computer control** for discovering and attaching to running Windows applications, with per-application **Ask / Always allow / Always deny** permissions. Approved windows support UI inspection, screenshots, clicks, typing, single keys, scrolling, dragging, and optional foreground activation. Background window input, launch previews, and foreground control are independently configurable.
- **Web search.** Fresh installations and defaults now enable web search and select **Model native search** by default; native protocol detection remains automatic.
- **Edge-first support and visual feedback.** Edge, Chrome, and Firefox are prioritized in the application list, with compatibility fallbacks for browser window reads and screenshots plus simulated mouse clicks. Automation remains active until the task finishes instead of stopping after each tool call; ESC exits immediately. The target window shows a thicker, more pronounced translucent blue gradient border, while DeskPet displays a draggable real-time preview that closes when the task completes.
- **Safety boundaries.** Computer control still requires explicit application window handles and rejects DeskPet itself, protected windows, and windows without ownership. Writes and foreground operations continue through approval or a saved application grant.

## 1.0.16-dev.1 · Windows preview

- **Thinking strength.** Every model exposes None, Light, Medium, High, and Ultra in the composer. Light, Medium, and High are shown by default, and “Available reasoning levels” under Conversation & input lets you choose which levels appear. The level is sent through each provider's documented parameter: the `thinking.type` toggle for MiMo/DeepSeek, `reasoning_effort` for OpenAI-compatible endpoints, a thinking budget for Anthropic, thinking level/budget for Gemini, `reasoning.effort` for Responses APIs, and the matching reasoning config option for subscription CLIs when available. The rail has rounded ends covered by the thumb, and Ultra adds flowing starlight inside the blue bar.
- **Interface and workspace.** The context tooltip shows the context-window share and used tokens with subtle heading/percent colors; hovering the model button shows the thinking-strength shortcut, the composer separates model name and strength with more spacing and distinct colors, and the compact strength popup uses the same text scale as the model name, highlights the level label and model row together on hover or focus, and supports smooth drag with snap-back. Dark tooltips across the app follow one edge-aware placement rule (bottom points up, top points down, left points right, right points left) and work from first launch; Ultra starlight glow follows the rounded rail instead of clipping the left corner. Both settings dropdowns share one width. Conversations whose workspace folder is missing are dimmed and unselectable in the sidebar with a “Workspace folder not found” hint, while no-project conversation hover cards show the actual default work directory.
- **Conversation switching.** Work conversations can switch directly between Codex subscriptions and other API models. Returning to Codex starts a fresh thread with the local history, and switching subscription accounts also starts a fresh thread automatically.
- **Reply duration.** Conversation requests no longer stop automatically after two minutes (including API, subscription CLI, Codex sign-in, and subagent requests); users can stop long-running thinking manually.
- **DeepSeek Web.** Multi-level thinking strength is not force-mapped; DeepSeek Web keeps its existing model selection behavior.
- **Stability.** Fixed an application-level exception during task reconciliation when a workspace directory no longer exists.

## 1.0.15

- **Speech and Live.** Dictation supports AI polishing, DeepSeek speech is available for recognition and playback, and Live calls recognize natural farewells before ending with a short in-character goodbye.
- **Local subagents.** Built-in Codex and Claude Code plugins can be enabled independently for automatic delegation, named subtasks, reviewed edit proposals, and subtask management.
- **Background chats and tasks.** Work continues after chat windows close, with completion summaries, approvals, and questions surfaced through companion bubbles, desktop notifications, or sidebar indicators.
- **Work experience.** Plugin, tool, and skill references remain attached to messages, question-and-answer ordering is stable, and a conversation/workspace deadlock has been fixed.
- **Companion presentation.** Showing, hiding, and switching companions use soft mist transitions. Holiday outfits switch automatically on first launch, and wardrobe choices save automatically.
- **Subscription and speech settings.** Subscription sign-in is shared across all five model categories, while Windows speech follows the system voice without a cloud API key.
- **GitHub delivery.** New commits prefer the built-in tool while preserving co-author attribution, with device authorization available directly in the conversation.
- **Stability.** Fixed a Backspace crash around Work tool references and stale DeepSeek Web configuration cleanup after signing out.

## 1.0.15-dev.4 · Windows preview

- **Dictation.** Select **Polish with AI** after the transcript appears in the draft. The button shows **AI polishing** while processing. Enable **Automatically polish dictation** under **Settings → Conversation & input → Input behavior** to use the conversation’s text model automatically. It is off by default, and the original transcript stays in the draft if polishing fails.
- **DeepSeek audio.** DeepSeek is available for speech recognition and read-aloud, with Stella and Tide voices for preview and playback.
- **Live calls.** The companion recognizes direct farewells and can use the configured text model to understand natural closing phrases such as “Let's call it a day.” The text model receives the current utterance. Once confirmed, the companion says a short farewell in character and disconnects after playback.
- **Companion switching.** The desktop companion changes under the same mist used for holiday outfits, then the mist disperses.
- **Local subagents.** Enable the built-in Codex or Claude Code plugin independently in **Extensions → Plugins**. DeskPet can delegate automatically or launch the subagent you name. The main agent reviews and applies proposed changes to selected project text files and rejects edits based on stale file contents. View results or cancel from the subagent panel.
- **Work references.** Plugin, tool, and skill references travel with the message and appear in the queue and sent history. Submitting the draft clears its reference.
- **Work questions.** Submitted answers appear with the question at its original position in the reply. The rest of the reply follows below, and reopening the conversation preserves the order.
- **Work UI stability.** Fixed a deadlock between conversations and workspaces that could freeze the main window and desktop companion during a task.

## 1.0.15-dev.3 · Windows preview

- **Companion visibility.** The companion appears through soft mist at launch and when shown manually. When hidden manually, the companion fades into the mist before it disperses.
- **Subscription models.** Signed-in accounts are shared across all five model categories. Add models in each category manually. Existing models and active selections are preserved.
- **Jump to latest.** During a conversation, the visible button shows three gently moving dots. Hover to see the down arrow. The arrow returns when the conversation finishes.
- **Background chats and tasks.** Chats and tasks continue after their windows close. When chat loses focus, the companion bubble shows completion summaries, pending approvals, and questions. When the companion is hidden, the desktop toast shows them. Review or answer in a popup or return to the original conversation. The sidebar shows a blue dot for other conversations that finish while chat has focus.
- **Composer stability.** Fixed an occasional crash when pressing Backspace after editing a Work draft with a tool reference.

## 1.0.15-dev.2 · Windows preview

- **Voice in DeepSeek Web.** Quick Chat and the main conversation can use configured speech recognition and Live models. Dictation turns audio into draft text, and Live uses the configured realtime voice service.
- **Windows speech.** System speech follows the default Windows voice and works without a cloud API key.
- **GitHub delivery.** The agent prefers the built-in commit tool for new commits, preserving co-author attribution. When the default GitHub connection needs sign-in, the conversation shows the device authorization link and copies the code.
- **Holiday outfits.** On the first launch during a holiday, the companion keeps its previous outfit for about 30 seconds, then switches with a soft mist animation. Busy interactions can delay the swap until 45 seconds. Wardrobe choices and returning to the default outfit save automatically.
- **DeepSeek Web sign-out recovery.** Signing in again queues a cleanup pass when the previous browser profile is still being retired.

## 1.0.14

- **Check out GitHub source.** Share one or more GitHub repository links in a Work conversation. The agent can check out a specific revision, distinguish the primary repository from reference repositories, and ask for confirmation before linking an unlinked project.
- **Deliver changes to GitHub.** Create repositories, commit and push changes, open pull requests, and check GitHub Actions for a specific commit from the conversation. Agent-created commits keep the user's author identity and credit DeskPetEbao as a co-author.
- **GitHub Work Summary.** See source repositories, the actual push destination, and expandable CI results. Resume the task after reconnecting GitHub or verify an uncertain write against the remote before continuing.
- **Activity and tool results.** Live status stays at the end of the reply, including file operations, commands, approvals, user input, source checkout, builds, tests, and CI. Completed results appear as gray, expandable summaries at the point they occurred, with icons and text aligned along the bottom.
- **Reply retries.** Recoverable interruptions and incomplete replies retry up to five times. The current attempt appears at the end of the reply. Stopping the reply cancels further retries.
- **Work questions.** Submitted questions and answers share a user message bubble. Long entries fade at the cutoff and expand on click. Carets align with placeholders in the free-form answer and new project name fields.
- **Work composer.** Use `@` to select skills and references and `/` to open conversation commands.

## 1.0.14-dev.2 · Windows preview

- **GitHub repository linking.** When Work resolves a verified GitHub repository for an unlinked project, DeskPet asks for confirmation. Submit Yes to save the link and use it in the current conversation.

- **GitHub development workflow.** Check out source from one or more GitHub links in a conversation, create repositories, commit and push changes, open pull requests, and check GitHub Actions for a specific commit. Git commits created by the agent keep the user's author identity and credit DeskPetEbao as a co-author.
- **Conversation activity.** Live progress stays at the end of the reply. Tool results appear between reply paragraphs as they complete and keep their positions afterward.

- **Work status.** Show when work is waiting for approval, an answer, or a command result. Show progress for source acquisition, builds, tests, and CI. Select skills with `@` and use `/` for conversation commands.

- **GitHub progress.** Work Summary shows primary and reference repositories and the actual push destination. Resume after reconnecting or verify uncertain GitHub writes against remote results. Expand CI status to see the commit, workflows, and log links.

## 1.0.14-dev.1 · Windows preview

- **Reply retries.** Recoverable interruptions and incomplete replies retry up to five times, with reconnection progress shown in the original reply. Stopping the reply cancels further retries.
- **Work questions.** Submitted questions and answers appear together in a user message bubble. Long entries fade at the cutoff and can be expanded to show the full text.
- **Text inputs.** Aligned the empty caret with the placeholder in the free-form answer and project name fields.
- **GitHub repository linking.** The Work Summary offers repository linking even when a project has no local Git repository or existing link.

## 1.0.13

- **Windows setup.** The wizard’s download assistant installs the complete packs for all five companions and the GitHub Copilot runtime by default. Either option can be deselected.
- **Companions.** Fixed Guga’s upper-left gaze in the default and Halloween outfits and reduced memory use when changing outfits repeatedly.
- **Chat and speech.** Chat follows the latest reply after you send a message. Proactive greetings and replies have separate speech settings. Long replies start playing sooner, and switching chats stops speech from the previous chat.
- **Settings.** Turn DeepSeek Web on or off in Authorization Center, and preview screen-aware greetings directly from proactive greeting settings.
- **Platforms.** 1.0.13 ships for Windows. macOS maintenance has ended, and Apple Silicon and Intel previews remain available from 1.0.12. [1.0.12 release](https://github.com/Eason4869/deskpet/releases/tag/v1.0.12)

## 1.0.12

- **Windows automatic updates.** DeskPet uses lightweight packages for in-app updates, including updates from older versions. Full offline installers and portable packages remain available for manual download. The updated updater supports downloads up to 1 GiB and portable archives up to 2 GiB when extracted.
- **Copilot runtime.** The lightweight build downloads and verifies the runtime when it first needs it. Chat and Authorization Center show the download status and resume the original action when it finishes. Full offline packages include the runtime.
- **Stability.** Fix a shutdown error when canceling official companion updates and improve the first screenshot in Windows playtests.
- **Image workspace.** Choose the provider and model separately, add reference images in batches, and remove them individually. The chosen model controls the reference limit. Reopening starts with an empty preview and keeps finished images in the gallery. The generation animation scales with the available space.
- **Windows interface.** Align the Authorization Center Beta badge and add a tooltip. Keep conversation previews anchored when switching chats, unify stock disclosure icons, and highlight the blocking app dialog when a click hits its disabled owner.

## 1.0.11

- **Authorization Center.** Sign in, sign in again, or disconnect Codex, GitHub Copilot, Google Antigravity, Grok Build, and DeepSeek Harness from settings on Windows and macOS. Model settings can bind accounts that are already signed in. xAI API device sign-in requires a configured OAuth client ID. xAI API usage is billed separately.
- **Subscription usage and sign-in recovery.** See the quotas, reset times, and refresh status your provider reports. A verified connection to the official Codex workspace can show remaining reset cards. Browser and device-code sign-in give clearer feedback when you cancel or retry, and sign-in and disconnect controls stay available when credentials cannot be read.
- **DeepSeek Web on Windows.** Sign in to the official DeepSeek website from Authorization Center, then choose DeepSeek Web from the model menu in regular chat or Quick Chat to send text and see replies as they arrive. DeepSeek Web has its own connection alongside DeepSeek Harness. By default, DeskPet sends your current companion persona with the first message and after persona changes. You can turn this off in the authorization card. Messages and any persona text sent appear in the DeepSeek web conversation.
- **DeepSeek Web reconnection on Windows.** An active reply can continue when you close the sign-in window. After disconnecting, you can sign in with a fresh browser profile even if the old one is still locked. DeskPet retries cleanup in the background. Your chat history remains available, and conversations linked to the previous sign-in prompt you to start a new one.
- **Windows model settings.** Chat, recognition, speech, Live, and images use a common layout. Search provider presets, add multiple connections for the same provider, and fetch or manually add models. Edit context and capabilities, restore automatic detection, or set a voice per speech or Live model. Choose system speech as a local provider and find automatic reading volume under Companion → Proactive greetings.
- **Model protocols and images.** Add OpenAI Responses, native Gemini chat and Work tools, and Live connection presets for OpenAI, Qwen, Grok, and Doubao. Set size, quality, and reference limits and test each image model individually. Multiple references carry through tasks, history, and gallery links when the provider supports them.
- **Work conversations on Windows.** Type @ to find project references and tools by category. Answer clarification questions in the conversation while retaining input focus and unsent drafts. Completion cards show verification results and follow-up actions. GitHub Copilot Work sessions use isolated runtime state. DeepSeek Harness supports regular chat and Work tool calls with approval.
- **GitHub and the Windows workspace.** Connect the DeskPet GitHub App from Extensions → Apps → GitHub or Work Summary. Complete browser authorization and choose the repositories DeskPet may access. The agent can read repository directories and files at a pinned commit. Commits, pushes, and pull request creation still require confirmation in the workspace.
- **Setup and languages.** The first-run and detailed guides cover Authorization Center, DeepSeek Web sign-in on Windows, and updated provider, model, and voice testing steps. Interface and error text received updates in all 13 languages. Default Work instructions and companion personas follow the interface language, and customized text is preserved.
- **Cloud sync and interface.** Choose a provider before entering the fields for a new cloud sync connection, with an option to show or hide credentials. Cloud write failures provide clearer feedback, and side chats and provider cards have refinements for light and dark themes.

## 1.0.11-dev.3 · Development preview

- **Authorization Center.** Sign in to and manage Codex, GitHub Copilot, Google Antigravity, and Grok Build in Windows and macOS settings. Model settings reuse the same authorizations.
- **Subscription usage.** View available quota, reset times, and refresh status. A verified Codex usage connection can show the remaining reset cards.
- **Work instructions and companion personas.** Work defaults adapt the built-in Codex instructions. Unedited defaults follow the interface language. Customized text is preserved.

## [1.0.11-dev.2](https://github.com/Eason4869/deskpet/releases/tag/v1.0.11-dev.2) · Development preview

- **Rebuilt Windows model settings.** Chat, recognition, speech, Live, and images share a layout with an active-model banner. Wide windows place providers beside models; narrow windows place providers above them. Light/dark themes, category icons, removal buttons, and subscription sections follow the same design.
- **Provider management.** Enter keys, protocols, and proxies when adding a service. The proxy address hides when disabled and defaults to port 7890. Search presets with brand icons, add duplicate connections with numeric name suffixes, and use OpenAI or Anthropic protocols for custom services.
- **Context and capabilities.** Read service metadata for context, text, images, audio, and tools, with editable overrides and an option to restore automatic detection. Missing metadata does not automatically mark a model unavailable.
- **Speech and voices.** Manage Windows system speech as a local provider and save a voice for each speech or Live model. Playback volume moves under Companion → Proactive greetings → Automatic reading. Add OpenAI, Qwen, Grok, and Doubao Live presets and connection protocols.
- **Image defaults and multiple references.** Edit size, quality, reference support, and reference limits, using available metadata where possible. Preserve multiple references across requests, tasks, history, gallery links, and cleanup checks. Single-reference protocols reject excess input explicitly.
- **Shared subscription connections.** Keep Codex OAuth and add official GitHub Copilot, Google Antigravity, and Grok Build CLI connections. Accounts appear in all five categories and support Chat and Work; other categories can try discovery or manually added model IDs, with access determined by real service responses. Install and authorize each CLI separately. Tool calls retain the existing approval flow.
- **Protocols and reliability.** Add OpenAI Responses and native Gemini chat, catalogs, and work tools. Fix shared-account additions/removals and proxy sync, asynchronous saves overwriting newer drafts, abnormal stream completion being treated as success, and stopped previews starting playback after a delayed save.
- **Setup and languages.** Adapt first-run setup to provider and model dialogs, including cancellation, retesting, and saving. Update interface and error resources in all 13 languages.
- **Cloud sync setup.** Choose a provider by logo before entering its connection details. Each provider includes instructions for the required fields. Cloud credentials, GitHub tokens, and mail authorization codes can be shown or hidden.
- **Interface refinements.** Align model catalogs and connection forms, and give the three CLI sign-in dialogs a consistent layout. Test each image model individually and see results centered in the card. The provider highlight follows the selection. Companion size and greeting volume use compact slider rows, and the greeting bubble shares Quick Chat's pointer shape. The main window has a one-pixel outline that follows the theme.

## 1.0.11-dev.1 · Development notes

- Add categorized @ references and inline clarification questions to Windows Work conversations while retaining input focus and unsent drafts.
- Read GitHub repository directories and files at a pinned commit, and show verification results and follow-up actions in work completion cards.
- Refine Extensions headings and the Work prompt entry, correct cloud-sync write-failure feedback, and update localization and regression checks.

## [1.0.10](https://github.com/Eason4869/deskpet/releases/tag/v1.0.10) · Production release

- **Cloud settings sync.** Open General → Data management → Cloud sync to connect Nextcloud, Nutstore, generic WebDAV, AWS S3, or Cloudflare R2. Endpoints that pass the conditional-write test can sync appearance, companion settings, and model choices manually or automatically in both directions. Resolve conflicting settings individually. Chat history, files, credentials, and device permissions stay on each device.
- **Windows plugins.** Install a plugin from a folder, ZIP, or AI draft in Extensions → Plugins, or ask the Work agent to prepare a draft in a conversation. Preview it and confirm installation. Plugins can provide composer decorations, slash commands, delivery card actions, and settings. Plugin dialog actions and the sample companion's placement have been adjusted.
- **Windows working folders.** A project can have multiple folders and a primary folder. Edit folders from the project menu or picker, and use the conversation's Working folder action to change only that conversation. Fixed default folder creation for Work conversations without a project and recovery of older folders after the installation directory is renamed.
- **Codex subscription.** Switch an existing Windows Work conversation to an authorized model while keeping its local history. A new thread carries completed exchanges forward, and an existing thread resumes directly. Sign-in can use .NET's default system proxy.
- **Interface and maintenance.** Fixed Quick Chat expansion after a restart and a flash before expansion. Restored all six scheduled-task template icons and constrained gallery prompt previews. Cache cleanup can reclaim rebuildable skill indexes, leftover voice files, and retired built-in assets.
- **Windows setup and builds.** Added a thin outline to the installer and uninstaller. The release pipeline supports Authenticode signing. Work agent PowerShell commands and background tasks retain execution checks for unsigned scripts downloaded from the internet.

Apple Silicon and Intel macOS preview packages accompany this release.

## 1.0.10-dev.3 · Development preview

- Added settings sync under General → Data management with WebDAV and S3-compatible connection tests, automatic sync, and conflict resolution. Credentials, chat history, and work permissions stay on each device.
- Clear Cache now covers rebuildable skill discovery indexes, leftover voice files, and verified obsolete built-in assets.
- Reorganized plugin management, local installation, and AI draft actions. The source view opens with the package files visible. The sample companion leaves space for the settings button and keeps the work bar in place.
- The Windows Work agent can create a plugin draft from a conversation and open it for review and installation confirmation.
- Fixed opening a previously maximized full conversation from Quick Chat after restart.
- Fixed starting Work conversations without a project after renaming the installation folder. Existing conversations can reconnect to their relocated dated workspace folders.
- Projects can store multiple working folders and designate a primary folder. Work conversations can edit their own folder from the sidebar or composer.

## 1.0.10-dev.2 · Development preview

- Fixed switching an existing Windows Work conversation to an authorized Codex subscription model. The model picker keeps the conversation and its local history. You can switch back before the first Codex request. An established Codex thread stays bound to its original account and project.
- A new Codex thread carries over completed exchanges, historical text attachments, and the names of older images and other files. When the target model has limited space, DeskPet shortens the history locally, keeping the beginning and end of messages where possible and prioritizing the current request and its attachments. Resuming an existing Codex thread continues without replaying its history.
- Codex sign-in now uses .NET default proxy selection in system mode, removing a redundant system-proxy lookup while preserving manual proxy, direct connections, and request limits.
- Added a thin rounded outline to the installation and uninstallation wizards to distinguish them from light backgrounds.
- Windows Agent foreground commands and background jobs use RemoteSigned to retain execution checks for unsigned PowerShell scripts marked as downloaded from the Internet, without changing system execution policy.
- Windows release builds support Authenticode publisher signing for the app, updater, installer, and uninstaller. Signed builds verify the publisher and timestamp before assets are packaged and published.

## 1.0.10-dev.1 · Development preview

- On Windows, open Extensions → Plugins to preview and manage plugins from local folders, ZIP files, or AI drafts.
- The bundled peeking companion starts disabled. Enable it to show the companion behind the upper-right corner of the Work composer.
- Plugins can add slash commands, delivery card actions, and settings. Confirm an action to run its preset with the native Work agent and the declared read-only tools.
- Fixed a flash of the full conversation window before the Quick Chat expansion animation.

## [1.0.9](https://github.com/Eason4869/deskpet/tree/v1.0.9) · Stable tag

Includes the changes from 1.0.9-dev.1 through dev.3. The new Work mode and subscription features below primarily target Windows; macOS continues with Apple Silicon and Intel preview packages.

- **ChatGPT subscription models:** Add Codex in model settings, authorize in the browser, and configure a proxy. Chat, Quick Chat, and Work can select authorized models. Removing a provider or model selects a remaining configuration or asks you to choose a model. Voice and image generation remain separately configured.
- **Work tasks and delivery:** Compact task markers provide context navigation, hover previews, and subtle motion driven by system playback. Review interrupted operations individually and inspect file changes, validation, and pending work in delivery cards. Context usage prefers service-reported data, and tasks without a project receive their own workspace directory.
- **Local development and app interaction:** Within approved permissions, agents can write project files, build apps, run commands and Git operations, and inspect target-app snapshots and control trees. Agents can create local automation for low-latency tasks without enabling pet screen observation. Conversation approvals apply only to the current conversation and project; entire-desktop snapshots and each sent email still require individual approval.
- **GitHub and mailboxes:** Connect GitHub through Credential Manager, CLI, or an access token. Gmail supports browser OAuth, while QQ Mail and NetEase personal mail use client authorization codes. Work conversations can search and read all three mailbox types, and send after enabling sending and reviewing each email.
- **Discover Skills:** Choose Composio, Baoyu Skills, myclaude, Anthropic, or a custom repository, with search, previews, independent refresh, and an optional HTTP proxy. GitHub archive loading, gateway fallbacks, and moved repository handling are improved.
- **Windows and installation:** Hover previews use fine borders and light shadows. Task preview flicker and Workspace wheel scrolling are fixed. The installer cycles companions automatically, adds button feedback, offers to close the running app during upgrades, and confirms before uninstalling. Close highlights, icon alignment, completion checkbox hit areas, and settings artwork placement are corrected.

## 1.0.9-dev.3 · Development preview

- In Windows Work mode, an approved playtest attempts an initial target-window snapshot. The agent can take fresh snapshots and inspect the control tree without enabling pet screen observation. An entire-desktop snapshot is sent to the current model after one-time confirmation.
- For tasks that need low-latency feedback, Work agents can create local automation for the current project, run it with approval, and report the observed result.
- The mouse wheel scrolls the right-side Workspace panel from its title, content, and padding.
- Work approvals can allow later requests in the current conversation and project until DeskPet exits. Entire-desktop snapshots and sent emails still require individual approval.
- The Windows GitHub integration offers Git Credential Manager, GitHub CLI, and personal access tokens, with installation options for missing tools.
- Gmail supports browser authorization and importing a Google desktop app OAuth configuration. New QQ Mail and NetEase personal mail apps connect with client authorization codes.
- Sending can be enabled independently for each mailbox. Each email requires a review of its recipients, message, and attachments before submission. Connections and sending preferences persist locally.
- Windows Work conversations can search connected mailboxes, read plain-text messages, and request user review before sending. This works with API models and Codex subscriptions.
- Work tool calls on GPT‑6.2 Sol and Astra use Responses with the official OpenAI API. Gmail authorization errors identify whether token exchange or account profile lookup failed.
- Discover Skills offers Composio, baoyu-skills, myclaude, and Anthropic presets alongside custom repositories. Refresh, search, and preview each repository individually. Large catalogs use a commit archive, Raw gateway failures fall back to official GitHub downloads, and renamed repositories can follow GitHub's redirects.
- Discover Skills has an independent HTTP proxy setting. It defaults to off, starts with `http://127.0.0.1:7890`, and remembers the configured address.
- Fixed Codex subscription snapshot routing and a journal check that incorrectly prevented writing project files during an active turn.
- Installer companions rotate automatically with a crossfade, and the indicator dots show progress.
- Installer window controls, setup actions, and completion buttons show a hand cursor and distinct hover and pressed states.
- The main window, quick chat, installer, and uninstaller show a centered white X on red when hovered. Dialogs and sidebar tabs keep their usual highlight.
- Installer completion options toggle when you click the checkbox itself. Settings artwork moves above the footer to keep Save, Restore, and Uninstall clear.
- The uninstall wizard asks for confirmation before removing program files after it opens from the app.
- When DeskPet is running, Setup can ask it to close normally and then continue after confirmation.
- The model picker falls back to an available configuration or asks you to choose after a removal. Quick chat supports ChatGPT subscription models.

## 1.0.9-dev.2 · Development preview

- On Windows, Work conversations show compact markers for tasks with available context at the left edge of the transcript. Click a marker to jump to the original request or hover to preview the result and available action.
- Idle markers pulse out of phase in response to system playback. Reduced motion uses static markers and immediate navigation.
- The composer shows context usage for the selected model and uses API or Codex usage when reported. Windows hover hints and previews have fine outlines and soft shadows.

## 1.0.9-dev.1 · Development preview

- Windows work conversations show task status and the next action above the composer, including approval, questions, recovery, and delivery.
- Review unresolved operations individually and resume the original task. Delivery cards contain changes, validation, pending work, and output files. Verified checks can become project facts.
- The Windows text provider picker includes Codex with a ChatGPT subscription for Chat and Work. Authorize in the system browser and use system, manual HTTP, or direct network settings for app requests.
- New unassigned work conversations create a date-named folder on first submission. Click No project to open the conversation's folder.

## [1.0.8](https://github.com/Eason4869/deskpet/releases/tag/v1.0.8) · Production release

### Transitions and windows

- Flow, Ripple, Refraction, and Zipper reverse from the current frame when you switch back mid-transition. Avatar Ripple and Zipper Entrance continue from the current frame when you choose another companion. Theme reversals also work with Follow System.
- Theme and companion transitions keep playing while you scroll, switch conversations, edit or send messages, or resize the window. Revealed areas reflect your actions immediately.
- Quick Chat on Windows has a continuous rounded outline and pointer, with a clearer border in dark mode. It expands into Full Chat; windows briefly fade in and out when opened or closed separately.
- Full Chat on Windows remembers its size and maximized state. Its minimum size is 520 × 560 logical pixels, and older saved sizes below that limit are corrected on reopening.
- Update notes open on top of other windows and can be moved by dragging the header.

### Companion Home and settings

- Companion Home cards rise into view in sequence on Windows and macOS, taking about 0.35 seconds each. Once the relationship card settles, its ring draws clockwise to the current progress at 306° per second.
- Relationship stages appear from left to right. Points earned today, active days together, and days since meeting follow with staggered entrances. Journey entries grow downward in time with the keepsake cards and run from oldest to newest.
- Companion Home shows its final state immediately when reduced motion is enabled. Leaving or rebuilding the page clears animations so controls cannot remain hidden.
- Windows appearance settings include an artwork opacity slider, with a live preview in the lower-right corner of Chat and Settings. Artwork opacity, theme transition volume, and operation sound volume default to 50%; saved values carry over.
- Dropdowns match the original light and dark palettes and rounded corners. Short choices and volume or opacity sliders use labels on the left and controls on the right. The companion avatar in Settings has a rounded-square backdrop.
- The Windows usage heatmap reveals cells from bottom left to top right, and analysis bars grow upward to their values.

### Work and connections

- The Windows Work agent can use `git_push` with the project's GitHub `origin`. Its approval prompt shows the branch and commit. GitHub CLI, fine-grained PATs, and an optional HTTP proxy are supported.
- The Windows Workspace pane can pause, resume, edit, and delete a goal, with pause state saved per conversation. Queued requests and checkpoints cannot resume a goal invalidated by an edit or deletion.
- Windows GitHub and Gmail cards have a right-aligned Manage button. Their rounded dialogs adapt to light and dark themes and show connection status, authorization details, and account links. Gmail web sign-in is available independently.
- Fixed stale requests overriding a newer companion choice, along with transitions being interrupted or skipped by automatic scrolling or settings saves.

## 1.0.8-dev.3 · Development preview

- Full Chat on Windows has a minimum size of 520 × 560 logical pixels. Previously saved sizes below that limit are corrected when reopening.
- Dropdowns match the light and dark palettes and rounded corners. Short choices such as image generation concurrency and the operation sound slider line up with the theme transition controls.
- Companion artwork opacity, theme transition volume, and operation sound volume default to 50%. Saved values carry over.

## 1.0.8-dev.2 · Development preview

- Flow, Ripple, Refraction, and Zipper can reverse smoothly from the current frame when you switch back mid-transition. Selecting the active theme keeps the animation going. Follow System also supports reversals.
- Avatar Ripple and Zipper Entrance continue from the current frame when you select another companion. An animation already under way keeps playing while the next companion loads.
- Theme and companion animations keep playing as you scroll, switch conversations, edit or send messages, or resize the window. Revealed areas update immediately.
- The Windows quick chat bubble now has one continuous outline around its rounded corners and pointer, with a more visible border in dark mode.
- Quick Chat on Windows expands from its screen position into Full Chat. Chat windows briefly fade in and out when opened or closed on their own. Full Chat remembers its size and maximized state.
- Adjust companion artwork opacity in Windows appearance settings. It defaults to 30%, with a live preview in the lower-right corner of Settings and Chat. The companion avatar in Settings has a rounded-square backdrop.
- Companion Home cards rise into place on Windows, and the relationship ring draws clockwise to the current progress.
- The Windows usage heatmap reveals cells from bottom left to top right, and analysis bars grow up from the baseline.

## 1.0.8-dev.1 · Development preview

- The Windows Work agent can use `git_push` to push to the project's GitHub `origin`. The approval prompt shows the branch and commit. GitHub CLI, fine-grained PATs, and an optional HTTP proxy are supported.
- The Workspace pane on Windows can pause, resume, edit, and delete a goal. Pause state is saved per conversation. Queued requests and checkpoints cannot resume a goal invalidated by an edit or deletion.
- The GitHub and Gmail cards on Windows have a right-aligned Manage button. Their rounded dialogs adapt to light and dark themes and provide connection status, sign-in options, and account management. Gmail web sign-in is available independently of in-app OAuth configuration.
- Fixed stale requests overriding a newer companion selection and transitions being cut short or skipped when the chat scrolls automatically or settings are being saved.

## [1.0.7](https://github.com/Eason4869/deskpet/releases/tag/v1.0.7) · Production release

### Appearance and settings

- Switch directly between light and dark in the main chat window on Windows and macOS. The slider moves with your selection. Use the separate monitor button to follow the system, including animated transitions when the system appearance changes.
- Choose Flow, Ripple, Refraction, or Zipper in Appearance settings. Random is the default, and you can turn transitions off. Each animation has a synchronized sound, with a real recording for Zipper. Sounds are off by default and have a separate volume control.
- Settings content adapts to the window width, with switches, the animation picker, and volume aligned on the right. Added missing translations in settings, web search, and the setup guide.
- The theme preview frame fits its three cards. Theme, companion, speech, and size sliders use round thumbs and show their values while dragging in either theme.

### Companions

- The main chat window on Windows and macOS can reveal the next companion with an avatar ripple or a zipper effect once the companion is ready. Choose a companion from the avatar menu. The zipper pulls straight down while the opened edges roll outward.
- Choose Off, Avatar ripple, Zipper reveal, or Random in the partner settings. The choice applies immediately, defaults to Avatar ripple, and respects the system's reduced-motion setting.
- Guga's desktop width and height are each 10% smaller at the selected companion size.

### Scheduled tasks

- Create local scheduled tasks from chat or a form on Windows and macOS. The task page opens to six illustrated templates. Return to them from a draft or the details of a saved task.

### Work and connections

- The Windows work summary groups Git changes, plans, goals, and subagents. Completed subagents stay available, with details in the right pane. Approval prompts and questions appear above the composer.
- Closing a Windows side-chat tab stops its pending requests. Reopen it from the owning conversation's work summary to keep its title, messages, and unsent draft.
- In Windows Work conversations, use `+` or `@` to set a goal or start a plan. Confirm to leave plan mode and execute the selected plan.
- On Windows, connect through your existing GitHub CLI login or open device authorization from DeskPet. Fine-grained personal access tokens remain available. With workspace approvals, the agent can create repositories, commit selected files, push branches, and open pull requests. New repositories default to private.
- The Windows Plugins page adds read-only Gmail access. One-click authorization depends on DeskPet's Google OAuth configuration and approval.

Upgrading from 1.0.5 also brings the post-update release notes, work task recovery, and uninstall wizard improvements listed under the 1.0.6 source tag below.

## 1.0.6-dev.6 · Development preview

**Source tag [v1.0.6-dev.6](https://github.com/Eason4869/deskpet/tree/v1.0.6-dev.6).**

- On Windows and macOS, select the sun or moon in the main chat window to switch directly between light and dark with a sliding thumb. Select the adjacent monitor to follow the system theme. Appearance settings keep all three theme previews. Window transitions default to Random, with Off, Flow, Ripple, Refraction, and Zipper also available.
- Each theme animation has its own synchronized sound. Zipper uses a recording of a real zipper. Sounds are off by default and have a separate volume control.
- Settings pages use narrower, responsive content beneath the existing headings and tabs. Switches align to the right. The animation and volume controls line up with the language selector.
- Localizes text that appeared in English in settings, web search, and the setup guide.
- Scheduled tasks opens to six colorful template tiles by default. Drafts and saved task details both have a Back button, and the sidebar selection has rounded corners.

## 1.0.6-dev.5 · Development preview

- Windows and macOS add scheduled tasks. Approval and question prompts now align above the composer.
- The Windows workspace summary scrolls over its content, hides empty sections, and shows Git changes, plans, and goals separately. Completed subagents stay listed and open in the right-hand pane.
- In Windows Work mode, use `+` or `@` to enable per-conversation goal or plan mode. Once a plan is ready, confirm to exit plan mode and execute the approved plan.
- The Windows Plugins page adds GitHub and Gmail integrations with app icons. The workspace supports Git commits, pushes, and pull requests. Gmail uses read-only access. One-click authorization requires the official DeskPet Google OAuth configuration and Google verification.

## 1.0.6 · Production release

**Available as the [v1.0.6 source tag](https://github.com/Eason4869/deskpet/tree/v1.0.6). The next packaged stable release is 1.0.7.**

- A scrollable release notes dialog opens the first time DeskPet starts after an upgrade. Stable and development preview builds show their own release notes. When the previous version is known, the dialog includes the relevant versions skipped during the upgrade. Chinese and English notes are bundled for offline reading.
- The Windows work summary shows net file changes, side chats for the current conversation, subagent status and sources. Open a diff, switch or create a side chat, browse sent attachments and reply links, or add an attachment from the summary.
- After the first completed side-chat reply, the configured chat model generates a title for the tab and work summary.
- The work summary detects the GitHub repository and current branch from the project's Git checkout. Specify a repository for the project and open it from the summary.
- The Windows work agent stores execution logs per task and migrates older logs automatically. It tracks completion, failure, cancellation and restart interruption separately, preserves confirmed results when a task resumes, and prompts for review when an outcome is uncertain.
- The work task panel shows model request counts and recorded token usage, with controls to stop or resume a task.
- Work agent reply fragments, tool progress and result summaries are saved as encrypted events. Reopening an interrupted conversation restores those details and marks the turn as incomplete in Windows and macOS. Replay makes no model or tool calls.
- The Windows uninstaller shows progress and a dedicated completion page. It keeps application data by default and offers to remove settings, chat history and remaining files from the current installation after uninstalling.

## [1.0.6-dev.3](https://github.com/Eason4869/deskpet/releases/tag/v1.0.6-dev.3) · Development preview

- The Windows uninstall wizard uses the installer’s branding and companion artwork, with a progress view and a dedicated completion page.
- The completion page keeps application data by default and lets you remove settings, chat history, and app files stored in the current installation.

## 1.0.6-dev.2 · Development preview

**Updated on 2026-11-24 (Asia/Shanghai)**

- The work agent saves visible reply fragments, tool progress, and result summaries as ordered, encrypted events.
- Reopening an interrupted work conversation restores saved content and marks it as incomplete in the WPF and Avalonia chat views. Local replay makes zero model or tool calls.

## 1.0.6-dev.1 · Development preview

- The Windows work agent stores execution records by task. Existing journals migrate automatically, completed records no longer block new tasks, and uncertain outcomes prompt for review.
- Work sessions keep distinct outcomes for completion, failure, cancellation, and interruption. Resuming a task preserves confirmed results.
- The work task panel shows model request counts and recorded token usage, with controls to stop or continue a task.

## [1.0.5](https://github.com/Eason4869/deskpet/releases/tag/v1.0.5) · Production release

- Read selected ranges of text, CSV/TSV, XLS/XLSX, DOC/DOCX, PDF, and PPTX in chat. Spreadsheet views show raw values, display formats, formulas, and saved results. Legacy DOC and XLS files open without Office.
- Browse and read ZIP/TAR.GZ entries or run read-only queries against standalone SQLite files. Export a consistent standalone copy of active WAL databases before opening them.
- Inspect MP3, WAV, and MP4 metadata and extract MP4 frames. Text recognition in images and scanned PDFs depends on system OCR and installed languages.
- Preview and send from the same private attachment snapshot. Export original files from sent messages. Model requests contain the selected content and its attachment identifier.
- Remove individual text models from their rows in Windows model configuration, then save the changes.
- Improve Windows installer startup, progress animation, and reinstalls. Installed companions switch using local resources first. Upgrades restore the selected companion and check its assets in the background. Ebao’s regular actions work offline.
- Use one sound toggle for task notifications and companion appear, switch, and hide cues, with a separate volume control for companion sounds.

## [1.0.5-dev.1](https://github.com/Eason4869/deskpet/releases/tag/v1.0.5-dev.1) · Development preview

- Read selected ranges of text, CSV/TSV, XLS/XLSX, DOC/DOCX, PDF, and PPTX attachments. Fixed duplicate final rows in XLSX. Spreadsheet reads distinguish values, display formats, formulas, and saved results. Legacy DOC and XLS can be read without Office.
- Browse ZIP and TAR.GZ entries and run read-only queries against standalone SQLite files. Export a consistent standalone copy before opening an active WAL database.
- Inspect MP3, WAV, and MP4 metadata and extract MP4 frames. Image and scanned PDF OCR depend on available system languages and recognition capabilities. The Windows decoder returns the frame nearest the requested time.
- Private attachment snapshots support range preview, model submission, and original-file export. Requests contain the selected content and an attachment identifier.

## [1.0.4-dev.2](https://github.com/Eason4869/deskpet/releases/tag/v1.0.4-dev.2) · Development preview

- Store Windows installer artwork in separate compression blocks to avoid repeatedly decompressing the application payload before showing the wizard. Preserve the existing UI, five character illustrations, manual selection, and automatic carousel.
- Animate the active installation ring while pending steps remain static; stop updating the ring on the completion page.

## [1.0.4-dev.1](https://github.com/Eason4869/deskpet/releases/tag/v1.0.4-dev.1) · Development preview

- The Windows installer uses a light two-column layout and five companion portraits. Reinstalls keep an editable location with browse and reset actions. Desktop and login-startup choices apply on Finish while preserving custom entries and silent-update behavior.
- Switch installed companions from local resources first. A passive bubble reports installation or repair, supports cancellation and retry, and keeps the current companion while work is busy.
- Restore the last selected companion after an app upgrade, then silently check only that companion for compatible material updates. All current regular Ebao actions are included for offline use. Selecting Ebao silently prepares remaining holiday outfits; offline failure keeps it usable. Existing complete sources and owned outfits retain their whole generation until a complete replacement can safely switch.
- Load and reuse companion images on demand, verify material in the background, and retire unused old packages while protecting active readers and the latest usable version.
- One sound toggle controls task notifications and companion appear, switch and hide cues. Companion cues retain their own volume and three previews, respecting quiet mode and occupied speech audio.
- This is a development preview. Production release 1.0.3 remains Latest.

## [1.0.3](https://github.com/Eason4869/deskpet/releases/tag/v1.0.3) · Production release

- Release the key visibility controls and Windows image-card layout improvements from 1.0.3-dev.1.
- Mask credentials when switching between macOS providers that share the same key.
- Restore accessible names for masked and revealed Windows web-search key fields, including live language changes.
- Add regression coverage for shared-key provider switches and Windows accessible names.

## [1.0.3-dev.1](https://github.com/Eason4869/deskpet/releases/tag/v1.0.3-dev.1) · Development preview

**Release date: 2026-11-06 (Asia/Shanghai)**

- Build on production release 1.0.2 with eye buttons for masked model, voice, image, web-search, messaging and MCP credentials. Keys start hidden, remain editable while revealed, and return to a hidden state when switching providers or leaving a page. Existing save behavior is retained.
- Fix Windows web-search API keys losing their input border when revealed. The border remains after focus moves elsewhere, with theme colors and busy-state disabling preserved.
- Reorganize Windows image-test and conversation image-card actions: a full-width primary Preview button, equal-width Save as and Copy image buttons, a separate folder action, and a divider before image details. Long labels wrap inside narrow cards.
- Add show/hide tooltips and accessible names in all thirteen languages. Update both READMEs with preview downloads, current production links and usage instructions.
- Publish on the Preview channel without replacing production release 1.0.2 as Latest. App, installer and update packages retain the full `1.0.3-dev.1` identity.

## [1.0.2](https://github.com/Eason4869/deskpet/releases/tag/v1.0.2) · Production release

- Include the web search, settings layout, guidance and conversation link-opening improvements from dev.1 and dev.2.
- Align in-app dialogs with a borderless rounded style and compact cache maintenance layout. Center review dialogs over the actual operation window, use the real review window for the guide exercise, and keep actions accessible in small windows.
- Replace tray reminders with consistent passive cards. Add four gentle marimba cues for completion, review, permission and failure, with a separate preference, volume control and immediate DND cancellation without replay afterward.
- Rename the proactive-greeting option and add automatic reading. When global read-aloud is enabled, preset, AI and automatic screen-aware greetings can speak while yielding to other speech, recording and DND.

## 1.0.2-dev.2 · Development preview

- Fix Windows web-source citations at the bottom of long replies jumping to the top instead of opening the page, while preserving automatic scrolling when extending a text selection to the document end.
- Open conversation web links in embedded browser tool tabs by default, including named links, bare URLs, quotes, tables and source lists. Quick chat opens the browser tools in the full chat window; temporary side chat uses its owning window's tools.
- Retain right-click actions for the external browser and copying link addresses, along with image previews. Narrow windows keep the existing full-tab layout.
- Update both READMEs with the source version, web search instructions and link-opening behavior.

## 1.0.2-dev.1 · Development preview

- Fix duplicate `@` and `/` menus when quick chat expands into a full conversation.
- Add native web search and ten external search providers across conversation, quick chat and work mode, plus one custom endpoint with a compatible API format and separate encrypted credentials.
- Reorganize settings while retaining primary navigation, remove the duplicate skills entry, align disclosure controls, and show instruction and capability details directly.
- Shorten setup guidance, correct moved targets and plugin navigation, and preserve progress and verification evidence.

## [1.0.1](https://github.com/Eason4869/deskpet/releases/tag/v1.0.1) · Production release

- Allow custom work and chat sections to be deleted, moving their contents to the default section while preserving records and workspace files. Default sections are retained.
- Use consistent in-app confirmation and error dialogs for section and project deletion, with Cancel focused by default and support for themes and live language changes.
- Roll back section or project membership when deletion cannot be saved, preserving existing data.

## [1.0.0](https://github.com/Eason4869/deskpet/releases/tag/v1.0.0) · First production release

**Release date: 2026-11-03 (Asia/Shanghai)**

DeskPet enters its 1.x production release line. This version brings companion interactions, personal conversations, project work, images, voice and messaging channels into one application, with changes to reply text, conversation-owned tools and temporary side chat. Windows has production installer and portable packages. macOS continues as a platform preview with a separate interface.

### Five companions and everyday interactions

- Ebao, Dafeiyu, Marfu, Xiaobei and Guga retain separate ordinary-chat history, personality, voice preferences and relationship records.
- Drag, pet, feed, nap, use signature actions, wander and follow the pointer. Basic interactions require no model service and remain available while working or waiting for replies.
- Complete official packs include default artwork and ten holiday outfits. Wardrobes, relationship growth, holiday albums and custom ZIP packs are supported. Ebao supports offline startup; other companions download on demand. Material versions are independent of application versions.

### Conversations and project work

- Quick chat, ordinary chat and project work manage separate context, with sections, ordering, pinning, archiving, draft recovery and reading-position retention.
- Windows includes a native file Agent for reading, searching, creating and editing files, with native tool calling, execution records, net file changes, backup restoration, tasks and read-only subtasks.
- Markdown input, image/file attachments, queues, steering, model capabilities and context settings support ongoing work.
- Plan mode, three permission levels, independent review and Windows AppContainer terminal isolation control work access. The Agent terminal is off by default. Ask for approval / Approve for me still require individual human approval for commands. MCP and GitHub writes retain separate confirmation.

### Conversation and tool improvements in this release

- **Preserved public progress:** explanations addressed to the user stay in the reply body. Later tool calls no longer move displayed text into the thinking section, so final results can be read alongside preceding progress.
- **Correct empty-composer height:** adding an image no longer expands an empty editor. Typing or clearing text keeps its height stable. The background character sits above the composer, preserving input and reading space.
- **Improved Open with:** file menus list applicable Windows applications and offer the system application picker.
- **Dedicated messaging icon:** the settings entry is distinct from other features, making platform connections easier to find.
- **Tools retained per conversation:** right-side tabs, page content, selection, hidden state and layout belong to their main conversation and restore when switching within the current window. Closing a tab releases its tool; closing the window releases its instances. Persistence across application restarts is not promised.
- **Side chat inherits main context:** each request reads the owning main conversation's public history alongside its independent temporary messages. Switching to another main conversation does not change ownership. When a valid project is bound and the model supports tools, side chat may inspect that project through read-only tools, without file edits or command execution.
- **Side-chat entry and cancellation:** open from the main composer's `/` menu, window menu or tool tabs. Model/project settings are captured on opening. Its separate history is not saved, and closing its tab cancels its own request.

### Images, voice, messaging and extensions

- Image services, reference-based generation, gallery and task center offer progress, cancellation, explicit retry, favorites, filtering, batch original export and a recycle bin. Agent replies can return images directly.
- Dictation, Windows system speech, cloud speech and Gemini Live use independently configured services.
- Greetings can use local presets or AI. Optional desktop observation requires confirmation of capture scope and receiving services; Windows supports application or full-desktop capture. Observation is off by default, without guaranteed automatic sensitive-content redaction.
- QQ, WeChat, Feishu, DingTalk and WeCom use local outbound connections, separate remote text context and optional access restrictions. Remote users receive no Agent tools.
- Skills support repository discovery and ZIP/local import; MCP has connection management. Text usage distinguishes actual, estimated, unknown and zero values and does not replace provider billing.
- Light, dark and system themes, plus thirteen interface languages, switch immediately after settings are saved.

### Documentation and updates

- Chinese and English READMEs are rewritten with fresh screenshots from this version's isolated preview. They show all five companions, new conversations, project work, temporary side chat, model settings and messaging. All screenshot content is demonstration data, without personal chats or real model names.
- Platform requirements, quick start, model costs, work permissions, local data, configuration, development and license references are covered. Windows capabilities do not imply Mac parity.
- The current changelog starts with the first production release. Complete earlier records move to detailed development logs, retaining original versions, dates, release states and historical notes.
- Windows updates still verify assets and wait for tasks, drafts and data to be safely saved. Existing `data` is retained; downgrades are unsupported. Exit the app and back up the full data directory before migration or upgrade.

### Current limits

- Model, voice and image calls use the user's own services and credentials. Multi-turn work and auxiliary features may incur additional charges. Model visibility does not establish compatibility or account access.
- Messaging currently supports text. QR generation and automated UI checks do not establish real-account authorization or successful inbound/outbound messaging.
- Windows UI changes do not establish Mac parity. macOS previews are ad-hoc signed without Developer ID signing or notarization. Real Mac audio, screen permissions and multi-display behavior still require hardware acceptance testing.
- Windows packages are currently not code-signed. Generated translations have resource checks but not native-speaker review.
- The embedded browser has no download support. MCP HTTP currently supports a JSON subset, not SSE. Temporary side-chat history is not saved; conversation tool states restore only within the current window.

Downloads and usage: [1.0.0 release](https://github.com/Eason4869/deskpet/releases/tag/v1.0.0) · [README](README.en.md) · [installation and backup](docs/installation.md) · [image generation guide](docs/image-generation.md).

---

See the [historical development log](https://github.com/Eason4869/deskpet/blob/v1.0.12/docs/development-log.en.md) in the 1.0.12 source snapshot.
