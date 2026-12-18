# 映词 · PotplayerHelper

给没有字幕的日语电影生成**简体中文或中日双语 SRT**。将本地视频拖进窗口，确认音轨，点「开始生成」。完成后可以在 PotPlayer 中直接播放，也可以把字幕交给其他播放器使用。

已有日文 SRT 时，直接拖入字幕文件即可沿用原时间轴，省去语音识别。模型下载完成后，识别和翻译都在本机运行，无需云端 API 密钥。

![映词主界面，包含文件拖放区、字幕样式、原声音轨和保存位置](tests/window.png)

[安装](#安装) · [使用](#使用) · [字幕文件](#字幕文件) · [进度与隐私](#进度与隐私) · [常见问题](#常见问题) · [开发与测试](#开发与测试)

## 安装

仓库提供 C# 源码、界面、安装脚本和测试。可执行文件、模型和第三方运行库由本机下载或编译生成。**已经有配置好模型的目录时，直接双击 `中文字幕助手.exe` 即可。**

### 选择安装方式

| 你手上的文件 | 要安装的组件 | 安装参数 |
| --- | --- | --- |
| 没有字幕的日语电影、录音 | PotPlayer 的 Whisper 组件、FFmpeg、语音模型、翻译模型和 llama.cpp | 默认完整安装 |
| 已带时间轴的日文 SRT | 翻译模型和 llama.cpp，无需 PotPlayer | `-SrtOnly` |

- **系统**　64 位 Windows，建议 Windows 10/11、.NET Framework 4.8、Windows PowerShell 5.1 或 PowerShell 7。下载脚本调用 `curl.exe`，编译使用 .NET Framework 自带的 64 位 C# 编译器和 WPF。
- **磁盘**　请把项目放在可写目录。完整运行文件约 1.88 GB，另需下载缓存和临时音频空间。两小时影片的临时音频约 230 MB。
- **显卡**　优先使用 Vulkan。已在 GTX 1660 SUPER 6 GB 上测试，实际速度取决于设备和对白密度。部分初始化或推理失败时会尝试 CPU，速度可能较慢。

### 从源码开始

**1. 准备播放器。** 仅翻译 SRT 可跳过此步。安装 [PotPlayer](https://potplayer.daum.net/)，在播放画面右键选择「字幕 → 声音生成字幕」，按播放器提示安装 Whisper 引擎。确认播放器安装目录中至少有以下一个文件。

```text
Module\Whisper\Vulkan\main64.exe
Module\Whisper\CPU\main64.exe
```

助手使用自己的语音模型。若存在 `Module\Whisper\whisper.bin`，会同时启用人声检测。

**2. 下载项目。** 在 PowerShell 中执行以下命令，或在 GitHub 选择 **Code → Download ZIP**，解压后进入包含 `build.ps1` 的目录。

```powershell
git clone https://github.com/fireking0415/PotplayerHelper.git
Set-Location .\PotplayerHelper
```

**3. 安装依赖。** 首次运行前请阅读[混元模型使用条款](models/HY-MT-LICENSE.txt)。下面两条命令任选一条。安装脚本会核对 SHA-256，跳过已经通过校验的文件。

```powershell
# 完整安装，处理电影、音频和字幕
.\setup.ps1

# 仅翻译日文 SRT，以后可再次运行完整安装补齐组件
.\setup.ps1 -SrtOnly
```

默认从 GitHub Releases、PyPI 和 Hugging Face 下载。如果 Hugging Face 连接困难，可显式选择第三方模型镜像 `.\setup.ps1 -ModelHost hf-mirror.com`，校验值保持不变。此选项仅更改模型来源。

**4. 编译并运行。** 编译成功会显示 `SRT checks passed`，并在项目根目录生成主程序。

```powershell
.\build.ps1
.\中文字幕助手.exe
```

若 Windows PowerShell 提示禁止运行本地脚本，先确认脚本内容和来源。对于通过 Git 克隆的本地文件，可在当前命令启动的进程内使用 `RemoteSigned`，不改变系统的长期设置。

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\setup.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\build.ps1
```

<details>
<summary>手动安装、离线迁移与文件校验</summary>

可以在联网电脑上完成安装，再复制主程序、`使用说明.txt`、`runtime` 和 `models` 到目标电脑的同一目录。处理视频时，目标电脑还要具备 PotPlayer 的 Whisper 组件。

| 组件 | 来源与版本 | 目标位置 |
| --- | --- | --- |
| 语音识别 | [Whisper large-v3-turbo Q5](https://huggingface.co/ggerganov/whisper.cpp/blob/main/ggml-large-v3-turbo-q5_0.bin) | `models\ggml-large-v3-turbo-q5_0.bin` |
| 日译中 | [腾讯混元 HY-MT1.5-1.8B Q4_K_M](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) | `models\HY-MT1.5-1.8B-Q4_K_M.gguf` |
| 本地推理 | [llama.cpp b13435](https://github.com/ggml-org/llama.cpp/releases/tag/b13435) 的 `llama-b13435-bin-win-vulkan-x64.zip` | `runtime\llama\` 下放置 `llama-server.exe` 和配套 DLL |
| 提取音轨 | [imageio-ffmpeg 0.8.2](https://pypi.org/project/imageio-ffmpeg/0.8.2/#files) 的 Windows AMD64 wheel | 将包中 `imageio_ffmpeg/binaries/` 下的 FFmpeg 可执行文件另存为 `runtime\ffmpeg.exe` |

手动下载的原版 ZIP 或 wheel 也可以按原文件名放到 `build\downloads\`，然后运行安装脚本自动校验并提取。两份模型按表中路径保存。`setup.ps1 -CheckOnly` 只核对脚本管理的依赖，不会联网或检查 PotPlayer。仅翻译 SRT 时加 `-SrtOnly`。

</details>

## 使用

1. 拖入一个文件，或按 **Ctrl + O**。视频支持 MP4、MKV、MOV、AVI 等，音频支持 WAV、MP3、FLAC、M4A 等。实际可读格式取决于 FFmpeg。
2. 选择**简体中文**或**中日双语**。多音轨视频会优先选择标为日语的音轨。没有语言标记时默认第一条，可手动切换。
3. 默认保存到原文件所在目录。若目录只读，点「更改」选择可写目录。
4. 点「开始生成」。可最小化窗口，等待提取音轨、识别日语、翻译和保存完成。
5. 点「用 PotPlayer 播放」或「打开目录」。想同时保留两种样式，可在结果页点「另存双语」或「另存纯中文」，无需重复计算。

也可以把文件路径传给程序，进入窗口后确认设置并开始。

```powershell
.\中文字幕助手.exe "D:\Movies\春天.mkv"
```

## 字幕文件

输出为带 BOM 的 UTF-8 SRT，原视频和已有字幕均不会被覆盖。双语字幕第一行是中文，第二行是日文。

| 场景 | 保存结果示例 |
| --- | --- |
| 首次处理 `春天.mkv`，同目录无同名字幕 | `春天.srt` |
| `春天.srt` 已存在，再导出简体中文 | `春天.zh-CN.srt` |
| 已有同名字幕，再导出中日双语 | `春天.zh-ja.srt` |
| 上述双语文件也存在 | `春天.zh-ja.2.srt`，之后继续递增 |

```srt
1
00:00:01,000 --> 00:00:03,500
昨天去电影院了吗？
昨日、映画館に行きましたか？
```

导入日文 SRT 时建议使用 UTF-8。无法按 UTF-8 解码时会尝试 Windows 日文编码 CP932。单文件上限 32 MiB，单条字幕最多 750 个字符。会合并条目内换行、去除常见样式标签，跳过空条目和无效时长。

## 进度与隐私

- FFmpeg 提取 16 kHz 单声道音频，按约 10 分钟分段。Whisper 识别日语，助手将各段时间轴还原到原片位置。混元逐句翻译，相邻对白间隔不超过 8 秒时会尝试参考前一句日文。
- 翻译期间会启动 `llama-server.exe`，仅监听 `127.0.0.1` 的临时端口，使用临时密钥。助手不向外部翻译服务发送音视频或字幕，任务结束时关闭本地翻译进程。
- 点「取消任务」后，`cache\` 会保留已完成片段的日文和已翻译的句子。重新选择相同路径、内容未变的文件和相同音轨可续跑。未完成的识别片段需要重做，部分任务会重新提取音轨。
- 程序正常结束或取消时会清理临时音频，成功保存后清理本次进度。异常退出可能留下音频或文本。若不再需要续跑，可在关闭助手后清理 `cache\`。分享项目时请勿附带缓存或个人媒体文件。

## 常见问题

| 现象 | 处理办法 |
| --- | --- |
| 右上角显示「检查组件」 | 悬停查看提示，再运行 `.\setup.ps1 -CheckOnly`。只安装 SRT 模式时也可能显示此提示，直接选择日文 SRT 即可。 |
| 找不到 PotPlayer 或 Whisper | 检查上面的 `main64.exe` 路径。程序检查 `D:\software\PotPlayer`、卸载注册表和 Program Files 下的 `DAUM\PotPlayer`。特殊安装路径可在 [Tools.cs](src/Tools.cs) 的 `FindPlayer` 中添加后重新编译。 |
| 下载中断或校验失败 | 网络恢复后重跑安装命令。若提示 SHA-256 不匹配，先移走提示中指定的异常文件，再从对应版本的来源重新下载。 |
| 模型加载慢、引擎退出 | 关闭其他占用显存的应用，检查可用内存和显卡驱动。确认 `llama-server.exe` 与 DLL 来自同一发行包，并允许本机回环连接。 |
| 识别结果不对或没有对白 | 核对是否选中了日语原声。当前识别语言固定为日语，无法读取画面中的硬字幕或招牌文字。背景音乐、方言、多人重叠说话和同音词可能造成漏译或误译。 |
| 字幕重复或播放器加载了另一份字幕 | 将正确的 SRT 拖入 PotPlayer。若已开启实时字幕翻译或声音生成字幕，可关闭对应功能，避免重复处理。 |

## 开发与测试

| 文件 | 用途 |
| --- | --- |
| [src/Main.xaml](src/Main.xaml)、[src/App.cs](src/App.cs) | WPF 界面、拖放、音轨选择和调用播放器 |
| [src/Job.cs](src/Job.cs)、[src/Tools.cs](src/Tools.cs) | 媒体探测、分段、外部进程和进度缓存 |
| [src/Translator.cs](src/Translator.cs)、[src/Subtitles.cs](src/Subtitles.cs) | 本地翻译、SRT 解析与防覆盖保存 |
| [setup.ps1](setup.ps1)、[runtime/checksums.csv](runtime/checksums.csv) | 下载依赖、核对压缩包、模型和运行文件 |
| [build.ps1](build.ps1)、[tests/](tests/) | 编译、生成图标、渲染预览和测试 |

`.\build.ps1` 可在没有模型的情况下编译并运行基础 SRT 测试。构建产物包括 `中文字幕助手.exe`、`Preview.exe`、`Verify.exe` 和 `build\window.png`。可独立执行以下检查。

```powershell
.\Verify.exe
.\Preview.exe
```

完整安装后，可用短小的日语 MKV 做窗口测试。测试会将输入复制到 `build\`，触发「开始生成」和「另存双语」，检查是否生成两份 SRT。请选择有清晰人声、能在 160 秒内处理完的短片。

```powershell
.\Preview.exe "D:\Samples\日语短片.mkv"
```

[Verify.cs](tests/Verify.cs) 的带参数模式另有针对特定双音轨样本的断言，包含音轨序号、时间和对白关键词。仓库未附该媒体样本。提交问题时请附系统、显卡、所选音轨、出错阶段和脱敏报错，避免公开私人影片或缓存。

## 第三方组件

Powered by Tencent HY。模型和工具分别遵循各自的使用条款。请参阅[组件来源及校验信息](runtime/NOTICE.txt)、[混元模型使用条款](models/HY-MT-LICENSE.txt)和 [imageio-ffmpeg 许可](runtime/imageio-ffmpeg-LICENSE.txt)。
