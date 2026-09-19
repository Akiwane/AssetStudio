# AssetStudioModAvalonia

[![Upstream](https://img.shields.io/badge/upstream-aelurum%2FAssetStudio-blue)](https://github.com/aelurum/AssetStudio)
[![Based on](https://img.shields.io/badge/based%20on-Perfare%2FAssetStudio-lightgrey)](https://github.com/Perfare/AssetStudio)
[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Avalonia](https://img.shields.io/badge/GUI-Avalonia%2011-8B5CF6)](https://avaloniaui.net/)
[![AI Coding](https://img.shields.io/badge/AI%20Coding-generated-orange)](#ai-coding-声明--disclaimer)

本仓库是 [AssetStudioMod](https://github.com/aelurum/AssetStudio) 的本地衍生版本：解析核心沿用 AssetStudio / AssetStudioMod，桌面界面改为 **Avalonia**，并增加贴图磁盘写回、批量透明、会话备份等能力。

---

## AI Coding 声明 / Disclaimer

> **本仓库中由本分支新增或改写的代码（含 Avalonia GUI、贴图写回、批量透明、时间倒流、跨平台打包相关改动等）主要由 AI 辅助编写。**
>
> 这不是经过完整人工审计的产品级软件。AI 生成代码可能包含逻辑错误、边界遗漏、平台差异和安全隐患。请自行审查、测试后再使用；因使用本工具造成的数据损坏、资产丢失或其他损失，维护者不承担责任。
>
> 上游 [Perfare/AssetStudio](https://github.com/Perfare/AssetStudio) 与 [aelurum/AssetStudio](https://github.com/aelurum/AssetStudio) 的作者 **并未** 参与本分支的 AI 改写，也不对本衍生版本负责。
>
> This fork’s new/rewritten parts (Avalonia GUI, on-disk texture patch, batch transparency, session rewind, packaging changes, etc.) were **largely written with AI assistance**. Treat it as experimental. Review and test before use. Upstream authors are not responsible for this derivative.

**本仓库、本工具、原作者、修改者以及本分支的 AI 改写均与 Unity Technologies 及其关联公司无关，未获其赞助或授权。**

---

## 功能概览

### 解析与导出（继承自 AssetStudio / AssetStudioMod）

- Unity 版本：**1.7 – 6000.2**；团结引擎 **Tuanjie 1.0 – 1.6**（部分）
- 资源类型：
  - **Texture2D / Texture2DArray**：png、tga、jpeg、bmp、webp
  - **Sprite**：从 Texture2D 裁切后导出；支持带 alpha mask 的 Sprite
  - **AudioClip**：mp3、ogg、wav、m4a、fsb；FSB 可转 WAV(PCM)
  - **Font**：ttf、otf
  - **Mesh**：obj
  - **TextAsset**、**MovieTexture**、**VideoClip**
  - **Shader**（Unity &lt; 2021）
  - **MonoBehaviour**：json
  - **Animator**：绑定 AnimationClip 后导出 FBX
- AssetStudioMod 增强：Live2D Cubism 导出、Switch swizzle 贴图、WebP、UnityCN 加密包检测（仅检测，不解密）
- CLI（Windows / Linux / macOS）

### 本分支新增

| 能力 | 说明 |
| --- | --- |
| Avalonia GUI | 跨平台桌面界面，布局对齐原 WinForms：场景树、资源列表、预览、Dump |
| 贴图磁盘写回 | 修改贴图像素后按原长度写回 `image_data`；解包目录再打回原始 UnityFS / `.tj3d`（LZ4HC） |
| 批量透明 | 将选中贴图像素置透明，可维护批量列表后一次处理 |
| 时间倒流 | 会话备份（`.asbak`，默认写系统临时目录），可回滚写回操作 |
| 主题 | System / Light / Dark |
| macOS 发布 | `osx-arm64` 自包含发布，可打成 `.app` / `.dmg` |

写回约束：替换数据必须与原始 `image_data` **等长**；不支持 UnityCN 加密包。解包后再打包时，使用官方 UnityFS + LZ4HC（Unity 5.3+ 各平台均支持该压缩）。

---

## 运行环境

| 程序 | 运行时 |
| --- | --- |
| Avalonia GUI（本分支） | [.NET 8](https://dotnet.microsoft.com/download/dotnet/8.0)（自包含发布不需要本机安装 SDK） |
| CLI（`net8`） | Windows：.NET Desktop Runtime 8；Linux / macOS：.NET Runtime 8 |
| 上游 WinForms GUI | 见 [aelurum/AssetStudio](https://github.com/aelurum/AssetStudio)（本解决方案默认构建 Avalonia + CLI） |

macOS 最低建议 **12.0**。Apple Silicon 使用 `osx-arm64` 产物。

---

## 构建

需要：.NET 8 SDK。FBX 原生工程若要完整编译，需安装 [FBX SDK 2020.2.1](https://www.autodesk.com/developer-network/platform-technologies/fbx-sdk-2020-2-1) 并改工程里的 include / lib 路径。日常跑 GUI / CLI 可直接用仓库内预置的原生库。

跨平台解决方案：

```bash
dotnet build AssetStudio.CrossPlatform.sln -c Release
```

仅 GUI：

```bash
dotnet run --project AssetStudioAvalonia/AssetStudioAvalonia.csproj -c Release
```

### 发布 macOS（osx-arm64）

**必须关闭裁剪。** Avalonia 编译后的 XAML 依赖反射；`PublishTrimmed=true` 会留下残缺的 `Avalonia.Markup.Xaml.dll`，启动时主线程 `abort()`（看起来像 SIGABRT）。

往同一输出目录增量发布时，旧的裁剪 DLL **不会被覆盖**。发布前先删掉输出目录：

```bash
rm -rf ./publish-osx
dotnet publish AssetStudioAvalonia/AssetStudioAvalonia.csproj \
  -c Release -r osx-arm64 --self-contained true \
  -p:PublishTrimmed=false \
  -o ./publish-osx
```

检查 `publish-osx/Avalonia.Markup.Xaml.dll` 大约 **83KB**，且包含 `get_IntermediateRootObject`。约 41KB 的文件是裁剪残留，不能用。

将产物拷进 `AssetStudio.app/Contents/MacOS/`，`Info.plist` 的 `CFBundleExecutable` 设为 `AssetStudioModAvalonia`。自包含目录里有大量未签名 DLL，签名需要 `--deep`，并关闭 library validation（JIT）：

```bash
codesign --force --deep --sign - \
  --entitlements entitlements.plist \
  AssetStudio.app
```

`entitlements.plist` 至少包含：

- `com.apple.security.cs.allow-jit`
- `com.apple.security.cs.allow-unsigned-executable-memory`
- `com.apple.security.cs.disable-library-validation`

未公证的 `.app` 首次打开可能被隔离，可执行：`xattr -cr AssetStudio.app`。

崩溃时（Finder 打开没有控制台）会写：

- `~/Library/Application Support/AssetStudioModAvalonia/crash.log`
- `/tmp/assetstudio-crash.log`

---

## GUI 用法

### 加载

- **File → Load file / Load folder**：加载资源或 AssetBundle。
- Bundle 默认在内存中解压，体积大时占用高。可先 **Extract file / Extract folder** 解压到磁盘再加载。
- 支持拖放文件 / 文件夹。

### 浏览

- **Scene Hierarchy**：场景树。
- **Asset List**：名称、Container、类型、PathID、大小；支持搜索与按类型过滤。
- **Preview / Dump**：预览与结构转储。超大资源会跳过预览以免卡住界面。

### 导出

使用 **Export** / **Model** 菜单导出资源、模型、Live2D、Animator。

首次导出 **MonoBehaviour** 时需要指定程序集目录（通常是 `Managed`）。Il2Cpp 请先用 [Il2CppDumper](https://github.com/Perfare/Il2CppDumper) 生成 dummy dll，再选该目录。

### 贴图写回与批量透明

1. 在 Asset List 中选中贴图，右键 **设为透明**，或 **加入批量处理列表** 后使用 **操作 → 批量透明**。
2. 写回只改磁盘上的原始数据块，并尽量打回原来的 UnityFS / `.tj3d`。
3. 加载整个目录并修改其中的 `data.tj3d` 时，**不必重新导入**即可继续操作。
4. **操作 → 时间倒流** 可查看并恢复本次会话的备份。

---

## CLI 用法

完整参数见 [AssetStudioCLI/ReadMe.md](AssetStudioCLI/ReadMe.md)。

```bash
# 统计各类型数量
AssetStudioModCLI <资源目录> -m info

# 导出全部支持类型
AssetStudioModCLI <资源目录>

# 只导出贴图 / Sprite / 音频
AssetStudioModCLI <资源目录> -t tex2d,sprite,audio

# 指定输出目录
AssetStudioModCLI <资源目录> -o <输出目录>

# Dump
AssetStudioModCLI <资源目录> -m dump -o <输出目录>

# Live2D
AssetStudioModCLI <资源目录> -m live2d
```

便携版（.NET 6+）：`dotnet AssetStudioModCLI.dll <资源目录>`。

---

## 工程结构

| 项目 | 说明 |
| --- | --- |
| `AssetStudio` | 资源解析核心 |
| `AssetStudioUtility` | 导出、贴图解码、FBX 等工具层 |
| `AssetStudioAvalonia` | 跨平台 GUI（本分支主界面） |
| `AssetStudioCLI` | 命令行 |
| `AssetStudioGUI` | 上游 WinForms GUI（Windows） |
| `AssetStudio.PInvoke` / `*Native` | 原生库封装（FBX、贴图解码、FMOD、Oodle） |

跨平台请用 `AssetStudio.CrossPlatform.sln`；完整 Windows 解决方案仍为 `AssetStudio.sln`。

---

## 开源依赖

### Texture2DDecoder

- [Ishotihadus/mikunyan](https://github.com/Ishotihadus/mikunyan)
- [BinomialLLC/crunch](https://github.com/BinomialLLC/crunch)
- [Unity-Technologies/crunch](https://github.com/Unity-Technologies/crunch/tree/unity)

### 压缩

- LZMA：[7-zip/sdk](https://www.7-zip.org/sdk.html)
- Oodle：[zao/ooz](https://github.com/zao/ooz)

### GUI

- [Avalonia](https://github.com/AvaloniaUI/Avalonia) 11.3.x

---

## 上游与游戏特化分支

- 原作：[Perfare/AssetStudio](https://github.com/Perfare/AssetStudio)
- 本仓库基于：[aelurum/AssetStudio](https://github.com/aelurum/AssetStudio)（AssetStudioMod）
- 游戏特化示例：[ArknightsStudio](https://github.com/aelurum/AssetStudio/tree/ArknightsStudio)

上游变更记录见 [CHANGELOG.md](CHANGELOG.md)。
