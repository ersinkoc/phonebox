"""Run the phone bridge's JVM checks against the production BridgeClip.kt and AgentStream.kt.

Like test-agent-stream.py: uses the Kotlin compiler and dependencies already cached by the Android Gradle build; needs
no Android device and no test framework. Run the Android Gradle build once first so they are cached.
"""
import os
from pathlib import Path
import subprocess
import tempfile

from kotlin_compiler import cached_kotlin_classpaths

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "android/app/src/main/java/net/oxog/phonebox/deskpanel"
# production files that must compile on a plain JVM (no Android types), then the stand-in link and the checks
PRODUCTION = ["BridgeClip.kt", "AgentStream.kt", "NotificationFilter.kt", "DeliveryQueue.kt", "BridgeConfigCache.kt", "NotificationDelivery.kt", "PhoneMediaModel.kt", "StandbyPolicy.kt"]
CHECKS = ["AgentLink.kt", "BridgeChecks.kt", "NotificationFilterChecks.kt", "PhoneMediaChecks.kt", "StandbyPolicyChecks.kt"]


def main():
    compiler_cp, classpath = cached_kotlin_classpaths(ROOT)
    output = Path(tempfile.mkdtemp(prefix="phonebox-bridge-check-"))
    sources = [APP / f for f in PRODUCTION] + [ROOT / "tools/kotlin-tests" / f for f in CHECKS]
    # a renamed or deleted file must fail the run, not drop its checks without a word
    missing = [str(f.relative_to(ROOT)) for f in sources if not f.is_file()]
    if missing:
        raise SystemExit("ERROR: missing source files: " + ", ".join(missing))
    subprocess.run(["java", "-cp", compiler_cp, "org.jetbrains.kotlin.cli.jvm.K2JVMCompiler", "-no-stdlib", "-no-reflect",
                    "-jvm-target", "17", "-classpath", classpath, "-d", str(output), *map(str, sources)], check=True, timeout=120)
    for main_class in ("net.oxog.phonebox.deskpanel.BridgeChecksKt", "net.oxog.phonebox.deskpanel.NotificationFilterChecksKt", "net.oxog.phonebox.deskpanel.PhoneMediaChecksKt", "net.oxog.phonebox.deskpanel.StandbyPolicyChecksKt"):
        result = subprocess.run(["java", "-cp", str(output) + os.pathsep + classpath, main_class], timeout=120)
        if result.returncode != 0:
            raise SystemExit(result.returncode)


if __name__ == "__main__":
    main()
