#!/usr/bin/env python3
"""Adjusts the Android project `flutter create` makes (CI creates it fresh each run).

  python3 tool/patch_native.py android   name, permissions, http for home servers, minSdk 24, no backups,
                                         FragmentActivity (fingerprint prompt) and a secure window
"""
import glob
import re
import sys


def read(p):
    with open(p, encoding="utf-8") as f:
        return f.read()


def write(p, s):
    with open(p, "w", encoding="utf-8") as f:
        f.write(s)
    print("patched", p)


def android():
    m = "android/app/src/main/AndroidManifest.xml"
    s = read(m)
    s = s.replace('android:label="vaulthawk"', 'android:label="VaultHawk"')
    for p in [
        "android.permission.INTERNET",  # sync; home servers are often plain http://192.168.x.x:8590
        "android.permission.USE_BIOMETRIC",  # fingerprint / face unlock
    ]:
        if p not in s:
            s = s.replace("<application", f'<uses-permission android:name="{p}"/>\n    <application', 1)
    if "usesCleartextTraffic" not in s:
        s = s.replace("<application", '<application android:usesCleartextTraffic="true"', 1)
    # The vault's key is in the Android Keystore, which doesn't come back with a backup; and backups shouldn't
    # carry the vault around anyway.
    if "allowBackup" not in s:
        s = s.replace("<application", '<application android:allowBackup="false" android:fullBackupContent="false"', 1)
    write(m, s)

    g = "android/app/build.gradle.kts"
    s = read(g)
    s = re.sub(r"minSdk\s*=\s*flutter\.minSdkVersion", "minSdk = 24", s)
    write(g, s)

    # local_auth shows the system fingerprint/face prompt, which needs a FragmentActivity. FLAG_SECURE keeps the
    # vault out of screenshots, screen recordings and the recent-apps preview.
    for p in glob.glob("android/app/src/main/kotlin/**/MainActivity.kt", recursive=True):
        package = re.search(r"^package\s+([\w.]+)", read(p), re.M).group(1)
        write(p, f"""package {package}

import android.os.Bundle
import android.view.WindowManager
import io.flutter.embedding.android.FlutterFragmentActivity

class MainActivity : FlutterFragmentActivity() {{
    override fun onCreate(savedInstanceState: Bundle?) {{
        super.onCreate(savedInstanceState)
        window.setFlags(WindowManager.LayoutParams.FLAG_SECURE, WindowManager.LayoutParams.FLAG_SECURE)
    }}
}}
""")


if __name__ == "__main__":
    {"android": android}[sys.argv[1]]()
