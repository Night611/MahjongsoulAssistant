"""Export the pinned S42.8k brain and legal-action scoring head for ONNX Runtime."""

import io
from pathlib import Path

import numpy as np
import onnx
import onnxruntime as ort
import torch

from worker import create_engine


class MortalGraph(torch.nn.Module):
    def __init__(self, engine):
        super().__init__()
        self.brain = engine.brain
        self.dqn = engine.dqn

    def forward(self, observation, legal):
        return self.dqn(self.brain(observation), legal)


def main():
    torch.set_num_threads(2)
    engine = create_engine("cpu")
    graph = MortalGraph(engine).eval()
    observation = torch.zeros((1, 1012, 34), dtype=torch.float32)
    legal = torch.ones((1, 46), dtype=torch.bool)
    exported = io.BytesIO()
    torch.onnx.export(graph, (observation, legal), exported, opset_version=17, dynamo=False,
                      input_names=["observation", "legal"], output_names=["scores"])
    data = exported.getvalue()
    onnx.checker.check_model(data)
    options = ort.SessionOptions()
    options.intra_op_num_threads = 2
    session = ort.InferenceSession(data, options, providers=["CPUExecutionProvider"])
    rng = np.random.default_rng(42800)
    for _ in range(3):
        observation = torch.from_numpy((rng.random((1, 1012, 34)) < .02).astype(np.float32))
        legal = torch.from_numpy(rng.random((1, 46)) < .60)
        with torch.inference_mode():
            expected = graph(observation, legal).numpy()
        scores = session.run(["scores"], {"observation": observation.numpy(), "legal": legal.numpy()})[0]
        mask = legal.numpy()
        np.testing.assert_array_equal(np.isneginf(scores), ~mask)
        np.testing.assert_allclose(scores[mask], expected[mask], rtol=1e-4, atol=5e-5)
        if scores.argmax() != expected.argmax():
            raise ValueError("ONNX and PyTorch chose different actions")
    output = Path(__file__).resolve().parent / "weights/s42-inference.onnx"
    temporary = output.with_suffix(".new")
    temporary.write_bytes(data)
    temporary.replace(output)
    print(output, len(data))


if __name__ == "__main__":
    main()
