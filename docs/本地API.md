# MechCtrl 本地 API

MechCtrl 内置一个**仅绑定回环地址（127.0.0.1）**的本地 HTTP + WebSocket 服务，
用于完整读取遥测数据并控制全部硬件功能，同时自带一个网页控制台。

- 默认启用，默认端口 `8637`（在 `%LOCALAPPDATA%\MechCtrl\ui.json` 的 `ApiEnabled` / `ApiPort` 配置，
  也可在程序内 **设置 → 本地 API** 中直接开关、改端口）。
- 令牌保存在 `ui.json` 的 `ApiToken`，可在 **设置 → 本地 API** 查看、复制或重新生成（不再写入日志）。
- 未监听任何外部网卡；令牌可放在 `Authorization: Bearer <token>`、`X-Api-Token` 头，或 `?token=` 查询参数。
- 响应统一 UTF-8 JSON；开放 CORS，`OPTIONS` 预检返回 200。

## 网页控制台

浏览器打开 `http://127.0.0.1:8637/`，粘贴令牌即可看到实时遥测与全部控制项。

## REST 接口

基础路径 `/api/v1`。除 `GET /health` 外均需令牌。

### 只读

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/health` | 服务状态（无需令牌） |
| GET | `/state` | 聚合：遥测 + 控制态 + 能力 + 预设 + 设置 |
| GET | `/live` | 遥测 + 控制态（WebSocket 推送同结构） |
| GET | `/telemetry` | 仅实时遥测快照 |
| GET | `/control` | 仅控制态（模式/强冷/睿频/触控板/背光/电池/GPU） |
| GET | `/capabilities` | 机型、EC 通道、支持位、NVAPI/风扇表可用性 |
| GET | `/presets` | 预设列表 |

### 控制（POST JSON）

| 路径 | 请求体 | 说明 |
|---|---|---|
| `/mode` | `{"mode":"office\|balance\|turbo\|custom"}` | 切换功耗模式 |
| `/fan-boost` | `{"enabled":true}` | 风扇强冷 |
| `/turbo` | `{"enabled":true}` | 睿频开关 |
| `/touchpad` | `{"enabled":true}` | 触控板开关 |
| `/backlight` | `{"enabled":true,"level":1-4,"red":0-255,"green":0-255,"blue":0-255}` | 键盘背光 |
| `/battery-limit` | `{"limit":60\|80\|100,"platformOverride":true}` 或 `{"restore":true}` | 充电阈值 |
| `/gpu-power` | `{"enabled":true,"watts":5-25}` 或 `{"enabled":false}` | Dynamic Boost |
| `/gpu-offsets` | `{"coreMhz":0,"memoryMhz":0}` | GPU 超频偏移（0/0 复位） |
| `/gpu-thermal` | `{"celsius":65-95}` | GPU 温度墙 |
| `/presets/apply` | `{"key":"full_power"}` | 应用预设 |
| `/presets` | 完整预设 JSON | 新建/更新自定义预设 |
| `/presets/remove` | `{"key":"..."}` | 删除自定义预设 |
| `/settings` | 部分 `UiSettings` 字段，如 `{"backdrop":"Mica","showOsd":true,"apiPort":8637}` | 更新设置；`apiEnabled`/`apiPort` 需重启生效（返回 `restartRequired`） |
| `/osd` | `{"text":"...","glyph":"\uE946"}` | 弹出 OSD 提示 |
| `/window` | `{"action":"open\|hide\|settings\|togglePanel\|showPanel\|hidePanel"}` | 窗口/面板控制 |
| `/restore` | `{}` | 重新下发当前模式（硬件状态恢复） |
| `/command` | `{"action":"<动作>", ...}` | 通用入口，等价于上表 body 加 `action` |

## WebSocket

- 地址：`ws://127.0.0.1:8637/api/v1/ws?token=<token>`
- 连接后依次收到：
  - `{"type":"hello","port":8637,"intervalMs":1000}`
  - 每约 1 秒 `{"type":"state","data":<同 GET /live>}`
- 发送指令：`{"action":"<动作>","payload":{...}}`，`action` 与 REST 控制动作同名；
  无嵌套参数时可直接平铺，如 `{"action":"mode","mode":"turbo"}`。
  服务端回 `{"type":"ack","action":...,"ok":true,"data":...}`。

## 示例

```bash
TOKEN=打开 ui.json 或 app.log 获取
curl -H "Authorization: Bearer $TOKEN" http://127.0.0.1:8637/api/v1/state
curl -X POST -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
     -d '{"mode":"turbo"}' http://127.0.0.1:8637/api/v1/mode
curl -X POST -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
     -d '{"enabled":true,"level":3,"red":0,"green":255,"blue":255}' \
     http://127.0.0.1:8637/api/v1/backlight
```

## 说明

- 硬件操作串行执行，避免 EC 争用；WebSocket 有客户端连接时会临时保持遥测高频采样，
  断开后恢复正常后台采样。
- 开关与端口可在 **设置 → 本地 API** 中实时生效（设置页会自动重启服务）；通过 API 的 `/settings` 修改开关/端口只保存并返回 `restartRequired`，需重启程序生效。
