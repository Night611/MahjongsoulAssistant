# 日麻助手 · Mahjong Assistant v0.13.2

Windows 与 Android 共用的四人日麻识别和复盘工具。支持雀魂横屏截图、蓝桌牌河检测、手牌与副露识别、向听与进张比较，以及本地 Mortal-S42 推理。画面遮挡、动画和布局变化可能影响结果，请遵守平台规则。

## 直接使用

从仓库的 **Releases → v0.13.2** 下载对应附件。

| 平台 | 文件 | 使用方法 |
| --- | --- | --- |
| Windows x64 | MahjongAssistant-Windows-x64-v0.13.2.zip | 装有 .NET Framework 4.8 的电脑上完整解压，双击 MahjongAssistant.exe。保留同目录的配置文件、DLL 和子目录。 |
| Android 8.0 及以上 | MahjongAssistant-Android-v0.13.2.apk | 安装后可试用模拟牌局。实时识别需要悬浮窗和录屏授权，优先选择单个应用。全屏录制时注意隐私，用完后停止录屏。 |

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

- `src/` 包含共享识别逻辑、Mortal 接口和 Windows 界面。
- `android/` 包含录屏、悬浮窗和移动端界面。
- `models/blue-river/` 包含本地训练的蓝桌牌河模型。
- `models/mortal-s42/` 包含 [Mortal-S42](https://huggingface.co/haor/Mortal-S42) 权重、模型转换脚本和 Rust 编码器。已在 `upstream/` 收录构建编码器所需的 [Mortal](https://github.com/Equim-chan/Mortal) 源文件，提交为 0cff2b52982be5b1163aa9a62fb01f03ce91e0d2。重建编码器需要对应 Rust 工具链和链接器，应用构建直接使用预编译库。
- `tests/` 测试包含模拟牌局、空白输入和可选本地图片测试。其余专项回归测试需要本地素材，不随版本分发。
- 第三方声明见 [NOTICE](assets/THIRD-PARTY-NOTICES.txt)、[Mortal 授权](models/mortal-s42/LICENSE) 和 [运行库声明](assets/onnx-runtime/licenses/)。各组件保留各自授权。



## 许可与对应源码

本项目整体按 [GNU AGPL 第 3 版](LICENSE) 发布，第三方组件、模型及素材保留各自适用的许可和版权。详情见 [第三方声明](assets/THIRD-PARTY-NOTICES.txt)、[Rust 依赖](assets/RUST-NOTICES.txt) 和 [模型构建说明](BUILD-MODELS.md)。

v0.13.2 于 2026-12-16 整理。下载客户端的同一发行页提供对应的 MahjongAssistant-Source-v0.13.2.zip。再分发修改版时，请明确标注改动及日期，保留原声明并按许可提供该版本的对应源码。修改版若支持用户通过网络远程交互，请依 AGPL 第 13 条提供源码获取入口。
