# SPDX-License-Identifier: AGPL-3.0-or-later
"""Local stdio inference for the Windows assistant's public board snapshots."""

import argparse
import hashlib
import json
from pathlib import Path
import sys


ROOT = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
REACH = 37
KAN = 42


def create_engine(device):
    import torch
    from engine import MortalEngine
    from model import Brain, DQN

    identity = json.loads((ROOT / "model-identity.json").read_text(encoding="utf-8"))
    checkpoint = ROOT / identity["file"]
    checksum = hashlib.sha256()
    with checkpoint.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            checksum.update(chunk)
    if checksum.hexdigest() != identity["sha256"]:
        raise ValueError("S42.8k checkpoint checksum mismatch")
    weights = torch.load(checkpoint, map_location="cpu", weights_only=True)
    brain = Brain(version=4, conv_channels=192, num_blocks=40)
    dqn = DQN(version=4)
    brain.load_state_dict(weights["mortal"], strict=True)
    dqn.load_state_dict(weights["current_dqn"], strict=True)
    return MortalEngine(brain, dqn, is_oracle=False, version=4, device=torch.device(device),
                        enable_amp=device == "cuda", enable_quick_eval=False, name="S42.8k")


def evaluate(engine, state, allowed, kan_select=False):
    import numpy as np

    features, legal = state.encode_obs(4, kan_select)
    allowed_mask = np.zeros(legal.shape, dtype=bool)
    allowed_mask[allowed] = True
    mask = legal & allowed_mask
    if not mask.any():
        return None
    actions, values, _, _ = engine.react_batch([features], [mask], None)
    action = actions[0]
    if not mask[action] or not np.isfinite(np.asarray(values[0])[mask]).all():
        raise ValueError("Mortal returned an invalid action or score")
    return action


def react(engine, request):
    from libriichi.state import state_from_screen

    state = state_from_screen(json.dumps(request["board"], separators=(",", ":")))
    allowed = request["actions"]
    action = evaluate(engine, state, allowed)
    if action is None:
        return {"unavailable": True}
    result = {"action": action, "device": engine.device.type}
    if action == REACH:
        state.update(json.dumps({"type": "reach", "actor": request["board"]["seat"]}))
        tile = evaluate(engine, state, [face for face in allowed if face < REACH])
        if tile is None:
            return {"unavailable": True}
        result["tile"] = tile
    if action == KAN and request["board"]["discard"]:
        tile = evaluate(engine, state, request["kan_tiles"], kan_select=True)
        if tile is None:
            return {"unavailable": True}
        result["tile"] = tile
    return result


def warm(device):
    import numpy as np
    import torch
    from libriichi.consts import ACTION_SPACE, obs_shape

    torch.set_num_threads(2)
    torch.set_num_interop_threads(1)
    target = "cuda" if device == "auto" and torch.cuda.is_available() else device
    if target == "auto":
        target = "cpu"
    features = np.zeros(obs_shape(4), dtype=np.float32)
    mask = np.zeros(ACTION_SPACE, dtype=bool)
    mask[45] = True
    try:
        engine = create_engine(target)
        engine.react_batch([features], [mask], None)
    except RuntimeError:
        if device != "auto" or target != "cuda":
            raise
        engine = create_engine("cpu")
        engine.react_batch([features], [mask], None)
    return engine


def reply(value):
    print(json.dumps(value, separators=(",", ":")), flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--device", choices=("auto", "cpu", "cuda"), default="auto")
    try:
        engine = warm(parser.parse_args().device)
    except Exception as error:
        reply({"ready": False, "error": str(error)})
        return 1
    reply({"ready": True, "device": engine.device.type})
    for line in sys.stdin:
        try:
            reply(react(engine, json.loads(line)))
        except BaseException as error:
            # PyO3 can raise PanicException for malformed model input. Keep the next request usable.
            if isinstance(error, (SystemExit, KeyboardInterrupt, GeneratorExit)):
                raise
            reply({"error": str(error)})
    return 0


if __name__ == "__main__":
    sys.exit(main())
