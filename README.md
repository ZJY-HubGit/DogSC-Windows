<p align="center">
  <img src="upstream/Resources/AppIconMaster.png" width="104" alt="DogSC 图标">
</p>

<h1 align="center">DogSC for Windows</h1>

<p align="center">从屏幕顶部开始录制，在同一条时间线上剪辑画面、校对字幕和调整运镜。</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-1769AA?style=flat-square" alt="Windows 10 和 11">
  <img src="https://img.shields.io/badge/架构-x64-30363D?style=flat-square" alt="x64">
  <img src="https://img.shields.io/badge/上游版本-v0.2.1-30363D?style=flat-square" alt="基于 v0.2.1">
</p>

<p align="center">
  <a href="#下载与运行"><b>下载与运行</b></a> ·
  <a href="#从源码构建">从源码构建</a> ·
  <a href="Windows/ai-help-zh.txt">AI 使用说明</a> ·
  <a href="https://github.com/laogou717/dogsc">macOS 原项目</a>
</p>

![Windows 编辑器实拍。左侧为 AI 对话，中间是人物短片预览，底部可以看到三段剪辑和两段缩放。](docs/images/editor.jpg)

这是基于 **DogSC v0.2.1** 的非官方 Windows 移植版。录制条、编辑器布局和项目导入参考了神烦老狗的 macOS 版本；Windows 端使用 C#、WinForms、WPF 和 FFmpeg 实现。[上游基准源码](https://github.com/laogou717/dogsc/tree/cac5ae55c34ea95197b2edba17fd0173bd688910)

## 下载与运行

1. 在本仓库的 **Releases** 页面，下载资产 **`DogSC-v0.2.1-Windows-x64.zip`**，完整解压到一个可写的文件夹。适用于 Windows 10／11 x64，需要 .NET Framework 4.8 和 Microsoft Visual C++ v14 x64 运行库。[微软运行库下载](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)
2. 第一次双击 **`Start-DogSC.cmd`**。它会下载并校验视频工具、离线字幕模型等组件，首次下载约 540 MiB，建议预留 1.5 GB 磁盘空间。中断后可以重新运行。
3. 准备完成后，双击文件夹里的 **`DogSC.exe`** 即可启动。离线也能录制、剪辑和识别字幕；移动程序时请带上整个文件夹。

当前发布的 EXE 未作代码签名。Windows 11 开启「智能应用控制」时可能阻止启动，公司或学校管理的设备也可能限制运行。遇到「应用程序控制策略已阻止此文件」时，个人设备可等待提供受信任签名的版本，受管设备可联系管理员核准。[微软智能应用控制说明](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)

## 从录制到导出

<p align="center">
  <img src="docs/images/recording.png" width="350" alt="Windows 悬浮录制条，包含计时、标记、暂停和停止按钮">
</p>

| 步骤 | 怎么用 |
| --- | --- |
| 录制 | 顶部录制条可选择显示器、窗口或区域，同时录入系统声音和麦克风。点红色按钮开始，按 **Ctrl+Alt+M** 在口误或重点处留标记，按 **Ctrl+Alt+R** 结束并进入编辑器。 |
| 剪辑 | 波形显示在片段缩略图下方。拖动播放头，按 **Ctrl+B** 分割。右键可调速、复制、移动片段或分离声音。背景、留白、圆角、手动缩放和摄像头叠加在右侧调整。 |
| 字幕 | 打开左栏「字幕 → 语音识别」，用本地 Whisper 转录，校对后应用。支持双语字幕和 SRT 导入、导出。 |
| AI 助手 | 按 **Ctrl+K** 打开左侧对话。先在「设置 → AI → 配置连接」连接自己的 API 或本机 Codex CLI，再输入「在第 3 秒分割主轨」。预览操作后确认应用，**Ctrl+Z** 可撤销。 |
| 保存与导出 | **Ctrl+S** 保存为 `.dogscwin` 工程，**Ctrl+E** 导出 MP4 或 M4A。工程引用原始素材，迁移时请一并复制视频、摄像头轨和光标轨迹。 |

macOS 工程可通过 `project.json` 导入并另存。部分样机、3D 效果和项目参数的呈现有平台差异。USB 录制 iPhone／iPad 还需要 Apple 设备支持和匹配的驱动，实体设备兼容性尚未逐机验证。[完整操作指南](Windows/zh-guide.txt)

AI 请求会将指令、近期对话摘要、时间线摘要、素材名称和已有字幕文字发给所选服务。仅使用本机 Whisper 生成字幕时，音频在本地处理。首页截图使用了本地演示服务。[AI 配置、用例与数据说明](Windows/ai-help-zh.txt)

## 从源码构建

在 **Windows 10／11 x64** 上，用 **64 位 Windows PowerShell 5.1** 进入仓库根目录。构建脚本使用 .NET Framework 4.8 自带的 C# 编译器以及 Windows 的 WinMetadata。首次完整构建需要联网还原依赖。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Windows\Tools\restore-dependencies.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Windows\build.ps1
.\DogSC-Windows-x64\DogSC.exe
```

| 目标 | 在仓库根目录运行 |
| --- | --- |
| 仅编译主程序与 USB 桥接器 | `.\Windows\build.ps1 -CompileOnly` |
| 生成 GitHub Release 用的便携 ZIP | 完整构建后运行 `.\Windows\Portable\prepare-public.ps1` |
| 为当前机器制作含运行组件的单文件 EXE | 完整构建后运行 `.\Windows\Portable\package.ps1` |
| 验证导入、剪辑、带声音的视频导出 | `.\Windows\Tests\VerifyPackage.ps1` |

依赖还原脚本支持 `-CacheDirectory` 和 `-Offline`。公开 ZIP 从组件发布方或固定的上游资源快照取得依赖。准备好的运行目录和本地自解压 EXE 含有第三方程序、模型和字体，各项许可见依赖清单。[依赖、固定版本与许可证](docs/dependencies.md)

## 项目结构

| 路径 | 内容 |
| --- | --- |
| [Windows](Windows/) | 录制、时间线、渲染、AI 对话和 Windows 界面 |
| [Windows/Portable](Windows/Portable/) | 便携 ZIP、首次启动入口与单文件打包工具 |
| [Windows/Tests](Windows/Tests/) | 媒体导入导出、录制保存、编辑器与界面回归测试 |
| [upstream](upstream/) | 来自固定 macOS 版本的图标、语言资源、字体说明及原始许可 |

## 致谢与许可

感谢 **神烦老狗** 开源 DogSC。Windows 主程序按 MIT 许可发布，USB 桥接器按 GPL-3.0-only 发布。FFmpeg、iPhoneMirror、Rive、Whisper、字体及测试素材分别沿用其原有条款。截图中的格蕾丝·霍珀肖像来自美国海军，由 Matplotlib 样例数据提供。[MIT 许可](LICENSE) · [上游许可](upstream/LICENSE) · [第三方来源](docs/dependencies.md)

由 GPT 6.2 Astra移植
