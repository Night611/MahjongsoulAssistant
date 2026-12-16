# Android 客户端

从 [MainActivity.cs](MainActivity.cs) 查看图片导入、实时模式入口和权限请求。[CaptureService.cs](CaptureService.cs) 处理录屏画面，[MobileAnalysis.cs](MobileAnalysis.cs) 调用共享分析代码，[CaptureOverlay.cs](CaptureOverlay.cs) 展示结果。

[CaptureRate.cs](CaptureRate.cs) 保存读取间隔。默认 600 毫秒，快速 230 毫秒，慢速 1000 毫秒。间隔越长，画面更新后可能需要等待更久才能看到建议。

[构建通用 APK](../README.md#android)
