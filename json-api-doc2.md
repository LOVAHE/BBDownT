# JSON API 文档 v2

> [v1](./json-api-doc.md) 即将弃用，请使用 v2。

v2 支持解析视频、并行下载、取消、重试和实时进度。

## 使用方法

#### 启动服务器

```shell
BBDownT serve --api-token <token>
```

服务器默认监听 `http://127.0.0.1:23333`。

所有请求需携带 Token，请求头任选一种：

```text
Authorization: Bearer <token>
X-BBDownT-Token: <token>
```

#### 解析视频

```shell
curl -X POST -H 'Content-Type: application/json' -H 'Authorization: Bearer <token>' -d '{ "url": "BV1qt4y1X7TW" }' http://localhost:23333/v2/parse
```

返回全部分 P。需指定分 P 序号，获取画质和字幕：

```shell
curl -X POST -H 'Content-Type: application/json' -H 'Authorization: Bearer <token>' -d '{ "url": "BV1qt4y1X7TW" }' http://localhost:23333/v2/parse/1
```

#### 添加任务

```shell
curl -X POST -H 'Content-Type: application/json' -H 'Authorization: Bearer <token>' -d '{ "url": "BV1qt4y1X7TW" }' http://localhost:23333/v2/tasks
```

#### 指定画质和编码

```shell
curl -X POST -H 'Content-Type: application/json' -H 'Authorization: Bearer <token>' -d '{ "url": "BV1qt4y1X7TW", "dfnPriority": "1080P 高清", "encodingPriority": "HEVC" }' http://localhost:23333/v2/tasks
```

#### 查看任务

```shell
curl -H 'Authorization: Bearer <token>' http://localhost:23333/v2/tasks
```

#### 实时查看进度

```shell
curl -N -H 'Authorization: Bearer <token>' http://localhost:23333/v2/events
```

## API

### 解析视频

```http
POST /v2/parse
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 获取视频信息和全部分 P |
| Body | 与添加任务相同，不能填写 `selectPage` |
| 返回 | `200 OK`：`ParsedVideo` |
| 返回 | `400 Bad Request`：请求无效 |
| 返回 | `422 Unprocessable Entity`：解析失败 |

最多同时解析 4 个视频，超出时排队。

不支持解析 UP 主空间链接。

### 解析分 P

```http
POST /v2/parse/{index}
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 获取单个分 P 的画质和字幕 |
| 参数 | `{index}`：分 P 序号 |
| Body | 与解析视频相同 |
| 返回 | `200 OK`：`ParsedPart` |
| 返回 | `400 Bad Request`：请求无效 |
| 返回 | `422 Unprocessable Entity`：解析失败 |

指定画质下载时，`quality` 填入 `dfnPriority`，`codec` 填入 `encodingPriority`。

### 添加任务

```http
POST /v2/tasks
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 添加任务 |
| Body | `ServeRequestOptions`，通常只填 `url` |
| 返回 | `201 Created`：`Task` |
| 返回 | `400 Bad Request`：请求无效 |
| 返回 | `429 Too Many Requests`：任务队列已满 |

未填写的字段使用配置文件中的设置。

### 获取任务列表

```http
GET /v2/tasks
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 获取任务列表 |
| 参数 | `status`：任务状态，多个状态用逗号分隔 |
| 参数 | `limit`：返回的任务数量，默认全部 |
| 参数 | `offset`：跳过的任务数量，默认 0 |
| 返回 | `200 OK`：`{ "items": [], "total": 0 }`，`items` 为任务列表，`total` 为任务总数 |

### 获取特定任务

```http
GET /v2/tasks/{id}
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 获取单个任务 |
| 返回 | `200 OK`：`Task` |
| 返回 | `404 Not Found`：任务不存在 |

### 取消任务

```http
POST /v2/tasks/{id}/cancel
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 取消任务，任务停止后状态变为 `canceled` |
| 返回 | `202 Accepted`：`Task` |
| 返回 | `404 Not Found`：任务不存在 |
| 返回 | `409 Conflict`：任务已结束 |

### 重试任务

```http
POST /v2/tasks/{id}/retry
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 重试失败或已取消的任务，任务 ID 不变 |
| 返回 | `202 Accepted`：`Task` |
| 返回 | `404 Not Found`：任务不存在 |
| 返回 | `409 Conflict`：任务未结束或已成功 |
| 返回 | `429 Too Many Requests`：任务队列已满 |

### 移除已结束的任务

```http
DELETE /v2/tasks
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 移除所有已结束的任务，不删除已下载的文件 |
| 参数 | `status`：任务状态，可选 `succeeded`、`failed`、`canceled`，多个状态用逗号分隔 |
| 返回 | `200 OK`：`{ "removed": 0 }`，`removed` 为移除的任务数量 |

