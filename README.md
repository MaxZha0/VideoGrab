# VideoGrab — 多平台视频下载工具

基于 .NET Framework 4.8 / WinForms 的 Windows 桌面下载器，支持批量链接提取、下载历史与 Chrome / Edge 浏览器插件联动。

## 运行

```
output\VideoGrab.exe
```

## 功能

- **链接下载**：粘贴单个/多个分享链接（每行 1 个，最多 30 个），点击「提取」解析；结果拆分为视频 / 音频 / 封面图片三类行，可切换清晰度、批量下载、单行下载/取消、打开文件或所在目录。
- **视频抠像**：选择或拖入本地视频，自动抠出主体，导出带 Alpha 通道的 ProRes 4444 MOV（`原文件名_抠像.mov`，保存在原视频同目录），可直接拖入 Premiere 放在原画面上一层使用，保留原音频。常规镜头用 u2netp 逐帧快速处理；近景/特写等轻量模型不可靠的镜头自动改用 BiRefNet-lite（优先 DirectML 显卡加速，失败回退 CPU）按关键帧抠像并插值过渡。
- **下载历史**：每次下载成功后记录网站链接、资源名称与下载时间，保存到 `%APPDATA%\VideoGrab\history.json`（同一链接只保留最新一条）；每条记录支持「再次提取」回到链接下载页重新解析，也可单独删除，顶部「全部删除」可清空全部记录。
- **浏览器插件**：附带 Chrome / Edge Manifest V3 扩展（`chrome-extension`，构建时复制到 `output\chrome-extension`）。在支持的页面右下角显示下载按钮，点击后通过 Native Messaging 调用 VideoGrab 自动提取（不自动下载）；程序已运行时会把窗口带到最上层。插件页提供一键打开扩展页、打开扩展目录和安装本地通信组件。
- **保存路径**：底部直接编辑或更改文件夹；配置保存到 `%APPDATA%\VideoGrab\config.json`，默认使用系统「下载」文件夹。
- **设置页**：yt-dlp / ffmpeg 路径、Cookie 来源浏览器、代理地址、并发数、提取后自动下载。代理留空自动读取 Windows 系统代理，填 `direct` 强制直连；B 站链接在自动代理模式下改为直连以避免 HTTP 412。
- **检查更新**：显示当前 yt-dlp 版本，通过 GitHub Release 列表查询可更新版本并逐行下载覆盖 `output\tools\yt-dlp.exe`。
- **左侧导航**：链接下载、下载历史、浏览器插件、视频抠像、检查更新、设置。

## 支持平台（已实测）

- **yt-dlp**：B站、小红书、微博、央视网、虎牙、今日头条、Twitter（X）、Pornhub
- **原生实现**：抖音（`Core/Douyin.cs`）、新华网（`Core/Xinhua.cs`）、耳聆网（`Core/Ear0.cs`，未登录状态只下载试听 MP3，原始 WAV 需登录账号）
- 其他 yt-dlp 支持的站点未逐一实测；YouTube 可能触发登录/bot 校验，斗鱼当前提取器不可用。

## 工程结构

```
VideoGrab/
  tools/yt-dlp.exe
  tools/models/birefnet-lite.onnx  高精度主体抠像模型（构建时复制到 output\models\）
  tools/models/u2netp.onnx         轻量逐帧抠像/兜底模型（构建时复制到 output\models\）
  chrome-extension/          Chrome / Edge 扩展源码（manifest.json / background.js / content.js / icons）
  src/
    VideoGrab.csproj  Program.cs  app.manifest  VideoGrab.ico
    Core/  AppSettings.cs  MediaItem.cs  YtDlp.cs  MediaBuilder.cs  Downloader.cs
           Douyin.cs  Xiaohongshu.cs  Xinhua.cs  Ear0.cs  ProxyResolver.cs
           VideoMatting.cs  DownloadHistory.cs  BrowserPluginInstaller.cs  NativeHost.cs  MiniJson.cs
    UI/    Theme.cs  Icons.cs  Sidebar.cs  InputControls.cs  Buttons.cs
           EmptyStateView.cs  ResultList.cs  LinkDownloadPage.cs
           HistoryPage.cs  BrowserPluginPage.cs  MattingPage.cs  SettingsPage.cs  UpdatePage.cs  MainForm.cs
  output/                    构建产物（已忽略）：VideoGrab.exe、tools\yt-dlp.exe、models\、chrome-extension\、DirectML.dll、onnxruntime.dll
```

## 编译

```
dotnet build src\VideoGrab.csproj -c Release
```

- 构建产物输出到 `output\`，关闭 pdb / exe.config 生成；JSON 使用 .NET Framework 自带的 `System.Web.Extensions`。视频抠像依赖 x64 版 `Microsoft.ML.OnnxRuntime.DirectML` 1.20.1（DirectML.dll + onnxruntime.dll）以及 `tools\models\` 下的 `birefnet-lite.onnx`、`u2netp.onnx`，其余功能无第三方 DLL。
- 仅使用 `Microsoft.NETFramework.ReferenceAssemblies` 1.0.3 作为 net48 编译期引用程序集。
- 扩展安装：Chrome 打开 `chrome://extensions` 开启开发者模式 →「加载已解压的扩展程序」→ 选择 `output\chrome-extension`，并在程序「浏览器插件」页点击「安装本地通信组件」。