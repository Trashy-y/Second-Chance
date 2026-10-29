"""Compare actual recovery/radar declarations against the audited Git baseline."""
from pathlib import Path
import json
import re
import subprocess

root = Path(__file__).resolve().parent.parent
baseline = "4185d69"
old = subprocess.check_output(
    ["git", "show", f"{baseline}:SecondChance/SecondChancePlugin.cs"], cwd=root
).decode("utf-8-sig")
new = (root / "SecondChance/SecondChancePlugin.cs").read_text(encoding="utf-8-sig")


def body(source, name):
    matches = list(re.finditer(
        rf"(?m)^        private[^\n(]+\b{re.escape(name)}\(", source
    ))
    assert len(matches) == 1, (name, "expected one declaration", len(matches))
    start = source.index("{", matches[0].end())
    depth, end = 1, start + 1
    while depth:
        assert end < len(source), (name, "unclosed body")
        depth += (source[end] == "{") - (source[end] == "}")
        end += 1
    return source[start:end].replace("\r\n", "\n")


names = ["UpdateRecovery", "OnCharacterDeath", "TryAutomaticRetry", "GuardRetryButton",
         "RefreshOwnedRadarMarkers", "ClearOwnedRadarMarkers"]
checks = {name: body(old, name) == body(new, name) for name in names}
report = {"baseline": baseline, "declarationsMatchedExactlyOnce": True,
          "unchangedMethods": checks}
(root / "Verification/recovery-source-comparison.json").write_text(json.dumps(report, indent=2))
print(json.dumps(report, indent=2))
assert all(checks.values()), "Recovery/radar source changed; review before proceeding"
