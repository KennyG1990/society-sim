"""Multi-decade (60y uninterrupted vs interrupted parity, 90y second-seed) and 1,000-actor all-15-module peak-load probe."""
from __future__ import annotations

import json
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def run_probe(archive: Path) -> dict:
    with TemporaryDirectory() as folder:
        root = Path(folder)
        if shutil.disk_usage(folder).free < 2 * 1024**3:
            raise RuntimeError("Low scratch space")
        with ZipFile(archive) as zf:
            zf.extract("SocietySim.dll", root)
        shutil.copyfile(Path(__file__).with_name("CombinedLoadProbe.cs"), root / "Program.cs")
        (root / "Probe.csproj").write_text(
            """<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework>
  <OutputType>Exe</OutputType>
  <ImplicitUsings>enable</ImplicitUsings>
  <Nullable>enable</Nullable>
  <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
</PropertyGroup>
<ItemGroup>
  <Reference Include="SocietySim"><HintPath>SocietySim.dll</HintPath></Reference>
</ItemGroup>
</Project>""",
            encoding="utf-8",
        )
        subprocess.run(
            ["dotnet", "build", "Probe.csproj", "-c", "Release", "--disable-build-servers", "-m:1", "-v:q", "-p:NuGetAudit=false"],
            cwd=root,
            check=True,
            timeout=180,
        )
        res = subprocess.run(
            ["dotnet", "bin/Release/net10.0/Probe.dll"],
            cwd=root,
            capture_output=True,
            text=True,
            encoding="utf-8",
            timeout=180,
        )
        if res.returncode != 0:
            raise RuntimeError(f"CombinedLoadProbe failed ({res.returncode}):\nSTDOUT:\n{res.stdout}\nSTDERR:\n{res.stderr}")
        metrics = json.loads(res.stdout.strip().splitlines()[-1])
        p60 = metrics["parity60y"]
        assert p60["y30"] and p60["y60"], metrics
        assert metrics["sweep90y"]["epoch"]["foldedObservations"] > 0, metrics
        peak = metrics["peak1000"]
        assert peak["actors"] == 1000 and peak["p99Ms"] < 250.0, peak
        assert peak["peakWorkingSetMiB"] < 2048.0, peak
        print("TELEMETRY " + json.dumps(metrics, sort_keys=True))
        print(
            f"PASS combined 15-module 60y parity ({p60['y60'][:12]}), 90y compaction "
            f"(obs={metrics['sweep90y']['epoch']['foldedObservations']}, xfer={metrics['sweep90y']['epoch']['foldedTransfers']}), "
            f"and 1000-actor peak (p99={peak['p99Ms']}ms, rss={peak['peakWorkingSetMiB']}MiB)"
        )
        return metrics


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_combined_multidecade.py <starter.zip>")
    run_probe(Path(sys.argv[1]))
