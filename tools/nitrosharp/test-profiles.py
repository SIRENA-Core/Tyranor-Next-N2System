#!/usr/bin/env python3
"""校验 engine/nitrosharp/profiles.json，并把解析后的 profile 固定成快照。

    python tools/nitrosharp/test-profiles.py [--update]

只读：除 --update 外不改任何文件，不需要游戏数据、设备或构建产物。

检查内容：
- 结构：version、id 唯一、必填字段、图标路径模板、挂载点、设计分辨率；
- 路径安全：detect 条目、挂载档案、启动脚本都是相对游戏目录的路径，最多一层子目录，
  不含绝对路径、盘符、反斜杠、空段、`.`、`..` 和控制字符；
- 识别语义：allOf 全部命中才命中，noneOf 命中即排除，大小写精确；
- 互斥：取某个 profile 的最小目录（正好含它的 allOf），不会被另一个 profile 同时命中，
  否则主 App 按「暂不支持」处理；
- 快照：profile-snapshots/<id>.json 保存该 profile 解析后的全部字段（含引擎默认值），
  profiles.json 一改就必须显式 --update 并一起提交。
"""
import json
from pathlib import Path
import re
import sys
import unittest

ROOT = Path(__file__).resolve().parents[2]
PROFILES = ROOT / "engine/nitrosharp/profiles.json"
SNAPSHOTS = Path(__file__).resolve().parent / "profile-snapshots"

# GameProfile.Read 在 profile 条目缺这些键时用的默认值（src/NitroSharp.Rebuild/GameProfile.cs）。
DEFAULTS = {
    "startupScript": "boot.nss",
    "dev.contentRoot": "content",
    "dev.scriptRoot": "nss",
    "dev.useUtf8": False,
    "dev.detectEncoding": False,
    "dev.platformId": 100,
    "font.family": "VL Gothic",
    "font.size": 20,
}
# 没有默认值、缺失就直接启动失败。
REQUIRED = ("designResolution", "icons.waitLine", "icons.waitPage", "icons.waitAuto", "icons.backlogVoice")

ICON = re.compile(r"^(?P<fmt>[^#]+)#(?P<count>\d+)$")
ID = re.compile(r"^[a-z0-9]+(?:-[a-z0-9]+)*$")
LANGUAGE = re.compile(r"^[a-z]{2,3}(?:-[A-Za-z0-9]{2,8})*$")
RESOLUTION = re.compile(r"^[1-9]\d{2,4}x[1-9]\d{2,4}$")


def catalog():
    return json.loads(PROFILES.read_text(encoding="utf-8"))


def profiles():
    return catalog()["profiles"]


def resolve(profile):
    """profile 条目加上引擎默认值，就是宿主交给引擎的完整字段集合。"""
    resolved = dict(DEFAULTS)
    resolved.update(profile)
    for key in REQUIRED:
        if key not in resolved:
            raise KeyError(key)
    return resolved


def detect_of(profile):
    return profile["detect"]


def folder_of(profile):
    """该 profile 的最小目录：正好含它要求的条目，不含别的。"""
    return set(detect_of(profile)["allOf"])


def matches(profile, folder):
    """主 App 的识别规则：allOf 全部存在（精确大小写）且 noneOf 一个都不存在。"""
    detect = detect_of(profile)
    return set(detect["allOf"]) <= folder and not set(detect.get("noneOf") or []) & folder


def conflicts(profiles):
    # Any possible common folder must contain this union. A noneOf veto
    # on the union remains a veto on every superset.
    found = []
    for i, a in enumerate(profiles):
        for b in profiles[i + 1:]:
            union = folder_of(a) | folder_of(b)
            if matches(a, union) and matches(b, union):
                found.append((a["id"], b["id"], sorted(union)))
    return found


