# Blue-River 牌河检测与 Mortal-S42 推理模型

| 模型 | 用途 | 文件 |
| --- | --- | --- |
| Blue-River | 在蓝桌画面中定位弃牌 | `blue-river/blue-river.onnx` |
| Mortal-S42 | 根据局面与合法动作计算各动作分数 | `mortal-s42/weights/s42-inference.onnx` |

`mortal-s42/native/bin/` 存放各平台的局面编码器。重新导出 Mortal 时使用 `s42-inference.pth`，参数信息见 [模型记录](mortal-s42/model-identity.json)。

[模型与编码器构建步骤](../BUILD-MODELS.md)
