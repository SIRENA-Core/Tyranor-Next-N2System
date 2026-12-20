"""Run both upstream suites, allowing only exact failing cases seen on e3869842."""
from pathlib import Path
import re
import subprocess
import tempfile
from xml.etree import ElementTree

root = Path(__file__).resolve().parents[2]
engine = root / "engine/nitrosharp"
known = {
    "NitroSharp.Tests": 'NitroSharp.Tests.EntityQueryTests.InvalidQueriesDoNotParse(query: "foo/")',
    "NitroSharp.NsScript.Tests": 'NitroSharp.NsScript.Tests.LexerTests.ValidIdentifier(text: "bg165_03_3_O-FRONT見上げ_a")',
}
(root / "build").mkdir(exist_ok=True)
failed = False
for suite, baseline in known.items():
    with tempfile.TemporaryDirectory(dir=root / "build") as temp:
        run = subprocess.run(["dotnet", "test", "src/" + suite, "-m:2", "-c", "Release",
                              "--logger", "trx;LogFileName=results.trx", "--results-directory", temp],
                             cwd=engine)
        tree = ElementTree.parse(Path(temp) / "results.trx")
        rows = tree.findall(".//{*}UnitTestResult")
        failures = [r.attrib["testName"] for r in rows if r.get("outcome") != "Passed"]
        print(suite, len(rows), "tests; failures:", failures, flush=True)
        # xUnit also reports a failed case in TRX RunInfo. Only accept an
        # exact echo of the known failure, never an unrelated runner error.
        echo = re.compile(r"\[xUnit\.net [0-9:.]+\] +" + re.escape(baseline) + r" \[FAIL\]")
        for info in tree.findall(".//{*}RunInfo[@outcome='Error']"):
            message = info.findtext("{*}Text", "")
            if failures != [baseline] or not echo.fullmatch(message):
                print("Unexpected test runner error:", message, flush=True)
                failed = True
        if not rows or failures not in ([], [baseline]) or run.returncode != int(bool(failures)):
            failed = True
raise SystemExit(int(failed))