def check_entry(name):
    """相对游戏目录、最多一层子目录、无空段／`.`／`..`：宿主扫描只看一层。"""
    if not isinstance(name, str) or not name:
        return "不是非空字符串"
    if name != name.strip():
        return "首尾有空白"
    if any(ch in name for ch in "\\\0") or any(ord(ch) < 32 for ch in name):
        return "含反斜杠或控制字符"
    if name.startswith("/") or re.match(r"^[A-Za-z]:", name):
        return "不是相对路径"
    if name.endswith("/"):
        return "以 / 结尾"
    parts = name.split("/")
    if len(parts) > 2:
        return "超过一层子目录"
    if any(not part or part in (".", "..") for part in parts):
        return "含空段、`.` 或 `..`"
    return None


def check_asset(name):
    """档案内资产路径：可以多级，但仍然必须是相对路径、无空段／`.`／`..`。"""
    if not isinstance(name, str) or not name:
        return "不是非空字符串"
    if any(ch in name for ch in "\\\0") or any(ord(ch) < 32 for ch in name):
        return "含反斜杠或控制字符"
    if name.startswith("/") or re.match(r"^[A-Za-z]:", name):
        return "不是相对路径"
    parts = name.split("/")
    if any(not part or part in (".", "..") for part in parts):
        return "含空段、`.` 或 `..`"
    return None


