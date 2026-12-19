"""Run both upstream suites, allowing only exact failing cases seen on e3869842."""
from pathlib import Path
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
        if not rows or (failures and failures != [baseline]) or (run.returncode and
                (run.returncode != 1 or not failures or tree.find(".//{*}RunInfo[@outcome='Error']") is not None)):
            failed = True
raise SystemExit(int(failed))
