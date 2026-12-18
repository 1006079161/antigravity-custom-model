# Antigravity 接口面板

给 Google Antigravity 桌面版做的一键切换工具：在**账号套餐模型**和**你自己的 OpenAI 兼容接口**之间来回切，不用手改 JSON，也不用记操作顺序。

单文件 exe，185 KB，配置跟着 exe 走，随便放哪个目录都行。

![面板截图](docs/panel.png)

## English

A small Windows tool that switches Google Antigravity between its built-in plan models and **your own OpenAI-compatible endpoint**.

Antigravity does support routing inference to a gateway — a `gateway` block in `~/.gemini/config/config.json` — but there is no UI for it, and editing that file by hand has three traps:

1. The language server rewrites the file when it exits, so edits made while the app is running are silently discarded. You have to wait for every process to die before writing.
2. `gateway.url` must **not** end with `/v1`; Antigravity appends `/v1/chat/completions` itself.
3. Models Antigravity doesn't recognise get a 200K context fallback and a 4096-token output cap unless you declare `maxOutputTokens`.

This tool handles the ordering for you, and adds an endpoint self-check that runs three probes: list models, send a plain chat request, and send a request carrying `tools`. The last one matters most — Antigravity is an agent, so an endpoint that never returns `tool_calls` silently degrades it into a chat box where file edits and terminal runs stop working.

Single-file `exe` (~180 KB), MIT licensed, settings stored next to the binary so you can move it anywhere.

## 为什么有这个东西

Antigravity 官方给的"自定义"只有两档，都不够用：

- 桌面版 `Settings > Models > API Keys` 只能贴个人 Gemini API Key，模型仅限 Gemini，**不能填自定义端点**；
- 企业网关 `admin_settings.json` 能接任意端点，但那是 MDM 下发用的，要管理员权限。

中间那一档——普通用户想把自己订阅的中转、本地 Ollama / LM Studio / vLLM 跑起来的模型接进反重力——实际上只需要往 `%USERPROFILE%\.gemini\config\config.json` 里写一个 `gateway` 块。但手工改有三个坑，我每个都踩过一次：

1. **反重力运行着改没用。** language server 退出时会用内存里的副本回写这个文件，你写的 `gateway` 会被静默冲掉。必须先让进程全部退出，再改文件。
2. **`gateway.url` 不能带 `/v1`。** 反重力自己拼 `/v1/chat/completions`，你写成 `http://host:4000/v1` 就变成 `/v1/v1/chat/completions`。
3. **不声明 `maxOutputTokens` 的话输出上限只有 4096。** 而且反重力只认识 Gemini / GPT / Claude 系列的上下文窗口，别的模型 ID 一律按 200K 兜底。

这个面板把这三件事变成点一下。

## 功能

- **原生 / 自定义** 单选，点「应用并重启反重力」就完成：优雅关闭 → 等进程退出 → 改写配置 → 带参数重启。
- 自定义接口可填：地址、API Key、模型 ID、显示名称、协议（`openai` / `genai`）、最大输出 tokens。
- **读取当前配置**：把正在生效的 `gateway` 反填回表单，不用自己记之前填了啥。
- **接口自检**：三步探你的接口——
  1. `GET /v1/models` 看模型列表；
  2. 发一条纯文本对话；
  3. 发一条带 `tools` 的请求，看它到底回不回 `tool_calls`。

  第三步是关键。反重力是 agent，每轮都带工具 schema 并期待 `tool_calls`；一个只会回纯文本的"兼容接口"接上去之后，agent 的文件编辑、终端、浏览器会全部失效，退化成聊天框。自检会直接把这件事告诉你，而不是让你开一轮对话才发现。
- 反重力主程序路径、启动代理都可改；路径留空时自动探测。

## 对接口的要求

自定义模式下，反重力会按 OpenAI Chat Completions 协议发请求，所以接口需要：

- `POST /v1/chat/completions`，支持 `stream: true` 的 SSE（结尾 `data: [DONE]`）；
- 接受 `tools` 数组并返回 `tool_calls`（`finish_reason: "tool_calls"`），参数名严格照 schema 来；
- 能接受 `role: "tool"` 的消息回灌，用于工具结果。

LiteLLM、new-api、OneAPI 这类网关，以及 Ollama / LM Studio / vLLM 的 OpenAI 兼容层都满足。用 `genai` 协议的话则要实现 Gemini API 格式。

## 它到底改了什么文件

只动 `%USERPROFILE%\.gemini\config\config.json` 里的 `gateway` 和 `models` 两个键，其余键（`sidecars`、`userSettings` 等）原样保留。首次运行时把当时的状态备份成同目录的 `config.json.native.bak`。

自定义模式写入的内容形如：

```json
{
  "gateway": {
    "enabled": true,
    "url": "http://127.0.0.1:4000",
    "apiKey": "sk-...",
    "wireProtocol": "openai"
  },
  "models": {
    "defaultModelId": "my-model",
    "list": [
      { "modelId": "my-model", "displayName": "My Model", "maxOutputTokens": 8192 }
    ]
  }
}
```

切回原生就是把这两个键删掉。

## 构建

```bash
dotnet publish -c Release -r win-x64 --self-contained false \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

需要 .NET SDK 6+，产物是单个 `AgyPanel.exe`。运行需要 .NET 6 Windows Desktop 运行时；想彻底免依赖就把 `--self-contained false` 换成 `--self-contained true`（体积会到 150 MB 左右）。

推一个 `v*` 的 tag，GitHub Actions 会在 `windows-latest` 上跑上面这条命令，并把 exe 作为附件挂到该 tag 的 Release 上（见 `.github/workflows/build-release.yml`）。WPF 只能在 Windows 上构建，别改成 ubuntu runner。

## 已知限制

- `gateway.enabled = true` 之后反重力**不再走 Google 登录**。套餐里的 Gemini / Claude、云端 Agent、以及跟账号绑定的功能在网关期间不可用，切回原生即恢复。
- 只在 Windows 上开发和实测（反重力 2.38 – 2.41）。macOS 的配置路径是 `~/.gemini/config/config.json`（相同），但组织级文件在 `/Library/Application Support/Antigravity/`，Linux 在 `/etc/antigravity/`；面板目前只写用户级文件。
- 反重力需要 2.15.0 以上才有网关模式。
- 反重力对不认识的模型 ID 一律按 200K 上下文兜底，面板没有提供覆盖入口——目前没找到可靠的字段名，与其写一个猜出来的键，不如不写。
- 非官方工具，与 Google 无隶属关系；Antigravity 是 Google 的商标。

## License

MIT，见 [LICENSE](LICENSE)。
