[简体中文](README.md) · [English](README.en.md)

# DeskPet · 桌面伙伴

DeskPet 把一位会动、会回应的伙伴放在你的桌面上。你可以摸摸它、换件衣服，也可以和它聊天、语音通话、生成图片，或在工作区里让 AI 帮你处理本机项目。

[下载正式版](https://github.com/Eason4869/deskpet/releases/latest) · [查看开发预览](https://github.com/Eason4869/deskpet/releases) · [快速开始](#快速开始) · [更新日志](CHANGELOG.md) · [反馈问题](https://github.com/Eason4869/deskpet/issues)

## 下载与安装

首次使用推荐从 **GitHub Releases → Assets** 下载正式版。想试用已公开的开发预览，可在发布列表里找标有 **Pre-release** 的版本。macOS 安装包目前均为平台预览，下载时请核对功能说明和芯片架构。

| 系统 | 下载哪个文件 | 怎么打开 |
| --- | --- | --- |
| Windows 10 / 11 x64，需 .NET Framework 4.8 或更高 | 安装版 **DeskPet-Windows-Setup-版本.exe**，便携版 **DeskPet-Windows-版本.zip** | 安装版运行向导即可，默认安装到当前用户目录。便携版完整解压后运行 **桌面伙伴.exe**。 |
| macOS 14 或更高 | Apple Silicon 选 **arm64-preview**，Intel 选 **x86_64-preview**。提供 DMG 和 ZIP。 | 打开 DMG 或解压 ZIP，把 **DeskPet.app** 拖到「应用程序」。预览包使用临时签名，未经 Developer ID 签名及 Apple 公证。 |

[安装、升级、备份与卸载](docs/installation.md) · [发布包命名和 SHA256 校验](docs/release-naming.md)

## 快速开始

1. **先和伙伴打个招呼。** 拖动伙伴可以换位置，单击头部可以抚摸，按鼠标中键打开动作轮盘。普通桌面互动可以离线使用。
2. **选一位喜欢的伙伴。** 初次启动默认是 E包。其余官方伙伴首次选择时下载，安装后可离线使用。用主窗口的头像菜单切换伙伴，在衣柜查看节日衣装。
3. **接入模型，发第一条消息。** 打开 **设置 → 配置引导**。以 Windows 的 API 服务为例，进入 **模型配置 → 对话模型 → 添加服务商**，填入地址、协议和 API Key，获取或手动添加模型，设为当前并保存。双击伙伴打开快速对话，右键菜单可以打开主窗口。订阅接入和不同协议的配置见[配置引导](docs/configuration-guide.md)。
4. **试试工作模式。** 在 Windows 主窗口切到 **工作**，选择或新建项目、绑定本机目录，再选择支持工具调用的模型。可以先用计划模式梳理任务，核对目录和权限后再执行。[工作流程与权限](docs/agent-workflows.md)

## 桌面伙伴与外观

| E包 | 大肥鱼 | 马尔芙 | 小贝 | 咕嘎 |
| :---: | :---: | :---: | :---: | :---: |
| <img src="previews/release-1.0.0/companion-e-bao.png" width="170" alt="E包"> | <img src="previews/release-1.0.0/companion-dafeiyu.png" width="170" alt="大肥鱼"> | <img src="previews/release-1.0.0/companion-marfu.png" width="170" alt="马尔芙"> | <img src="previews/release-1.0.0/companion-xiaobei.png" width="170" alt="小贝"> | <img src="previews/release-1.0.0/companion-gugugaga.png" width="170" alt="咕嘎"> |

每位伙伴都有独立的普通聊天、人格、音色和关系记录。工作项目和工作提示词可以跨伙伴使用。官方伙伴各有默认外观和十套节日衣装，也支持导入自制角色包。

<details>
<summary>查看五位伙伴的跑动预览</summary>

| E包 | 大肥鱼 | 马尔芙 | 小贝 | 咕嘎 |
| :---: | :---: | :---: | :---: | :---: |
| <img src="previews/ebao-running.gif" width="130" alt="E包跑动"> | <img src="previews/dafeiyu-running.gif" width="130" alt="大肥鱼跑动"> | <img src="previews/marfu-running.gif" width="130" alt="马尔芙跑动"> | <img src="previews/xiaobei-running.gif" width="130" alt="小贝跑动"> | <img src="previews/gugugaga-running.gif" width="130" alt="咕嘎向右跑动"> |

</details>

### 主题与角色切换

在主聊天窗口点太阳或月亮切换主题，点显示器恢复跟随系统。**设置 → 通用 → 外观与交互** 中可以选择流水、涟漪、折光或拉链等动效。主题音效可独立开启和调整。

![Windows 主聊天窗口的四种亮暗主题切换动效](previews/release-1.0.11/theme-switch-effects.gif)

动图在浅色和深色之间交替切换，依次演示 **流水 → 涟漪 → 折光 → 拉链**。

切换伙伴时，可以在 **设置 → 伙伴 → 伙伴与人格** 选择头像涟漪、拉链开场、随机或关闭。伙伴主页可以查看关系进度和相伴历程。

![Windows 主聊天窗口的伙伴切换演示，包含头像涟漪和拉链开场](previews/release-1.0.7/companion-transition.gif)

[日常互动](docs/daily-use.md) · [角色包](docs/character-packs.md) · [节日衣装](docs/holiday-outfits.md) · [关系与纪念册](docs/companion-relationship/user-guide.md)

## 聊天、模型与语音

- **会话管理。** 个人对话支持搜索、置顶、归档和跨项目移动。输入框支持 Markdown、图片和文件附件。默认 **Enter** 发送，**Shift + Enter** 换行。
- **模型配置。** 对话、识别、朗读、Live 和生图可分别选择模型。对话支持 OpenAI Chat Completions、Responses、Anthropic 兼容和 Gemini 原生协议。Windows 的 1.0.11 开发线还可按模型调整上下文、工具或图像能力、音色和生图参数。可用能力以服务和账号权限为准。
- **语音与生图。** 可以分别接入听写、自动朗读和 Live 实时语音。生成的图片可在图库中查看、收藏和筛选。Windows 的 1.0.11 开发线支持在模型配置里设置默认尺寸、质量和参考图上限。

[模型与语音设置](docs/dialogue-setup.md) · [图像生成与图库](docs/image-generation.md)

### 1.0.11 开发分支

以下功能按当前开发分支说明。可直接下载的公开构建及功能范围以各自的 Release 为准。

- **授权中心（Beta）。** Windows 和 macOS 可在 **设置 → 授权中心** 登录和管理 Codex、GitHub Copilot、Google Antigravity 或 Grok Build。回到模型配置即可复用已授权的账号。支持查看服务商提供的订阅额度或重置信息，也可重新授权或断开。API Key 仍在对应服务商的连接设置中填写。[订阅接入说明](docs/codex-subscription.md)
- **DeepSeek 网页版（仅 Windows）。** 在 **设置 → 授权中心 → DeepSeek 网页版** 登录后，从普通聊天或快速对话的模型菜单选择它。它只支持文字。消息会发送到 DeepSeek 官网，官网可能保存会话。**使用当前桌宠人格** 默认开启，首条消息或人格变更时，设定会随消息送出并显示在官网会话里。可在同一张卡片关闭。DeepSeek Harness 的订阅授权单独管理。[配置引导](docs/configuration-guide.md)
- **默认人格与工作提示词。** 未编辑过的默认内容随界面语言切换，自己写过的内容会保留。

## Windows 项目工作区

![DeskPet Windows 工作区示例，包含项目会话和右侧文件预览](previews/release-1.0.0/workspace.png)

- **管理文件与目录。** 一个项目可以绑定多个目录并指定主目录。会话有自己的工作目录入口。工作区支持文件预览、浏览器、PowerShell 终端和 Git 变更详情。
- **跟进长任务。** 工作摘要可查看计划、目标、来源、子智能体和文件变更。可暂停或继续会话目标，也可以从所属会话的工作摘要找回关闭的侧聊及草稿。
- **连接 GitHub。** 打开 **拓展 → 应用 → GitHub → 管理**。可以用 Git Credential Manager 在浏览器授权、复用 GitHub CLI 登录，或填写细粒度访问令牌。连接后，工作 Agent 可按工作区审批流程建仓、绑定远端、提交指定文件、推送分支并创建 PR。新仓库默认私有。
- **扩展工具。** 在 **拓展** 中配置技能、MCP 和应用，或从文件夹、ZIP 安装插件。也可以让工作 Agent 创建插件草稿，预览后再确认安装。Gmail、QQ 邮箱和网易邮箱可用于搜索、读取邮件，开启发信权限后还需审核每封邮件。

[Windows 工作区、GitHub 和工具权限](docs/agent-workflows.md) · [插件示例](examples/plugins/README.md)

## 定时任务、消息渠道与同步

| 功能 | 从哪里开始 |
| --- | --- |
| **定时任务** | Windows 和 macOS 可从模板卡片开始，也可在聊天中描述时间和任务，或直接用表单创建。 |
| **主动问候与桌面感知** | 可配置主动问候、桌面识别和图片转述。[桌面感知说明](docs/proactive-desktop.md) |
| **消息渠道** | QQ、微信、飞书、钉钉和企业微信可接入文字聊天。[渠道配置](docs/im-channels.md) |
| **配置云同步** | 在 **设置 → 通用 → 数据管理 → 云同步** 连接 WebDAV 或 S3 兼容存储，测试通过后可手动或自动同步外观、伙伴和模型设置。聊天历史、文件、密钥和本机权限留在各设备上。[跨设备同步](docs/installation.md#跨设备同步配置) |
| **界面语言** | 共 13 种界面语言，可在头像菜单或 **设置 → 通用 → 外观与交互** 中切换。 |

## 从源码构建

Windows 构建使用 .NET Framework 4.8、System.Speech、Python 和 Pillow。在仓库根目录打开 PowerShell 并运行以下命令。

~~~powershell
python -m pip install Pillow
.\Build.ps1 -Target App -OutputDirectory "$PWD\work\local-app"
~~~

构建后打开 **work/local-app** 下的 **桌面伙伴.exe**。Windows 安装器使用 Inno Setup。Avalonia 和共享核心使用 **desktop/global.json** 指定的 .NET 10 SDK。

[开发分支](https://github.com/Eason4869/deskpet/tree/dev) · [开发日志](docs/development-log.md) · [macOS 构建和打包](installer/macos/README.md)

## 作者与许可

DeskPet 由 **彧晟Eason** 开发。项目的原创应用源代码采用 [MIT 许可证](LICENSE)。角色美术与动画、音效、字体、平台标识及第三方依赖按各自的授权条款处理。素材和依赖的来源、署名及许可详见[素材来源](docs/sources.md)和[第三方声明](docs/third-party-notices.md)。