class StructureTest(unittest.TestCase):
    def test_source_lock(self):
        lock = json.loads(PROFILES.with_name("source-lock.json").read_text(encoding="utf8"))
        self.assertEqual(lock["version"], 1)
        self.assertEqual(lock["nitrosharp"]["url"], "https://github.com/CommitteeOfZero/nitrosharp.git")
        for name in ("nitrosharp", "veldrid"):
            self.assertRegex(lock[name]["revision"], r"^[0-9a-f]{40}$")
        for doc in ("README.md", "NOTICE.md", "CHANGELOG.md"):
            self.assertIn(lock["nitrosharp"]["revision"], (ROOT / doc).read_text(encoding="utf8"))

    def test_catalog_is_well_formed(self):
        data = catalog()
        self.assertEqual(data["version"], 1, "version 必须是 1")
        entries = data["profiles"]
        self.assertTrue(entries, "profiles 不能为空")
        ids = [p["id"] for p in entries]
        self.assertEqual(len(ids), len(set(ids)), f"重复的 profile id: {ids}")
        for p in entries:
            with self.subTest(profile=p["id"]):
                self.assertRegex(p["id"], ID)
                self.assertTrue(p["name"])
                self.assertIn(p["source"], {"upstream", "tyn"})
                self.assertRegex(p["language"], LANGUAGE)
                self.assertIs(p.get("vertical", False), False)
                self.assertRegex(p["designResolution"], RESOLUTION)
                self.assertIsInstance(p["archives"], list)
                self.assertTrue(p["archives"] and all(isinstance(a, str) and a for a in p["archives"]))
                self.assertIn(p.get("encryption", "none"), {"none", "npa-muramasa", "npa-muramasa-jyanen", "npa-kikokugai", "npa-demonbane"})
                self.assertIn(p.get("encoding", "shift_jis"), {"shift_jis", "utf-8", "gbk"})
                # GameProfile.Read 没有默认值，缺了宿主直接启动失败。
                for key in REQUIRED:
                    self.assertIn(key, p, f"缺少必填字段 {key}")

    def test_detect_rules_are_well_formed(self):
        for p in profiles():
            with self.subTest(profile=p["id"]):
                detect = detect_of(p)
                self.assertIsInstance(detect["layout"], str)
                self.assertTrue(detect["layout"])
                self.assertIsInstance(detect["allOf"], list)
                self.assertTrue(detect["allOf"], "allOf 不能为空，否则任何目录都命中")
                self.assertEqual(len(detect["allOf"]), len(set(detect["allOf"])), "allOf 有重复条目")
                none_of = detect.get("noneOf", [])
                self.assertIsInstance(none_of, list)
                self.assertEqual(len(none_of), len(set(none_of)), "noneOf 有重复条目")
                # 同一个条目既要求存在又要求不存在，规则自相矛盾，永远不命中。
                self.assertFalse(set(none_of) & set(detect["allOf"]), "allOf 与 noneOf 互相矛盾")

    def test_icon_patterns_are_well_formed(self):
        for p in profiles():
            for key in ("icons.waitLine", "icons.waitPage", "icons.waitAuto", "icons.backlogVoice"):
                with self.subTest(profile=p["id"], key=key):
                    if key not in p:
                        continue  # 缺失由 test_catalog_is_well_formed 报
                    match = ICON.match(p[key])
                    self.assertIsNotNone(match, f"{key} 应为 '<路径>#<张数>'")
                    self.assertGreater(int(match.group("count")), 0)
                    self.assertRegex(match.group("fmt"), r"%0?\d*d", f"{key} 缺少 printf 序号")
                    self.assertIsNone(check_asset(match.group("fmt")), f"{key}: {check_asset(match.group('fmt'))}")

    def test_mounts_are_well_formed(self):
        for p in profiles():
            mounts = p.get("dev.mounts") or []
            self.assertTrue(mounts, f"{p['id']}: 没有挂载点")
            seen = set()
            for m in mounts:
                with self.subTest(profile=p["id"], mount=m.get("mount")):
                    self.assertTrue(m["mount"])
                    self.assertTrue(m["archive"])
                    self.assertIsNone(check_entry(m["mount"]), f"{p['id']}: mount {m['mount']}")
                    self.assertIsNone(check_entry(m["archive"]), f"{p['id']}: archive {m['archive']}")
                    if "fileNamesIni" in m:
                        self.assertIsNone(check_entry(m["fileNamesIni"]), f"{p['id']}: fileNamesIni {m['fileNamesIni']}")
                    if "encoding" in m:
                        # 可选覆盖档案：存在时替换同名挂载点，缺省时必须还有原档可用。
                        self.assertIn(m["encoding"], {"shift_jis", "utf-8", "gbk"})
                        self.assertTrue(any(o["mount"] == m["mount"] and "encoding" not in o for o in mounts),
                                        "覆盖档案没有对应的原档挂载")
                    else:
                        self.assertNotIn("font.family", m, "font.family 只随带 encoding 的覆盖档案生效")
                    pair = (m["mount"], m["archive"])
                    self.assertNotIn(pair, seen, "重复的挂载点")
                    seen.add(pair)
            if "startupScript" in p:
                self.assertIsNone(check_entry(p["startupScript"]), f"{p['id']}: startupScript")

    def test_paths_are_safe(self):
        for p in profiles():
            detect = detect_of(p)
            for name in detect["allOf"] + list(detect.get("noneOf") or []):
                with self.subTest(profile=p["id"], entry=name):
                    self.assertIsNone(check_entry(name), f"{name}: {check_entry(name)}")


class DetectTest(unittest.TestCase):
    def test_all_of_and_none_of_decide_matching(self):
        profile = next(p for p in profiles() if p["id"] == "ch-noah")
        full = folder_of(profile)
        self.assertTrue(matches(profile, full), "含全部 allOf 的目录应命中")
        for name in full:
            with self.subTest(missing=name):
                self.assertFalse(matches(profile, full - {name}), f"缺 {name} 时不应命中")
        for name in profile["detect"]["noneOf"]:
            with self.subTest(extra=name):
                self.assertFalse(matches(profile, full | {name}), f"多出 {name} 时不应命中")
        # 大小写精确：主 App 不做大小写折叠。
        with self.subTest(case="upper"):
            self.assertFalse(matches(profile, {n.upper() for n in full}))
        self.assertFalse(matches(profile, set()))

    def test_profiles_are_mutually_exclusive(self):
        self.assertEqual(conflicts(profiles()), [])

    def test_conflict_check_catches_a_second_profile(self):
        base = profiles()[0]
        # 只是换了个 id 的同款规则：同一个目录两个 profile 都命中，必须报冲突。
        duplicate = json.loads(json.dumps(base))
        duplicate["id"] = "synthetic-duplicate"
        self.assertTrue(conflicts([base, duplicate]))
        # 更宽的规则（allOf 多一项）也会抢同一批目录。
        wider = json.loads(json.dumps(base))
        wider["id"] = "synthetic-wider"
        wider["detect"]["allOf"] = base["detect"]["allOf"] + ["extra.dat"]
        self.assertTrue(conflicts([base, wider]))
        # 换一套识别依据的另一部作品：互不命中，不该报冲突。
        other = json.loads(json.dumps(base))
        other["id"] = "synthetic-other"
        other["detect"] = {"layout": "npa-afs", "allOf": ["script.mpk", "nss/other.nss"], "noneOf": []}
        self.assertEqual(conflicts([base, other]), [])
        self.assertFalse(matches(other, folder_of(base)))
        self.assertFalse(matches(base, folder_of(other)))
        other["detect"]["allOf"].remove("script.mpk")
        self.assertTrue(conflicts([base, other]))


