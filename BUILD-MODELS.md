# 模型与原生编码器构建

[Blue-River 训练](#blue-river) · [Mortal-S42 导出](#mortal-s42) · [原生编码器构建](#原生编码器)

v0.13.2 · 2026-12-16。日常构建使用仓库中已校验的权重和编码器，无须重新训练。以下命令从源码根目录运行，建议在单独的工作副本执行，重新导出会改变校验值。

## Blue-River

[原数据集](https://universe.roboflow.com/new-workspace-bqapo/mahjong-detasets/dataset/23) 为 Roboflow 用户 new-workspace-bqapo 工作区的 mahjong 雀魂 detasets v23 meld plus。原下载归档的 data.yaml 和 README.dataset.txt 均标注 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。筛选蓝桌四人局、裁剪牌河、过滤及合并标注为 discarded_tile。保留原训练和验证划分，分别为 87 和 10 张。仓库只附筛选标识和处理代码，不附原图、标注或私有截图。

自行取得原版 YOLOv8 格式数据，保持 train、valid 目录结构。使用 Python、PyTorch、Ultralytics、OpenCV、NumPy、PyYAML 和 ONNX。原训练使用 Ultralytics 8.4.231、PyTorch 2.12.1+cu132，随机种子 42，输入 640，60 轮。将 [Ultralytics](https://github.com/ultralytics/ultralytics) 的 yolo11n.pt 放入 training/checkpoints/。

    python training/prepare.py D:/datasets/roboflow-v23
    python training/train.py

结果在 training/work/output/，包含训练权重和 ONNX。发布版删除了 ONNX 描述中的本机路径。训练环境和数据导出版本可能影响结果，不保证逐字节复现。发布前检查导出元数据，不要上传 work 目录。

## Mortal-S42

[haor 的 S42.8k](https://huggingface.co/haor/Mortal-S42) 按 Apache-2.0 提供。项目仅保留 mortal 和 current_dqn 两组推理参数，移除训练状态并转换为 ONNX opset 17。原始和提取后的 SHA-256 见 models/mortal-s42/model-identity.json。安装 torch、numpy、onnx、onnxruntime 后执行下列命令，会检查三个随机输入的分数和合法动作，再写入模型。

    python models/mortal-s42/export_onnx.py

## 原生编码器

[上游 Mortal](https://github.com/Equim-chan/Mortal/tree/0cff2b52982be5b1163aa9a62fb01f03ce91e0d2) 源码子集在 models/mortal-s42/upstream。构建脚本在暂存目录去掉 Python 绑定，加入屏幕状态适配和 C 接口。使用 Windows x64、Python、支持 edition 2024 的 Rust、Cargo、MinGW-w64 和 Android NDK 28.2.13676358。安装 x86_64-pc-windows-gnu、aarch64-linux-android、armv7-linux-androideabi、i686-linux-android、x86_64-linux-android 目标。确保工具链在 PATH 中，首次运行需要获取 Cargo 依赖。

    python models/mortal-s42/build_native.py windows
    foreach ($abi in 'android','android-arm','android-x86','android-x64') {
        python models/mortal-s42/build_native.py $abi --ndk D:/Android/sdk/ndk/28.2.13676358
    }

生成文件在 models/mortal-s42/native/bin。修改模型或原生库后请重新核验并更新 tools/assets.sha256，再按 README 构建。第三方组件的许可和来源见 assets/THIRD-PARTY-NOTICES.txt 及 assets/RUST-NOTICES.txt。
