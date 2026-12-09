# 儿童端迁移到 Android 平板 · 方案 v1

> 本轮目标：确定家长端 / 儿童端的分工与通信方式，完成工程重组和儿童端骨架；平板不在身边，APK 构建环境只做到“能准备的先准备”。

## 1. 结论摘要

- 家长端保留 Windows：现有 WPF 家长面板、ASP.NET Core Studio、AI 生成、素材包管理全部不动。
- 儿童端改为 Android 平板上的 .NET MAUI（C#）应用，只负责“看、听、练、记本机进度”。
- 两端通信走 **ADB 反向端口转发**（`adb reverse`）：平板里的 `127.0.0.1:5088` 就是电脑上的家长端服务端，儿童端无需知道电脑 IP，也不依赖同一 Wi-Fi。
- 儿童端把学习进度 POST 回家长端；家长端通过 `/api/child/devices` 读取汇总。学习数据仍以平板本地 SQLite 为准，家长端只收汇总。
- 工程已重组为 `Shared / Parent / Child / Server` 四层，家长端 + 服务端编译通过；儿童端骨架已完成，等待 Android 构建环境补齐后出 APK。

## 2. 目标与边界

| 项目 | 现在 | 本轮之后 |
| --- | --- | --- |
| 儿童端 | Windows WPF，全屏 | Android 平板 MAUI，横屏，大字号 |
| 家长端 | WPF 家长面板 + Studio | 单窗口五模块：学习预览 / 关卡管理 / 关卡创作 / 儿童平板 / 设置 |
| 素材与 AI | Python + DeepSeek | 不变 |
| 通信 | 同机 HTTP | ADB 端口转发 + HTTP；局域网作为后续备选 |
| 学习数据 | 电脑 SQLite | 平板 SQLite 为主，汇总上报家长端 |

不做的事：云账号、公网访问、多设备并发管理、iOS、应用商店发布、平板端家长功能。

## 3. 工程重组（已完成）

```text
PinYinLearn.sln
├─ src/
│  ├─ PinYinLearn.Shared/      net8.0   模型 + 素材包 + 进度 + 音频接口（两端共用）
│  ├─ PinYinLearn.Parent/      WPF     家长端单窗口：学习预览 + 关卡管理 + 关卡创作 + 儿童平板 + 设置
│  ├─ PinYinLearn.Child/       MAUI     net9.0-android 儿童端骨架
│  └─ PinYinLearn.Server/      ASP.NET  Studio + 素材包 + 儿童进度接收
├─ tools/                      Python   生成、AI、TTS、打包
└─ docs/                       本文档
```

- `PinYinLearn.App` 已重命名为 `PinYinLearn.Parent`，命名空间同步改为 `PinYinLearn.Parent.*`。
- 共用代码抽到 `PinYinLearn.Shared`：`PackManifest`、`LevelContent`、`WordCard`、`PackService`、`ContentService`、`ProgressService`、`AppDbContext`、`IAudioPlayer`。
- 平台相关部分保留在各自工程：WPF 的 NAudio、MaterialDesign、窗口；Android 的 MediaPlayer、资源解包、MAUI 样式。
- 素材生成脚本改为写入 `PinYinLearn.Parent/Assets/Packs`，并新增 `--with-child` 参数，把同一份素材包导出成儿童端 `Resources/Raw/packs` 与 `filelist.txt`。

## 4. 可移植性矩阵

| 现有能力 | Android 是否可行 | 处理方式 |
| --- | --- | --- |
| 素材包 JSON + WAV | 可行 | 原样复用；包体 34.7 MB，随 APK 内置或首次同步 |
| 内容加载 `ContentService` | 可行 | 已抽到 Shared，路径由 `LoadedPack.RootPath` 决定 |
| 素材同步 `PackService` | 可行 | HttpClient 不变；服务端地址由 `PackEnvironment.ServerUrl` 注入 |
| 进度 SQLite | 可行 | EF Core + SQLite 在 Android 可用；数据库放 `FileSystem.AppDataDirectory` |
| 音频播放 | 需替换 | NAudio 仅 Windows；儿童端使用 `Android.Media.MediaPlayer` |
| MaterialDesignInXaml | 不可用 | MAUI 用自带控件 + 自定义样式（已建 `Colors.xaml` / `Styles.xaml`） |
| 无边框全屏窗口 | 不需要 | Android 全屏 + 横屏锁定；状态栏由系统管理 |
| 三阶段进度/星星逻辑 | 可行 | 进度接口已共用；儿童端按平板布局重写展示层 |
| Studio 页面 / AI 生成 | 留在电脑 | 儿童端不调用 DeepSeek |
| 家长面板 | 留在电脑 | 平板端不提供家长入口 |

