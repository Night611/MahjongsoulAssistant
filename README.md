# 日麻助手 · Mahjong Assistant v0.14.0

Windows 与 Android 共用的四人日麻识别和复盘工具。支持雀魂横屏截图、蓝桌牌河检测、手牌与副露识别、向听与进张比较，以及本地 Mortal-S42 推理。画面遮挡、动画和布局变化可能影响结果，请遵守平台规则。

## 直接使用

**v0.14.0 新增牌上双推荐和手动攻防。** [查看更新日志](CHANGELOG.md) · [发行说明](https://github.com/Night611/MahjongsoulAssistant/releases/tag/v0.14.0) · [完整源码与模型](https://github.com/Night611/MahjongsoulAssistant/releases/download/v0.14.0/MahjongAssistant-Source-v0.14.0.zip) · [文件校验](https://github.com/Night611/MahjongsoulAssistant/releases/download/v0.14.0/SHA256SUMS.txt)

| 平台 | 文件 | 使用方法 |
| --- | --- | --- |
| Windows x64 | [下载便携版 ZIP](https://github.com/Night611/MahjongsoulAssistant/releases/download/v0.14.0/MahjongAssistant-Windows-x64-v0.14.0.zip) | 装有 .NET Framework 4.8 的电脑上完整解压，双击 MahjongAssistant.exe。保留同目录的配置文件、DLL 和子目录。 |
| Android 8.0 及以上 | [下载通用版 APK](https://github.com/Night611/MahjongsoulAssistant/releases/download/v0.14.0/MahjongAssistant-Android-v0.14.0.apk) | 安装后可试用模拟牌局。实时识别需要悬浮窗和录屏授权，优先选择单个应用。全屏录制时注意隐私，用完后停止录屏。 |

两个版本都内置 Blue-River 和 Mortal-S42，无需下载权重或联网推理。Android 为本地测试签名，包含 arm64-v8a、armeabi-v7a、x86 和 x86_64。不同系统的录屏行为可能有差异。

## 牌上提示与攻防

默认使用面板和自动弃牌。选择 Mortal-S42 并开始实时识别后，可以随时切换显示和弃牌偏好。

- Windows 在工具栏选择「牌上提示」，可以最小化主面板。将游戏切回前台后，两个标记会跟随牌桌，鼠标可以穿过。选「面板」即可收起。
- Android 在首页选择「显示 · 牌上前两名」，也可以轻触悬浮窗的显示和弃牌按钮依次切换。轻触标题可展开详情，拖动标题可以移动面板。建议横屏全屏使用，优先只录制雀魂。
- 金色标记为首选，蓝色为次选。「打」表示弃牌，「立」表示宣告立直时的弃牌。同种牌优先标记摸牌位，其余选择最右边一张，赤五与普通五分别计算。只有一种合法弃牌时只标一张。看图分析可在面板查看指数。
- 推荐指数范围为 0 到 100，按所有合法弃牌的相对分数归一化后取整，只显示前两名。指数不代表胜率、和牌率或放铳率。
- 「自动」保留模型首选。「进攻」侧重向听、进张、打点和保留宝牌。「防守」侧重降低放铳风险和预计失点。手动偏好由助手在模型允许的弃牌中重排，保留模型的立直和鸣牌决定。切换无需重复推理。模型未能给出建议时面板会注明使用本地规则。
- 等牌、画面未读稳或手牌变化时，牌上标记收起。若手机不允许额外悬浮窗，或者录屏与显示区域比例不匹配，请参考面板。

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

2026-12-19 更新至 v0.14.0，新增牌上双候选和手动攻防。对应源码包为 MahjongAssistant-Source-v0.14.0.zip。再分发修改版时，请明确标注改动及日期，保留原声明并按许可提供该版本的对应源码。修改版若支持用户通过网络远程交互，请依 AGPL 第 13 条提供源码获取入口。
