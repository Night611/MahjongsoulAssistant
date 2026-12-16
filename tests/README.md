# 模拟牌局、日麻计分与模型推理测试

在仓库根目录用 Windows PowerShell 运行以下命令。

```powershell
.\Build.ps1 -Verify -VerifyMortal -VerifyYolo
```

[Verify.cs](Verify.cs) 检查模拟手牌、计分、Mortal 推理和 YOLO 空白输入。未提供本地图片时会跳过对应的牌桌测试。可用 [Hanchan.ps1](Hanchan.ps1) 运行东风或半庄模拟。
