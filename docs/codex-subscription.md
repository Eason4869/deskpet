# 聊天和工作会话使用 ChatGPT 订阅

在「设置 → 授权中心」登录 ChatGPT。在「模型配置 → 对话模型 → 添加服务商」选择 **Codex**，绑定已登录的账号，再刷新模型列表和测试连接。在模型配置登录的账号也会出现在授权中心。订阅资格和用量以 ChatGPT 账号及工作区策略为准。 [订阅授权与用量](https://developers.openai.com/siwc/token-sharing-open-source)

聊天和工作会话的模型选择器都会列出已授权的 Codex 模型，选中后显示「使用 ChatGPT 订阅」。聊天直接发送流式模型请求，可携带聊天上下文和已添加的附件。

工作执行需要本机的 Codex App Server。可安装官方 Windows Codex 应用，或安装带有 OpenAI 有效签名的官方 Codex CLI 并将 `codex.exe` 放在 PATH。预览要求 0.171.0 或更新系列的运行时，实测版本为 0.171.0-alpha.13.2。DeskPet 管理授权，CLI 提供运行时。已有 Codex 工作线程继续使用原账号和项目，切换账号或执行端可新建工作会话。 [Codex CLI](https://learn.chatgpt.com/docs/cli) · [App Server](https://learn.chatgpt.com/docs/app-server)

授权中心的「连接 Codex 用量」可通过签名的官方 Codex 组件查询订阅额度。只有能核对登录邮箱和工作区时才显示账户用量和剩余重置卡。显示「暂不可用」时，可用「查看官方信息」打开 ChatGPT 用量页面。重置卡在 DeskPet 中只供查看。

授权中心也管理 GitHub Copilot、Google Antigravity 和 Grok Build。Copilot 通过 DeskPet 的 GitHub OAuth App 在浏览器登录。Antigravity 和 Grok Build 由官方组件完成授权和模型调用。Antigravity 显示当前本机官方登录对应的额度，官方组件 1.5.22 或以上可手动刷新。

如果自行构建并使用自己的 GitHub OAuth App，可将它的公开 Client ID 设置为 `DESKPET_COPILOT_CLIENT_ID`。GitHub 的 OAuth App 设置页可启用 Device Flow。发行工作流读取同名仓库变量。 [GitHub Device Flow](https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/authorizing-oauth-apps#device-flow)

## 代理

| 请求 | 走哪个代理 |
|---|---|
| 浏览器里的登录和授权 | 系统浏览器自己的代理设置。手动配置时，先在浏览器侧启用所需代理。 |
| 本机登录回调 | 浏览器连接 `127.0.0.1` 的本地回环地址。 |
| 令牌、模型列表与推理 | 采用 Codex 服务商选中的「跟随系统」「手动 HTTP 代理」或「直连」。手动代理支持如 `127.0.0.1:7890` 的地址。 |

「测试代理」用于检查应用侧连通性。「测试连接」完成一次真实订阅推理，可确认授权后的模型请求。用量到上限时，可从会话中的「查看用量」进入 ChatGPT。

## 任务和权限

任务状态条显示当前动作。审批、核对与交付都从这里进入。文件或命令结果未确定时逐项查看记录并保存判断，再按「继续任务」。历史回复保留交付信息。Codex 的 Windows 沙箱按当前账户权限读取文件，工作文件的写入限定在当前项目。首次选择 Codex 模型会显示这项权限。需要运行命令时，在工作权限中选择沙箱终端模式。计划模式使用只读沙箱。

创建无项目工作会话时，首次提交会在默认工作区分配一个日期文件夹。同日有多个会话时会加序号。会话仍归在「无项目」，点击该标签可打开分配的文件夹。

## 本地子 Agent

在 Windows 的「拓展 → 插件」分别启用内置的 Codex 和 Claude Code。Codex 使用本机官方 CLI 的登录。Claude Code 需要安装官方 Windows CLI，并让 DeskPet 进程能读到你自己的 `ANTHROPIC_API_KEY`。两个开关默认关闭。

DeskPet 可以按任务需要自动委派审查、分析、规划或编辑。你也可以在工作对话中说「让 Codex 和 Claude Code 分别审查这次改动，汇总结果」，按点名的插件创建子任务。DeskPet 只传入子任务说明和按当前项目权限读取的显式选定资料。两个子任务可独立查看结果和取消。

编辑模式允许子 Agent 对指定的项目文本文件提交修改提案，由主 Agent 检查内容和范围后逐文件应用。应用遵守当前工作权限，文件发生变化时会拒绝旧提案。计划模式仅支持审查。子 Agent 按任务快照运行，命令和继续委派均关闭。

[Codex CLI 文档](https://learn.chatgpt.com/docs/cli/reference) · [Claude Code 非交互模式](https://code.claude.com/docs/en/headless)
