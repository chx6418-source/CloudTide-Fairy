<div align="center">

<img src="docs/images/preview.gif" width="256" height="256" alt="双击中央屏唤醒 Fairy，在工作台键盘输入，回复出现在主屏下方">

# CloudTide Fairy

0.6.0 新艾利都的日常支持角色留言、预约回电、独立记忆、七种场景、语音插话及运行状态中心。详细操作见使用手册。

在 Wallpaper Engine 的录像店工作间里唤醒 Fairy，直接从桌面和她聊天。

**[下载 Windows x64 版 0.6.0](https://github.com/chx6418-source/CloudTide-Fairy/raw/refs/heads/main/downloads/CloudTide.FairyInput.exe)** · [订阅 CT-003 壁纸](https://steamcommunity.com/sharedfiles/filedetails/?id=3855403456) · [使用手册](docs/guide.md) · [校验值](downloads/SHA256SUMS.txt)

</div>

## 第一次对话

需要 Windows x64、.NET Framework 4.8、Wallpaper Engine 和一个兼容 OpenAI Chat Completions 的模型服务。扩展在系统托盘运行，聊天入口在壁纸里。只用音乐卡片、歌词和律动时，无需安装扩展。

1. **安装扩展**。在 Wallpaper Engine 里应用 [CT-003 Fairy · 录像店工作间](https://steamcommunity.com/sharedfiles/filedetails/?id=3855403456)。运行下载的 `CloudTide.FairyInput.exe`，按提示安装到当前用户目录。更新时先从托盘退出旧版。
2. **设置模型**。在扩展的「模型」页填写服务地址、模型名和自己的 API 密钥，点「保存全部设置」。本机免密服务可留空密钥。想先用文字聊天，可以把「朗读」设为「关闭」。
3. **配对订阅版壁纸**。在扩展的「壁纸配对」页复制配对码，粘贴到这张壁纸的「Fairy 对话扩展 · 配对码」属性并保存。请勿分享配对码或含码的壁纸预设。
4. **唤醒 Fairy**。在 5 分钟内双击桌面中央的显示器，等 Fairy 完全出现，再双击画面下方的键盘。如果中央屏已经显示 Fairy，直接双击键盘。首次连接成功后，保留壁纸属性即可沿用配对。
5. **开始聊天**。在键盘位置输入一句话，按 Enter 发送。Shift + Enter 换行，Esc 收起输入框并保留草稿。回复会出现在中央屏幕下方，点击字幕可以中止生成或朗读。

> 创意工坊订阅版请用上面的配对码完成首次连接。0.6.0 的自动配对仅识别主屏上指定目录中的本地 CT-003 工程。

## 在扩展里可以设置什么

| 功能 | 用法 |
| --- | --- |
| 对话 | 选择模型和思考强度，修改说话风格与示例。可用档位取决于模型服务。 |
| 记忆 | 本机保留最近 6 轮。试着说「记住我喜欢简短回答」，再说「读取长期记忆」。 |
| 查资料 | 配置支持搜索的 DeepSeek 官方服务后，可按需搜索或阅读公开网页。 |
| 语音 | 支持 Windows 朗读、CosyVoice3、本机 HTTP 和兼容语音 API。语音输入需单独配置转写服务。 |
| 启动 | 可随 Windows 登录启动。CosyVoice3 默认在唤醒 Fairy 时预热，开机预热默认关闭。 |

[模型与缓存](docs/images/model-preview.png) · [语音预热](docs/images/voice-preview.png) · [对话风格](docs/images/style-preview.png) · [对话示例](docs/images/examples-preview.png)

## 下载与数据说明

下载目录中的 EXE 是未签名的 Windows x64 程序。可在下载目录运行 `Get-FileHash .\CloudTide.FairyInput.exe -Algorithm SHA256`，与 [SHA256SUMS.txt](downloads/SHA256SUMS.txt) 对照。

设置、配对和记忆由 Windows 按当前用户加密保存在本机。对话会把问题和相关上下文发送给你配置的模型，启用搜索、远程朗读或转写时，相应内容会交给所选服务，可能产生费用。安装包不含 API 密钥、语音模型或参考音。[使用手册](docs/guide.md) 介绍数据范围、停用方法、故障排查和卸载。

## 从源码构建

在 Windows x64 上安装 .NET Framework 4.8，在仓库根目录用 PowerShell 运行以下命令。

```powershell
.\build.ps1
```

脚本使用系统 C# 编译器，在仓库根目录生成 `CloudTide.FairyInput.exe`。所需的界面图片和 Python 语音脚本已经包含在仓库中。只有使用本机 CosyVoice3 时才需要另行准备对应环境。

安装 Node.js 22 或更新版本后，可用以下命令执行本机测试。接口测试需要一个可用的 Windows 桌面语音，窗口测试需要交互式桌面。

```powershell
node tests/verify.cjs
node tests/verify-window.cjs --startup
node tests/verify-window.cjs --layout
```

[更多测试说明](docs/guide.md#本地构建和自测) 覆盖字幕、焦点、记忆和壁纸联动。浏览器测试需额外提供 CT-003 壁纸文件。

## 项目说明

这是基于《绝区零》游戏画面的非官方桌面扩展。动图中的对话和音乐为演示内容。代码许可见 [LICENSE](LICENSE)。游戏画面、标识及相关素材的权利归各自权利人所有。
