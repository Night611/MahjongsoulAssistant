# 模拟牌局、日麻计分与模型推理测试

在仓库根目录用 Windows PowerShell 运行以下命令。

```powershell
.\Build.ps1 -Verify -VerifyMortal -VerifyYolo
```

[Verify.cs](Verify.cs) 检查模拟手牌、计分、Mortal 推理和 YOLO 空白输入。未提供本地图片时会跳过对应的牌桌测试。可用 [Hanchan.ps1](Hanchan.ps1) 运行东风或半庄模拟。

[PromptChecks.cs](PromptChecks.cs) 使用内存生成的操作按钮画面验证组合操作和残缺画面。策略测试覆盖 530、621、624、立直、禁切、牌上标记与原版切换。
