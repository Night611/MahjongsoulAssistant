# 手牌与副露识别、攻守分析和 Windows 界面

| 功能 | 代码入口 |
| --- | --- |
| 窗口采集与界面 | [WindowCapture](WindowCapture.cs)、[AssistantForm](AssistantForm.cs) |
| 牌上标记与手动攻防 | [TileBadgeWindow](TileBadgeWindow.cs)、[DiscardHints](DiscardHints.cs) |
| 牌桌与副露识别 | [Vision](Vision.cs)、[MeldReading](MeldReading.cs) |
| 牌河与点数读取 | [YoloRiverDetector](YoloRiverDetector.cs)、[ScoreReading](ScoreReading.cs) |
| 出牌建议与对手分析 | [DiscardStrategy](DiscardStrategy.cs)、[OpponentModel](OpponentModel.cs) |
| Mortal 输入与推理 | [MortalInput](MortalInput.cs)、[MortalAdvisor](MortalAdvisor.cs) |

[Android 项目文件](../android/MahjongAssistant.Android.csproj) 列出了手机端共享的源文件。

## 自动策略与对手推测

[RankedDefense.cs](RankedDefense.cs) 负责轻防 530、东风 621 和半庄 624 的弃牌选择。[OpponentForecast.cs](OpponentForecast.cs) 和 [ForecastNetwork.cs](ForecastNetwork.cs) 根据可见信息估计风险。[OpponentPanel.cs](OpponentPanel.cs) 在 Windows 上展示三家估计。
