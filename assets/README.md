# 牌面特征、点数字形与 ONNX 运行库

台面识别使用 `tile-model.tsv` 匹配牌面，使用 `score-glyphs.tsv` 识别点数字形。Windows 运行时从 `onnx-runtime/` 加载依赖，移动端通过项目文件引用 ONNX Runtime。

[组件来源与授权](THIRD-PARTY-NOTICES.txt) · [Rust 依赖声明](RUST-NOTICES.txt) · [运行库许可](onnx-runtime/licenses/)