已知 Android 差异：

- `AppContext.BaseDirectory` 内的 APK 资源不是普通文件，内置素材必须先解压到应用私有目录。
- 默认禁止明文 HTTP，`AndroidManifest.xml` 已加 `usesCleartextTraffic="true"`（仅本地开发）。
- 应用退到后台可能被系统回收，进度必须即时落库，不能只放内存。
- 触摸目标建议不小于 64dp；儿童端字号从 20sp 起步，正文 25sp，目标字 86–170sp。

## 5. ADB 通信方案

### 5.1 数据方向

```text
家长端电脑                                     Android 平板
┌──────────────────────────┐   adb reverse    ┌──────────────────────────┐
│ ASP.NET Core 127.0.0.1:5088 │ ◄──────────────► │ 儿童端 http://127.0.0.1:5088 │
│  - /api/packs                │   USB 数据线      │  - 拉取素材包 / 音频          │
│  - /api/child/progress       │                  │  - 上报学习进度汇总           │
│  - /api/child/devices        │                  │  - 本地 SQLite 为权威数据     │
└──────────────────────────┘                  └──────────────────────────┘
```

- 部署时执行：`adb reverse tcp:5088 tcp:5088`。
- 儿童端默认 `server-url = http://127.0.0.1:5088`，可在应用偏好中改成局域网地址（后续版本再做设置页）。
- 断开 USB 后隧道消失，儿童端自动回退到本地素材包与本机进度，不影响学习。

### 5.2 为什么不用 adb push / adb pull

- Android 11+ 的分区存储限制 shell 访问 `/sdcard/Android/data/<包名>`，`adb pull` 取不到应用私有数据。
- `run-as` 只对 debuggable 包可用，正式包不可依赖。
- 走 HTTP + `adb reverse` 不依赖存储权限，也不需要 root，且同一套代码将来可直接切局域网。

### 5.3 家长端与平板

家长端左侧导航的“儿童平板”页提供：

1. 设备列表（`adb devices -l`，显示型号与连接状态）。
2. 选择 APK 并安装（`adb install -r`）。
3. 打开 5088 隧道（`adb reverse`）。
4. 启动儿童端（`am start` / `monkey`）。
5. 卸载儿童端（`adb uninstall`）。
6. 操作日志。

ADB 路径解析顺序：环境变量 `ADB_PATH` → `%USERPROFILE%\.pinyinlearn\adb_path.txt` → `D:\Android\android-sdk\platform-tools\adb.exe` → `%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe` → PATH。

### 5.4 家长端单窗口整合（已完成）

家长端只保留一个 WPF 主窗口，左侧固定导航五项：

| 模块 | 内容 |
| --- | --- |
| 学习预览 | 原 Windows 学习界面，仅家长查看，进度仍记本机 SQLite |
| 关卡管理 | 关卡列表、切换当前关卡、重置本关进度、打开素材目录 |
| 关卡创作 | WPF 内嵌 Studio：检查素材、AI 写 4 句、生成草稿、审核发布 |
| 儿童平板 | ADB 安装 APK、打开 5088 隧道、启动/卸载、操作日志、平板学情 |
| 设置 | 本机服务状态与启动、素材同步状态与检查更新、网页调试入口、AI 配置、ADB/APK 路径 |

- 家长端启动时由 `ServerLauncher` 静默拉起 ASP.NET Core 服务；服务退居后台 API，浏览器 Studio 仅作调试入口。
- 原 `ParentWindow`、`ChildDeviceWindow` 两个弹窗已删除，能力迁入上述页面。
- 学习预览保留是为了家长先看一遍内容；儿童端以平板上的操作与进度为准。

