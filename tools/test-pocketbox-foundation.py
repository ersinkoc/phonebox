"""Run plain-Java PocketBox policies/transport without an Android SDK."""
from pathlib import Path
import os
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "android/app/src/main/java/net/oxog/phonebox/deskpanel/pocketbox"
files = sorted(SOURCE.glob("*.java")) + sorted((SOURCE / "http").glob("*.java"))
files.append(ROOT / "tools/pocketbox-tests/FoundationChecks.java")
cached = Path.home() / ".cache/pocketbox-toolchain/jdk-17.0.21.1+2/bin/java"
java = os.environ.get("POCKETBOX_JAVA") or (str(cached) if cached.is_file() else shutil.which("java"))
if not java:
    raise SystemExit("A Java runtime with jdk.compiler is required")
symbols = Path(java).resolve().parent.parent / "lib/ct.sym"
flags = ["--release", "17"] if symbols.is_file() else ["--source", "17", "--target", "17"]
if not symbols.is_file():
    print("Host Java API symbols unavailable: checking behavior/Java 17 bytecode, not Android compatibility.", flush=True)
with tempfile.TemporaryDirectory(prefix="pocketbox-jvm-") as output:
    subprocess.run([java, "-m", "jdk.compiler/com.sun.tools.javac.Main",
                    *flags, "-d", output, *map(str, files)], check=True)
    subprocess.run([java, "-cp", output, "pocketbox.tests.FoundationChecks"], check=True)
