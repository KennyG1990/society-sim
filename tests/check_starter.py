"""Verify the copied starter in a directory without source or build products."""
import argparse
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def check(dotnet, archive):
    with TemporaryDirectory() as folder:
        with ZipFile(archive) as bundle:
            bundle.extractall(folder)
        def run(*args):
            return subprocess.run(args, cwd=folder, capture_output=True, text=True, encoding="utf-8", check=True).stdout

        catalog = json.loads(run(dotnet, "SocietySim.Cli.dll", "modules"))
        if {m["id"] for m in catalog["modules"]} != {"memory", "economy", "law", "police", "fire", "witnessReports", "retrieval"}:
            raise ValueError("Incomplete starter catalog")
        for profile in ("memory", "economy", "civic", "witness-dispatch", "context"):
            if not json.loads(run(dotnet, "SocietySim.Cli.dll", "check-config", profile + ".json"))["ready"]:
                raise ValueError("Packaged manifest did not validate")
        import sys
        output = run(sys.executable, "-B", "client.py", "--dotnet", dotnet)
        if "I saw the lanterns light up." not in output or "Jo: []" not in output:
            raise ValueError("Packaged client failed the witness/reload example")
        context = run(sys.executable, "-B", "ask_character.py", "--dotnet", dotnet)
        if "PASS: ranked witness, attributed report and uninformed bystander" not in context:
            raise ValueError("Packaged actor-context example failed")
        paired = run(sys.executable, "-B", "paired_save.py", "--dotnet", dotnet)
        if "PASS: paired rewind and wrong-generation rejection" not in paired:
            raise ValueError("Packaged game-save pairing example failed")
        # Execute the two transcripts directly from the guide that shipped in the ZIP.
        guide = (Path(folder) / "README.md").read_text(encoding="utf-8")
        if not (Path(folder) / "module-api.md").is_file():
            raise ValueError("Missing API reference")
        transcripts = [section.split("\n```", 1)[0] for section in guide.split("```jsonl\n")[1:]]
        if len(transcripts) != 2:
            raise ValueError("Expected two walkthrough transcripts")

        def replay(transcript):
            result = subprocess.run([dotnet, "SocietySim.Cli.dll", "connect", "witness-dispatch.json", "harbor.sim"],
                                    input=transcript + "\n", cwd=folder, capture_output=True, text=True, check=True)
            ready, *replies = map(json.loads, result.stdout.splitlines())
            ids = [json.loads(line)["id"] for line in transcript.splitlines()]
            if (not ready["ready"] or ready["providers"]["incidentReports"] != "witnessReports"
                    or [r["id"] for r in replies] != ids or not all(r["ok"] for r in replies)):
                raise ValueError(f"Published walkthrough failed: {replies}")
            return [r["result"] for r in replies]

        first, resumed = [replay(transcript) for transcript in transcripts]
        expected_report = dict(reportId="case-7", source="may", site="east-gate", kind="gate-open", tick=12, witnessEventId="gate-7")
        if (first[3] != [] or first[4] != {"applied": True} or first[6]["state"] != "enRoute"
                or first[6]["unitId"] != "unit-2" or first[7] != {"saved": True} or resumed[1] != first[6]
                or resumed[0]["report"] != expected_report or resumed[2] != {"applied": False}):
            raise ValueError("Published walkthrough disagrees with the restored world")
    print("PASS: extracted starter, five profiles, ranked context example, memory client, both guide transcripts and paired game-save rewind.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    check(args.dotnet, args.archive)