## 6. 本机环境现状（已实测可出 APK）

已具备：

- .NET SDK 9.0.308；工作负载 `maui-android 9.0.120`、`android 35.0.105`、`maui-windows 9.0.120`、`ios`、`maccatalyst`、`aspire`。
- **Android SDK**：Visual Studio 共享目录 `D:\ProgramData\Microsoft Visual Studio\Shared\Android\android-sdk`，含 `platforms;android-34/35`、`build-tools;35.0.0`、`platform-tools`（adb）。
- 另有独立 SDK `D:\Android\android-sdk`（仅 android-30，不足以编译 net9.0-android），本轮已把 platform-tools 补进该目录供 ADB 使用。
- JDK 11（`C:\Program Files\Microsoft\jdk-11.0.16.101-hotspot`）可编译；参考工程 `BLEControlWPF/AndroidApp/HeartAppAndroid` 的历史构建记录同样使用 JDK 11。
- 参考工程 `D:\Workspace\BLEControlWPF\AndroidApp\HeartAppAndroid` 是 net9.0-android MAUI 单工程，已产出 80 MB 调试 APK，说明本机具备完整 MAUI Android 能力。

实测结果（2026-12-03）：

- `maui-android` 工作负载已恢复安装。
- 设置 `ANDROID_HOME` 指向 VS 共享 SDK 后，`PinYinLearn.Child` 编译成功（0 错误，74 个 XAML/包提示警告）。
- 产物：`src/PinYinLearn.Child/bin/Debug/net9.0-android/com.pinyinbridge.child-Signed.apk`，约 49.8 MB。

真机实测（2026-12-06，荣耀平板 9 柔光版 HEY2-W19）：

- 系统 Android 13（API 33），物理 1600×2560、密度 340dpi，横屏逻辑尺寸约 **1205×753dp**。
- Debug 包使用 Fast Deployment 时，真机会因缺少程序集启动即崩；工程已固定 `EmbedAssembliesIntoApk=true`。
- Release 包仅打 arm64，v1.1 为 59.5 MB；已安装并在真机验证：启动、五页签、答题、音频、进度上报均正常。
- 素材包 v3，10 关 × 10 词，147 个音频；平板内置包按“包编号:版本号”重新解包，升级 APK 后会拿到新关卡与新音频。
- 选关面板可看到第 1–10 关的状态、星星与进度；第 2 关完成后“进入下一关”可直接加载第 3 关。
- Release 产物：`src/PinYinLearn.Child/bin/Release/net9.0-android/publish/com.pinyinbridge.child-Signed.apk`，另存一份到 `dist/PinYinLearn-Child-v1.1-arm64.apk`（`versionName 1.1` / `versionCode 2`）。

构建命令（必须带 SDK 环境变量）：

```powershell
$env:ANDROID_HOME = 'D:\ProgramData\Microsoft Visual Studio\Shared\Android\android-sdk'
$env:ANDROID_SDK_ROOT = $env:ANDROID_HOME
dotnet build src/PinYinLearn.Child -c Debug
# 发布给平板的安装包（arm64、自带程序集）
dotnet publish src/PinYinLearn.Child -c Release
```

> 建议把这两行写进用户环境变量，否则命令行构建会报 XA5300「找不到 Android SDK 目录」。

## 7. 平板侧准备（已完成）

1. 设置 → 关于平板 → 连续点击版本号开启开发者选项。
2. 开发者选项 → 打开 USB 调试；用数据线连接电脑，平板上确认授权。
3. 电脑执行 `adb devices`，状态应为 `device`。
4. 家长端打开“儿童平板” → 安装 APK → 打开 5088 隧道 → 启动儿童端。
5. 首次启动若无内置素材包，需要保持隧道在线完成一次同步。

## 8. 儿童端设计规范（已落到 MAUI 骨架）

