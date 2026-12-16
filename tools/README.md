# 离线资源校验与 Windows 便携版打包

在仓库根目录运行 `.\tools\Verify-Assets.ps1`，按 [assets.sha256](assets.sha256) 核对模型、运行库和识别数据。

运行 `.\tools\Package-Windows.ps1` 会先校验资源，再编译、测试并生成便携版 ZIP。脚本最后输出压缩包路径。
