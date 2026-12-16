# 日麻助手 · Mahjong Assistant v0.13.2

Windows 与 Android 共用的四人日麻识别和复盘工具。支持雀魂横屏截图、蓝桌牌河检测、手牌与副露识别、向听与进张比较，以及本地 Mortal-S42 推理。画面遮挡、动画和布局变化可能影响结果，请遵守平台规则。

## 直接使用

[发行说明](https://github.com/Night611/MahjongsoulAssistant/releases/tag/v0.13.2) · [完整源码](https://github.com/Night611/MahjongsoulAssistant/releases/download/v0.13.2/MahjongAssistant-Source-v0.13.2.zip) · [文件校验](https://github.com/Night611/MahjongsoulAssistant/releases/download/v0.13.2/SHA256SUMS.txt)

| 平台 | 文件 | 使用方法 |
| --- | --- | --- |
| Windows x64 | [MahjongAssistant-Windows-x64-v0.13.2.zip](https://github.com/Night611/MahjongsoulAssistant/releases/download/v0.13.2/MahjongAssistant-Windows-x64-v0.13.2.zip) | 装有 .NET Framework 4.8 的电脑上完整解压，双击 MahjongAssistant.exe。保留同目录的配置文件、DLL 和子目录。 |
| Android 8.0 及以上 | [MahjongAssistant-Android-v0.13.2.apk](https://github.com/Night611/MahjongsoulAssistant/releases/download/v0.13.2/MahjongAssistant-Android-v0.13.2.apk) | 安装后可试用模拟牌局。实时识别需要悬浮窗和录屏授权，优先选择单个应用。全屏录制时注意隐私，用完后停止录屏。 |

两个版本都内置 Blue-River 和 Mortal-S42，无需下载权重或联网推理。Android 为本地测试签名，包含 arm64-v8a、armeabi-v7a、x86 和 x86_64。不同系统的录屏行为可能有差异。

## 从源码构建

仓库包含运行所需的两个 ONNX 模型、Windows 运行库、五个原生编码器。示例牌局由程序生成，两个客户端不含截图。源码不附带游戏截图。另附 S42 推理用 PyTorch 权重。无需下载训练数据。开发工具链、个人签名密钥及训练过程文件未打包。

### Windows

在 Windows x64 上使用 Windows PowerShell 和 .NET Framework 4.8，进入项目根目录执行以下命令。

```powershell
.\tools\Verify-Assets.ps1
.\Build.ps1 -Verify -VerifyMortal -VerifyYolo
.\Start.cmd
```

### Android

在 Windows 安装 .NET 10 SDK、Android 工作负载、Android SDK 36 和兼容的 JDK。首次还原 NuGet 包需要联网。使用已有的本地工具链时，可将 RIICHI_TOOLCHAIN 指向包含 dotnet、sdk、jdk 和 packages 的目录。

```powershell
.\Build-Android.ps1
```

输出为 `build/MahjongAssistant-Universal.apk`。自己的签名与现有 APK 不同时不能直接覆盖安装。请独立保管签名密钥。

## 目录与来源

| 目录 | 用途 |
| --- | --- |
| [android/](android/) | Android 录屏、悬浮窗与识别频率设置 |
| [assets/](assets/) | 牌面特征、点数字形与 ONNX 运行库 |
| [models/](models/) | Blue-River 牌河检测与 Mortal-S42 推理模型 |
| [src/](src/) | 手牌与副露识别、攻守分析和 Windows 界面 |
| [tests/](tests/) | 模拟牌局、日麻计分与模型推理测试 |
| [tools/](tools/) | 离线资源校验与 Windows 便携版打包 |
| [training/](training/) | YOLO11n 训练样本筛选与牌河模型导出 |

## 许可与对应源码

本项目整体按 [GNU AGPL 第 3 版](LICENSE) 发布，第三方组件、模型及素材保留各自适用的许可和版权。详情见 [第三方声明](assets/THIRD-PARTY-NOTICES.txt)、[Rust 依赖](assets/RUST-NOTICES.txt) 和 [模型构建说明](BUILD-MODELS.md)。

v0.13.2 于 2026-12-16 整理。下载客户端的同一发行页提供对应的 MahjongAssistant-Source-v0.13.2.zip。再分发修改版时，请明确标注改动及日期，保留原声明并按许可提供该版本的对应源码。修改版若支持用户通过网络远程交互，请依 AGPL 第 13 条提供源码获取入口。