- 横屏锁定，底部 5 个大标签：故事 / 字词卡 / 识字 / 识拼音 / 跟读；统一为“左图标 + 右文字”单行，标签名与关卡内阶段标题完全一致。
- 目标字统一用琥珀色 + 加粗标出：故事全文、故事句子、字词卡、答题题干、跟读页保持一致。
- 故事页先给出整段故事并标出本关要学的字，再逐句带拼音听读；说明文字只保留“点句子听读音”，不再放教学设计类长句。
- 字词卡只显示整词，拼音在词上方、与词字号接近（36 / 40）；目标字在词中变色，卡片高度明显压缩，4 列网格。
- 识字 / 识拼音 / 跟读三页各自只显示自己的进度条（识字、识拼音、跟读），不再重复展示三关进度。
- 识字 / 识拼音题干显示整词（目标字变色），用词义消除多音字歧义；答错只标红所选项并允许重答，答对后“反馈 + 下一题”在居中区域内横向排列（`Spacing=14`、高 60dp），不再左右分贴屏幕两侧。
- 完成面板只给出进入下一阶段的按钮；重置入口唯一：跟读全部完成、且本关三阶段都完成时，跟读完成页出现“重学本关”（`icon_replay`），识字 / 识拼音页与小题右侧不再出现“重置关卡”。
- 顶部“第 N / 10 关”按钮打开选关面板：5×2 卡片显示每关标题、状态、星星与进度，可随时跳到任意一关；每关进度独立。
- 跟读全部完成后优先显示“进入下一关”，最后一关改为“回到选关”；选关面板同时提供“重学本关”。
- 字号：页面标题 28，正文 26，题目字 90–110，按钮 20–26；触控区：主按钮高 72–76dp，选项 320×118dp，标签高 96dp。
- 颜色：米白底 + 墨色字 + 青绿主色 + 琥珀奖励色，对比度满足儿童远距离阅读；反馈靠整块按钮变色，不依赖细小图标。
- 音频：每张卡、每句故事、每道题都可点按播放，不要求孩子读文字说明。

### 8.1 视觉素材与背景（v1.1）

- 统一风格：奶油米白底 + 青绿 + 琥珀，手绘绘本感、粗描边、无渐变高光；生成提示词与主图都留在 `artifacts/ui-assets/source/`。
- 背景层：`Resources/Images/ui_background.jpg`（2048×1280，278 KB）铺满页面，上用 `BoxView Color=Cream Opacity=0.72` 压一层，既保留约 28% 画面又不干扰文字。`csproj` 设 `Resize="false"`，只保留单份 `res/drawable`，避免多密度版本让 APK 多出十几 MB。
- 图标组：底部标签 `tab_story/cards/char/pinyin/read.png`（34dp），功能图标 `icon_star`、`icon_play`、`icon_speaker`、`icon_check`、`icon_close`、`icon_replay`、`icon_arrow_right`、`icon_arrow_down`、`icon_sparkle`（24dp），深色主按钮使用 `icon_arrow_right_white`、`icon_check_white` 白色变体；奖励块 `star_tile.png`（64dp）。
- 应用图标与启动页：`Resources/AppIcon/appicon.png`（桥 + 书 + 星星）配奶油底 `#F7F3EA`；`Resources/Splash/splash.png` 同底色、`BaseSize 200,200`。旧 SVG 图标已移到 `artifacts/ui-assets/legacy/`，避免 resizetizer 继续生成旧图。
- 素材生产：`tools/process_ui_assets.py` 负责去品红背景、trim/pad、九宫格切片、生成白色图标变体、缩放 2048×1280 背景与 1024 应用图/启动图，并把成品复制到 `Resources/Images`、`Resources/AppIcon`、`Resources/Splash`；原始大图、分类切片、旧资源都留在 `artifacts/ui-assets/{source,icons/tabs,icons/functions,background,app,legacy}`，与工程资源隔离。
- MAUI 注意：Button 的 `ImageSource` 按图片原始 dp 渲染，必须给 `MauiImage` 设 `BaseSize`（icon 24、tab 34、star_tile 64），否则 128px 图标会撑成 128dp。

## 9. 已完成的代码改动

