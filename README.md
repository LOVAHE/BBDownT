[![img](https://img.shields.io/github/stars/LOVAHE/BBDownT?label=%E7%82%B9%E8%B5%9E)](https://github.com/LOVAHE/BBDownT)  [![img](https://img.shields.io/github/last-commit/LOVAHE/BBDownT?label=%E6%9C%80%E8%BF%91%E6%8F%90%E4%BA%A4)](https://github.com/LOVAHE/BBDownT/commits)  [![img](https://img.shields.io/github/release/LOVAHE/BBDownT?label=%E6%9C%80%E6%96%B0%E7%89%88%E6%9C%AC)](https://github.com/LOVAHE/BBDownT/releases)  [![img](https://img.shields.io/github/license/LOVAHE/BBDownT?label=%E8%AE%B8%E5%8F%AF%E8%AF%81)](https://github.com/LOVAHE/BBDownT)  [![Build Latest](https://github.com/LOVAHE/BBDownT/actions/workflows/build_latest.yml/badge.svg)](https://github.com/LOVAHE/BBDownT/actions/workflows/build_latest.yml)  [![CodeQL](https://github.com/LOVAHE/BBDownT/actions/workflows/codeql.yml/badge.svg?branch=v2)](https://github.com/LOVAHE/BBDownT/actions/workflows/codeql.yml)  [![group](https://img.shields.io/badge/Telegram-@BBDownT-2CA5E0?style=flat-square&logo=telegram&logoColor=white)](https://t.me/BBDownT)

<p align="center"><img src="assets/logo.svg" width="96" alt="BBDownT"></p>

简体中文 | [English](README.en.md)

# BBDownT
一个在终端里使用的哔哩哔哩下载器，有交互界面，也可以用命令行。Bilibili Downloader.

本项目接手自 [BBDown](https://github.com/nilaoda/BBDown)，后续项目名称、命令和文档均以 `BBDownT` 为准。

> 本项目仅供个人学习、研究和非商业性用途。使用本工具时，需自行确保遵守相关法律法规，特别是与版权相关的法律条款。开发者不对因使用本工具而产生的任何版权纠纷或法律责任承担责任。请谨慎使用，并仅在有合法授权的情况下使用相关内容。

# 功能
- [x] 交互界面：粘贴链接即可选择分P、画质和音轨
- [x] 番剧下载(Web|TV|App)
- [x] 课程下载(Web)
- [x] 普通内容下载(Web|TV|App)
- [x] 合集/列表/收藏夹/个人空间解析与下载
- [x] 多分P自动下载
- [x] 选择指定分P进行下载
- [x] 选择指定清晰度进行下载
- [x] 下载外挂字幕并转换为srt格式
- [x] 自动合并音频+视频流+字幕流+章节信息`(使用ffmpeg或mp4box)`
- [x] 单独下载视频/音频/字幕
- [x] 二维码登录账号
- [x] 多线程下载，音频和视频同时下载
- [x] 支持调用aria2c下载
- [x] 支持AVC/HEVC/AV1编码
- [x] 支持8K/HDR/HDR Vivid/杜比视界/杜比全景声下载
- [x] 自定义存储文件名
- [x] 自动刷新cookie
- [x] 空降助手：跳过或剪掉恰饭等片段
- [x] 中文和英文界面

# TODO
- [ ] 支持更多自定义选项

# 下载
Release版本：https://github.com/LOVAHE/BBDownT/releases

自动构建产物：https://github.com/LOVAHE/BBDownT/actions/workflows/build_latest.yml

# 快速开始
从 [Release](https://github.com/LOVAHE/BBDownT/releases) 下载对应系统的版本，解压后直接运行：
```
BBDownT
```

不带参数运行会打开交互界面：粘贴视频链接或 BV 号，按回车，再选择分P、画质和音轨即可下载。带上链接或参数运行则使用命令行模式，用法见[命令行参数](#命令行参数)。

更新到最新版本：
```
BBDownT --update
```
程序改名后使用新名字，如 `bbd --update`。正式版更新到最新正式版，测试版更新到同版本号的后续测试版。

本软件也以 [Dotnet Tool](https://www.nuget.org/packages/BBDownT/) 形式发布。如果你本地有dotnet环境，使用如下命令即可安装使用
```
dotnet tool install --global BBDownT
```

如果需要更新BBDownT，使用如下命令
```
dotnet tool update --global BBDownT
```

# 注意
本软件混流时需要外部程序：

* 普通视频：[ffmpeg](https://www.gyan.dev/ffmpeg/builds/) ，或 [mp4box](https://gpac.io/downloads/)
* 杜比视界：ffmpeg5.0以上或新版mp4box.

# 演示
![1](https://user-images.githubusercontent.com/20772925/88686407-a2001480-d129-11ea-8aac-97a0c71af115.gif)

下载完毕后在当前目录查看MP4文件：

![2](https://user-images.githubusercontent.com/20772925/88478901-5e1cdc00-cf7e-11ea-97c1-154b9226564e.png)

# 使用教程

<details>
<summary>交互界面</summary>

---

不带任何参数运行 `BBDownT` 即进入交互界面。输出被重定向或不在终端中运行时不会进入交互界面。

1. 粘贴视频链接或 BV 号，按回车。
2. 多P视频、合集或收藏夹会列出全部条目：空格勾选，`A` 全选/全不选，输入数字跳转，`S` 搜索标题，回车进入下一步。
3. 依次选择画质和音轨。标为“推荐”的一项按配置文件中的画质和编码优先级挑选。
4. 下载时显示每一项的进度和剩余时间，`Ctrl+C` 停止。

输入 `/` 打开命令菜单，`Tab` 或 `→` 补全命令；按 `?` 查看快捷键。

| 命令 | 作用 |
| --- | --- |
| `/settings` | 设置 |
| `/login` | 登录网页账号 |
| `/logintv` | 登录 TV 账号 |
| `/quit` | 退出 |

在设置中修改的选项会保存到配置文件（默认为程序同目录下的 `BBDownT.config`），命令行模式同样会读取。

</details>

<details>
<summary>界面语言</summary>

---

BBDownT 默认跟随系统语言：中文系统显示中文，其他系统显示英文。需要指定时使用 `--ui-lang`：
```
BBDownT --ui-lang zh "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

`auto` 跟随系统，`zh` 为中文，`en` 为英文。也可以写入配置文件，或在交互界面的 `/settings` 里「界面」一栏修改。

API 服务器（`serve`）默认使用中文，接口返回的提示文字保持不变；只有明确指定 `--ui-lang en` 时才使用英文。

</details>

<details>
<summary>常用命令</summary>  

---

下载普通视频：
```
BBDownT "https://www.bilibili.com/video/BV1qt4y1X7TW"
```
使用TV接口下载(粉丝量大的UP主基本上是无水印片源)：
```
BBDownT -tv "https://www.bilibili.com/video/BV1qt4y1X7TW"
```
当分P过多时，默认会隐藏展示全部的分P信息，你可以使用如下命令来显示所有每一个分P。
```
BBDownT --show-all "https://www.bilibili.com/video/BV1At41167aj"
```
选择下载某些分P的三种情况：
* 单个分P：10
```
BBDownT "https://www.bilibili.com/video/BV1At41167aj?p=10"
BBDownT -p 10 "https://www.bilibili.com/video/BV1At41167aj"
```
* 多个分P：1,2,10
```
BBDownT -p 1,2,10 "https://www.bilibili.com/video/BV1At41167aj"
```
* 范围分P：1-10
```
BBDownT -p 1-10 "https://www.bilibili.com/video/BV1At41167aj"
```
下载番剧全集：
```
BBDownT -p ALL "https://www.bilibili.com/bangumi/play/ss33073"
```

</details>

<details>
<summary>WEB/TV鉴权</summary>  

---
  
扫码登录网页账号：
```
BBDownT login
```
然后按照提示操作。登录成功后会同时保存用于刷新Cookie的`ac_time_value`，后续运行时会在需要时自动刷新本地Cookie。

扫码登录云视听小电视账号：
```
BBDownT logintv
```
然后按照提示操作

手动加载网页cookie：
```
BBDownT -c "SESSDATA=******" "https://www.bilibili.com/video/BV1qt4y1X7TW"
```
如需手动Cookie也支持自动刷新，请同时包含`bili_jct`和`ac_time_value`。旧版本生成的`BBDownT.data`如果缺少`ac_time_value`，需要重新执行一次`BBDownT login`。

手动加载云视听小电视token：
```
BBDownT -tv -token "******" "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

</details>

<details>
<summary>APP鉴权</summary>  

---

> TV登录产生的`access_token`也可以给APP接口使用。可复制`BBDownTTV.data`到`BBDownTApp.data`使程序自动读取.

目前程序无法自动获取鉴权信息，推荐通过**抓包**来获取.

在请求Header中寻找键为`authorization`的项，其值形为`identify_v1 5227************1`，其中的`5227************1`就是token(access_key)

获取后手动通过`-token`命令加载, 或写入`BBDownTApp.data`使程序自动读取.
  
```
BBDownT -app -token "******" "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

</details>

<details>
<summary>配置文件</summary>

---

BBDownT支持读取本地配置文件以简化命令行的手动输入。

如果没有指定`--config-file`，则默认读取程序同目录下的`BBDownT.config`文件；若指定该参数，则读取对应文件。

服务器模式默认使用独立的配置文件，即程序同目录下的`BBDownT.Server.config`，未填写的选项使用`BBDownT.config`中的设置。

普通启动只读取BBDownT自己的配置文件，不会自动探测、迁移旧版BBDown的配置、登录文件或下载归档。

一个典型的配置文件:
```config
#本文件是BBDownT程序的配置文件
#以#开头的都会被程序忽略
#然后剩余非空白内容程序逐行读取，对于一个选项，其参数应当在下一行出现

#例如下面将设置输出文件名格式
--file-pattern
<videoTitle>[<dfn>]

--multi-file-pattern
<videoTitle>/[P<pageNumberWithZero>]<pageTitle>[<dfn>]

#下面设置下载多个分P时，每个分P的下载间隔为2秒
--delay-per-page
2

#开启弹幕下载功能
--download-danmaku
```

</details>

<details>
<summary>自定义输出文件名格式</summary>

---

BBDownT支持自定义合并时的文件名组成。
|  代码   | 含义  |
|  ----  | ----  |
`<videoTitle>`|视频主标题
`<pageNumber>`|视频分P序号
`<pageNumberWithZero>`|视频分P序号(前缀补零)
`<pageNumberWithZero:N>`|视频分P序号(固定至少N位, 1～10)
`<pageTitle>`|视频分P标题
`<bvid>`|视频BV号
`<aid>`|视频aid
`<cid>`|视频cid
`<dfn>`|视频清晰度
`<res>`|视频分辨率
`<fps>`|视频帧率
`<videoCodecs>`|视频编码
`<videoBandwidth>`|视频码率
`<audioCodecs>`|音频编码
`<audioBandwidth>`|音频码率
`<ownerName>`|上传者名称(下载番剧时，该值为"")
`<ownerMid>`|上传者mid(下载番剧时，该值为"")
`<publishDate>`|发布时间(yyyy-MM-dd_HH-mm-ss)
`<apiType>`|API类型（TV/APP/INTL/WEB）

</details>

<details>
<summary>字幕选择</summary>

国内视频字幕使用新版字幕接口，自动解析编码后的字幕地址，不再回退到旧版播放器、视频详情或 gRPC 字幕接口。国际站继续使用其独立字幕接口。

---

查看可用字幕及筛选结果，不下载字幕文件：
```
BBDownT -info --sub-only "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

下载中英文字幕，同语言优先选择普通(CC)字幕，没有时保留AI字幕：
```
BBDownT --sub-only --subtitle-language zh,en --ai-subtitle-policy prefer-human "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

`--subtitle-language`用逗号分隔多个语言，不区分大小写。`zh`、`en`会匹配同一语言族的字幕，例如`ai-zh`、`en-US`；`zh-Hans`、`ai-zh`等带连字符的代码只匹配对应语言。不指定时不限制字幕语言。

`--ai-subtitle-policy`支持以下选项：

| 选项 | 含义 |
| --- | --- |
| `exclude` | 排除AI字幕 |
| `include` | 包含AI字幕 |
| `prefer-human` | 同语言族有普通(CC)字幕时跳过AI字幕，否则保留AI字幕 |
| `only` | 仅下载AI字幕 |

不指定策略时沿用`--skip-ai`，默认跳过AI字幕；显式指定策略时优先使用该策略。语言和策略参数也可以写入配置文件。

手动选择需要下载的字幕，并允许AI字幕出现在候选中：
```
BBDownT --sub-only -ia --skip-ai false "https://www.bilibili.com/video/BV1qt4y1X7TW"
```
然后按照提示输入从1开始的字幕序号，支持逗号列表、范围、`ALL`或`NONE`。直接回车保留所有候选，输入错误会重新询问。使用`-info`时只显示列表，不进行交互。

`-p`、文件名模板和`--skip-subtitle`同样适用；没有符合条件的字幕时会给出提示。同语言存在多条字幕时，文件名会增加轨道标识，避免互相覆盖。

*PS: 程序先筛选语言，再应用AI策略，因此指定`zh-Hans`不会自动改选`ai-zh`。普通(CC)是平台分类，不保证人工校对；来源未知的字幕在`prefer-human`策略下会保留，但不会替代AI字幕。*

</details>

<details>
<summary>配音语言选择</summary>

查看视频当前及可选的配音语言。配音列表位于音视频流列表之后，默认版本标记为 `[默认]` 并在终端中以绿色显示；AI 版本标记为 `[AI]`，显式选择其他版本时另标记 `[当前]`：

```bash
BBDownT -info "BVxxxx"
```

如果列表中包含 `en-US`，可以选择这个版本，或仅保存它的音频：

```bash
BBDownT --audio-language en-US "BVxxxx"
BBDownT --audio-language en-US --audio-only "BVxxxx"
```

- 语言代码以该视频的 `-info` 列表为准，上面的 `en-US` 只是示例。一次选择一个代码，不区分大小写，但必须完整匹配；`en` 不会自动匹配 `en-US`。
- 不指定时沿用接口默认版本；需要原声时，选择列表中对应原声的代码。此功能使用平台已有配音，不生成翻译或配音。
- 目前仅支持默认 WEB 模式下的 DASH 音视频流，不能与 `-tv`、`-app`、`-intl`、`--sub-only`、`--cover-only`、`--danmaku-only` 一起使用。
- 找不到语言或接口未确认返回该版本时直接报错，不会静默改回默认版本。选择后重新获取整套音视频地址，视频画面也可能随平台翻译版本变化。
- 显式选择会在最终输出及主音视频临时文件名中加入后缀，如 `视频.audio-en-us.mp4` 或 `视频.audio-en-us.m4a`，防止和其他配音版本混淆。
- 配合 `--save-archives-to-file` 时，显式配音版本不读写默认配音的下载归档；常规混流模式由带语言后缀的输出文件判断是否已下载，`--skip-mux` 仍走已有原始流下载流程。
- `--language` 仍只设置封装文件的音轨语言标签，例如 `--language eng`。字幕仍由 `--subtitle-language` 和 AI 字幕策略选择，不会因切换配音自动改选。
- 参数也可写入配置文件。`-ia` 仍选择音视频规格，配音语言通过 `--audio-language` 指定。

</details>

<details>
<summary>空降助手（跳过恰饭片段）</summary>

---

BBDownT 可以从兼容 [BilibiliSponsorBlock](https://github.com/hanydd/BilibiliSponsorBlock) 的服务器查询视频中的恰饭、三连提醒等片段，然后写成章节或直接剪掉。程序不内置服务器地址，需要自行设置：
```
BBDownT --sponsor-server "https://服务器地址" --sponsor-action cut "https://www.bilibili.com/video/BV1qt4y1X7TW"
```

`--sponsor-action` 设置查到片段后的处理方式：

| 选项 | 含义 |
| --- | --- |
| `ask` | 每次询问，仅交互界面可用；交互界面默认使用 |
| `chapter` | 把片段写成章节 |
| `cut` | 直接剪掉片段 |
| `none` | 不处理；命令行默认使用 |

`--sponsor-categories` 设置要处理的片段类型，用逗号分隔，默认为 `sponsor,selfpromo,interaction`：

| 类型 | 含义 |
| --- | --- |
| `sponsor` | 恰饭 |
| `selfpromo` | 自我推广 |
| `interaction` | 三连提醒 |
| `intro` | 片头 |
| `outro` | 片尾 |
| `preview` | 预告回顾 |
| `filler` | 闲聊离题 |
| `music_offtopic` | 非音乐部分 |
| `padding` | 空白 |

这些参数也可以写入配置文件，或在交互界面的 `/settings` 中设置。剪掉片段需要 ffmpeg，以及与它放在同一目录的 ffprobe。

</details>

<details>
<summary>下载个人空间全部投稿</summary>

---

直接输入UP主的空间地址，可以导出该UP主的全部投稿视频地址：
```
BBDownT "https://space.bilibili.com/123456"
```
视频地址会保存到工作目录下的`UP主名称的投稿视频.txt`文件中。

如果你需要自动下载这些视频，可以加上`--download-all`：
```
BBDownT --download-all "https://space.bilibili.com/123456"
```
程序会先保存完整的视频地址文件，保存成功后再按顺序逐个下载。

默认每个视频下载完成后等待10秒再下载下一个，你可以使用如下命令调整间隔：
```
BBDownT --download-all --delay-per-video 15 "https://space.bilibili.com/123456"
```
将`--delay-per-video`设为`0`可以取消等待。如果一个视频有多个分P，分P之间的间隔仍然使用`--delay-per-page`设置。

其他下载参数也可以一起使用，例如只下载音频，并保存到指定目录：
```
BBDownT --download-all --audio-only --work-dir "./downloads" "https://space.bilibili.com/123456"
```

如果某个视频下载失败，程序会等待指定间隔后继续下载下一个，最后统一提示失败数量。有失败项时，命令会返回失败状态。

*PS: 这里只会读取本次生成的txt文件，暂不支持直接传入已有的txt文件。与`--only-show-info`同时使用时只导出视频地址。*

</details>

<details>
<summary>API服务器</summary>

启动服务器（自定义监听地址和端口）：

```shell
BBDownT serve -l http://0.0.0.0:12450
```

API服务器不支持HTTPS配置，如果有需要请自行使用nginx等反向代理进行配置

API详细请参考[json-api-doc2.md](./json-api-doc2.md)

</details>

# 命令行参数
目前命令行参数支持情况
```
Description:
  BBDownT是一个免费且便捷高效的哔哩哔哩下载/解析软件.

Usage:
  BBDownT <url> [command] [options]

Arguments:
  <url>  视频地址 或 av|bv|BV|ep|ss

Options:
  -tv, --use-tv-api                                            使用TV端解析模式
  -app, --use-app-api                                          使用APP端解析模式
  -intl, --use-intl-api                                        使用国际版(东南亚视频)解析模式
  --use-mp4box                                                 使用MP4Box来混流
  -e, --encoding-priority <encoding-priority>                  视频及音频编码的选择优先级, 用逗号分割 例: "hevc,av1,avc,flac,eac3,m4a"；与 -q 同时使用时越靠前越优先
  -q, --dfn-priority <dfn-priority>                            画质优先级,用逗号分隔 例: "8K 超高清, 1080P 高码率, HDR 真彩, 杜比视界"；与 -e 同时使用时越靠前越优先
  -info, --only-show-info                                      仅解析音视频和字幕信息，不下载；配合 --sub-only 仅列出字幕
  --show-all                                                   展示所有分P标题
  -aria2, --use-aria2c                                         调用aria2c进行下载(你需要自行准备好二进制可执行文件)
  -ia, --interactive                                           交互式选择音视频和字幕；字幕支持多选
  -hs, --hide-streams                                          不要显示所有可用音视频流
  -mt, --multi-thread                                          使用多线程下载(默认开启)
  --simply-mux                                                 精简混流，不增加描述、作者等信息
  --video-only                                                 仅下载视频；与 --audio-only 同时使用时下载两条独立主流并跳过混流，源不支持时失败
  --audio-only                                                 仅下载音频；与 --video-only 同时使用时下载两条独立主流并跳过混流，源不支持时失败
  --danmaku-only                                               仅下载弹幕
  --sub-only                                                   仅下载字幕
  --cover-only                                                 仅下载封面
  --skip-mux                                                   跳过混流步骤
  --skip-subtitle                                              跳过字幕下载
  --skip-cover                                                 跳过封面下载
  --force-http                                                 下载音视频时强制使用HTTP协议替换HTTPS（国内模式默认开启，国际模式默认关闭）
  -dd, --download-danmaku                                      下载弹幕
  -ddf, --download-danmaku-formats <download-danmaku-formats>  指定需下载的弹幕格式, 用逗号分隔, 可选 xml/ass, 默认: "xml,ass"
  --skip-ai                                                    跳过AI字幕下载(默认开启)
  --subtitle-language <subtitle-language>                      筛选字幕语言，逗号分隔；zh/en 匹配语言族，zh-Hans/ai-zh 精确匹配
  --ai-subtitle-policy <ai-subtitle-policy>                    字幕AI策略: exclude/include/prefer-human/only；显式指定时优先于 --skip-ai
  --sponsor-server <sponsor-server>                            空降助手兼容服务器地址；设置后会查询视频里的恰饭等片段
  --sponsor-action <sponsor-action>                            查到片段后的处理方式：ask 每次询问（仅交互界面），chapter 写成章节，cut 直接剪掉，none 不处理；交互界面默认 ask，命令行默认不处理
  --sponsor-categories <sponsor-categories>                    要处理的片段类型，逗号分隔，默认 sponsor,selfpromo,interaction；可选 sponsor,selfpromo,interaction,intro,outro,preview,filler,music_offtopic,padding
  --video-ascending                                            视频升序(最小体积优先)
  --audio-ascending                                            音频升序(最小体积优先)
  --allow-pcdn                                                 不替换PCDN域名, 仅在正常情况与--upos-host均无法下载时使用
  -F, --file-pattern <file-pattern>                            使用内置变量自定义单P存储文件名:
  
                                                               <videoTitle>: 视频主标题
                                                               <pageNumber>: 视频分P序号
                                                               <pageNumberWithZero>: 视频分P序号(按总分P数位数补零)
                                                               <pageNumberWithZero:N>: 视频分P序号(固定至少N位, 1～10)
                                                               <pageTitle>: 视频分P标题
                                                               <bvid>: 视频BV号
                                                               <aid>: 视频aid
                                                               <cid>: 视频cid
                                                               <dfn>: 视频清晰度
                                                               <res>: 视频分辨率
                                                               <fps>: 视频帧率
                                                               <videoCodecs>: 视频编码
                                                               <videoBandwidth>: 视频码率
                                                               <audioCodecs>: 音频编码
                                                               <audioBandwidth>: 音频码率
                                                               <ownerName>: 上传者名称
                                                               <ownerMid>: 上传者mid
                                                               <publishDate>: 收藏夹/番剧/合集发布时间
                                                               <videoDate>: 视频发布时间(分p视频发布时间与<publishDate>相同)
                                                               <apiType>: API类型(TV/APP/INTL/WEB)
  
                                                               默认为: <videoTitle>
  -M, --multi-file-pattern <multi-file-pattern>                使用内置变量自定义多P存储文件名:
  
                                                               默认为: <videoTitle>/[P<pageNumberWithZero:2>]<pageTitle>
  --mtime                                                      将文件的修改时间设为视频发布时间
  -p, --select-page <select-page>                              选择指定分p或分p范围: (-p 8 或 -p 1,2 或 -p 3-5 或 -p ALL 或 -p LAST 或 -p 3,5,LATEST)
  --language <language>                                        设置混流的音频语言(代码), 如chi, jpn等
  --audio-language <audio-language>                            选择配音语言，精确匹配 -info 列出的代码；仅默认WEB/DASH模式，输出文件附加语言后缀
  -ua, --user-agent <user-agent>                               指定user-agent；登录态默认使用持久化浏览器配置，匿名默认使用随机user-agent
  -c, --cookie <cookie>                                        设置字符串cookie用以下载网页接口的会员内容
  -token, --access-token <access-token>                        设置access_token用以下载TV/APP接口的会员内容
  --aria2c-args <aria2c-args>                                  调用aria2c的附加参数(默认参数包含"-x16 -s16 -j16 -k 5M", 使用时注意字符串转义)
  --work-dir <work-dir>                                        设置程序的工作目录
  --ffmpeg-path <ffmpeg-path>                                  设置ffmpeg的路径
  --mp4box-path <mp4box-path>                                  设置mp4box的路径
  --aria2c-path <aria2c-path>                                  设置aria2c的路径
  --upos-host <upos-host>                                      自定义upos服务器
  --force-replace-host                                         强制替换下载服务器host(默认开启)
  --save-archives-to-file                                      按视频和分P记录下载结果，用于后续跳过已完成的分P
  --delay-per-page <delay-per-page>                            设置下载合集分P之间的下载间隔时间(单位: 秒, 默认无间隔)
  --download-all                                               导出UP主空间TXT清单后，按清单逐条下载全部投稿
  --delay-per-video <delay-per-video>                          批量下载时视频之间的间隔秒数，默认10，0为不等待
  --host <host>                                                指定BiliPlus host(使用BiliPlus需要access_token, 不需要cookie, 解析服务器能够获取你账号的大部分权限!)
  --ep-host <ep-host>                                          指定BiliPlus EP host(用于代理api.bilibili.com/pgc/view/web/season, 大部分解析服务器不支持代理该接口)
  --tv-host <tv-host>                                          自定义tv端接口请求Host(用于代理api.snm0516.aisee.tv)
  --area <area>                                                (hk|tw|th) 使用BiliPlus时必选, 指定BiliPlus area
  --config-file <config-file>                                  读取指定的BBDownT本地配置文件(默认为: BBDownT.config)
  --debug                                                      输出调试日志
  --ui-lang <ui-lang>                                          界面语言：auto 跟随系统，zh 中文，en 英文
  --update                                                     将独立可执行程序更新到最新版本（测试版可更新到同版本号的后续测试版）；需单独使用
  --migrate                                                    手动迁移程序目录中的旧版BBDown配置、登录文件和下载记录
  --api-token <api-token>                                      服务器API鉴权Token，多个Token用半角逗号分隔，未配置时会自动生成
  -?, -h, --help                                               显示帮助
  --version                                                    显示版本

Commands:
  login      通过APP扫描二维码以登录您的WEB账号
  logintv    通过APP扫描二维码以登录您的TV账号
  loginintl  登录国际站 BiliBili（Bstation），默认使用国际版 App 扫码
  serve      以服务器模式运行
```

# 迁移

如果你使用的是BBDown，并且想更新至BBDownT，不需要繁琐的重新配置，可以直接使用迁移命令完成一键迁移。

首先将BBDownT放到老的BBDown目录内，使用一键命令

```bash
BBDownT --migrate
```

`--migrate`必须单独使用，不能与视频地址或其他参数同时使用。迁移程序所在目录中的文件，映射关系如下：

| 旧文件 | 新文件 |
| --- | --- |
| `BBDown.config` | `BBDownT.config` |
| `BBDown.data` | `BBDownT.data` |
| `BBDownTV.data` | `BBDownTTV.data` |
| `BBDownApp.data` | `BBDownTApp.data` |
| `BBDown.archives` | `BBDownT.archives` |

如果目标文件已经存在，程序会跳过该项，不会覆盖目标文件。迁移成功后，原文件会改名为带有`.migrated-时间戳`后缀的备份文件。迁移过程中出现错误时，命令会返回非零状态。

启用 `--save-archives-to-file` 后，新记录使用 `aid:cid`，每个分P独立归档。旧的 aid 记录保留：仅在原始视频页列表确认该 aid 只有一个分P时沿用；多P或页数未知时逐页检查，不把旧记录视为所有分P均已完成。只选一个分P也不会改变原始视频的页数判断。

# 贡献者

* [heipa24](https://github.com/heipa24)：番剧 DRM 报错（[#23](https://github.com/LOVAHE/BBDownT/pull/23)）、章节标题为空（[#26](https://github.com/LOVAHE/BBDownT/pull/26)）、网络中断后重试（[#28](https://github.com/LOVAHE/BBDownT/pull/28)）

# 致谢

* https://github.com/nilaoda/BBDown
* https://github.com/bggRGjQaUbCoE/PiliPlus
* https://github.com/Shane32/QRCoder
* https://github.com/icsharpcode/SharpZipLib
* https://github.com/protocolbuffers/protobuf
* https://github.com/grpc/grpc
* https://github.com/dotnet/command-line-api
* https://github.com/spectreconsole/spectre.console
* https://github.com/FFmpeg/FFmpeg
* https://github.com/gpac/gpac
* https://github.com/aria2/aria2
