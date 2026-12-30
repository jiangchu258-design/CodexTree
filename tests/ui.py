"""Offline WinForms checks. Run build.ps1 first to generate frog.res.png."""
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
FX = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319"
SUITES = ("WidthSuite", "HeightSuite", "PrioritySuite", "DoneSuite",
          "PlanSuite", "WorkTests", "Dual")


def instrument(work):
    # Compile a test-only Dock in the scratch directory. Never write the installed
    # state, access a real checklist or send commands to a running Codex process.
    source = (ROOT / "Dock.cs").read_text(encoding="utf-8-sig")
    replacements = {
        "void Send(string s){": (
            "readonly List<string> sent=new List<string>();\n"
            "    void Send(string s){sent.Add(s);}\n"
            "    void UnusedSend(string s){"
        ),
        "void LabelAt(Graphics g,": (
            "readonly List<string> paintedTitles=new List<string>();\n"
            "    void LabelAt(Graphics g,"
        ),
        "if(w<1)return;\n        TextRenderer.DrawText(g,s,font": (
            "if(WorkList.Contains(x,y)&&font==bold)paintedTitles.Add(s);\n"
            "        if(w<1)return;\n        TextRenderer.DrawText(g,s,font"
        ),
    }
    for old, new in replacements.items():
        if source.count(old) != 1:
            raise RuntimeError("Update Dock.cs test hooks before running")
        source = source.replace(old, new)
    (work / "TestDock.cs").write_text(source, encoding="utf-8")


def run(work):
    instrument(work)
    resource = ROOT / "frog.res.png"
    if not resource.is_file():
        raise RuntimeError("Run build.ps1 first")
    options = [str(FX / "csc.exe"), "/nologo", "/target:exe", "/platform:x64",
               "/optimize+", "/codepage:65001", "/out:TestWork.exe",
               "/r:System.Web.Extensions.dll", f"/resource:{resource},frog.png"]
    for ref in ("UIAutomationClient", "UIAutomationTypes", "WindowsBase"):
        options.append(f"/r:{FX / 'WPF' / ref}.dll")
    sources = [str(path) for path in ROOT.glob("*.cs") if path.name != "Dock.cs"]
    sources += ["TestDock.cs"] + [str(ROOT / "tests" / "ui" / (s + ".cs")) for s in SUITES]
    for suite in SUITES:
        subprocess.run([*options, "/main:" + suite, *sources], cwd=work, check=True)
        subprocess.run([str(work / "TestWork.exe")], cwd=work, check=True, timeout=60)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="codextree-ui-") as folder:
        run(Path(folder))
