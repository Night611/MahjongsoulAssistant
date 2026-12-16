"""Build the screen adapter against the pinned Mortal 0cff2b5 runtime source."""

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parent


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("upstream", type=Path, help="Mortal source checkout")
    upstream = parser.parse_args().upstream.resolve(strict=True)
    with tempfile.TemporaryDirectory(prefix="mahjong-screen-encoder-") as staging:
        source = Path(staging)
        for name in ("Cargo.toml", "Cargo.lock"):
            shutil.copy2(upstream / name, source / name)
        for name in ("libriichi", "exe-wrapper"):
            shutil.copytree(upstream / name, source / name)
        module = source / "libriichi" / "src" / "state"
        shutil.copy2(ROOT / "screen_snapshot.rs", module / "screen_snapshot.rs")
        entry = module / "mod.rs"
        code = entry.read_text(encoding="utf-8")
        registration = "    m.add_class::<PlayerState>()?;"
        if code.count(registration) != 1:
            raise ValueError("Unexpected upstream state module")
        entry.write_text("mod screen_snapshot;\n" + code.replace(registration,
            registration + "\n    m.add_function(wrap_pyfunction!(screen_snapshot::state_from_screen, &m)?)?;"),
            encoding="utf-8")
        env = dict(os.environ)
        target = Path(env.get("CARGO_TARGET_DIR", str(source / "target"))).resolve()
        env["CARGO_TARGET_DIR"] = str(target)
        subprocess.run(["cargo", "build", "--release", "--locked", "-p", "libriichi",
                        "--no-default-features", "--features", "pymod"], cwd=source, env=env, check=True)
        shutil.copy2(target / "release" / "riichi.dll", ROOT / "libriichi.pyd")


if __name__ == "__main__":
    main()
