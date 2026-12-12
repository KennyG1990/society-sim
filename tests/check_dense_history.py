"""Build the public-only history fixture. Capacity refusal is distinct from corruption and from success."""
import argparse
import ctypes
import json
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def check_free(folder):
    if shutil.disk_usage(folder).free < 2*1024**3:
        raise RuntimeError("Low scratch space")
    if sys.platform == "win32":
        # MEMORYSTATUSEX starts with two DWORDs, total physical bytes and available physical bytes.
        memory = (ctypes.c_uint64*8)()
        memory[0] = ctypes.sizeof(memory)
        if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(memory)) or memory[2] < 4*1024**3:
            raise RuntimeError("Low available physical memory")


def run(archive, sizes, compact):
    with TemporaryDirectory() as folder:
        root = Path(folder)
        check_free(root)
        with ZipFile(archive) as bundle:
            bundle.extract("SocietySim.dll", root)
        shutil.copyfile(Path(__file__).with_name("DenseHistoryProbe.cs"), root/"Program.cs")
        (root/"Test.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
<ItemGroup><Reference Include="SocietySim"><HintPath>SocietySim.dll</HintPath></Reference></ItemGroup></Project>""")
        subprocess.run(["dotnet","build","Test.csproj","-c","Release","--disable-build-servers","-m:1","-v:q",
                        "-p:NuGetAudit=false"],check=True,cwd=root,timeout=180)
        unsupported=[]
        for size in sizes:
            for mode in ("idle","dense"):
                job=root/(size+"-"+mode)
                job.mkdir()
                check_free(job)
                data=subprocess.run(["dotnet",str(root/"bin/Release/net10.0/Test.dll"),size,mode,
                                     *(["br1"] if compact else [])],cwd=job,
                                    text=True,stdout=subprocess.PIPE,timeout=240)
                print(data.stdout, end="", flush=True)
                data.check_returncode()
                if not json.loads(data.stdout)["durable"]:
                    unsupported.append((size,mode))
        if unsupported:
            print("CAPACITY FAILED, prior generation intact:",unsupported)
            return 2
        return 0


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("archive")
    parser.add_argument("sizes",nargs="+",choices=["1000","10000","100000"])
    parser.add_argument("--compact",action="store_true",help="Explicitly select br1 in both fixtures")
    args=parser.parse_args()
    sys.exit(run(args.archive,args.sizes,args.compact))