### 移除特定已结束的任务

```http
DELETE /v2/tasks/{id}
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 移除单个已结束的任务，不删除已下载的文件 |
| 返回 | `204 No Content`：任务已移除 |
| 返回 | `404 Not Found`：任务不存在 |
| 返回 | `409 Conflict`：任务未结束 |

### 实时获取任务变化

```http
GET /v2/events
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 实时返回任务变化 |
| 返回 | `200 OK`：`text/event-stream` 事件流 |

`task` 事件返回 `Task`，`removed` 事件返回被移除的任务 ID：

```text
event: task
data: {"id":"1a2b3c4d","url":"BV1qt4y1X7TW","status":"running",...}

event: removed
data: {"id":"1a2b3c4d"}
```

`EventSource` 不能设置请求头，浏览器需使用 `fetch`。

### 获取服务器状态

```http
GET /v2/server
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 获取服务器状态 |
| 返回 | `200 OK`：`ServerState` |

### 修改并发任务数

```http
PATCH /v2/server
```

| 项目 | 内容 |
| ---- | ---- |
| 说明 | 修改并发任务数，立即生效，并保存到 `BBDownT.Server.config` |
| Body | `{ "concurrency": 4 }` |
| 返回 | `200 OK`：`ServerState` |
| 返回 | `400 Bad Request`：请求无效 |

### 错误

Token 缺失或错误时返回 `401 Unauthorized`。

请求出错时返回 JSON，`detail` 为出错原因：

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Bad Request",
  "status": 400,
  "detail": "未知参数：urll"
}
```

## 服务器配置

服务器默认读取 `BBDownT.Server.config`，未填写的选项使用 `BBDownT.config` 中的设置。

以下选项可写在启动命令或 `BBDownT.Server.config` 中：

| 配置 | 说明 |
| ---- | ---- |
| `--listen <url>` | 监听地址，默认 `http://127.0.0.1:23333` |
| `--api-token <token>` | Token，多个 Token 用半角逗号分隔，未配置时自动生成 |
| `--server-concurrency <num>` | 并发任务数，默认 2 |
| `--server-max-queue <num>` | 队列上限，默认 100 |
| `--server-max-finished <num>` | 保留的已结束任务数，默认 1000 |
| `--server-finished-retention-hours <hours>` | 已结束任务保留时间，默认 24 小时 |
| `--server-download-root <path>` | 下载目录，默认为当前目录 |
| `--server-allow-aria2c-args` | 允许任务填写 `aria2cArgs` |
| `--server-allow-custom-output` | 允许任务填写 `workDir` |
| `--server-allow-custom-network-hosts` | 允许任务填写 `host`、`epHost`、`tvHost`、`allowPcdn` 和自定义的 `uposHost` |
| `--server-allow-private-callbacks` | 允许任务回调内网和本机地址 |
| `--cookie-allowed-domains <domains>` | 允许携带 Cookie 的域名，多个域名用逗号分隔 |
| `--allow-insecure-tls` | 忽略 TLS 证书错误 |
| `--max-grpc-message-mb <num>` | gRPC 响应上限，默认 64 MiB |

## 数据结构

没有值的字段为 `null`，时间使用 ISO 8601 格式。

### `ServeRequestOptions` 数据结构

常用字段，字段名不区分大小写：

- `url` `<string>`: 视频链接或编号，必填
- `selectPage` `<string>`: 要下载的分 P，如 `3`、`1-5`、`ALL`
- `dfnPriority` `<string>`: 画质优先级，多个画质用逗号分隔
- `encodingPriority` `<string>`: 编码优先级，多个编码用逗号分隔
- `useTvApi` `<bool>`: 使用 TV 接口
- `useAppApi` `<bool>`: 使用 APP 接口
- `audioOnly` `<bool>`: 只下载音频
- `videoOnly` `<bool>`: 只下载视频
- `filePattern` `<string>`: 文件名格式，只能是相对路径
- `uposHost` `<string>`: 下载节点，如 `cosov`
- `callBackWebHook` `<string>`: 回调地址，任务结束时向该地址 POST `Task`

全部字段见 [ServeRequestOptions.cs](./BBDownT/Model/ServeRequestOptions.cs) 和 [MyOption.cs](./BBDownT/MyOption.cs)。

### `Task` 数据结构

