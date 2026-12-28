# Android 客户端

从 [MainActivity.cs](MainActivity.cs) 查看图片导入、实时模式入口和权限请求。[CaptureService.cs](CaptureService.cs) 处理录屏画面，[MobileAnalysis.cs](MobileAnalysis.cs) 调用共享分析代码，[CaptureOverlay.cs](CaptureOverlay.cs) 展示结果。

[CaptureRate.cs](CaptureRate.cs) 保存读取间隔。默认 600 毫秒，快速 230 毫秒，慢速 1000 毫秒。间隔越长，画面更新后可能需要等待更久才能看到建议。

[TileBadgeView.cs](TileBadgeView.cs) 在手牌上方显示首选和次选，并保存显示方式与弃牌偏好。两端使用相同的[排序与定位](../src/DiscardHints.cs)。

[构建通用 APK](../README.md#android)

## 推荐策略

在首页选择「轻防 530」「分场攻防」「原版」或「本地规则」后重新启动实时识别。前两项与 Windows 共用 [RankedDefense.cs](../src/RankedDefense.cs)。悬浮窗可切换手动攻防，切回自动后恢复首页选定的策略。
