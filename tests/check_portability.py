"""Compile the C# scale probe directly against a tested archive. Run one isolated job at a time."""
import argparse
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile

if __name__ == "__main__":
    p=argparse.ArgumentParser()
    p.add_argument("archive")
    p.add_argument("jobs",nargs="+",choices=["1000","10000","100000","limit"])
    args=p.parse_args()
    with TemporaryDirectory() as folder:
        root=Path(folder)
        if shutil.disk_usage(folder).free<2*1024**3: raise RuntimeError("Low scratch space")
        with ZipFile(args.archive) as z:z.extract("SocietySim.dll",root)
        shutil.copyfile(Path(__file__).with_name("PortableProbe.cs"),root/"Program.cs")
        (root/"Test.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
<ItemGroup><Reference Include="SocietySim"><HintPath>SocietySim.dll</HintPath></Reference></ItemGroup></Project>""")
        subprocess.run(["dotnet","build","Test.csproj","-c","Release","--disable-build-servers","-m:1","-v:q",
                        "-p:NuGetAudit=false"],check=True,cwd=root,timeout=180)
        for job in args.jobs:
            subprocess.run(["dotnet","bin/Release/net10.0/Test.dll",job],cwd=root,check=True,timeout=240)