- `id` `<string>`: 任务 ID
- `url` `<string>`: 视频链接或编号
- `status` `<string>`: 状态
  - `queued`: 等待中
  - `running`: 运行中
  - `succeeded`: 成功
  - `failed`: 失败
  - `canceled`: 已取消
- `videoId` `<string?>`: 视频 AID，空间投稿为 `mid:UID`
- `title` `<string?>`: 标题
- `cover` `<string?>`: 封面链接
- `current` `<object?>`: 当前下载的分 P，`index` 为第几个，`total` 为总数；批量下载投稿时为视频
- `progress` `<double>`: 总进度，0-1
- `speed` `<double>`: 下载速度，Byte/s
- `downloadedBytes` `<long>`: 已下载大小，Byte
- `files` `<List<string>>`: 已保存的文件路径
- `error` `<string?>`: 失败原因
- `createdAt` `<string>`: 添加时间
- `startedAt` `<string?>`: 开始时间
- `finishedAt` `<string?>`: 结束时间

### `ServerState` 数据结构

- `version` `<string>`: 版本
- `concurrency` `<int>`: 并发任务数
- `running` `<int>`: 运行中的任务数
- `queued` `<int>`: 等待中的任务数
- `maxQueue` `<int>`: 队列上限

### `ParsedVideo` 数据结构

- `videoId` `<string>`: 视频 AID
- `title` `<string>`: 标题
- `description` `<string?>`: 简介
- `cover` `<string?>`: 封面链接
- `publishedAt` `<string?>`: 发布时间
- `uploader` `<object?>`: UP 主，视频来自多个 UP 主时为 `null`
  - `id` `<string?>`: UID
  - `name` `<string?>`: 昵称
- `selectedPart` `<int?>`: 链接指定的分 P 序号
- `parts` `<List<object>>`: 全部分 P
  - `index` `<int>`: 序号
  - `title` `<string>`: 标题
  - `duration` `<long?>`: 时长，秒
  - `bvid` `<string?>`: BV 号
  - `cid` `<string?>`: cid
  - `episodeId` `<string?>`: 番剧 ep 号

### `ParsedPart` 数据结构

- `index`、`title`、`duration`、`bvid`、`cid`、`episodeId`: 与 `parts` 中的字段相同
- `previewOnly` `<bool>`: 是否只有试看片段，为 `true` 时不能下载
- `videos` `<List<object>>`: 视频流，默认下载第一条
  - `quality` `<string>`: 画质
  - `codec` `<string>`: 编码
  - `resolution` `<string?>`: 分辨率
  - `frameRate` `<string?>`: 帧率
  - `bitrate` `<long?>`: 码率，kbps
  - `size` `<long?>`: 大小，Byte
  - `unwatermarked` `<bool?>`: 是否无水印，`null` 为不确定
  - `urls` `<List<string>>`: 下载地址，分段视频有多个地址
- `audios` `<List<object>>`: 音频流，默认下载第一条
  - `codec` `<string>`: 编码
  - `bitrate` `<long?>`: 码率，kbps
  - `size` `<long?>`: 大小，Byte
  - `url` `<string>`: 下载地址
- `backgroundAudios` `<List<object>>`: 背景音，字段与 `audios` 相同
- `dubbings` `<List<object>>`: 角色配音
  - `title` `<string>`: 配音名称
  - `person` `<string>`: 配音人员
  - `audios` `<List<object>>`: 音频流，字段与 `audios` 相同
- `audioLanguages` `<List<object>>`: 配音语言
  - `code` `<string>`: 语言代码，可填入 `audioLanguage`
  - `title` `<string>`: 语言名称
  - `isAi` `<bool>`: 是否为 AI 配音
  - `isDefault` `<bool>`: 是否为默认语言
  - `isCurrent` `<bool>`: 是否为当前语言
- `subtitles` `<List<object>?>`: 字幕，获取失败时为 `null`
  - `language` `<string>`: 语言代码
  - `name` `<string>`: 语言名称
  - `format` `<string>`: 字幕格式，`srt` 或 `ass`
  - `source` `<string?>`: 字幕来源，`cc` 为普通字幕，`ai` 为 AI 字幕，`aiTranslation` 为 AI 翻译，`null` 为未知
  - `selected` `<bool>`: 是否默认下载
- `chapters` `<List<object>>`: 章节
  - `title` `<string>`: 标题
  - `start`、`end` `<int>`: 起止时间，秒
- `skipSegments` `<List<object>>`: 空降助手片段
  - `category` `<string>`: 类型
  - `start`、`end` `<double>`: 起止时间，秒

## 注意事项

- 任务保存在内存中，程序退出后任务丢失。
- 修改配置文件后需重启服务器。
