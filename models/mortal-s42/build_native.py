"""Build the C ABI screen encoder from the same pinned libriichi source as worker.py."""

import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess


# Keep the drive alias on Windows so native linkers receive ASCII paths.
HERE = Path(os.path.abspath(__file__)).parent
ROOT = HERE.parents[1]
TOOLCHAINS = ROOT / "build/engine-benchmark/engines/toolchains"
UPSTREAM = HERE / "upstream"
NDK = ROOT / "build/android-toolchain/sdk/ndk/28.2.13676358"
TARGETS = {
    "windows": ("x86_64-pc-windows-gnu", "win-x64", "riichi_encoder.dll"),
    "android": ("aarch64-linux-android", "arm64-v8a", "libriichi_encoder.so"),
    "android-arm": ("armv7-linux-androideabi", "armeabi-v7a", "libriichi_encoder.so"),
    "android-x86": ("i686-linux-android", "x86", "libriichi_encoder.so"),
    "android-x64": ("x86_64-linux-android", "x86_64", "libriichi_encoder.so"),
}


def before(text, marker):
    if text.count(marker) != 1:
        raise ValueError(f"Unexpected upstream source near {marker!r}")
    return text.split(marker, 1)[0]


def without_python(text):
    text = re.sub(r"^\s*#\[(?:pyclass|pymethods|pyfunction|pyo3\([^\n]*\)|getter|new)\]\r?\n", "", text, flags=re.M)
    return re.sub(r"^use (?:pyo3|numpy|crate::py_helper)[^;]*;\r?\n", "", text, flags=re.M)


def stage_source(upstream, staging):
    source = upstream / "libriichi/src"
    output = staging / "src"
    for module in ("algo", "mjai", "state"):
        (output / module).mkdir(parents=True, exist_ok=True)
    shutil.copytree(source / "algo", output / "algo", dirs_exist_ok=True)
    for name in ("array", "chi_type", "hand", "macros", "rankings", "tile", "vec_ops"):
        shutil.copy2(source / (name + ".rs"), output)
    shutil.copy2(source / "mjai/event.rs", output / "mjai/event.rs")
    (output / "mjai/mod.rs").write_text("mod event;\npub use event::Event;\n", encoding="utf-8")

    constants = before((source / "consts.rs").read_text(encoding="utf-8"), "pub(crate) fn register_module")
    (output / "consts.rs").write_text(without_python(constants), encoding="utf-8")
    modules = before((source / "state/mod.rs").read_text(encoding="utf-8"), "pub(crate) fn register_module")
    (output / "state/mod.rs").write_text(without_python(modules) +
        "mod screen_snapshot;\npub(crate) use screen_snapshot::encode_screen;\n", encoding="utf-8")
    for name in ("action", "agent_helper", "getter", "item", "obs_repr", "player_state", "sp_tables", "test", "update"):
        module = source / "state" / (name + ".rs")
        content = module.read_text(encoding="utf-8")
        if name == "obs_repr":
            prefix = before(content, "#[pymethods]")
            native = content[len(prefix):].find("\nimpl PlayerState {\n    /// Returns `(obs, mask)`\n    #[must_use]")
            if native < 0:
                raise ValueError("Cannot find the native observation encoder")
            content = prefix + content[len(prefix) + native:]
        (output / "state" / module.name).write_text(without_python(content), encoding="utf-8")

    snapshot = before((HERE / "screen_snapshot.rs").read_text(encoding="utf-8"), "/// Encode a partial, public view")
    bridge = (HERE / "native/state_bridge.rs").read_text(encoding="utf-8")
    (output / "state/screen_snapshot.rs").write_text(without_python(snapshot) + bridge, encoding="utf-8")
    shutil.copy2(HERE / "native/lib.rs", output / "lib.rs")
    shutil.copy2(HERE / "native/Cargo.toml", staging / "Cargo.toml")
    # Reuse the upstream dependency versions when Cargo prunes the Python-only crates.
    lockfile = staging / "Cargo.lock"
    if not lockfile.exists():
        shutil.copy2(upstream / "Cargo.lock", lockfile)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform", choices=TARGETS)
    parser.add_argument("--upstream", type=Path, default=UPSTREAM)
    parser.add_argument("--ndk", type=Path, default=NDK)
    parser.add_argument("--rust", type=Path, default=TOOLCHAINS / "rust")
    parser.add_argument("--build-dir", type=Path, default=ROOT / "build/mortal-native/encoder")
    args = parser.parse_args()
    target, abi, library = TARGETS[args.platform]
    staging = args.build_dir.absolute() / abi
    stage_source(args.upstream.resolve(strict=True), staging)

    env = os.environ.copy()
    rust = args.rust.absolute()
    cargo = rust / "bin/cargo.exe"
    if not cargo.is_file():
        cargo = "cargo"
    else:
        env["PATH"] = str(cargo.parent) + os.pathsep + env.get("PATH", "")
        env["RUSTC"] = str(rust / "bin/rustc.exe")
    if (TOOLCHAINS / "cargo-cache/vendor").is_dir():
        env["CARGO_HOME"] = str(TOOLCHAINS / "cargo-cache")
    if args.platform.startswith("android"):
        clang = args.ndk.absolute() / "toolchains/llvm/prebuilt/windows-x86_64/bin/clang.exe"
        if not clang.is_file():
            raise FileNotFoundError(clang)
        key = "CARGO_TARGET_" + target.upper().replace("-", "_")
        env[key + "_LINKER"] = str(clang)
        triple = target.replace("armv7-", "armv7a-")
        env[key + "_RUSTFLAGS"] = f"-Clink-arg=--target={triple}26 -Clink-arg=-Wl,-z,max-page-size=16384 -Cstrip=symbols"
    mingw = Path(r"C:\msys64\ucrt64\bin")
    if (mingw / "gcc.exe").is_file():
        env["PATH"] = str(mingw) + os.pathsep + env.get("PATH", "")
        env.setdefault("CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER", str(mingw / "gcc.exe"))
    env["CARGO_TARGET_DIR"] = str(staging / "target")
    # Strip host-specific paths from Rust panic locations for distribution.
    flags = "CARGO_TARGET_" + target.upper().replace("-", "_") + "_RUSTFLAGS"
    remap = [f"--remap-path-prefix={Path.home()}=/builder",
             f"--remap-path-prefix={ROOT}=/project",
             f"--remap-path-prefix={staging}=/encoder"]
    env["CARGO_ENCODED_RUSTFLAGS"] = "\x1f".join(env.get(flags, "").split() + remap)
    command = [str(cargo), "build", "--release", "--target", target]
    if args.platform.startswith("android"):
        # Keep the ASCII drive alias for the NDK linker on Windows.
        command[1] = "rustc"
        command.extend(["--lib", "--", "-C", "link-arg=-no-canonical-prefixes"])
    subprocess.run(command, cwd=staging, env=env, check=True)
    destination = HERE / "native/bin" / abi / library
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(staging / "target" / target / "release" / library, destination)
    print(destination)


if __name__ == "__main__":
    main()
