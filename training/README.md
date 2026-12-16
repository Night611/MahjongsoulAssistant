# YOLO11n 训练样本筛选与牌河模型导出

[prepare.py](prepare.py) 按 [selection.json](selection.json) 筛选 Roboflow v23 蓝桌样本，裁剪牌河区域并合并弃牌标注。输入采用 YOLOv8 标注格式。

[train.py](train.py) 使用 YOLO11n 训练并导出 ONNX。训练输出保存在 `work/output/`。数据集和本地训练结果均不随仓库分发。

[数据来源、训练参数与命令](../BUILD-MODELS.md#blue-river)