def flatten(value, prefix=""):
    """把嵌套结构展平成 'a.b[0]' -> 值，快照差异能报到具体字段。"""
    if isinstance(value, dict):
        out = {}
        for key, item in value.items():
            out.update(flatten(item, f"{prefix}.{key}" if prefix else key))
        return out
    if isinstance(value, list):
        out = {}
        for index, item in enumerate(value):
            out.update(flatten(item, f"{prefix}[{index}]"))
        return out
    return {prefix: value}


def differing_keys(expected, actual):
    left, right = flatten(expected), flatten(actual)
    return sorted(key for key in set(left) | set(right) if left.get(key, ...) != right.get(key, ...))


class SnapshotTest(unittest.TestCase):
    def test_every_profile_has_a_snapshot_and_none_is_orphaned(self):
        ids = {p["id"] for p in profiles()}
        files = {path.stem for path in SNAPSHOTS.glob("*.json")}
        self.assertEqual(ids - files, set(), "缺快照：跑 --update 后一起提交")
        self.assertEqual(files - ids, set(), "快照对应的 profile 已不存在")

    def test_profiles_match_their_snapshots(self):
        differing = []
        for p in profiles():
            path = SNAPSHOTS / f"{p['id']}.json"
            try:
                expected = snapshot(p)
            except KeyError as missing:
                differing.append(f"{p['id']}: 缺少必填字段 {missing.args[0]}")
                continue
            if not path.exists():
                differing.append(f"{p['id']}: 缺 {path.name}")
                continue
            actual = json.loads(path.read_text(encoding="utf-8"))
            if actual != expected:
                changed = differing_keys(expected, actual)
                differing.append(f"{p['id']}: {', '.join(changed[:8])}"
                                 + (f" 等 {len(changed)} 处" if len(changed) > 8 else ""))
        self.assertEqual(differing, [], "profile 快照与 profiles.json 不一致，确认改动后 --update：" + "; ".join(differing))


def snapshot(profile):
    resolved = resolve(profile)
    resolved.pop("id", None)  # 已经在外面，不重复
    return {"id": profile["id"], "resolved": resolved}


def write_snapshots():
    SNAPSHOTS.mkdir(exist_ok=True)
    for p in profiles():
        path = SNAPSHOTS / f"{p['id']}.json"
        text = json.dumps(snapshot(p), indent=2, ensure_ascii=False, sort_keys=True) + "\n"
        path.write_text(text, encoding="utf-8", newline="\n")
    return len(profiles())


def main():
    # Windows 控制台默认不是 UTF-8，不改就会把中文提示打成乱码。
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")
    arguments = sys.argv[1:]
    if "--update" in arguments:
        sys.argv[1:] = [a for a in arguments if a != "--update"]
        count = write_snapshots()
        print(f"已写入 {count} 个快照到 {SNAPSHOTS}")
    result = unittest.main(exit=False, verbosity=2).result
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main())
