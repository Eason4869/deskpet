[简体中文](README.md) · [English](README.en.md)

# DeskPet · 桌面伙伴

让桌面上的伙伴陪你互动、聊天和处理项目。当前开发预览 **1.0.11-dev.2** 重做了 Windows 模型配置，统一管理五类模型、API 服务和订阅登录，增加模型能力、音色与生图参数设置。正式版 **1.0.10** 继续提供配置云同步、Windows 插件和多目录项目。

[下载开发预览](https://github.com/Eason4869/deskpet/releases/tag/v1.0.11-dev.2) · [下载正式版](https://github.com/Eason4869/deskpet/releases/latest) · [快速开始](#快速开始) · [更新日志](CHANGELOG.md) · [反馈问题](https://github.com/Eason4869/deskpet/issues)

## 功能亮点

![Windows 主聊天窗口使用流水动效在亮色与暗色之间切换](previews/release-1.0.8-dev.3/theme-switch.gif)

| 功能 | 怎么使用 |
| --- | --- |
| **Windows 模型配置** | 在五个类别中分别选择当前模型，管理 API 服务和共享订阅账号。添加时填写密钥、协议与代理；同一服务商可重复添加，模型和服务商均可单独移除。 |
| **音色与生图参数** | 在模型行的「…」中设置上下文、模型能力、朗读或 Live 音色，以及生图默认尺寸、质量和参考图上限。 |
| **角色切换动效** | 从主聊天窗口的头像菜单切换伙伴。新角色准备完成后，头像涟漪或拉链开场揭示新的聊天界面。在 **设置 → 伙伴 → 伙伴与人格** 可选关闭、头像涟漪、拉链开场或随机。 |
| **亮暗切换** | 点太阳或月亮直接切换，点显示器恢复跟随系统。外观设置提供流水、涟漪、折光、拉链和随机。途中切回可折返，日常操作不会中断动效；主题音效可独立开启和调节。 |
| **伙伴主页** | 卡片依次上浮，关系进度顺时针加载，相伴历程从久远到最近展开。系统开启减少动态效果时直接显示结果。 |
| **定时任务** | 从六张彩色模板卡片开始，也可在聊天中描述时间和任务，或直接填写表单。 |
| **Windows 工作区** | 从左侧任务刻度跳转到工作记录。从工作摘要找回侧聊，查看文件变更、验证结果和交付。 |
| **配置云同步** | 在 **设置 → 通用 → 数据管理 → 云同步** 测试连接，选择在设备间自动同步外观、伙伴配置和模型选择。 |

## 下载安装

| 平台 | 系统要求 | 安装方式 |
| --- | --- | --- |
| Windows | Windows 10 / 11 x64，.NET Framework 4.8 或更高 | 从[发布页](https://github.com/Eason4869/deskpet/releases/latest)选择 Windows 安装包或便携 ZIP。便携版需完整解压后启动 **桌面伙伴.exe**。 |
| macOS 预览 | macOS 14 或更高，Apple Silicon 或 Intel | 选择适用架构的 DMG 或 ZIP。预览包采用临时签名，未做 Developer ID 签名或公证。 |

发布页同时提供源码、角色包、皮肤创作模板和 SHA256 校验。[安装、升级、备份与卸载](docs/installation.md)

## 快速开始

1. **和伙伴互动**。拖动伙伴换位置，单击头部抚摸，按中键打开动作轮盘。互动可离线使用。
2. **选择伙伴**。E包的常规动作随应用提供。其余官方伙伴首次选择时下载，安装并校验后可离线使用。节日衣装可在衣柜查看。
3. **设置模型并开始聊天**。打开 **设置 → 配置引导**；Windows 也可直接进入 **模型配置 → 对话模型 → 添加服务商**，填写地址、协议和 API Key，获取或手动添加模型，点击「设为当前」并保存。双击伙伴打开快速对话，右键菜单可打开主窗口。
4. **在 Windows 处理项目**。切到 **工作**，绑定项目目录，选择支持工具调用的模型并核对权限。可先用计划模式梳理工作，再确认执行。

对话支持 OpenAI Chat Completions、Responses、Anthropic 兼容和 Gemini 原生协议。Windows 可添加 Codex 并在浏览器授权；GitHub Copilot、Google Antigravity 和 Grok Build 通过各自官方 CLI 授权和调用，需要先安装对应 CLI。订阅账号在五类模型的服务商管理中共享显示，可以尝试读取或手动添加模型；实际调用能力取决于服务端与账号权限。

听写、朗读、生图和网页搜索分别配置。Live 服务预置 Gemini、OpenAI、千问、Grok 和豆包；选择预置后仍需核对模型、音色和账号权限。自动朗读音量位于 **伙伴 → 主动问候**。[配置引导](docs/configuration-guide.md) · [模型与语音](docs/dialogue-setup.md)

## 五位伙伴

| E包 | 大肥鱼 | 马尔芙 | 小贝 | 咕嘎 |
| :---: | :---: | :---: | :---: | :---: |
| <img src="previews/release-1.0.0/companion-e-bao.png" width="170" alt="E包"> | <img src="previews/release-1.0.0/companion-dafeiyu.png" width="170" alt="大肥鱼"> | <img src="previews/release-1.0.0/companion-marfu.png" width="170" alt="马尔芙"> | <img src="previews/release-1.0.0/companion-xiaobei.png" width="170" alt="小贝"> | <img src="previews/release-1.0.0/companion-gugugaga.png" width="170" alt="咕嘎"> |

每位伙伴有独立的普通对话、人格、音色和关系记录。工作项目和工作提示词可跨伙伴使用。官方伙伴各有默认外观和十套节日衣装，也可导入自制角色包。[日常互动](docs/daily-use.md) · [角色包](docs/character-packs.md) · [节日衣装](docs/holiday-outfits.md) · [关系与纪念册](docs/companion-relationship/user-guide.md)

Windows 设置页可调节右下角立绘的不透明度并实时预览；新配置的立绘不透明度、主题音效和操作音效音量均为 50%。

音量和伙伴大小的圆形滑块在拖动时显示当前数值，并适配亮暗主题。咕嘎的桌面显示宽高各缩小 10%，按已选的伙伴大小计算。

## 聊天与项目工作

- **聊天与草稿**。会话支持搜索、置顶、归档和跨项目移动。输入框支持 Markdown、图片和文件附件，默认 **Enter** 发送，**Shift + Enter** 换行。
- **工作摘要**。Windows 可查看 Git 变更、计划、目标、子智能体和来源。关闭侧聊标签会停止该侧聊的请求。从所属会话的工作摘要可恢复同一侧聊的标题、消息和草稿。
- **工作目标**。Windows 右侧工作空间支持暂停、继续、修改和删除目标，状态按会话保留。
- **工作目录**。Windows 项目可添加多个目录并设定主目录。会话菜单的 **工作目录** 只调整该会话，项目选择器中的 **编辑** 可修改项目目录或「无项目」的默认目录。
- **工具标签**。Windows 工作区支持文件预览、浏览器、PowerShell 终端和变更详情。当前窗口内的工具布局按会话保留。[工作流程、权限和沙箱](docs/agent-workflows.md)
- **本机定时任务**。Windows 和 macOS 可创建定时任务，草稿和已保存任务都可返回模板页。

Windows 快速对话可放大到完整窗口，完整窗口记住大小与最大化状态，最小为 520 × 560 逻辑像素。暗色快速对话使用清晰、连续的描边。

### 插件

在 Windows 的 **拓展 → 插件** 可以从文件夹或 ZIP 安装插件，也可以使用 AI 创建草稿。工作对话里也可以直接描述想添加的功能，由 Agent 准备草稿，预览并确认后安装。随包的「探头小伙伴」可用来试用输入框装饰。

### GitHub 与工作 Agent

在 Windows 的 **拓展 → 应用 → GitHub → 管理** 先选择连接方式。可使用 Git Credential Manager 在浏览器授权、复用 GitHub CLI 登录或填写细粒度访问令牌。缺少组件时可从连接界面启动安装。

Agent 按工作区审批流程建仓、绑定远端、提交指定文件、通过 `git_push` 推送当前分支并创建 PR。建仓默认私有，提交保留其余已暂存文件。首次使用工作模式时可在[工作流程指南](docs/agent-workflows.md)查看每种权限的具体行为。

### 发现技能与邮箱

在 Windows 的 **拓展 → 技能 → 添加技能 → 在发现里浏览** 选择预设或自定义 GitHub 仓库，点击刷新可搜索并预览技能。「使用代理」默认关闭，启用后可填写 HTTP 代理地址，预填 `http://127.0.0.1:7890`。

在 **拓展 → 应用** 可连接 Gmail、QQ 邮箱或网易邮箱。Gmail 使用启用了 Gmail API 的 Google 桌面应用 OAuth 配置，QQ 邮箱和网易邮箱使用客户端授权码。工作模式可搜索和读取已连接的邮箱。为指定邮箱启用「允许发送邮件」后，仍需审核每封邮件的收件人、正文和附件。

## 更多功能

| 功能 | 使用说明 |
| --- | --- |
| 生图、图库、收藏、筛选和回收站 | [图像生成](docs/image-generation.md) |
| 听写、自动朗读和 Live 实时语音 | [语音配置](docs/dialogue-setup.md) |
| 主动问候、桌面识别与图片转述 | [桌面感知](docs/proactive-desktop.md) |
| QQ、微信、飞书、钉钉与企业微信文字对话 | [消息渠道](docs/im-channels.md) |
| 技能、MCP、网页搜索和用量统计 | [工作与工具](docs/agent-workflows.md) |

DeskPet 提供 13 种界面语言。可从头像菜单或 **设置 → 通用 → 外观与交互** 选择语言。

云同步提供 Nextcloud、坚果云、通用 WebDAV、AWS S3 和 Cloudflare R2 连接选项。通过连接测试后，在每台设备上连接同一账号和存储位置，即可手动或自动双向同步。有冲突时可选择保留各项设置的本机值或云端值。聊天记录、文件、密钥及设备权限保留在本机。

在 1.0.11-dev.2 中，新建连接时先选服务商，再按页面说明填写地址和凭据。已有连接可直接打开编辑。

## 构建与开发

在 Windows 仓库根目录运行 PowerShell 命令。构建使用 .NET Framework 4.8、System.Speech、Python 和 Pillow。

~~~powershell
python -m pip install Pillow
.\Build.ps1 -Target App -OutputDirectory "$PWD\work\local-app"
~~~

从 **work/local-app** 启动 **桌面伙伴.exe**。Windows 安装器使用 Inno Setup。Avalonia 与共享核心使用 **desktop/global.json** 指定的 .NET 10 SDK。[Mac 原生桥接](desktop/DeskPet.Platform.Mac/README.md) · [Apple Silicon 和 Intel 打包](installer/macos/README.md)

[开发分支](https://github.com/Eason4869/deskpet/tree/dev) · [开发日志](docs/development-log.md) · [发布包命名与校验](docs/release-naming.md)

## 作者与许可

作者 **彧晟Eason**。素材、平台标识、字体和依赖各有许可。[素材来源](docs/sources.md) · [第三方声明](docs/third-party-notices.md)。再分发整个项目或用于商业用途前，请向作者确认授权。
