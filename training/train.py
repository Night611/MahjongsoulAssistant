"""Train and export the reviewed single-class blue-table river detector."""
from pathlib import Path
import json
import os
import shutil
import sys
import time

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parent
os.environ["YOLO_CONFIG_DIR"] = str(ROOT / "config")
os.environ["MPLCONFIGDIR"] = str(ROOT / "config" / "matplotlib")
os.environ["TORCH_HOME"] = str(ROOT / "cache" / "torch")

import torch
import yaml
import ultralytics
from ultralytics import YOLO

DATA = ROOT / "work/dataset/data.yaml"
OUT = ROOT / "work/output"
OUT.mkdir(parents=True, exist_ok=True)

cfg = yaml.safe_load(DATA.read_text(encoding="utf-8"))
names = cfg.get("names", [])
if isinstance(names, dict):
    names = [names[k] for k in sorted(names, key=lambda k: int(k))]
if names != ["discarded_tile"]:
    raise SystemExit(f"Expected exactly ['discarded_tile']; got {names!r}")

model = YOLO(str(ROOT / "checkpoints" / "yolo11n.pt"))
device = 0 if torch.cuda.is_available() else "cpu"
start = time.time()
result = model.train(
    data=str(DATA),
    project=str(OUT),
    name="train",
    imgsz=640,
    epochs=60,
    patience=12,
    batch=8,
    device=device,
    workers=0,
    seed=42,
    deterministic=True,
    pretrained=True,
    cache=False,
    plots=False,
    amp=False,
    close_mosaic=10,
)

best = Path(result.save_dir) / "weights" / "best.pt"
best_model = YOLO(str(best))
val_metrics = best_model.val(data=str(DATA), split="val", imgsz=640, batch=8, workers=0, device=device, plots=False)
exported = best_model.export(format="onnx", imgsz=640, opset=12, simplify=False, dynamic=False)
target = OUT / "blue-river.onnx"
shutil.copy2(exported, target)
print(f"ONNX: {target}")
