# 依赖与来源

公开源码包包含 Windows 端源码、测试、构建脚本和界面所需的上游资源。公开发行 ZIP 提供已编译的主程序与 USB 桥接器，首次启动时再准备较大的第三方组件。下载文件名、地址和 SHA-256 均可在还原脚本中核对。[还原脚本](../Windows/Tools/restore-dependencies.ps1)

| 组件 | 版本与用途 | 来源和条款 |
| --- | --- | --- |
| DogSC for macOS | v0.2.1，基准提交 `cac5ae55c34ea95197b2edba17fd0173bd688910`。应用图标、界面图形和语言资源来自此版本。 | [原始项目](https://github.com/laogou717/dogsc/tree/cac5ae55c34ea95197b2edba17fd0173bd688910) · [MIT](../upstream/LICENSE) |
| FFmpeg / ffprobe | yt-dlp Windows x64 静态构建 `N-125875-g5d4d3bdc61-20260731`，用于采集、媒体探测与编解码。此构建启用了 GPL 和 version3。 | [精确构建与下载](https://github.com/yt-dlp/FFmpeg-Builds/releases/tag/autobuild-2026-07-31-16-16) · [FFmpeg 源码](https://github.com/FFmpeg/FFmpeg/tree/5d4d3bdc61) · [许可说明](https://ffmpeg.org/legal.html) |
| Rive WebAssembly | `@rive-app/canvas-advanced` 2.40.1，随包提供 JS 加载器与 WASM，用于渲染 Rive 动效。 | [发布包](https://www.npmjs.com/package/@rive-app/canvas-advanced/v/2.40.1) · [MIT](../Windows/MotionRuntime/LICENSE) |
| whisper.cpp / Whisper | whisper.cpp v1.8.2 x64 CPU，搭配多语言 tiny 模型的 GGML Q5_1 版本，提供离线语音识别。 | [运行时](https://github.com/ggml-org/whisper.cpp/releases/tag/v1.8.2) · [模型](https://huggingface.co/ggerganov/whisper.cpp/blob/main/ggml-tiny-q5_1.bin) · [运行时许可](../Windows/WhisperRuntime/LICENSE-whisper.cpp.txt) · [模型许可](../Windows/WhisperRuntime/LICENSE-model.txt) |
| USB 桥接器 / iPhoneMirror | 自有桥接器以独立进程运行，源码标注 GPL-3.0-only，并调用 iPhoneMirror v1.8.3 的原生组件。libusb 等依赖各有独立许可。 | [桥接器源码](../Windows/AppleCaptureHelper/) · [GPL 全文](../Windows/IosRuntime/LICENSE) · [对应上游源码](https://github.com/RayrenSX/iPhoneMirror/tree/v1.8.3) · [组件声明](../Windows/IosRuntime/THIRD_PARTY_NOTICES.md) |
| 阿里巴巴普惠体 3.0 | 使用 Regular、Medium 和 SemiBold 三种字重。应用仅在进程内加载字体。公开源码及发行 ZIP 提供来源、校验值和原始法律声明。 | [字体官网](https://www.alibabafonts.com/) · [法律声明](../upstream/Resources/Fonts/LICENSE.txt) · [文件校验值](../upstream/Resources/Fonts/SHA256SUMS) |
| Microsoft Visual C++ v14 x64 | Whisper 和 USB 的原生组件需要 Microsoft 运行库。公开版使用系统安装的 x64 运行库。 | [微软官方下载](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) · [再分发说明](https://learn.microsoft.com/cpp/windows/redistributing-visual-cpp-files) |

用于人像回归测试和 README 截图的 `grace_hopper.jpg` 是美国海军拍摄的格蕾丝·霍珀肖像，来自 Matplotlib v3.10.0 的样例数据。README 中的编辑器画面由 Windows 版运行测试项目时截取。[原始样例](https://github.com/matplotlib/matplotlib/blob/v3.10.0/lib/matplotlib/mpl-data/sample_data/grace_hopper.jpg)

准备另一台机器的离线构建环境时，先在联网机器执行以下命令，再把缓存目录复制到目标机器，使用相同的源码版本还原。

```powershell
# 联网机器
.\Windows\Tools\restore-dependencies.ps1 -CacheDirectory D:\DogSC-cache

# 离线机器
.\Windows\Tools\restore-dependencies.ps1 -CacheDirectory D:\DogSC-cache -Offline
.\Windows\build.ps1
```