- `src/PinYinLearn.Parent/`：改名、引用 Shared、新增 `Services/AdbService.cs`、`Services/ServerLauncher.cs`、`Services/ChildProgressService.cs`；主窗口改为左侧导航单窗口，新增 `Views/LevelsView`、`Views/StudioView`、`ViewModels/StudioViewModel`、`Views/DevicesView`（含平板学情）、`Views/SettingsView`（含素材同步状态与手动检查）；原 `ParentWindow`、`ChildDeviceWindow` 已删除。
- `src/PinYinLearn.Shared/`：模型、`PackService`（新增 `PackEnvironment`）、`ContentService`（故事目标字标记）、`ProgressService`（支持自定义数据库路径）、`IAudioPlayer`。
- `src/PinYinLearn.Child/`：MAUI 工程、五页签主界面、`AndroidAudioPlayer`、`ChildRuntime`（路径、按素材包版本号重新解包、设备号）、`ProgressSyncService`、横屏与明文 HTTP 配置；平板适配：全屏隐藏状态栏、字词卡 4 列整词卡、三关独立进度条、答错重答、完成面板与重置本关、10 关选关与逐关进度、仅 arm64 打包；v1.1 完成界面重构：绘本背景 + 半透明遮罩、全套图标、居中答题反馈、标签与阶段同名、重置入口收敛到跟读完成页。
- `src/PinYinLearn.Server/`：新增 `POST /api/child/progress`、`GET /api/child/devices` 与 `ChildProgressStore`。
- `tools/build_pack.py`：输出目录改到 Parent，新增 `--with-child` 导出儿童端内置素材与文件清单。
- `tools/process_ui_assets.py`：素材后处理（去底、裁剪、切片、白色变体、尺寸与格式转换），成品写入 `Resources`，源图与分类切片留在 `artifacts/ui-assets`。

## 10. 里程碑

| 阶段 | 内容 | 状态 |
| --- | --- | --- |
| M1 | 工程重组、家长端/服务端编译通过 | 完成 |
| M2 | 儿童端 MAUI 骨架与设计规范 | 完成，已编译 |
| M3 | ADB 部署窗口 + 进度回传接口 | 完成（无真机验证） |
| M4 | 补齐 Android 构建环境，出首个 APK | 完成：49.8 MB 调试 APK |
| M5 | 家长端单窗口整合（五模块 + 服务自启） | 完成，已在本机逐页验证 |
| M6 | 真机安装、隧道、进度回传联调 | 完成：荣耀平板 9 实测 |
| M7 | 平板分辨率适配与首版 Release APK | 完成：1205×753dp，58.5 MB arm64 |
| M8 | 10 关选关、逐关进度与客户端学情/同步 | 完成：素材包 v3，真机验证 |
| M9 | 儿童端 UI 重构与素材化（背景、图标、应用图标、启动页、重置入口收敛） | 完成：v1.1，真机验证 |
| M10 | 局域网直连备选、平板设置页、多设备管理 | 后续 |

## 11. 风险与待确认

1. **工作负载**已恢复；若再次丢失，用 `dotnet workload install maui-android` 重装。
2. **SDK 路径**：必须显式设置 `ANDROID_HOME` 指向 VS 共享 SDK，否则命令行构建报 XA5300。
3. **MAUI 真机行为**：`RelativeSource AncestorType` 绑定、`MediaPlayer`、全屏隐藏状态栏均已在荣耀平板 9 上确认正常。
4. **APK 体积**：Release 59.5 MB，主要来自内置 34.7 MB 音频；背景图已固定单密度，若还需压缩可改为首次联网同步、APK 只带占位素材。
5. **ADB 依赖**：USB 调试对家长有学习成本；后续可增加“Wi-Fi ADB”或局域网 HTTP 两种备选。
6. **断开隧道后的同步**：答题后会推送一次；断线时静默丢弃，重连后需下一次进度变化才会补报。建议后续在启动时补一次全量上报。家长端“平板学情”展示的是最近一次成功上报。
7. **儿童误触退出**：已加沉浸式全屏并隐藏状态栏；返回键拦截尚未做，家长可用系统手势退出。
