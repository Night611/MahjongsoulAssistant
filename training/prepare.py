"""Create a compact fallback from the verified blue full-annotation cohort."""

import json
from collections import Counter
from pathlib import Path

import cv2
import numpy as np
import yaml


import argparse
ROOT = Path(__file__).resolve().parent
REVIEW = ROOT / "selection.json"
DESTINATION = ROOT / "work" / "dataset"
ROI = (0.25, 0.10, 0.75, 0.73)


def fit_board(width, height):
    fitted_width = min(width, round(height * 16 / 9))
    fitted_height = min(height, round(width * 9 / 16))
    return ((width - fitted_width) // 2, (height - fitted_height) // 2, fitted_width, fitted_height)


def in_river(center_x, center_y, board):
    x0, y0, width, height = board
    vx = (center_x - x0) * 1468 / width
    vy = (center_y - y0) * 826 / height
    depth = (vy - 93) / 554
    if not 0 < depth < 1:
        return False
    ty = 800 * (924 * depth) / (668 + 256 * depth)
    tx = 800 * (vx - 400 + 128 * depth) / (668 + 256 * depth)
    section_coordinates = ((tx - 252, ty - 523), (ty - 231, 255 - tx),
                           (544 - tx, 240 - ty), (524 - ty, tx - 542))
    return any(0 <= x <= 297 and 0 <= y <= 205 for x, y in section_coordinates)


def convert(image_file, source_split):
    image = cv2.imdecode(np.fromfile(image_file, dtype=np.uint8), cv2.IMREAD_COLOR)
    if image is None:
        raise ValueError(f"Couldn't decode {image_file.name}")
    height, width = image.shape[:2]
    x0, y0, board_width, board_height = board = fit_board(width, height)
    left, top = x0 + round(ROI[0] * board_width), y0 + round(ROI[1] * board_height)
    right, bottom = x0 + round(ROI[2] * board_width), y0 + round(ROI[3] * board_height)
    crop_width, crop_height = right - left, bottom - top
    source_labels = SOURCE / source_split / "labels" / (image_file.stem + ".txt")
    converted = []
    for label in source_labels.read_text(encoding="utf-8-sig").splitlines():
        _, cx, cy, box_width, box_height = label.split()
        cx, cy = float(cx) * width, float(cy) * height
        if not in_river(cx, cy, board):
            continue
        bw, bh = float(box_width) * width, float(box_height) * height
        x1, x2 = max(left, cx - bw / 2), min(right, cx + bw / 2)
        y1, y2 = max(top, cy - bh / 2), min(bottom, cy + bh / 2)
        if x2 <= x1 or y2 <= y1:
            raise ValueError(f"River box outside fixed ROI in {image_file.name}")
        values = ((x1 + x2 - 2 * left) / (2 * crop_width),
                  (y1 + y2 - 2 * top) / (2 * crop_height),
                  (x2 - x1) / crop_width, (y2 - y1) / crop_height)
        converted.append("0 " + " ".join(f"{value:.7f}" for value in values))
    if not converted:
        raise ValueError(f"No river labels in selected image {image_file.name}")
    content = image[top:bottom, left:right]
    ok, encoded = cv2.imencode(".jpg", content, [cv2.IMWRITE_JPEG_QUALITY, 93])
    if not ok:
        raise ValueError(f"Couldn't encode {image_file.name}")
    (DESTINATION / source_split / "images" / (image_file.stem + ".jpg")).write_bytes(encoded.tobytes())
    (DESTINATION / source_split / "labels" / (image_file.stem + ".txt")).write_text(
        "\n".join(converted) + "\n", encoding="utf-8")
    return len(converted)


def main():
    review = json.loads(REVIEW.read_text(encoding="utf-8"))
    output = {}
    for split in ("train", "valid"):
        approved = {item["stem"] for item in review["candidates"][split]}
        (DESTINATION / split / "images").mkdir(parents=True, exist_ok=True)
        (DESTINATION / split / "labels").mkdir(parents=True, exist_ok=True)
        stats = Counter()
        for image_file in sorted((SOURCE / split / "images").glob("*.jpg")):
            if image_file.stem.split(".rf.")[0] not in approved:
                continue
            stats["boxes"] += convert(image_file, split)
            stats["images"] += 1
        output[split] = {"originals": len(approved), **stats}
    if [output[k]["images"] for k in ("train", "valid")] != [87, 10]:
        raise ValueError(f"Unexpected v23 dataset split: {output}")
    config = {"path": str(DESTINATION.resolve()), "train": "train/images", "val": "valid/images",
              "names": ["discarded_tile"], "nc": 1}
    (DESTINATION / "data.yaml").write_text(yaml.safe_dump(config, sort_keys=False), encoding="utf-8")
    (DESTINATION / "provenance.json").write_text(
        json.dumps({"roi": ROI, "selection": "Blue four-player reviewed full labels",
                    "splits": output, "source": "Roboflow mahjong-detasets v23 CC BY 4.0"}, indent=2) + "\n",
        encoding="utf-8")
    print(output)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path, help="Roboflow v23 YOLOv8 dataset root")
    SOURCE = parser.parse_args().source
    if DESTINATION.exists():
        raise SystemExit("Use a clean work directory to prevent mixing training data.")
    for split in ("train", "valid"):
        if not (SOURCE / split / "images").is_dir():
            raise SystemExit(f"Missing {split}/images")
    main()
